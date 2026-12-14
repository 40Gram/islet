// No-rules brawl: one continuous fight until a knockout.
import * as THREE from 'three';
import { Brawler } from './brawler.js';
import { KICKS, SPECIALS } from './moves.js';
import { blankInput } from './fighter.js';
import { BrawlAI } from './brawlai.js';
import { POWER_LIST, POWERS } from './powers.js';
import { World, FLOOR_Y, RING_Y } from './world.js';
import { WEAPONS } from './weapons.js';
import { FIGHTER_MIN_DIST } from './config.js';
import { clamp, rand, chance } from './mathutil.js';

const V = THREE.Vector3;

function newStats() {
  return { thrown: 0, landed: 0, dmg: 0, counters: 0, blocked: 0, kd: 0, weaponHits: 0, throws: 0, ringouts: 0, dives: 0, perfect: 0, parries: 0, tables: 0, kicks: 0, combos: 0, secrets: 0, signatures: 0 };
}

// named combos: sequences of landed attacks
export const COMBOS = [
  { name: 'Двойка-тройка', seq: ['jab', 'cross', 'lhook'], effect: 'daze' },
  { name: 'Мельница', seq: ['lhook', 'rupper'], effect: 'dmg', bonus: 8 },
  { name: 'Тайский клинч', seq: ['k_knee', 'k_knee'], effect: 'daze', bonus: 6 },
  { name: 'Ножницы', seq: ['jab', 'k_high'], effect: 'dmg', bonus: 10 },
  { name: 'Палач', seq: ['cross', 'cross', 'k_front'], effect: 'push', bonus: 6 },
  { name: 'Гроза', seq: ['jab', 'jab', 'cross', 'rupper'], effect: 'daze', bonus: 10 },
  { name: 'Подкос', seq: ['k_low', 'k_low'], effect: 'dmg', bonus: 6 },
];

export class BrawlMatch {
  constructor(defs, weaponIds, controllers, settings, powers = []) {
    this.settings = settings;
    this.world = new World();
    this.fighters = [new Brawler(defs[0], 0, this.world, weaponIds[0]), new Brawler(defs[1], 1, this.world, weaponIds[1])];
    this.fighters.forEach((f, i) => { f.power = powers[i] || POWER_LIST[(Math.random() * POWER_LIST.length) | 0]; f.resetPowerRound(); });
    this.controllers = controllers.map((c, i) => (c.type === 'cpu' ? { ...c, ai: new BrawlAI(this.fighters[i], c.difficulty || settings.difficulty, this) } : c));
    this.fighters[0].place(-1.3, 0.2, Math.PI / 2);
    this.fighters[1].place(1.3, -0.2, -Math.PI / 2);
    for (const f of this.fighters) { f.setState('scripted'); f.forcedMove = { target: null, faceYaw: f.yaw }; }
    this.phase = 'intro'; this.phaseT = 0;
    this.time = 0; this.fightTime = 0;
    this.events = [];
    this.timeScale = 1; this.slowmo = 0;
    this.stats = [newStats(), newStats()];
    this.getups = [null, null];
    this.result = null;
    this.itemSerial = 1;
    this.rounds = settings.rounds || 3;
    this.toWin = Math.ceil(this.rounds / 2);
    this.round = 1;
    this.wins = [0, 0];
    this.hitLog = [[], []];
    this.tug = null;
    this.poseAll(0);
  }

  emit(e) { this.events.push(e); }
  isHuman(i) { return this.controllers[i].type === 'human'; }
  opp(f) { return f === this.fighters[0] ? this.fighters[1] : this.fighters[0]; }
  idx(f) { return f === this.fighters[0] ? 0 : 1; }
  setPhase(p) { this.phase = p; this.phaseT = 0; }
  slow(scale, dur) { this.timeScale = scale; this.slowmo = dur; }

  poseAll(dt) {
    const [a, b] = this.fighters;
    a.computePose(b, this.time, dt);
    b.computePose(a, this.time, dt);
  }

