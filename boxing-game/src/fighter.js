import * as THREE from 'three';
import { PUNCHES, RING_HALF } from './config.js';
import {
  UP, clamp, lerp, smooth, easeOut, approach, rand, composeYRZX, solveTwoBone, noise1, Spring3, angleWrap,
} from './mathutil.js';

const V = THREE.Vector3;
const tmpQ = new THREE.Quaternion();
const t1 = new V(), t2 = new V(), t3 = new V(), t4 = new V();

function blankInput() {
  return {
    moveX: 0, moveY: 0, headX: 0, headY: 0,
    block: false, body: false, power: false, upper: false, l2: 0, r2: 0,
    pressed: {}, tokens: [], held: {},
  };
}
export { blankInput };

let punchSerial = 1;
const HPK = 0.12; // how much of the raw damage goes into the health pools

export class Fighter {
  constructor(def, corner) {
    this.def = def;
    this.corner = corner; // 0 red, 1 blue
    this.name = def.name;
    this.stance = def.stance;
    this.leadSign = def.stance === 'orthodox' ? 1 : -1; // +x is the fighter's LEFT
    const st = def.stats;
    this.s = {
      power: st.power / 100, speed: st.speed / 100, stamina: st.stamina / 100,
      chin: st.chin / 100, defense: st.defense / 100, footwork: st.footwork / 100,
    };
    this.traits = new Set(def.traits || []);
    const look = def.look;
    const s = look.height / 1.8;
    const W = look.bulk;
    this.dim = {
      s, W,
      ankle: 0.075 * s, shin: 0.42 * s, thigh: 0.43 * s, hipToPelvis: 0.06 * s,
      hipW: 0.095 * W, spine: 0.34 * s, shoulderUp: 0.10 * s, shoulderW: 0.185 * W,
      neckBase: 0.16 * s, headUp: 0.17 * s, headR: 0.112 * Math.sqrt(s),
      upper: 0.30 * s, fore: 0.33 * s,
    };
    if (def.dims) Object.assign(this.dim, def.dims); // measured from a 3D model's skeleton
    this.dim.pelvisH = this.dim.ankle + this.dim.shin + this.dim.thigh + this.dim.hipToPelvis;
    this.reach = this.dim.upper + this.dim.fore;

    // pose outputs (world)
    this.pose = {
      pelvis: new V(), qPelvis: new THREE.Quaternion(), chest: new V(), qChest: new THREE.Quaternion(),
      neck: new V(), head: new V(), qHead: new THREE.Quaternion(), qRoot: new THREE.Quaternion(),
      shoulder: [new V(), new V()], elbow: [new V(), new V()], glove: [new V(), new V()],
      hip: [new V(), new V()], knee: [new V(), new V()], ankle: [new V(), new V()],
      footYaw: [0, 0], footLift: [0, 0],
      bodyPoint: new V(), chin: new V(),
    };
    // index 0 = left side, 1 = right side
    this.feet = [0, 1].map(() => ({ pos: new V(), stepping: false, t: 0, from: new V(), to: new V(), dur: 0.15 }));

    this.headSpring = new Spring3(170, 15);
    this.headRotSpring = new Spring3(150, 13); // x pitch, y yaw, z roll
    this.torsoSpring = new Spring3(120, 13);   // x pitch, z roll
    this.seed = Math.random() * 100;
    this.resetFight();
  }

  side(hand) { return hand === 'lead' ? this.leadSign : -this.leadSign; } // +1 left, -1 right
  handIndex(hand) { return this.side(hand) > 0 ? 0 : 1; }

  resetFight() {
    this.headHP = 100; this.bodyHP = 100;
    this.stun = 0; this.stamina = 100; this.maxStamina = 100; this.fatigue = 0;
    this.kdRound = 0; this.kdTotal = 0;
    this.secondWindUsed = false;
    this.faceDamage = 0; this.cut = 0;
    this.sweat = 0;
    this.resetState();
  }

  resetState() {
    this.state = 'idle';
    this.stateT = 0;
    this.punch = null; this.buffer = null;
    this.lean = { x: 0, d: 0, b: 0 };
    this.blockAmt = 0; this.blockLow = 0;
    this.twist = 0; this.lungeOff = 0;
    this.hitstun = 0; this.lastPunchT = 10; this.lastHitT = 10;
    this.slipBonus = 0; this.leanPrev = 0;
    this.fall = 0; this.fallType = 'back';
    this.clinchT = 0; this.clinchCD = 0;
    this.tauntT = 0; this.feintT = 0;
    this.vel = new V();
    this.walk = new V();
    this.rocked = false;
    this.headSpring.reset(); this.headRotSpring.reset(); this.torsoSpring.reset();
    this.forcedMove = null; // {target:V3, speed} used by match for walking to corners
    this.celebrate = 0; this.dejected = 0;
    this.flash = 0;
  }

  place(x, z, yaw) {
    this.pos = this.pos || new V();
    this.pos.set(x, 0, z);
    this.yaw = yaw;
    this.resetState();
    this.snapFeet = true;
  }

  get isDown() { return this.state === 'down' || this.state === 'getup' || this.state === 'out'; }
  get canAct() { return this.state === 'idle'; }
  get stunThreshold() {
    let t = (30 + 42 * this.s.chin) * (this.traits.has('ironChin') ? 1.25 : 1);
    t *= 0.42 + 0.58 * (this.headHP / 100);
    t *= 1 - Math.min(0.3, this.kdTotal * 0.08);
    return t;
  }
  get staminaRatio() { return this.stamina / 100; }

  forward(out = new V()) { return out.set(Math.sin(this.yaw), 0, Math.cos(this.yaw)); }
  left(out = new V()) { return out.set(Math.cos(this.yaw), 0, -Math.sin(this.yaw)); }

