// No-rules brawl: one continuous fight until a knockout.
import * as THREE from 'three';
import { Brawler } from './brawler.js';
import { blankInput } from './fighter.js';
import { BrawlAI } from './brawlai.js';
import { World, FLOOR_Y, RING_Y } from './world.js';
import { WEAPONS } from './weapons.js';
import { FIGHTER_MIN_DIST } from './config.js';
import { clamp, rand, chance } from './mathutil.js';

const V = THREE.Vector3;

function newStats() {
  return { thrown: 0, landed: 0, dmg: 0, counters: 0, blocked: 0, kd: 0, weaponHits: 0, throws: 0, ringouts: 0, dives: 0, perfect: 0, parries: 0, tables: 0 };
}

export class BrawlMatch {
  constructor(defs, weaponIds, controllers, settings) {
    this.settings = settings;
    this.world = new World();
    this.fighters = [new Brawler(defs[0], 0, this.world, weaponIds[0]), new Brawler(defs[1], 1, this.world, weaponIds[1])];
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
      if (this.phaseT > 4.5 || this.skipIntro) {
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
      }
      this.updateItems(dt);
      if (this.phase === 'ko' && this.phaseT > 1.4 && this.result && !this.result.celebrating) {
        const w = this.result.winner;
        this.result.celebrating = true;
        if (!w.isDown && !w.airborne) { w.punch = null; w.swing = null; w.setState('scripted'); w.forcedMove = { target: null, faceYaw: w.yaw }; w.celebrate = 0.01; }
      }
      if (this.phase === 'ko' && this.phaseT > 5) this.setPhase('result');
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
    if (ev.punch.crit) { ev.crit = true; this.slow(0.3, 0.3); }
    this.emit(ev);
    if (def.koed) return;
    // ring-out: heavy shots near the ropes send the opponent flying over them
    if (this.tryRingOut(att, def, ev.dmg, ev.punch.power || ev.punch.crit)) return;
    if (ev.knockdown) this.knockDown(def, att, ev.knockdown);
    else if (ev.daze) def.startDaze(ev.daze, this);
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
    const it = { id: this.itemSerial++, def, hp: def.hp, pos: f.pos.clone(), yaw: 0, held: null, onGround: false, owner: f };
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
    const res = o.receiveWeapon(f, raw, s.heavy, hitPt, this);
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
}