  update(dt, humanInputs, triggerVals) {
    this.time += dt;
    this.phaseT += dt;
    if (this.phase === 'intro') {
      for (const f of this.fighters) f.update(dt, blankInput(), this.opp(f), this);
      if (this.phaseT > (this.round > 1 ? 2.6 : 4.5) || this.skipIntro) {
        this.skipIntro = false;
        this.setPhase('fight');
        for (const f of this.fighters) { f.forcedMove = null; f.setState('idle'); }
        this.emit({ type: 'bell', count: 1 });
        this.emit({ type: 'fightStart' });
      }
      this.poseAll(dt);
      return;
    }
    if (this.phase === 'fight' || this.phase === 'ko') {
      if (this.phase === 'fight') this.fightTime += dt;
      const inputs = this.fighters.map((f, i) => {
        if (this.phase !== 'fight') return blankInput();
        const c = this.controllers[i];
        if (c.type === 'cpu') return c.ai.think(dt, this.opp(f));
        return humanInputs[i] || blankInput();
      });
      for (let i = 0; i < 2; i++) this.fighters[i].update(dt, inputs[i], this.opp(this.fighters[i]), this);
      this.updateGetups(dt, triggerVals);
      this.separate();
      this.poseAll(dt);
      for (let i = 0; i < 2; i++) {
        const f = this.fighters[i];
        const ev = f.checkPunch(this.opp(f));
        if (ev) this.handlePunch(ev);
        if (f.state === 'swing') this.checkSwing(f);
        if (f.state === 'kick') this.checkKick(f);
        if (f.state === 'special') this.checkSpecial(f);
      }
      this.updateTug(dt, inputs);
      this.updateItems(dt);
      if (this.phase === 'ko' && this.phaseT > 1.4 && this.result && !this.result.celebrating) {
        const w = this.result.winner;
        this.result.celebrating = true;
        if (!w.isDown && !w.airborne) { w.punch = null; w.swing = null; w.setState('scripted'); w.forcedMove = { target: null, faceYaw: w.yaw }; w.celebrate = 0.01; }
      }
      if (this.phase === 'ko' && this.phaseT > 4.5) {
        const wi = this.idx(this.result.winner);
        this.wins[wi]++;
        if (this.wins[wi] >= this.toWin) { this.result.final = true; this.setPhase('result'); }
        else this.nextRound();
      }
    }
    if (this.phase === 'result') {
      for (const f of this.fighters) f.update(dt, blankInput(), this.opp(f), this);
      this.poseAll(dt);
    }
    if (this.slowmo > 0) { this.slowmo -= dt / Math.max(0.15, this.timeScale); if (this.slowmo <= 0) this.timeScale = 1; }
  }

  // ---------------------------------------------------------------- collisions
  separate() {
    const [a, b] = this.fighters;
    if (a.airborne || b.airborne) return;
    if (a.state === 'grab' || b.state === 'grab') return;
    if (Math.abs(a.pos.y - b.pos.y) > 0.5) return;
    const d = new V().subVectors(b.pos, a.pos).setY(0);
    let dist = d.length();
    const minD = a.isDown || b.isDown ? 0.75 : FIGHTER_MIN_DIST;
    if (dist < minD) {
      if (dist < 1e-5) { d.set(1, 0, 0); dist = 1e-5; }
      d.divideScalar(dist);
      const push = minD - dist;
      const pa = a.pos.clone(), pb = b.pos.clone();
      if (a.isDown) b.pos.addScaledVector(d, push);
      else if (b.isDown) a.pos.addScaledVector(d, -push);
      else { a.pos.addScaledVector(d, -push / 2); b.pos.addScaledVector(d, push / 2); }
      this.world.constrain(a, pa); this.world.constrain(b, pb);
    }
  }