  // -------------------------------------------------------------------- logic
  update(dt, inp, opp, ctx) {
    this.stateT += dt;
    this.lastPunchT += dt;
    this.lastHitT += dt;
    if (this.clinchCD > 0) this.clinchCD -= dt;
    if (this.slipBonus > 0) this.slipBonus -= dt;
    if (this.flash > 0) this.flash -= dt;
    this.sweat = Math.min(1, this.sweat + dt * 0.008);

    // stun decay
    if (this.lastHitT > 0.7) this.stun = Math.max(0, this.stun - dt * (9 + 6 * this.s.chin));
    const thr = this.stunThreshold;
    this.rocked = this.stun > thr * 0.55 && !this.isDown;
    if (this.rocked && this.traits.has('secondWind') && !this.secondWindUsed && this.stun > thr * 0.72) {
      this.secondWindUsed = true;
      this.stun *= 0.3;
      this.stamina = Math.min(this.maxStamina, this.stamina + 35);
      ctx && ctx.emit && ctx.emit({ type: 'secondWind', fighter: this });
    }

    // passive head recovery
    if (this.lastHitT > 2.5 && !this.isDown) { this.headHP = Math.min(100, this.headHP + dt * 0.55); this.bodyHP = Math.min(100, this.bodyHP + dt * 0.2); }

    this.updateFacing(dt, opp);

    switch (this.state) {
      case 'down': this.updateDown(dt); break;
      case 'getup': this.fall = Math.max(0, 1 - this.stateT / 1.5); if (this.stateT >= 1.5) this.setState('idle'); break;
      case 'out': this.fall = Math.min(1, this.fall + dt * 1.5); break;
      case 'clinch': this.updateClinch(dt, inp, opp); break;
      case 'scripted': this.updateScripted(dt); break;
      default: this.updateActive(dt, inp, opp, ctx); break;
    }

    // springs
    this.headSpring.update(dt);
    this.headRotSpring.update(dt);
    this.torsoSpring.update(dt);
  }

  setState(s) { this.state = s; this.stateT = 0; }

  updateFacing(dt, opp) {
    if (!opp || this.isDown || this.state === 'scripted' && this.forcedMove && !this.forcedMove.face) {
      if (this.state === 'scripted' && this.forcedMove && this.walk.lengthSq() > 0.01) {
        const target = Math.atan2(this.walk.x, this.walk.z);
        this.yaw += angleWrap(target - this.yaw) * (1 - Math.exp(-6 * dt));
      }
      return;
    }
    const dx = opp.pos.x - this.pos.x, dz = opp.pos.z - this.pos.z;
    if (dx * dx + dz * dz < 1e-4) return;
    const target = Math.atan2(dx, dz);
    const rate = this.state === 'punch' ? 6 : 10;
    this.yaw += angleWrap(target - this.yaw) * (1 - Math.exp(-rate * dt));
  }

  speedMul() {
    let m = 1.15 - 0.3 * this.s.speed;
    if (this.traits.has('quickHands')) m *= 0.88;
    if (this.stamina < 25) m *= 1.0 + (25 - this.stamina) / 25 * 0.35;
    if (this.rocked) m *= 1.2;
    return m;
  }

  staminaFactor() { return 0.55 + 0.45 * clamp(this.stamina / 45, 0, 1); }

