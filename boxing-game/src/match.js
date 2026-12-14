// Match flow: rounds, clock, referee, knockdowns, clinches, stats and judges.
import * as THREE from 'three';
import { Fighter, blankInput } from './fighter.js';
import { AIController } from './ai.js';
import { RING_HALF, FIGHTER_MIN_DIST, REFEREE_LOOK } from './config.js';
import { clamp, rand, chance, lerp, angleWrap } from './mathutil.js';

const V = THREE.Vector3;
const C = RING_HALF - 0.5;
export const CORNERS = {
  red: new V(-C, 0, -C), blue: new V(C, 0, C), n1: new V(C, 0, -C), n2: new V(-C, 0, C),
};

function newRoundStats() {
  return { thrown: 0, landed: 0, jabT: 0, jabL: 0, powT: 0, powL: 0, head: 0, body: 0, dmg: 0, kd: 0, blocked: 0, counters: 0, forward: 0 };
}

const JUDGE_NAMES = ['Р. Карвальо', 'Д. Мэйсон', 'Е. Ковальчук', 'С. Ли', 'М. Бергер', 'А. Сантос'];

export class Match {
  constructor(defs, controllers, settings) {
    this.settings = settings;
    this.fighters = [new Fighter(defs[0], 0), new Fighter(defs[1], 1)];
    this.controllers = controllers.map((c, i) => {
      if (c.type === 'cpu') return { ...c, ai: new AIController(this.fighters[i], c.difficulty || settings.difficulty) };
      return c;
    });
    this.ref = new Fighter({ name: 'Рефери', stance: 'orthodox', stats: { power: 10, speed: 50, stamina: 100, chin: 100, defense: 50, footwork: 70 }, traits: [], look: REFEREE_LOOK }, 2);
    this.ref.isRef = true;
    this.round = 0;
    this.totalRounds = settings.rounds;
    this.roundLength = settings.roundLength;
    this.clock = this.roundLength;
    this.phase = 'intro';
    this.phaseT = 0;
    this.events = [];
    this.time = 0;
    this.timeScale = 1;
    this.slowmo = 0;
    this.stats = [[], []];
    this.totals = [newRoundStats(), newRoundStats()];
    const jn = [...JUDGE_NAMES].sort(() => Math.random() - 0.5).slice(0, 3);
    this.judges = jn.map((name) => ({ name, cards: [], bias: rand(-0.35, 0.35) }));
    this.result = null;
    this.kd = null;
    this.clinch = null;
    this.refSide = 1;
    this.paused = false;
    this.lastPunchLanded = null;

    this.fighters[0].place(CORNERS.red.x, CORNERS.red.z, Math.PI / 4);
    this.fighters[1].place(CORNERS.blue.x, CORNERS.blue.z, -3 * Math.PI / 4);
    this.ref.place(0, -C * 0.9, 0);
    this.ref.setState('scripted');
    this.ref.forcedMove = { target: new V(0, 0, 0), speed: 1.2 };
    for (const f of this.fighters) { f.setState('scripted'); f.forcedMove = { target: null, faceYaw: f.yaw }; }
    this.poseAll(0);
  }

  emit(e) { this.events.push(e); }
  isHuman(i) { return this.controllers[i].type === 'human'; }
  opp(f) { return f === this.fighters[0] ? this.fighters[1] : this.fighters[0]; }
  idx(f) { return f === this.fighters[0] ? 0 : 1; }

  setPhase(p) { this.phase = p; this.phaseT = 0; }