  // ---------------------------------------------------------------- punches
  handlePunch(ev) {
    const att = ev.attacker, def = ev.defender, ai = this.idx(att);
    const st = this.stats[ai];
    st.thrown++;
    if (ev.type === 'miss') {
      att.stamina = Math.max(0, att.stamina - ev.punch.cost * 0.4);
      this.emit(ev);
      return;
    }
    if (ev.type === 'parry') {
      this.stats[1 - ai].parries++;
      att.startDaze(1.25, this);
      def.counterWindow = 1.0;
      this.slow(0.35, 0.35);
      this.emit({ type: 'parry', fighter: def, attacker: att, point: ev.point });
      return;
    }
    ev.ctx = this;
    def.receive(ev);
    if (ev.type === 'block') { this.stats[1 - ai].blocked++; this.emit(ev); return; }
    st.landed++; st.dmg += ev.dmg;
    if (ev.counter) st.counters++;
    this.gainSig(att, def, ev.dmg * 0.32);
    if (ev.punch.crit) { ev.crit = true; this.slow(0.3, 0.3); }
    this.emit(ev);
    if (def.koed) return;
    // ring-out: heavy shots near the ropes send the opponent flying over them
    if (ev.punch.stormEnd) {
      const dir = new V().subVectors(def.pos, att.pos).setY(0).normalize();
      if (this.tryRingOut(att, def, Math.max(ev.dmg, 16), true)) return;
      def.walk.copy(dir).multiplyScalar(3.6);
      if (!ev.knockdown && !def.koed) def.startDaze(1.2, this);
      this.emit({ type: 'stormEnd', fighter: att, target: def });
      return;
    }
    if (this.tryRingOut(att, def, ev.dmg, ev.punch.power || ev.punch.crit)) return;
    if (ev.knockdown) this.knockDown(def, att, ev.knockdown);
    else if (ev.daze) def.startDaze(ev.daze, this);
    if (!def.koed && !def.isDown && !def.airborne) this.logHit(att, ev.punch.def.id);
    else if (ev.dmg > 16 && !ev.punch.body) this.slow(0.5, 0.2);
  }

  tryRingOut(att, def, dmg, heavy) {
    const W = this.world;
    if (!W.inRing(def.pos.x, def.pos.z)) return false;
    if (W.ropeDist(def.pos.x, def.pos.z) > 0.6) return false;
    const n = W.ropeNormal(def.pos.x, def.pos.z);
    const dir = new V().subVectors(def.pos, att.pos).setY(0).normalize();
    if (dir.dot(n) < 0.45) return false;
    const strong = (heavy && dmg > 13) || (def.state === 'dazed' && dmg > 9) || dmg > 22;
    if (!strong) return false;
    def.launch(dir.multiplyScalar(3.3 + dmg * 0.04), 4.6, 'ringout', att, this);
    this.stats[this.idx(att)].ringouts++;
    this.slow(0.35, 0.5);
    this.emit({ type: 'ringOut', fighter: def, attacker: att });
    return true;
  }

  // ---------------------------------------------------------------- weapons
  spawnWeapon(f, id) {
    const def = WEAPONS[id];
    const it = { id: this.itemSerial++, def, hp: Math.random() < 0.5 ? 1 : 2, pos: f.pos.clone(), yaw: 0, held: null, onGround: false, owner: f };
    this.world.items.push(it);
    return it;
  }