  updateActive(dt, inp, opp, ctx) {
    const P = inp.pressed;
    // --- head movement
    const slick = this.traits.has('slick') ? 1.4 : 1;
    const leanRate = 13 * slick * (this.rocked ? 0.6 : 1) * (this.stamina < 15 ? 0.7 : 1);
    let hx = clamp(inp.headX, -1, 1), hy = clamp(inp.headY, -1, 1);
    const busy = this.state === 'punch' || this.state === 'hit';
    const lm = busy ? 0.45 : 1;
    const tx = -hx * lm, td = Math.max(0, hy) * lm, tb = Math.min(0, hy) * lm;
    const before = Math.abs(this.lean.x) + this.lean.d + Math.abs(this.lean.b);
    this.lean.x = approach(this.lean.x, tx, leanRate, dt);
    this.lean.d = approach(this.lean.d, td, leanRate, dt);
    this.lean.b = approach(this.lean.b, tb, leanRate, dt);
    const after = Math.abs(this.lean.x) + this.lean.d + Math.abs(this.lean.b);
    if (after > before) this.stamina -= (after - before) * 1.6;
    if (after > 0.55) this.leanHold = (this.leanHold || 0) + dt; else this.leanHold = 0;

    // --- guard
    const wantBlock = inp.block && this.state !== 'punch' && this.state !== 'hit' && this.state !== 'taunt';
    this.blockAmt = approach(this.blockAmt, wantBlock ? 1 : 0, wantBlock ? 22 : 12, dt);
    this.blockLow = approach(this.blockLow, inp.body ? 1 : 0, 16, dt);

    // --- state timers
    if (this.state === 'hit') {
      this.hitstun -= dt;
      if (this.hitstun <= 0) this.setState('idle');
    } else if (this.state === 'taunt') {
      if (this.stateT > 1.3) {
        if (this.traits.has('showman')) {
          this.stamina = Math.min(this.maxStamina, this.stamina + 14);
          this.stun = Math.max(0, this.stun - 10);
        }
        this.setState('idle');
      }
    } else if (this.state === 'feint') {
      if (this.stateT > 0.26) this.setState('idle');
    }

    // --- actions
    const punchBtn = P.jab ? 'A' : P.cross ? 'B' : P.lhook ? 'C' : P.rhook ? 'D' : null;
    if (P.uppercut) this.buffer = { id: 'rupper', body: !!inp.body, power: !!inp.power, age: 0 };
    else if (punchBtn) {
      let id;
      if (inp.upper) id = (punchBtn === 'A' || punchBtn === 'C') ? 'lupper' : 'rupper';
      else id = { A: 'jab', B: 'cross', C: 'lhook', D: 'rhook' }[punchBtn];
      this.buffer = { id, body: !!inp.body, power: !!inp.power, age: 0 };
    }
    if (this.buffer) {
      this.buffer.age += dt;
      if (this.buffer.age > 0.4) this.buffer = null;
    }

    if (this.state === 'idle' || this.state === 'punch') {
      if (P.clinch && this.state === 'idle' && opp && this.clinchCD <= 0 && !opp.isDown && opp.state !== 'clinch') {
        const d = this.pos.distanceTo(opp.pos);
        if (d < 0.95) {
          ctx && ctx.requestClinch && ctx.requestClinch(this);
          return;
        }
        this.clinchCD = 1.0;
      }
      if (P.feint && this.state === 'idle') {
        this.setState('feint'); this.stamina -= 1.2; this.buffer = null;
        ctx && ctx.emit && ctx.emit({ type: 'feint', fighter: this });
      }
      if (P.taunt && this.state === 'idle' && opp && this.pos.distanceTo(opp.pos) > 1.3) {
        this.setState('taunt'); this.buffer = null;
        ctx && ctx.emit && ctx.emit({ type: 'taunt', fighter: this });
      }
    }

    if (this.buffer && (this.state === 'idle' || this.state === 'feint' || (this.state === 'punch' && this.canChain()))) {
      this.startPunch(this.buffer.id, this.buffer.body, this.buffer.power, ctx);
      this.buffer = null;
    }

    if (this.state === 'punch') this.advancePunch(dt, ctx);

    // --- twist
    let twTarget = -this.leadSign * 0.42; // bladed stance
    if (this.state === 'punch') {
      const p = this.punch;
      const w = p.phase === 'wind' ? smooth(p.t / p.wind) * 0.35 : p.phase === 'ext' ? 0.35 + 0.65 * smooth(p.t / p.ext) : 1 - smooth(p.t / p.rec);
      twTarget += this.leadSign * p.def.twist * 0.6 * w * (p.power ? 1.15 : 1);
      if (p.phase === 'wind' && p.power) twTarget -= this.leadSign * p.def.twist * 0.15 * smooth(p.t / p.wind);
      // small anticipation before every punch
      if (p.phase === 'wind') twTarget -= this.leadSign * p.def.twist * 0.1 * Math.sin(Math.PI * Math.min(1, p.t / p.wind));
    }
    if (this.state === 'feint') twTarget += this.leadSign * -0.15 * Math.sin(Math.PI * clamp(this.stateT / 0.26, 0, 1));
    this.twist = approach(this.twist, twTarget, 32, dt);
    // the hips start the rotation, the shoulders follow
    this.twistHip = approach(this.twistHip ?? this.twist, twTarget, 50, dt);

    // --- movement
    let mx = clamp(inp.moveX, -1, 1), my = clamp(inp.moveY, -1, 1);
    const mag = Math.hypot(mx, my);
    if (mag > 1) { mx /= mag; my /= mag; }
    let speed = 1.75 * (0.72 + 0.45 * this.s.footwork) * (this.traits.has('ringGeneral') ? 1.15 : 1);
    if (this.stamina < 20) speed *= 0.72;
    if (this.rocked) speed *= 0.6;
    if (this.blockAmt > 0.5) speed *= 0.6;
    if (this.state === 'punch') speed *= 0.35;
    if (this.state === 'hit') speed *= 0.3;
    if (this.state === 'taunt') speed *= 0.2;
    if (my < 0) speed *= 0.88;
    speed *= 1 - 0.5 * this.lean.d;
    const fwd = this.forward(t1), lft = this.left(t2);
    const desired = t3.set(0, 0, 0).addScaledVector(fwd, my * speed).addScaledVector(lft, -mx * speed);
    // rocked wobble
    if (this.rocked) {
      const tt = this.stateTotal = (this.stateTotal || 0) + dt;
      desired.addScaledVector(lft, noise1(tt * 1.3, this.seed) * 0.35);
    }
    this.walk.x = approach(this.walk.x, desired.x, 14, dt);
    this.walk.z = approach(this.walk.z, desired.z, 14, dt);
    this.pos.addScaledVector(this.walk, dt);
    if (this.walk.lengthSq() > 0.25) this.fatigue += dt * 0.02;

    // --- stamina regen
    if (this.lastPunchT > 0.55 && this.state !== 'punch') {
      let regen = 9.5 * (0.6 + 0.65 * this.s.stamina);
      if (this.traits.has('engine')) regen *= 1.3;
      regen *= 0.55 + 0.45 * (this.bodyHP / 100);
      if (this.blockAmt > 0.5) regen *= 0.65;
      if (this.rocked) regen *= 0.6;
      this.stamina = Math.min(this.maxStamina, this.stamina + regen * dt);
    }
    this.stamina = clamp(this.stamina, 0, this.maxStamina);
  }

  canChain() {
    const p = this.punch;
    if (!p) return true;
    if (p.phase === 'rec') return p.t > p.rec * 0.3;
    return false;
  }

  startPunch(id, body, power, ctx) {
    const def = PUNCHES[id];
    const m = this.speedMul() * (power ? 1.25 : 1);
    let cost = def.cost * (power ? 1.75 : 1);
    if (this.traits.has('volume') && (id === 'jab' || id === 'cross')) cost *= 0.65;
    const weak = this.stamina < cost;
    this.stamina = Math.max(0, this.stamina - cost);
    this.fatigue += cost * 0.004;
    this.punch = {
      serial: punchSerial++, def, id, body, power, weak,
      wind: def.wind * m * (power ? 1.7 : 1), ext: def.ext * m, rec: def.rec * m * (power ? 1.15 : 1),
      phase: 'wind', t: 0, start: new V(), aim: new V(), end: new V(), resolved: false, result: null,
      cost,
    };
    const hi = this.handIndex(def.hand);
    this.punch.start.copy(this.pose.glove[hi]);
    this.punch.end.copy(this.pose.glove[hi]);
    this.punch.aim.copy(this.pose.glove[hi]).addScaledVector(this.forward(t1), this.reach);
    this.setState('punch');
    this.lastPunchT = 0;
    this.blockAmt = Math.min(this.blockAmt, 0.3);
    ctx && ctx.emit && ctx.emit({ type: 'throw', fighter: this, punch: this.punch });
  }

  advancePunch(dt, ctx) {
    const p = this.punch;
    p.t += dt;
    if (p.phase === 'wind' && p.t >= p.wind) { p.t -= p.wind; p.phase = 'ext'; p.needsAim = true; }
    if (p.phase === 'ext') {
      // lunge
      if (p.def.lunge && !p.resolved) {
        const f = this.forward(t4);
        this.pos.addScaledVector(f, p.def.lunge * (dt / p.ext) * (p.power ? 1.4 : 1));
      }
      if (p.t >= p.ext && !p.resolved) {
        p.resolved = true; p.result = 'miss'; p.missPending = true;
      }
      if (p.resolved) { p.t = 0; p.phase = 'rec'; }
    }
    if (p.phase === 'rec' && p.t >= p.rec) {
      this.punch = null;
      this.setState('idle');
    }
  }