  // ------------------------------------------------------------------ update
  update(dt, humanInputs, triggerVals) {
    this.time += dt;
    this.phaseT += dt;
    const [a, b] = this.fighters;
    switch (this.phase) {
      case 'intro':
        if (this.phaseT > 5.5 || this.skipIntro) this.startRound();
        break;
      case 'roundStart':
        if (this.phaseT > 2.6) {
          this.setPhase('fight');
          this.emit({ type: 'bell', count: 1 });
          for (const f of this.fighters) { f.forcedMove = null; f.setState('idle'); }
        }
        break;
      case 'fight':
        this.updateFight(dt, humanInputs);
        break;
      case 'knockdown':
        this.updateKnockdown(dt, humanInputs, triggerVals);
        break;
      case 'roundEnd':
        if (this.phaseT > 3.2) {
          if (this.result) this.goToDecision();
          else { this.recoverBetweenRounds(); this.setPhase('break'); }
        }
        break;
      case 'break':
        // UI controls skipping; auto after 12 s
        if (this.phaseT > 12 || this.skipBreak) { this.skipBreak = false; this.startRound(); }
        break;
      case 'stoppage':
        if (this.phaseT > 4.5) this.setPhase('result');
        break;
      case 'decision':
        if (this.phaseT > 3.0 && !this.result.announced) { this.result.announced = true; this.emit({ type: 'decision', result: this.result }); }
        if (this.phaseT > 4.0) this.setPhase('result');
        break;
      case 'result':
        break;
    }
    // non-fight phases still animate fighters and ref
    if (this.phase !== 'fight' && this.phase !== 'knockdown') {
      for (const f of this.fighters) f.update(dt, blankInput(), this.opp(f), this);
    }
    this.updateRef(dt);
    this.resolveCollisions();
    this.poseAll(dt);
    if (this.slowmo > 0) { this.slowmo -= dt / Math.max(0.2, this.timeScale); if (this.slowmo <= 0) this.timeScale = 1; }
  }

  poseAll(dt) {
    const [a, b] = this.fighters;
    a.computePose(b, this.time, dt);
    b.computePose(a, this.time, dt);
    this.ref.computePose(null, this.time, dt);
  }

  startRound() {
    this.round++;
    this.clock = this.roundLength;
    this.stats[0][this.round - 1] = newRoundStats();
    this.stats[1][this.round - 1] = newRoundStats();
    for (const f of this.fighters) f.kdRound = 0;
    this.setPhase('roundStart');
    this.emit({ type: 'roundStart', round: this.round });
    // walk out of the corners a bit
    const [a, b] = this.fighters;
    a.place(CORNERS.red.x * 0.82, CORNERS.red.z * 0.82, Math.PI / 4);
    b.place(CORNERS.blue.x * 0.82, CORNERS.blue.z * 0.82, -3 * Math.PI / 4);
    for (const f of this.fighters) {
      f.setState('scripted');
      f.forcedMove = { target: null, faceYaw: f.yaw };
    }
    this.ref.forcedMove = { target: new V(0, 0, 0), speed: 1.4 };
    this.clinch = null; this.kd = null;
  }

  updateFight(dt, humanInputs) {
    const fs = this.fighters;
    this.clock -= dt;
    const inputs = fs.map((f, i) => {
      const c = this.controllers[i];
      if (c.type === 'cpu') return c.ai.think(dt, this.opp(f));
      return humanInputs[i] || blankInput();
    });
    for (let i = 0; i < 2; i++) {
      const f = fs[i];
      const before = f.pos.clone();
      f.update(dt, inputs[i], this.opp(f), this);
      // ring generalship: moving toward opponent
      const o = this.opp(f);
      const toward = before.distanceTo(o.pos) - f.pos.distanceTo(o.pos);
      if (toward > 0 && this.stats[i][this.round - 1]) this.stats[i][this.round - 1].forward += toward;
    }
    this.resolveCollisions();
    this.poseAll(dt);
    // punches
    for (let i = 0; i < 2; i++) {
      const f = fs[i];
      const ev = f.checkPunch(this.opp(f));
      if (ev) this.handlePunchEvent(ev);
    }
    // clinch timer
    if (this.clinch) {
      this.clinch.t -= dt;
      if (this.clinch.t <= 0 || fs.some((f) => f.state !== 'clinch')) this.breakClinch();
    }
    if (this.phase === 'fight' && this.clock <= 0) this.endRound();
  }