  checkSwing(f) {
    const s = f.swing;
    if (!s || s.phase !== 'strike' || s.hit) return;
    const o = this.opp(f);
    if (!f.wGrip) return;
    const head = f.wGrip.clone().addScaledVector(f.wDir, s.def.headLen);
    const mid = f.wGrip.clone().addScaledVector(f.wDir, s.def.headLen * 0.55);
    if (Brawler.untouchable(o)) return;
    const targets = o.isDown ? [[o.pose.chest, 0.34], [o.pose.pelvis, 0.34], [o.pose.head, 0.25]] : [[o.pose.head, 0.21], [o.pose.chest, 0.28], [o.pose.bodyPoint, 0.26]];
    let hitPt = null;
    for (const [c, r] of targets) for (const p of [head, mid]) if (!hitPt && p.distanceTo(c) < r + 0.06) hitPt = p.clone();
    if (!hitPt) return;
    s.hit = true;
    const it = f.weapon;
    const ai = this.idx(f);
    // parry / block
    const toAtt = new V().subVectors(f.pos, o.pos).setY(0).normalize();
    const facing = toAtt.dot(o.forward(new V())) > 0.35;
    if (o.parryT > 0 && facing && !o.isDown) {
      f.startDaze(1.4, this); o.counterWindow = 1.0;
      this.slow(0.35, 0.35);
      this.emit({ type: 'parry', fighter: o, attacker: f, point: hitPt, weapon: true });
      this.damageWeapon(f, 1);
      return;
    }
    let raw = (s.heavy ? s.def.heavyDmg : s.def.dmg) * (0.85 + 0.3 * f.s.power) * (s.crit ? 1.6 : 1);
    if (o.blockAmt > 0.55 && facing && !o.isDown && (o.state === 'idle' || o.state === 'hit')) {
      const eff = s.def.id === 'hammer' && s.heavy ? 0.35 : 0.6;
      raw *= 1 - eff;
      o.stamina -= 14;
      this.emit({ type: 'weaponBlock', fighter: o, attacker: f, point: hitPt, weapon: s.def.id });
      o.applyHP(raw, this, f);
      this.damageWeapon(f, 1);
      return;
    }
    if (f.rageT > 0) raw *= 1.4;
    const res = o.receiveWeapon(f, raw, s.heavy, hitPt, this);
    this.gainSig(f, o, raw * 0.6);
    this.stats[ai].weaponHits++; this.stats[ai].landed++; this.stats[ai].dmg += raw;
    this.emit({ type: 'weaponHit', attacker: f, defender: o, point: hitPt, weapon: s.def.id, raw, heavy: s.heavy, crit: s.crit, dazed: !!res.daze, ko: o.koed });
    this.damageWeapon(f, 1);
    this.slow(s.heavy ? 0.3 : 0.55, s.heavy ? 0.35 : 0.15);
    if (o.koed || o.isDown) return;
    if (this.tryRingOut(f, o, raw * 1.2, s.heavy)) return;
    if (res.knockdown) this.knockDown(o, f, 'back');
    else if (res.daze) o.startDaze(res.daze, this);
  }

  damageWeapon(f, n) {
    const it = f.weapon;
    if (!it) return;
    it.hp -= n;
    if (it.hp <= 0) {
      f.weapon = null;
      this.world.items = this.world.items.filter((x) => x !== it);
      if (it.owner) { it.owner.weaponOut = false; it.owner.weaponCD = 12; }
      this.emit({ type: 'weaponBreak', fighter: f, item: it, point: f.wGrip ? f.wGrip.clone() : f.pose.chest.clone() });
    }
  }

  updateItems(dt) {
    for (const it of this.world.items) {
      if (it.held) { const h = it.held; it.pos.copy(h.wGrip || h.pose.chest); continue; }
      if (it.onGround) {
        const gy = this.world.floorAt(it.pos.x, it.pos.z) + 0.03;
        if (it.pos.y > gy) it.pos.y = Math.max(gy, it.pos.y - dt * 4);
      }
    }
  }