  // Called by match after posing both fighters.
  checkPunch(opp) {
    const p = this.punch;
    if (!p || this.state !== 'punch') return null;
    if (p.missPending) {
      p.missPending = false;
      return { type: 'miss', attacker: this, defender: opp, punch: p };
    }
    if (p.phase !== 'ext' || p.resolved) return null;
    const e = p.t / p.ext;
    if (e < 0.3) return null;
    if (opp.isDown) return null;
    const gi = this.handIndex(p.def.hand);
    const glove = this.pose.glove[gi];
    const gloveR = 0.08;
    if (p.body) {
      const d = glove.distanceTo(opp.pose.bodyPoint);
      if (d < 0.2 + gloveR) return this.resolveContact(opp, glove);
    } else {
      const target = p.def.path === 'upper' ? opp.pose.chin : opp.pose.head;
      const d = glove.distanceTo(target);
      if (d < opp.dim.headR + gloveR * 1.12) return this.resolveContact(opp, glove);
    }
    return null;
  }

  resolveContact(opp, glove) {
    const p = this.punch;
    p.resolved = true;
    p.end.copy(glove);
    p.phase = 'rec'; p.t = 0;
    // facing check: opponent's guard only protects the front
    const toAtt = t1.subVectors(this.pos, opp.pos).setY(0).normalize();
    const oppF = opp.forward(t2);
    const facing = toAtt.dot(oppF) > 0.35;
    let blocked = false, eff = 0;
    if (opp.blockAmt > 0.55 && facing && (opp.state === 'idle' || opp.state === 'hit')) {
      const low = opp.blockLow > 0.5;
      if (p.body === low) {
        blocked = true;
        eff = p.def.path === 'straight' ? 0.88 : p.def.path === 'hook' ? 0.74 : 0.6;
        if (p.body) eff = 0.8;
        if (opp.traits.has('rockSolid')) eff = Math.min(0.95, eff + 0.08);
        if (opp.stamina < 15) eff *= 0.55;
        if (p.power) eff -= 0.08;
      }
    }
    p.result = blocked ? 'block' : 'hit';
    return { type: blocked ? 'block' : 'hit', attacker: this, defender: opp, punch: p, eff, point: glove.clone() };
  }

  // compute damage the attacker deals to this fighter
  receive(ev) {
    const a = ev.attacker, p = ev.punch, def = p.def;
    let dmg = def.dmg * (0.72 + 0.56 * a.s.power);
    if (a.traits.has('heavyHands')) dmg *= 1.15;
    if (p.power) dmg *= 1.5;
    if (p.weak) dmg *= 0.6;
    if (p.crit) dmg *= 1.8;
    dmg *= a.staminaFactor();
    const counter = (this.state === 'punch' && this.punch && this.punch.phase !== 'rec') || this.state === 'feint';
    let counterMul = 1;
    if (counter) counterMul = def.id === 'jab' ? (a.traits.has('counterMaster') ? 1.4 : 1.2) : (a.traits.has('counterMaster') ? 1.8 : 1.4);
    dmg *= counterMul;
    if (a.slipBonus > 0) dmg *= a.traits.has('slick') ? 1.25 : 1.1;
    if (this.rocked && a.traits.has('finisher')) dmg *= 1.35;
    if (p.body) dmg *= 0.85 * (a.traits.has('bodySnatcher') ? 1.3 : 1);
    dmg *= 1.1 - 0.2 * this.s.defense;
    // ducking into an uppercut hurts more
    if (def.path === 'upper' && this.lean.d > 0.4 && !p.body) dmg *= 1.25;
    dmg *= rand(0.9, 1.1);
    const blocked = ev.type === 'block';
    if (blocked) dmg *= 1 - ev.eff;

    ev.counter = counter && !blocked;
    ev.dmg = dmg;

    const dir = t1.subVectors(this.pose.head, a.pose.shoulder[a.handIndex(def.hand)]).setY(0).normalize();
    const side = a.left(t2).multiplyScalar(a.side(def.hand)); // direction the punch comes from (attacker's hand side)

    if (blocked) {
      this.stamina -= def.dmg * (p.power ? 1.6 : 1) * 0.38 * (this.traits.has('rockSolid') ? 0.6 : 1);
      this.hitstun = 0.07 + (p.power ? 0.08 : 0);
      if (this.state === 'idle') this.setState('hit');
      this.headSpring.impulse(dir, 0.25);
      this.vel.addScaledVector(dir, 0.02);
      this.pos.addScaledVector(dir, 0.03 + (p.power ? 0.03 : 0));
      if (!p.body) this.headHP -= dmg * 0.4 * HPK; else this.bodyHP -= dmg * 0.4 * HPK;
      this.lastHitT = 0.4;
      return ev;
    }

    this.lastHitT = 0;
    this.flash = 0.12;
    let stunAdd = 0;
    if (p.body) {
      this.bodyHP -= dmg * HPK * 1.1;
      const drain = dmg * 0.65 * (a.traits.has('bodySnatcher') ? 1.5 : 1);
      this.stamina -= drain;
      this.maxStamina = Math.max(45, this.maxStamina - dmg * 0.13);
      this.torsoSpring.impulse(t3.set(1.6 + dmg * 0.12, 0, 0));
      this.headSpring.impulse(dir, 0.15);
      stunAdd = dmg * 0.15;
    } else {
      this.headHP -= dmg * HPK;
      this.faceDamage = Math.min(1, this.faceDamage + dmg * 0.004);
      if (dmg > 14 && Math.random() < 0.35) this.cut = Math.min(1, this.cut + 0.25);
      stunAdd = 0.42 * dmg * def.stun * (a.traits.has('heavyHands') ? 1.2 : 1) * (counter ? 1.3 : 1) * (p.power ? 1.1 : 1);
      const k = 0.5 + dmg * 0.09;
      if (def.path === 'straight') {
        this.headSpring.impulse(dir, k * 0.9);
        this.headRotSpring.impulse(t3.set(-k * 6, 0, 0));
      } else if (def.path === 'hook') {
        const across = t3.copy(side).multiplyScalar(-1);
        this.headSpring.impulse(across, k * 0.9);
        // rotate head away from the punch
        const yawDir = -a.side(def.hand) * (this.forward(t4).dot(a.forward(new V())) < 0 ? 1 : -1);
        this.headRotSpring.impulse(t4.set(0, yawDir * k * 9, -yawDir * k * 3));
      } else {
        this.headSpring.impulse(t3.set(0, 1, 0).addScaledVector(dir, 0.5), k * 0.8);
        this.headRotSpring.impulse(t4.set(-k * 10, 0, 0));
      }
      this.torsoSpring.impulse(t3.set(-k * 1.2, 0, 0));
    }
    this.stun += stunAdd;
    ev.stunAdd = stunAdd;
    // stagger step away from the shot
    this.walk.addScaledVector(dir, 0.5 + dmg * 0.06).addScaledVector(this.left(t3), (Math.random() - 0.5) * 0.4);
    this.pos.addScaledVector(dir, 0.02 + dmg * 0.0035);
    // being hit interrupts a punch in wind-up (or any punch, if the shot is heavy)
    const interrupt = this.state !== 'punch' || !this.punch || dmg > 9 || (this.punch.phase === 'wind' && dmg > 4);
    if (interrupt) {
      this.punch = null;
      this.hitstun = clamp(0.08 + dmg * 0.013, 0.08, 0.5);
      this.setState('hit');
    }
    this.stamina = Math.max(0, this.stamina);

    // knockdown checks
    if (this.headHP <= 0 || this.stun > this.stunThreshold) {
      ev.knockdown = 'back';
    } else if (this.bodyHP <= 0) {
      ev.knockdown = 'knee';
    }
    return ev;
  }