  handlePunchEvent(ev) {
    const ai = this.idx(ev.attacker);
    const st = this.stats[ai][this.round - 1];
    const p = ev.punch;
    const isJab = p.def.id === 'jab';
    st.thrown++; if (isJab) st.jabT++; else st.powT++;
    if (ev.type === 'miss') {
      // whiff costs extra stamina
      ev.attacker.stamina = Math.max(0, ev.attacker.stamina - p.cost * 0.45);
      // slip detection for the defender (slick bonus window)
      const d = ev.defender;
      if (Math.abs(d.lean.x) + d.lean.d + Math.abs(d.lean.b) > 0.45) {
        d.slipBonus = 0.7;
        if (ev.attacker.pos.distanceTo(d.pos) < 1.4) this.emit({ type: 'slip', fighter: d });
      }
      this.emit(ev);
      return;
    }
    ev.defender.receive(ev);
    if (ev.type === 'block') {
      this.stats[1 - ai][this.round - 1].blocked++;
      this.emit(ev);
      return;
    }
    st.landed++; if (isJab) st.jabL++; else st.powL++;
    if (p.body) st.body++; else st.head++;
    st.dmg += ev.dmg;
    if (ev.counter) st.counters++;
    this.emit(ev);
    if (ev.knockdown) this.startKnockdown(ev.defender, ev.attacker, ev.knockdown, ev);
    else if (ev.dmg > 15 && !p.body) { this.timeScale = 0.45; this.slowmo = 0.25; }
  }

  // ------------------------------------------------------------------ clinch
  requestClinch(f) {
    if (this.clinch || this.phase !== 'fight') return;
    const o = this.opp(f);
    if (o.isDown || o.state === 'scripted') return;
    const dur = rand(1.6, 2.4);
    f.enterClinch(dur, true);
    o.enterClinch(dur, false);
    this.clinch = { t: dur, by: f };
    this.emit({ type: 'clinch', fighter: f });
  }

  breakClinch() {
    if (!this.clinch) return;
    const [a, b] = this.fighters;
    const dir = new V().subVectors(b.pos, a.pos).setY(0);
    if (dir.lengthSq() < 1e-6) dir.set(1, 0, 0);
    dir.normalize();
    for (const f of this.fighters) {
      if (f.state === 'clinch') f.setState('idle');
      f.clinchCD = 3;
    }
    a.walk.copy(dir).multiplyScalar(-2.2);
    b.walk.copy(dir).multiplyScalar(2.2);
    this.clinch = null;
    this.emit({ type: 'break' });
  }

  // ------------------------------------------------------------------ knockdowns
  startKnockdown(down, attacker, type, ev) {
    this.clinch = null;
    down.knockDown(type);
    attacker.punch = null; attacker.buffer = null;
    attacker.setState('scripted');
    const s = this.stats[this.idx(down) === 0 ? 1 : 0][this.round - 1];
    s.kd++;
    // neutral corner farthest from the downed fighter
    const n = down.pos.distanceTo(CORNERS.n1) > down.pos.distanceTo(CORNERS.n2) ? CORNERS.n1 : CORNERS.n2;
    attacker.forcedMove = { target: n.clone().multiplyScalar(0.92), speed: 1.3, faceYaw: undefined };
    const isHuman = this.isHuman(this.idx(down));
    const kdr = down.kdRound;
    this.kd = {
      fighter: down, attacker, type, t: 0, count: 0, nextCount: 1.6,
      human: isHuman, progress: 0, upAt: null, success: false, tko: kdr >= 3,
      zones: [{ c: 0.5, ph: rand(0, 6) }, { c: 0.5, ph: rand(0, 6) }],
      width: 0, speed: 0,
    };
    const heart = down.traits.has('heart') ? 1 : 0;
    this.kd.width = Math.max(0.055, 0.15 + 0.05 * heart + 0.03 * down.s.chin - 0.035 * (kdr - 1) - 0.015 * (down.kdTotal - 1) - (down.headHP < 20 ? 0.02 : 0));
    this.kd.speed = 0.7 + 0.22 * (down.kdTotal - 1) + 0.1 * (kdr - 1);
    if (!isHuman) {
      const plan = this.controllers[this.idx(down)].ai.getupPlan(down);
      this.kd.cpuPlan = plan;
    }
    this.timeScale = 0.3; this.slowmo = 0.55;
    this.setPhase('knockdown');
    this.emit({ type: 'knockdown', fighter: down, attacker, tko: this.kd.tko });
  }