  // ---------------------------------------------------------------- dives
  diveLanded(f) {
    const o = this.opp(f);
    const ai = this.idx(f);
    const d = Math.hypot(o.pos.x - f.pos.x, o.pos.z - f.pos.z);
    this.stats[ai].dives++;
    if (d < 1.0 && !Brawler.untouchable(o) && !o.isDown) {
      o.applyHP(20 + 6 * f.s.power, this, f);
      this.emit({ type: 'diveHit', fighter: f, target: o });
      this.slow(0.25, 0.6);
      if (!o.koed) this.knockDown(o, f, 'back');
      // attacker rolls off
      f.setState('down'); f.fall = 0.7; f.fallType = 'knee'; f.downT = 0; f.quickUp = 0.9;
      if (!f.koed) this.onDown(f, 'roll');
    } else {
      f.applyHP(9, this, o);
      this.emit({ type: 'diveMiss', fighter: f });
      f.setState('down'); f.fall = 1; f.fallType = 'back'; f.downT = 0; f.quickUp = 1.6;
      if (!f.koed) this.onDown(f, 'crash');
    }
    f.vel.set(0, 0, 0);
  }

  // ---------------------------------------------------------------- downs & getups
  knockDown(f, by, type) {
    if (f.isDown || f.koed) return;
    if (f.power === 'chin' && !f.chinUsed && !f.airborne) {
      // stone chin: shrug off one knockdown per round
      f.chinUsed = true;
      f.punch = null; f.buffer = null; f.hitstun = 0.45;
      if (f.state !== 'dazed') f.setState('hit');
      f.stun *= 0.5;
      this.emit({ type: 'power', fighter: f, id: 'chin', name: POWERS.chin.name });
      return;
    }
    if (f.state === 'grab') f.releaseGrab();
    if (f.weapon && chance(0.6)) f.dropWeapon(this);
    f.knockDown(type);
    this.stats[this.idx(by)].kd++;
    this.slow(0.3, 0.5);
    this.emit({ type: 'knockdown', fighter: f, attacker: by });
    this.onDown(f, 'kd');
  }

  onDown(f, cause) {
    if (f.koed) return;
    const i = this.idx(f);
    const human = this.isHuman(i);
    const n = f.kdTotal;
    const g = {
      t: 0, human, progress: 0, zones: [{ c: 0.5, ph: rand(0, 6) }, { c: 0.5, ph: rand(0, 6) }],
      width: Math.max(0.08, 0.2 + 0.04 * (f.traits.has('heart') ? 1 : 0) - 0.02 * n - (f.hp < 25 ? 0.03 : 0)),
      speed: 0.7 + 0.12 * n, autoAt: 7.5,
    };
    if (!human) {
      const ai = this.controllers[i].ai;
      g.autoAt = ai.getupTime(f);
    }
    if (f.quickUp) { g.autoAt = f.quickUp; g.quick = true; f.quickUp = 0; }
    this.getups[i] = g;
  }

  updateGetups(dt, triggerVals) {
    for (let i = 0; i < 2; i++) {
      const g = this.getups[i];
      const f = this.fighters[i];
      if (!g) continue;
      if (f.koed) { this.getups[i] = null; continue; }
      if (f.state !== 'down') { this.getups[i] = null; continue; }
      g.t += dt;
      if (g.human && !g.quick && g.t > 0.8) {
        const [l, r] = (triggerVals && triggerVals[i]) || [0, 0];
        const vals = [l, r];
        let inside = 0;
        for (let k = 0; k < 2; k++) {
          const z = g.zones[k];
          const tt = g.t * g.speed + z.ph;
          z.c = clamp(0.5 + 0.32 * Math.sin(tt * (1 + k * 0.37)) + 0.1 * Math.sin(tt * 2.3 + k), 0.1, 0.9);
          z.in = Math.abs(vals[k] - z.c) < g.width;
          z.v = vals[k];
          if (z.in) inside++;
        }
        g.progress = clamp(g.progress + (inside === 2 ? dt * 0.55 : inside === 1 ? dt * 0.08 : -dt * 0.05), 0, 1);
      }
      if (g.progress >= 1 || g.t >= g.autoAt) {
        f.recoverFromKnockdown();
        f.getupInv = 1.0;
        this.getups[i] = null;
        this.emit({ type: 'getup', fighter: f });
      }
    }
  }