  knockDown(type) {
    this.punch = null; this.buffer = null;
    this.setState('down');
    this.fallType = type;
    this.fall = 0;
    this.kdRound++; this.kdTotal++;
    this.stun = 0;
    this.blockAmt = 0;
    this.lean.x = this.lean.d = this.lean.b = 0;
    this.walk.set(0, 0, 0);
  }

  recoverFromKnockdown() {
    this.headHP = Math.max(this.headHP, 58 - this.kdTotal * 7);
    this.bodyHP = Math.max(this.bodyHP, 35 - this.kdTotal * 4);
    this.stamina = Math.max(this.stamina, this.maxStamina * 0.55);
    this.stun = 0;
    this.setState('getup');
  }

  updateDown(dt) {
    const speed = this.fallType === 'knee' ? 1.4 : 1.25;
    this.fall = Math.min(1, this.fall + dt * speed);
    if (this.fall < 0.6 && this.fallType === 'back') {
      // slide back a bit while falling
      const f = this.forward(t1);
      this.pos.addScaledVector(f, -dt * 0.45);
    }
  }

  // clinch: initiated by match
  enterClinch(dur, initiator) {
    this.punch = null; this.buffer = null;
    this.setState('clinch');
    this.clinchT = dur;
    this.clinchInit = initiator;
    this.blockAmt = 0;
  }

  updateClinch(dt, inp, opp) {
    this.clinchT -= dt;
    this.lean.x = approach(this.lean.x, 0, 8, dt);
    this.lean.d = approach(this.lean.d, 0.15, 8, dt);
    this.lean.b = approach(this.lean.b, 0, 8, dt);
    this.twist = approach(this.twist, 0, 8, dt);
    if (this.clinchInit) this.stamina = Math.min(this.maxStamina, this.stamina + dt * 7);
    else this.stamina = Math.min(this.maxStamina, this.stamina + dt * 3);
    // pull toward opponent
    if (opp) {
      const d = this.pos.distanceTo(opp.pos);
      if (d > 0.56) {
        t1.subVectors(opp.pos, this.pos).setY(0).normalize();
        this.pos.addScaledVector(t1, Math.min(d - 0.56, dt * 1.2) * 0.5);
      }
    }
  }

  // scripted walking (to corner etc.)
  updateScripted(dt) {
    this.blockAmt = approach(this.blockAmt, 0, 6, dt);
    this.lean.x = approach(this.lean.x, 0, 6, dt);
    this.lean.d = approach(this.lean.d, 0, 6, dt);
    this.lean.b = approach(this.lean.b, 0, 6, dt);
    this.twist = approach(this.twist, this.isRef ? 0 : -this.leadSign * 0.2, 6, dt);
    const fm = this.forcedMove;
    if (fm && fm.target) {
      t1.subVectors(fm.target, this.pos).setY(0);
      const d = t1.length();
      const sp = fm.speed || 1.4;
      if (d > 0.05) {
        t1.multiplyScalar(Math.min(sp, d * 4) / d);
      } else t1.set(0, 0, 0);
      this.walk.x = approach(this.walk.x, t1.x, 8, dt);
      this.walk.z = approach(this.walk.z, t1.z, 8, dt);
      this.pos.addScaledVector(this.walk, dt);
      if (fm.faceYaw !== undefined && d < 0.3) this.yaw += angleWrap(fm.faceYaw - this.yaw) * (1 - Math.exp(-5 * dt));
    } else {
      this.walk.multiplyScalar(Math.exp(-8 * dt));
      if (fm && fm.faceYaw !== undefined) this.yaw += angleWrap(fm.faceYaw - this.yaw) * (1 - Math.exp(-5 * dt));
    }
    if (this.celebrate > 0) this.celebrate += dt;
  }

  clampToRing() {
    const lim = RING_HALF - 0.3;
    this.pos.x = clamp(this.pos.x, -lim, lim);
    this.pos.z = clamp(this.pos.z, -lim, lim);
  }