  updateKnockdown(dt, humanInputs, triggerVals) {
    const K = this.kd;
    K.t += dt;
    const down = K.fighter, att = K.attacker;
    down.update(dt, blankInput(), att, this);
    att.update(dt, blankInput(), down, this);

    if (K.tko) {
      if (K.t > 2.2) this.finish(att, 'TKO', `${down.name} — третий нокдаун в раунде`);
      return;
    }
    if (K.t >= K.nextCount && !K.success && K.count < 10) {
      K.count++;
      K.nextCount += 1.0;
      this.emit({ type: 'count', n: K.count });
    }
    if (K.success && K.count < 8 && K.t >= K.nextCount) {
      K.count++;
      K.nextCount += 1.0;
      this.emit({ type: 'count', n: K.count });
    }

    if (!K.success) {
      if (K.count >= 2) {
        if (K.human) {
          // mini game: keep both triggers inside the moving green zones
          const [l, r] = triggerVals[this.idx(down)] || [0, 0];
          const vals = [l, r];
          let inside = 0;
          for (let i = 0; i < 2; i++) {
            const z = K.zones[i];
            const tt = K.t * K.speed + z.ph;
            z.c = clamp(0.5 + 0.32 * Math.sin(tt * (1 + i * 0.37)) + 0.1 * Math.sin(tt * 2.3 + i), 0.1, 0.9);
            z.in = Math.abs(vals[i] - z.c) < K.width;
            z.v = vals[i];
            if (z.in) inside++;
          }
          if (inside === 2) K.progress += dt * 0.3;
          else if (inside === 1) K.progress += dt * 0.04;
          else K.progress -= dt * 0.06;
          K.progress = clamp(K.progress, 0, 1);
        } else {
          K.progress = clamp((K.t - 1.6) / Math.max(0.1, K.cpuPlan.at - 1.6), 0, 1);
          if (K.cpuPlan.success === false) K.progress = Math.min(K.progress, 0.6 + 0.2 * Math.sin(K.t * 2));
        }
        if (K.progress >= 1 && K.count < 10) {
          K.success = true;
          down.recoverFromKnockdown();
          this.emit({ type: 'getup', fighter: down });
        }
      }
      if (K.count >= 10 && !K.success) {
        down.setState('out');
        this.finish(att, 'KO', `${down.name} не смог подняться`);
      }
    } else {
      if (down.state === 'idle') { down.setState('scripted'); down.forcedMove = { target: null }; }
      if (down.state === 'scripted' && K.count >= 8 && !K.boxCalled) {
        // mandatory eight count done
        K.boxCalled = true;
        this.emit({ type: 'box' });
        down.forcedMove = null; down.setState('idle');
        att.forcedMove = null; att.setState('idle');
        this.kd = null;
        this.setPhase('fight');
      }
    }
  }

  // ------------------------------------------------------------------ rounds
  endRound() {
    this.clock = 0;
    this.emit({ type: 'bell', count: 3 });
    this.clinch = null;
    for (const f of this.fighters) {
      if (f.state === 'clinch') f.setState('idle');
      f.punch = null; f.buffer = null;
      f.setState('scripted');
    }
    const [a, b] = this.fighters;
    a.forcedMove = { target: CORNERS.red.clone().multiplyScalar(0.85), speed: 1.1 };
    b.forcedMove = { target: CORNERS.blue.clone().multiplyScalar(0.85), speed: 1.1 };
    this.ref.forcedMove = { target: new V(CORNERS.n1.x * 0.8, 0, CORNERS.n1.z * 0.8), speed: 1.0 };
    this.scoreRound();
    this.setPhase('roundEnd');
    this.emit({ type: 'roundEnd', round: this.round });
    if (this.round >= this.totalRounds) {
      this.decide();
    }
  }

  // between-round recovery, called when break begins
  recoverBetweenRounds() {
    for (const f of this.fighters) {
      const heart = f.traits.has('heart') ? 1.35 : 1;
      f.maxStamina = Math.min(100, f.maxStamina + 7 * heart) - f.fatigue * 0.2;
      f.maxStamina = clamp(f.maxStamina, 40, 100);
      f.stamina = Math.min(f.maxStamina, f.stamina + (f.maxStamina - f.stamina) * (0.75 + 0.1 * f.s.stamina));
      f.headHP = Math.min(100, f.headHP + (9 + 5 * f.s.chin) * heart);
      f.bodyHP = Math.min(100, f.bodyHP + 7 * heart);
      f.stun = 0;
      f.cut = Math.max(0, f.cut - 0.15);
      f.faceDamage = Math.max(0, f.faceDamage - 0.05);
    }
  }