  onKO(f, by) {
    if (this.result) return;
    if (this.tug) { const T = this.tug; this.tug = null; T.att.chokeTarget = null; for (const x of [T.att, T.def]) if (x !== f) x.setState('idle'); }
    const winner = by && by !== f ? by : this.opp(f);
    f.punch = null; f.swing = null;
    if (f.state === 'grab') f.releaseGrab();
    if (!f.airborne) { f.setState('out'); f.fallType = f.fallType || 'back'; }
    f.koed = true;
    this.getups[this.idx(f)] = null;
    this.result = { winner, loser: f, time: this.fightTime, method: 'Нокаут' };
    this.slow(0.2, 1.2);
    this.emit({ type: 'ko', winner, loser: f });
    this.setPhase('ko');
  }

  // ---------------------------------------------------------------- rounds
  nextRound() {
    this.round++;
    this.result = null;
    this.tug = null;
    this.getups = [null, null];
    this.world.items.length = 0;
    this.hitLog = [[], []];
    const keepSig = this.fighters.map((f) => f.sig || 0);
    for (let i = 0; i < 2; i++) {
      const f = this.fighters[i];
      f.resetFight(); f.resetBrawl();
      f.sig = keepSig[i];
      f.place(i === 0 ? -1.3 : 1.3, i === 0 ? 0.2 : -0.2, i === 0 ? Math.PI / 2 : -Math.PI / 2);
      f.setState('scripted'); f.forcedMove = { target: null, faceYaw: f.yaw };
    }
    this.setPhase('intro');
    this.emit({ type: 'roundStart', round: this.round, wins: [...this.wins] });
  }

  // ---------------------------------------------------------------- exhaustion
  collapse(f) {
    if (f.isDown || f.koed) return;
    f.knockDown('knee');
    f.kdTotal = Math.max(0, f.kdTotal - 1);
    f.quickUp = 2.2;
    f.stamina = 0;
    f.gassed = true;
    this.emit({ type: 'collapse', fighter: f });
    this.onDown(f, 'gassed');
  }

  // ---------------------------------------------------------------- generic raw hits (kicks / specials)
  rawHit(att, def, raw, opts) {
    const ai = this.idx(att);
    if (att.rageT > 0) raw *= 1.4;
    if (opts.crit) raw *= 1.6;
    const res = def.receiveWeapon(att, raw, !!opts.heavy, opts.point, this);
    this.stats[ai].landed++; this.stats[ai].dmg += raw;
    this.gainSig(att, def, raw);
    return res;
  }

  gainSig(att, def, raw) {
    att.sig = Math.min(100, (att.sig || 0) + raw * 0.9);
    def.sig = Math.min(100, (def.sig || 0) + raw * 0.55);
  }

  blockedBy(def, att, low) {
    const toAtt = new V().subVectors(att.pos, def.pos).setY(0).normalize();
    const facing = toAtt.dot(def.forward(new V())) > 0.35;
    if (!facing || def.isDown || !(def.state === 'idle' || def.state === 'hit')) return false;
    if (def.blockAmt < 0.55) return false;
    return low ? def.blockLow > 0.5 : true;
  }

  parried(def, att) {
    const toAtt = new V().subVectors(att.pos, def.pos).setY(0).normalize();
    return def.parryT > 0 && toAtt.dot(def.forward(new V())) > 0.3 && !def.isDown;
  }