  // -------------------------------------------------------------------- pose
  computePose(opp, time, dt) {
    const d = this.dim, P = this.pose, ls = this.leadSign;
    const s = d.s;
    P.qRoot.setFromAxisAngle(UP, this.yaw);
    const qRoot = P.qRoot;
    const fwd = this.forward(new V()), lft = this.left(new V());

    // breathing / bounce
    const moving = Math.min(1, this.walk.length() / 1.2);
    const tired = clamp(1 - this.stamina / 50, 0, 1);
    let bounce = Math.sin(time * (5.5 + moving * 3)) * 0.012 * (1 - this.blockAmt * 0.6) * (1 - tired * 0.5);
    if (this.isRef || this.state === 'scripted') bounce *= 0.25;
    const breathe = Math.sin(time * (1.6 + tired * 1.8)) * (0.004 + tired * 0.008);

    let crouch = (this.isRef ? 0.015 : 0.055) * s + this.lean.d * 0.2 * s + this.blockAmt * 0.02 + (this.blockLow * this.blockAmt) * 0.06;
    let pitch = this.lean.d * 0.5 + this.lean.b * 0.38; // lean.b in [-1,0] -> lean back
    let roll = -this.lean.x * 0.42;
    let lateralShift = this.lean.x * 0.07;
    // weight shift: slow sway when standing, side-to-side transfer with every step when moving
    lateralShift += Math.sin(time * 1.3 + this.seed) * 0.016 * (1 - moving) + Math.sin(time * 7.5 + this.seed) * 0.022 * moving;
    let backShift = this.lean.b * 0.07 + this.lean.d * 0.04;
    let twist = this.twist;
    let headPitchExtra = -pitch * 0.55;

    // punching body motion
    let punchDrop = 0;
    if (this.state === 'punch' && this.punch) {
      const p = this.punch;
      const w = p.phase === 'wind' ? smooth(p.t / p.wind) : p.phase === 'ext' ? 1 : 1 - smooth(p.t / p.rec);
      if (p.body) { crouch += 0.1 * s * w; pitch += 0.2 * w; roll += this.side(p.def.hand) * 0.15 * w; }
      if (p.def.path === 'upper') { punchDrop = 0.05 * w * (p.phase === 'wind' ? 1 : 0.5); crouch += punchDrop; }
      if (p.def.path === 'straight') pitch += 0.08 * w;
      if (p.def.path === 'hook') roll += this.side(p.def.hand) * -0.08 * w;
    }
    if (this.state === 'taunt') {
      twist = 0; pitch = -0.1;
    }
    if (this.rocked) {
      roll += noise1(time * 1.7, this.seed) * 0.12;
      pitch += 0.06;
      crouch += 0.03;
    }
    if (this.state === 'clinch') { pitch = 0.32; crouch += 0.04; }
    if (this.dejected > 0) { pitch = 0.15; headPitchExtra = 0.4; }

    // torso spring
    pitch += this.torsoSpring.p.x * 0.08;
    roll += this.torsoSpring.p.z * 0.08;

    // --- falling / lying
    let fallK = 0, fallG = 0;
    if (this.fall > 0) {
      if (this.fallType === 'back') {
        fallK = smooth(this.fall / 0.4);
        fallG = smooth((this.fall - 0.3) / 0.7);
      } else {
        fallK = smooth(this.fall / 0.6);
      }
    }

    let pelvisY = d.pelvisH - crouch + bounce + breathe * 0.3;
    if (this.fall > 0) {
      if (this.fallType === 'back') {
        pelvisY = lerp(lerp(pelvisY, 0.58 * s, fallK), 0.12, fallG);
        backShift += -0.06 * fallK - 0.42 * fallG;
        pitch = lerp(lerp(pitch, 0.25, fallK), -1.42, fallG);
        roll = lerp(roll, 0.15, fallG);
        twist = lerp(twist, 0, fallG);
        headPitchExtra = lerp(headPitchExtra, -0.2, fallG);
      } else {
        pelvisY = lerp(pelvisY, 0.47 * s, fallK);
        pitch = lerp(pitch, 0.55, fallK);
        roll = lerp(roll, 0, fallK);
        twist = lerp(twist, -ls * 0.2, fallK);
        headPitchExtra = lerp(headPitchExtra, 0.35, fallK);
        backShift += -0.12 * fallK;
      }
    }

    const gy = this.pos.y;
    P.pelvis.copy(this.pos).setY(pelvisY + gy + (this.poseLift || 0))
      .addScaledVector(lft, lateralShift)
      .addScaledVector(fwd, backShift);
    const hipTw = this.fall > 0 || this.twistHip === undefined ? twist : lerp(twist, this.twistHip, 0.6);
    composeYRZX(P.qPelvis, qRoot, hipTw * 0.5, roll * 0.3, pitch * 0.25);
    composeYRZX(P.qChest, qRoot, twist, roll, pitch);

    // chest center, using midway orientation for the spine
    tmpQ.copy(P.qPelvis).slerp(P.qChest, 0.5);
    P.chest.copy(P.pelvis).add(t1.set(0, d.spine, 0).applyQuaternion(tmpQ));
    P.neck.copy(P.chest).add(t1.set(0, d.neckBase, -0.005).applyQuaternion(P.qChest));
    for (let i = 0; i < 2; i++) {
      const side = i === 0 ? 1 : -1;
      P.shoulder[i].copy(P.chest).add(t1.set(side * d.shoulderW, d.shoulderUp + breathe, -0.01).applyQuaternion(P.qChest));
    }

    // head
    const hr = this.headRotSpring.p;
    let headYaw = -twist * 0.55 + hr.y * 0.05;
    if (this.state === 'taunt') headYaw += Math.sin(this.stateT * 9) * 0.35;
    composeYRZX(P.qHead, P.qChest, headYaw, -roll * 0.35 + hr.z * 0.05, headPitchExtra + hr.x * 0.05);
    P.head.copy(P.neck).add(t1.set(0, d.headUp, 0.025).applyQuaternion(P.qHead)).add(this.headSpring.p);
    P.chin.copy(P.head).add(t1.set(0, -0.07, 0.06).applyQuaternion(P.qHead));
    P.bodyPoint.copy(P.pelvis).add(t1.set(0, d.spine * 0.7, 0.12).applyQuaternion(tmpQ));

    // --- legs
    this.updateFeet(dt, fwd, lft, fallK, fallG);
    for (let i = 0; i < 2; i++) {
      const side = i === 0 ? 1 : -1;
      P.hip[i].copy(P.pelvis).add(t1.set(side * d.hipW, -d.hipToPelvis, 0).applyQuaternion(P.qPelvis));
      const foot = this.feet[i];
      P.ankle[i].copy(foot.pos).setY(foot.pos.y + d.ankle + foot.lift);
      P.footLift[i] = foot.lift;
      const pole = t2.copy(fwd).addScaledVector(lft, side * 0.25);
      if (fallG > 0) pole.addScaledVector(UP, fallG * 1.5);
      solveTwoBone(P.hip[i], P.ankle[i], d.thigh, d.shin, pole, P.knee[i], P.ankle[i]);
      P.footYaw[i] = this.yaw + (this.side('lead') === side ? -side * 0.15 : side * 0.55);
    }

    // --- arms
    for (let i = 0; i < 2; i++) {
      const side = i === 0 ? 1 : -1;
      const isLead = side === ls;
      const target = this.computeGloveTarget(i, side, isLead, opp, fwd, lft, time, fallK, fallG);
      const pole = this.computeElbowPole(i, side, isLead, fwd, lft, fallG);
      solveTwoBone(P.shoulder[i], target, d.upper, d.fore, pole, P.elbow[i], P.glove[i]);
    }
  }