  scoreRound() {
    const r = this.round - 1;
    const sa = this.stats[0][r], sb = this.stats[1][r];
    const val = (s, f, j) => s.powL * (1.0 + j.bias * 0.2) + s.jabL * (0.45 - j.bias * 0.1) + s.dmg * 0.05 + s.counters * 0.3
      + s.forward * 0.08 * (f.traits.has('ringGeneral') ? 1.5 : 1) - (s.thrown - s.landed) * 0.015;
    const [fa, fb] = this.fighters;
    for (const j of this.judges) {
      let A = val(sa, fa, j) + rand(-1.2, 1.2), Bv = val(sb, fb, j) + rand(-1.2, 1.2);
      let ca = 10, cb = 10;
      const diff = A - Bv;
      if (Math.abs(diff) < 0.5 && chance(0.4)) { /* even round */ }
      else if (diff > 0) cb = 9; else ca = 9;
      ca -= sb.kd; cb -= sa.kd;
      // a knockdown round is won by the fighter who scored it, unless both went down
      if (sa.kd > sb.kd && ca < cb + 1) { ca = 10; cb = 10 - (sa.kd - sb.kd) - 1; }
      if (sb.kd > sa.kd && cb < ca + 1) { cb = 10; ca = 10 - (sb.kd - sa.kd) - 1; }
      j.cards.push([clamp(ca, 6, 10), clamp(cb, 6, 10)]);
    }
  }

  decide() {
    const totals = this.judges.map((j) => j.cards.reduce((acc, c) => [acc[0] + c[0], acc[1] + c[1]], [0, 0]));
    let wa = 0, wb = 0, dr = 0;
    for (const t of totals) { if (t[0] > t[1]) wa++; else if (t[1] > t[0]) wb++; else dr++; }
    let winner = null, method;
    if (wa > wb) { winner = this.fighters[0]; method = wa === 3 ? 'Единогласное решение' : wb === 0 ? 'Решение большинства' : 'Раздельное решение'; }
    else if (wb > wa) { winner = this.fighters[1]; method = wb === 3 ? 'Единогласное решение' : wa === 0 ? 'Решение большинства' : 'Раздельное решение'; }
    else method = 'Ничья';
    this.result = { winner, method, totals, byKO: false, round: this.round, announced: false };
    this.decisionPending = true;
  }

  finish(winner, kind, detail) {
    const loser = this.opp(winner);
    this.result = { winner, method: kind === 'KO' ? 'Нокаут' : 'Технический нокаут', detail, byKO: true, round: this.round, time: this.roundLength - this.clock, announced: true };
    this.emit({ type: kind === 'KO' ? 'ko' : 'tko', winner, loser });
    winner.setState('scripted');
    winner.forcedMove = { target: null };
    winner.celebrate = 0.01;
    if (loser.state !== 'out' && loser.state !== 'down') { loser.setState('scripted'); loser.forcedMove = { target: null }; loser.dejected = 1; }
    this.kd = null;
    this.setPhase('stoppage');
  }

  // called by UI when break screen ends after final round
  goToDecision() {
    for (const f of this.fighters) { f.setState('scripted'); }
    const [a, b] = this.fighters;
    a.forcedMove = { target: new V(-0.6, 0, 0), speed: 1.0, faceYaw: Math.PI / 2 };
    b.forcedMove = { target: new V(0.6, 0, 0), speed: 1.0, faceYaw: -Math.PI / 2 };
    this.ref.forcedMove = { target: new V(0, 0, 0.2), speed: 1.0, faceYaw: Math.PI };
    this.setPhase('decision');
    if (this.result.winner) {
      this.result.winner.celebrate = 0.01;
      const l = this.opp(this.result.winner);
      l.dejected = 1;
    }
  }