  checkKick(f) {
    const k = f.kick;
    if (!k || k.phase !== 'ext' || k.hit || !f.kickPoint) return;
    const o = this.opp(f);
    if (Brawler.untouchable(o) || o.isDown) return;
    const p = f.kickPoint;
    let hit = false;
    if (k.def.target === 'head') hit = p.distanceTo(o.pose.head) < 0.26;
    else if (k.def.target === 'legs') hit = Math.hypot(p.x - o.pos.x, p.z - o.pos.z) < 0.42 && Math.abs(p.y - o.pos.y) < 0.5;
    else hit = p.distanceTo(o.pose.bodyPoint) < 0.34 || p.distanceTo(o.pose.chest) < 0.32;
    if (!hit) return;
    k.hit = true;
    const ai = this.idx(f);
    this.stats[ai].thrown++; this.stats[ai].kicks++;
    if (this.parried(o, f)) {
      f.startDaze(1.3, this); o.counterWindow = 1;
      this.slow(0.35, 0.35);
      this.emit({ type: 'parry', fighter: o, attacker: f, point: p.clone() });
      return;
    }
    let raw = k.def.dmg * (0.8 + 0.4 * f.s.power);
    if (this.blockedBy(o, f, k.type === 'low')) {
      raw *= 0.35; o.stamina -= 10;
      o.applyHP(raw * 0.5, this, f);
      this.emit({ type: 'kickBlock', fighter: o, attacker: f, point: p.clone() });
      return;
    }
    const res = this.rawHit(f, o, raw, { heavy: k.type === 'high', point: p, crit: k.crit });
    this.emit({ type: 'kickHit', attacker: f, defender: o, kick: k.type, name: k.def.name, point: p.clone(), raw });
    if (o.koed) return;
    this.logHit(f, k.def.id);
    if (k.type === 'low') { o.quickUp = 1.4; this.knockDown(o, f, 'back'); return; }
    if (k.type === 'front') {
      const dir = new V().subVectors(o.pos, f.pos).setY(0).normalize();
      o.walk.copy(dir).multiplyScalar(3.2);
      if (this.tryRingOut(f, o, raw + 6, true)) return;
    }
    if (res.knockdown) this.knockDown(o, f, 'back');
    else if (res.daze) o.startDaze(res.daze, this);
  }

  checkSpecial(f) {
    const s = f.sp;
    if (!s || s.phase !== 'ext' || s.hit) return;
    const o = this.opp(f);
    if (o.isDown || Brawler.untouchable(o)) return;
    const p = f.specialStrikePoint();
    if (!p) return;
    const tgt = s.def.target === 'head' ? o.pose.head : s.def.target === 'low' ? o.pose.pelvis : o.pose.bodyPoint;
    if (p.distanceTo(tgt) > (s.def.target === 'head' ? 0.3 : 0.36)) return;
    s.hit = true;
    if (this.parried(o, f)) {
      f.startDaze(s.def.signature ? 2.0 : 1.3, this); o.counterWindow = 1;
      if (s.def.signature) f.sig = 0;
      this.slow(0.3, 0.5);
      this.emit({ type: s.def.signature ? 'sigCounter' : 'parry', fighter: f, by: o, attacker: f, point: p.clone() });
      return;
    }
    if (this.blockedBy(o, f, false) && s.id !== 'lowblow' && s.id !== 'headbutt') {
      o.stamina -= 15;
      this.emit({ type: s.def.signature ? 'sigFail' : 'kickBlock', fighter: s.def.signature ? f : o, attacker: f, reason: 'block', point: p.clone() });
      if (s.def.signature) f.startDaze(0.9, this);
      return;
    }
    const raw = s.def.dmg * (0.85 + 0.3 * f.s.power);
    const res = this.rawHit(f, o, raw, { heavy: true, point: p, crit: s.crit });
    if (s.id === 'headbutt') f.applyHP(2, this, o);
    if (s.def.signature) this.stats[this.idx(f)].signatures++;
    this.emit({ type: 'specialHit', attacker: f, defender: o, id: s.id, name: s.def.name, point: p.clone(), raw, signature: !!s.def.signature });
    this.slow(s.def.signature ? 0.2 : 0.4, s.def.signature ? 0.8 : 0.3);
    if (o.koed) return;
    if (s.def.knockdown || res.knockdown) { if (!this.tryRingOut(f, o, raw, true)) this.knockDown(o, f, 'back'); }
    else if (s.def.daze) { o.stunImmune = 0; if (o.state !== 'dazed') o.startDaze(s.def.daze, this); }
    else if (res.daze) o.startDaze(res.daze, this);
  }