  guardPos(out, side, isLead, fwd, lft, time) {
    const P = this.pose;
    const tired = clamp(1 - this.stamina / 40, 0, 1);
    const drop = tired * 0.08 + (this.rocked ? 0.1 + Math.sin(time * 3 + side) * 0.03 : 0);
    let x, y, z;
    if (isLead) { x = 0.1; y = -0.11 - drop; z = 0.25; } else { x = 0.095; y = -0.12 - drop * 0.6; z = 0.15; }
    // little hand motion
    y += Math.sin(time * 2.3 + side * 1.7 + this.seed) * 0.012;
    z += Math.sin(time * 1.9 + side * 2.1 + this.seed) * 0.015 * (isLead ? 1 : 0.4);
    // high block: gloves cover face
    const b = this.blockAmt * (1 - this.blockLow);
    const bl = this.blockAmt * this.blockLow;
    x = lerp(x, 0.075, b); y = lerp(y, -0.02, b); z = lerp(z, 0.14, b);
    x = lerp(x, 0.1, bl); y = lerp(y, -0.36, bl); z = lerp(z, 0.17, bl);
    out.copy(P.head)
      .addScaledVector(lft, side * x)
      .addScaledVector(UP, y)
      .addScaledVector(fwd, z);
    return out;
  }

  computeGloveTarget(i, side, isLead, opp, fwd, lft, time, fallK, fallG) {
    const P = this.pose;
    const out = new V();
    this.guardPos(out, side, isLead, fwd, lft, time);

    if (this.isRef) return this.refGloveTarget(out, i, side, fwd, lft, time);
    if (this.fall > 0) {
      if (this.fallType === 'back') {
        // arms splay as they fall, land beside the head
        const lie = t1.copy(P.shoulder[i]).addScaledVector(lft, side * 0.28).addScaledVector(fwd, 0.05);
        const gy = this.pos.y;
        lie.y = Math.max(gy + 0.1, gy + (lie.y - gy) * (1 - fallG));
        out.lerp(lie, fallG);
        out.addScaledVector(lft, side * 0.12 * fallK * (1 - fallG));
        out.y -= 0.15 * fallK * (1 - fallG);
      } else {
        const rear = !isLead;
        if (rear) {
          const g = t1.copy(this.pos).addScaledVector(fwd, 0.42).addScaledVector(lft, side * 0.18);
          g.y = this.pos.y + 0.09;
          out.lerp(g, fallK);
        } else {
          out.lerp(t1.copy(P.chest).addScaledVector(fwd, 0.18).addScaledVector(lft, side * 0.05).addScaledVector(UP, -0.12), fallK);
        }
      }
      return out;
    }

    if (this.state === 'clinch' && opp) {
      const g = t1.copy(opp.pose.chest).addScaledVector(opp.left(t2), side * (isLead ? 0.18 : -0.18) * (opp.left(t3).dot(lft) > 0 ? 1 : -1))
        .addScaledVector(fwd, 0.02);
      g.y = opp.pose.chest.y + (isLead ? 0.05 : -0.08);
      out.lerp(g, 0.85);
      return out;
    }
    if (this.state === 'taunt') {
      const k = smooth(Math.min(this.stateT / 0.2, (1.3 - this.stateT) / 0.2));
      const g = t1.copy(P.shoulder[i]).addScaledVector(lft, side * 0.2).addScaledVector(UP, -0.42).addScaledVector(fwd, 0.08);
      g.y += Math.abs(Math.sin(this.stateT * 9 + side)) * 0.06;
      out.lerp(g, k);
      return out;
    }
    if (this.celebrate > 0) {
      const k = smooth(this.celebrate / 0.5);
      const g = t1.copy(P.shoulder[i]).addScaledVector(lft, side * 0.2).addScaledVector(UP, 0.52 + Math.sin(this.celebrate * 6 + side) * 0.04).addScaledVector(fwd, 0.04);
      out.lerp(g, k);
      return out;
    }
    if (this.dejected > 0) {
      const g = t1.copy(P.shoulder[i]).addScaledVector(lft, side * 0.06).addScaledVector(UP, -0.4).addScaledVector(fwd, 0.15);
      out.lerp(g, 0.8);
      return out;
    }
    if (this.state === 'feint' && isLead) {
      const k = Math.sin(Math.PI * clamp(this.stateT / 0.26, 0, 1));
      out.addScaledVector(fwd, 0.17 * k).addScaledVector(UP, -0.02 * k);
      return out;
    }

    const p = this.punch;
    if (this.state === 'punch' && p && this.handIndex(p.def.hand) === i) {
      const path = p.def.path;
      const pw = p.power ? 1.8 : 1;
      if (p.phase === 'wind') {
        const k = smooth(p.t / p.wind);
        if (path === 'straight') out.addScaledVector(fwd, -0.035 * k * pw).addScaledVector(UP, -0.01 * k);
        else if (path === 'hook') out.addScaledVector(lft, side * 0.06 * k * pw).addScaledVector(fwd, -0.04 * k * pw);
        else out.addScaledVector(UP, -0.12 * k * pw).addScaledVector(fwd, -0.03 * k);
        p.start.copy(out);
        // track target during wind-up
        if (opp) this.aimAt(p, opp);
      } else if (p.phase === 'ext' && !p.resolved) {
        if (p.needsAim) {
          if (opp) this.aimAt(p, opp);
          // clamp to reach from current shoulder
          p.needsAim = false;
        }
        const e = clamp(p.t / p.ext, 0, 1);
        const k = e * e * (3 - 2 * e) * 0.6 + easeOut(e) * 0.4;
        out.lerpVectors(p.start, p.aim, k);
        const arc = Math.sin(Math.PI * k);
        if (path === 'hook') out.addScaledVector(lft, side * 0.24 * arc).addScaledVector(UP, 0.03 * arc).addScaledVector(fwd, -0.04 * arc);
        else if (path === 'upper') out.addScaledVector(UP, -0.2 * arc).addScaledVector(fwd, -0.04 * arc);
        else out.addScaledVector(UP, 0.015 * arc);
        p.end.copy(out);
      } else {
        // recovery
        const k = smooth(p.t / p.rec);
        out.lerpVectors(p.end, out, k);
      }
    }
    return out;
  }