  // ------------------------------------------------------------------ referee
  updateRef(dt) {
    const ref = this.ref;
    const [a, b] = this.fighters;
    if (!ref.forcedMove) ref.forcedMove = { target: new V(), speed: 1.3 };
    const fm = ref.forcedMove;
    ref.refPose = 'idle';
    if (this.phase === 'fight' || this.phase === 'roundStart') {
      const mid = new V().addVectors(a.pos, b.pos).multiplyScalar(0.5);
      const ax = new V().subVectors(b.pos, a.pos).setY(0);
      if (ax.lengthSq() < 1e-6) ax.set(1, 0, 0);
      ax.normalize();
      const perp = new V(-ax.z, 0, ax.x).multiplyScalar(this.refSide);
      const target = mid.clone().addScaledVector(perp, 1.7);
      if (this.clinch) {
        target.copy(mid).addScaledVector(perp, 0.55);
        ref.refPose = 'separate';
      }
      const lim = RING_HALF - 0.35;
      // if the spot is out of the ring, try the other side, otherwise clamp
      if (Math.abs(target.x) > lim || Math.abs(target.z) > lim) {
        const alt = mid.clone().addScaledVector(perp, -1.7);
        if (Math.abs(alt.x) <= lim && Math.abs(alt.z) <= lim && !this.clinch) target.copy(alt);
      }
      target.x = clamp(target.x, -lim, lim); target.z = clamp(target.z, -lim, lim);
      fm.target = target;
      fm.speed = this.clinch ? 2.2 : 1.5;
      fm.faceYaw = Math.atan2(mid.x - ref.pos.x, mid.z - ref.pos.z);
    } else if (this.phase === 'knockdown' && this.kd) {
      const down = this.kd.fighter;
      const toAtt = new V().subVectors(this.kd.attacker.pos, down.pos).setY(0).normalize();
      const target = down.pos.clone().addScaledVector(toAtt, 0.9);
      const lim = RING_HALF - 0.35;
      target.x = clamp(target.x, -lim, lim); target.z = clamp(target.z, -lim, lim);
      fm.target = target; fm.speed = 2.0;
      fm.faceYaw = Math.atan2(down.pos.x - ref.pos.x, down.pos.z - ref.pos.z);
      ref.refPose = this.kd.count > 0 && !this.kd.tko ? 'count' : 'idle';
      if (this.kd.tko) ref.refPose = 'wave';
      ref.refCount = this.kd.count; ref.refCountT = this.kd.t - (this.kd.nextCount - 1);
    } else if (this.phase === 'stoppage') {
      ref.refPose = 'wave';
      if (this.phaseT > 2.5) ref.refPose = 'raise';
      const w = this.result && this.result.winner;
      if (w && this.phaseT > 2.0) {
        fm.target = w.pos.clone().add(new V(0.5, 0, 0.3));
        fm.faceYaw = Math.atan2(-fm.target.x, -fm.target.z);
      }
    } else if (this.phase === 'decision' || this.phase === 'result') {
      if (this.result && this.result.winner && this.phaseT > 3) ref.refPose = 'raise';
    }
    ref.update(dt, blankInput(), null, this);
  }

  resolveCollisions() {
    const [a, b] = this.fighters;
    const d = new V().subVectors(b.pos, a.pos).setY(0);
    let dist = d.length();
    const down = a.isDown || b.isDown;
    const minD = a.state === 'clinch' ? 0.5 : down ? 1.1 : FIGHTER_MIN_DIST;
    if (dist < minD) {
      if (dist < 1e-5) { d.set(1, 0, 0); dist = 1e-5; }
      d.divideScalar(dist);
      const push = minD - dist;
      if (a.isDown) b.pos.addScaledVector(d, push);
      else if (b.isDown) a.pos.addScaledVector(d, -push);
      else { a.pos.addScaledVector(d, -push / 2); b.pos.addScaledVector(d, push / 2); }
    }
    for (const f of this.fighters) f.clampToRing();
    this.ref.clampToRing();
    // keep ref out of fighters
    for (const f of this.fighters) {
      const r = new V().subVectors(this.ref.pos, f.pos).setY(0);
      const rd = r.length();
      const m = this.phase === 'knockdown' ? 0.55 : 0.7;
      if (rd < m && rd > 1e-5) this.ref.pos.addScaledVector(r, (m - rd) / rd);
    }
  }
}