  // ---------------------------------------------------------------- combos
  logHit(f, id) {
    const i = this.idx(f);
    const log = this.hitLog[i];
    const now = this.time;
    log.push({ id, at: now });
    while (log.length && now - log[0].at > 2.2) log.shift();
    for (const C of COMBOS) {
      const n = C.seq.length;
      if (log.length < n) continue;
      const tail = log.slice(-n);
      let ok = true;
      for (let k = 0; k < n; k++) { if (tail[k].id !== C.seq[k]) ok = false; if (k && tail[k].at - tail[k - 1].at > 1.0) ok = false; }
      if (!ok) continue;
      log.length = 0;
      const o = this.opp(f);
      this.stats[i].combos++;
      if (C.bonus) o.applyHP(C.bonus, this, f);
      this.gainSig(f, o, 10);
      this.emit({ type: 'combo', fighter: f, name: C.name });
      if (o.koed || o.isDown) return;
      if (C.effect === 'daze' && o.state !== 'dazed') { o.stunImmune = 0; o.startDaze(1.6, this); }
      if (C.effect === 'push') { const dir = new V().subVectors(o.pos, f.pos).setY(0).normalize(); if (!this.tryRingOut(f, o, 30, true)) o.walk.copy(dir).multiplyScalar(4); }
      return;
    }
  }

  // ---------------------------------------------------------------- signature choke: shared tug-of-war bar
  startTug(att, def) {
    if (att.state === 'grab') att.releaseGrab();
    att.punch = null; def.punch = null; att.swing = null; def.swing = null; att.kick = null; def.kick = null;
    if (def.weapon) def.dropWeapon(this);
    att.setState('choke'); def.setState('choked');
    att.chokeTarget = def;
    this.tug = { att, def, pos: 0, t: 0, cpuAcc: [0, 0] };
    this.stats[this.idx(att)].signatures++;
    this.slow(0.4, 0.4);
    this.emit({ type: 'sigStart', fighter: att, id: 'choke', name: 'Медвежьи объятия' });
    this.emit({ type: 'tugStart', att, def });
  }

  updateTug(dt, inputs) {
    const T = this.tug;
    if (!T) return;
    T.t += dt;
    const ai = this.idx(T.att), di = this.idx(T.def);
    const presses = [0, 0];
    for (const i of [ai, di]) {
      const c = this.controllers[i];
      if (c.type === 'cpu') {
        const rate = { easy: 5, normal: 7.5, hard: 9.5, legend: 11 }[c.ai.diffKey] || 7.5;
        T.cpuAcc[i] += dt * rate * (0.8 + Math.random() * 0.4);
        while (T.cpuAcc[i] >= 1) { T.cpuAcc[i] -= 1; presses[i]++; }
      } else {
        const inp = inputs[i];
        if (inp && inp.pressed && inp.pressed.jab) presses[i]++;
      }
    }
    T.pos += presses[ai] - presses[di];
    if (presses[ai] || presses[di]) this.emit({ type: 'tugPress', pos: T.pos });
    const done = T.pos >= 20 ? 'att' : T.pos <= -20 ? 'def' : T.t > 14 ? (T.pos >= 0 ? 'att' : 'def') : null;
    if (!done) return;
    const { att, def } = T;
    this.tug = null;
    att.chokeTarget = null;
    att.setState('idle'); def.setState('idle'); def.poseLift = 0;
    if (done === 'att') {
      def.applyHP(26 + 6 * att.s.power, this, att);
      this.emit({ type: 'tugEnd', winner: att, loser: def, att: true });
      if (!def.koed) { def.stunImmune = 0; this.knockDown(def, att, 'back'); }
    } else {
      this.emit({ type: 'tugEnd', winner: def, loser: att, att: false });
      att.startDaze(1.6, this);
      const dir = new V().subVectors(def.pos, att.pos).setY(0).normalize();
      def.walk.copy(dir).multiplyScalar(1.5);
    }
  }
}