  refGloveTarget(out, i, side, fwd, lft, time) {
    const P = this.pose;
    const sh = P.shoulder[i];
    // relaxed: hands hang by the sides, slightly in front
    out.copy(sh).addScaledVector(lft, side * 0.07).addScaledVector(UP, -0.52).addScaledVector(fwd, 0.08);
    const pose = this.refPose;
    if (pose === 'separate') {
      out.copy(sh).addScaledVector(fwd, 0.45).addScaledVector(UP, -0.1).addScaledVector(lft, side * 0.1);
    } else if (pose === 'count' && i === 1) {
      // right arm chops down on every count
      const k = clamp(this.refCountT || 0, 0, 1);
      const up = k < 0.35 ? smooth(k / 0.35) : 1 - smooth((k - 0.35) / 0.3);
      out.copy(sh).addScaledVector(fwd, 0.4).addScaledVector(UP, -0.25 + up * 0.5).addScaledVector(lft, -0.05);
    } else if (pose === 'count' && i === 0) {
      out.copy(sh).addScaledVector(fwd, 0.15).addScaledVector(UP, -0.4).addScaledVector(lft, 0.12);
    } else if (pose === 'wave') {
      const w = Math.sin(time * 12) * 0.25;
      out.copy(sh).addScaledVector(fwd, 0.35).addScaledVector(UP, 0.0).addScaledVector(lft, side * (0.35 + w));
    } else if (pose === 'raise' && i === 1) {
      out.copy(sh).addScaledVector(UP, 0.55).addScaledVector(lft, -0.15);
    }
    return out;
  }

  aimAt(p, opp) {
    const P = this.pose;
    const tgt = p.body ? opp.pose.bodyPoint : (p.def.path === 'upper' ? opp.pose.chin : opp.pose.head);
    p.aim.copy(tgt);
    if (p.body) {
      // aim slightly to the side we're punching (liver / ribs)
      const side = this.side(p.def.hand);
      p.aim.addScaledVector(this.left(t2), -side * 0.05);
    }
    // clamp to reach
    const sh = P.shoulder[this.handIndex(p.def.hand)];
    const reach = this.reach * 0.985 + (p.def.path === 'straight' ? 0.05 : 0) + p.def.lunge + (p.def.hand === 'rear' && p.def.path === 'straight' ? 0.08 : 0);
    t3.subVectors(p.aim, sh);
    const L = t3.length();
    if (L > reach) p.aim.copy(sh).addScaledVector(t3, reach / L);
  }

  computeElbowPole(i, side, isLead, fwd, lft, fallG) {
    const pole = new V();
    // default: elbows down and slightly out, back
    pole.copy(UP).multiplyScalar(-1).addScaledVector(lft, side * 0.45).addScaledVector(fwd, -0.3);
    const p = this.punch;
    if (this.state === 'punch' && p && this.handIndex(p.def.hand) === i) {
      const w = p.phase === 'wind' ? smooth(p.t / p.wind) : p.phase === 'ext' ? 1 : 1 - smooth(p.t / p.rec);
      const pp = new V();
      if (p.def.path === 'hook') pp.copy(lft).multiplyScalar(side * 1).addScaledVector(UP, p.body ? -0.35 : 0.0).addScaledVector(fwd, -0.35);
      else if (p.def.path === 'upper') pp.copy(UP).multiplyScalar(-1).addScaledVector(lft, side * 0.2).addScaledVector(fwd, 0.1);
      else pp.copy(UP).multiplyScalar(-1).addScaledVector(lft, side * 0.6);
      pole.lerp(pp, w);
    }
    if (this.state === 'clinch') pole.copy(lft).multiplyScalar(side).addScaledVector(UP, -0.3);
    if (this.celebrate > 0) pole.copy(lft).multiplyScalar(side).addScaledVector(fwd, 0.3);
    if (fallG > 0) pole.lerp(t1.copy(lft).multiplyScalar(side).addScaledVector(UP, 0.5), fallG);
    return pole;
  }

  updateFeet(dt, fwd, lft, fallK, fallG) {
    const ls = this.leadSign, d = this.dim;
    const wide = 1 + this.lean.d * 0.25 + this.blockLow * this.blockAmt * 0.15;
    for (let i = 0; i < 2; i++) {
      const side = i === 0 ? 1 : -1;
      const isLead = side === ls;
      const desired = t1.copy(this.pos);
      if (isLead) desired.addScaledVector(lft, side * 0.13 * d.s * wide).addScaledVector(fwd, 0.21 * d.s * wide);
      else desired.addScaledVector(lft, side * 0.15 * d.s * wide).addScaledVector(fwd, -0.23 * d.s * wide);
      if (this.fall > 0) {
        if (this.fallType === 'back') desired.addScaledVector(fwd, 0.1 * fallG);
        else if (!isLead) desired.addScaledVector(fwd, -0.22 * fallK);
      }
      // punch stepping: rear foot pivots, lead foot steps on lunges
      if (this.state === 'punch' && this.punch && isLead && this.punch.def.lunge > 0.05) {
        const p = this.punch;
        const w = p.phase === 'ext' ? 1 : p.phase === 'rec' ? 1 - smooth(p.t / p.rec) : 0;
        desired.addScaledVector(fwd, 0.06 * w);
      }
      desired.y = this.pos.y;
      const f = this.feet[i];
      if (this.snapFeet || this.airborne || Math.abs(f.pos.y - desired.y) > 0.05) { f.pos.copy(desired); f.stepping = false; f.lift = 0; continue; }
      if (f.stepping) {
        f.t += dt;
        const k = clamp(f.t / f.dur, 0, 1);
        f.to.lerp(desired, 0.3); // keep re-targeting smoothly
        f.pos.lerpVectors(f.from, f.to, smooth(k));
        f.lift = Math.sin(Math.PI * k) * 0.045;
        if (k >= 1) { f.stepping = false; f.lift = 0; }
      } else {
        f.lift = 0;
        const other = this.feet[1 - i];
        const dist = f.pos.distanceTo(desired);
        const thresh = this.fall > 0 ? 0.04 : 0.12;
        if (dist > 0.7) { f.pos.copy(desired); }
        else if (dist > thresh && (!other.stepping || dist > 0.3)) {
          f.stepping = true; f.t = 0;
          f.dur = clamp(0.11 + dist * 0.12, 0.1, 0.2);
          f.from.copy(f.pos);
          f.to.copy(desired).addScaledVector(this.walk, 0.08);
        }
      }
    }
    this.snapFeet = false;
  }
}
