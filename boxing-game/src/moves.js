// Extra moves for the Brawler: secret button sequences, kicks, specials, signature attacks.
import * as THREE from 'three';
import { Brawler } from './brawler.js';
import { solveTwoBone, clamp, smooth, approach, lerp, UP } from './mathutil.js';

const V = THREE.Vector3;
const t1 = new V(), t2 = new V(), t3 = new V();
const MODS = new Set(['L1', 'R1', 'L2', 'R2']);

// ------------------------------------------------------------------ secret sequences
export const SECRETS = [
  { id: 'weapon', name: 'Из-под ринга', seq: [{ t: 'SQ', h: ['L2', 'R1'] }, { t: 'U' }, { t: 'D' }], pad: 'L2+R1+□ → ↑ → ↓ (за рингом, у края)', kb: 'Пробел+B+J → ↑ → ↓' },
  { id: 'backfist', name: 'Удар с разворота', seq: [{ t: 'L' }, { t: 'R' }, { t: 'TR' }], pad: '← → △', kb: '← → I' },
  { id: 'superman', name: 'Супермен', seq: [{ t: 'D' }, { t: 'U' }, { t: 'SQ' }], pad: '↓ ↑ □', kb: '↓ ↑ J' },
  { id: 'headbutt', name: 'Удар головой', seq: [{ t: 'U' }, { t: 'U' }, { t: 'O' }], pad: '↑ ↑ ○ (вплотную)', kb: '↑ ↑ L' },
  { id: 'hipthrow', name: 'Бросок через бедро', seq: [{ t: 'D' }, { t: 'R' }, { t: 'X' }], pad: 'в захвате: ↓ → ✕', kb: 'в захвате: ↓ → K' },
  { id: 'rage', name: 'Ярость', seq: [{ t: 'TR', h: ['L2', 'R2'] }, { t: 'D' }, { t: 'D' }], pad: 'L2+R2+△ → ↓ → ↓ (сил меньше 40%)', kb: 'Пробел+Shift+I → ↓ → ↓' },
  { id: 'lowblow', name: 'Ниже пояса', seq: [{ t: 'X', h: ['L1'] }, { t: 'X' }], pad: 'L1+✕ → ✕ (раз за раунд)', kb: 'V+K → K' },
  { id: 'taunt', name: 'Дразнилка', seq: [{ t: 'U' }, { t: 'U' }, { t: 'D' }, { t: 'D' }], pad: '↑ ↑ ↓ ↓', kb: '↑ ↑ ↓ ↓' },
];

// ------------------------------------------------------------------ kicks & specials
export const KICKS = {
  front: { id: 'k_front', name: 'Прямой ногой', wind: 0.14, ext: 0.16, rec: 0.3, dmg: 9, target: 'body', reach: 1.2, cost: 8, lead: true },
  high: { id: 'k_high', name: 'Хай-кик', wind: 0.24, ext: 0.17, rec: 0.42, dmg: 16, target: 'head', reach: 1.1, cost: 12 },
  low: { id: 'k_low', name: 'Подсечка', wind: 0.14, ext: 0.15, rec: 0.32, dmg: 6, target: 'legs', reach: 1.05, cost: 8 },
  knee: { id: 'k_knee', name: 'Колено', wind: 0.1, ext: 0.13, rec: 0.26, dmg: 11, target: 'body', reach: 0.8, cost: 7 },
};

export const SPECIALS = {
  backfist: { name: 'Удар с разворота', wind: 0.32, ext: 0.13, rec: 0.3, dmg: 15, target: 'head', part: 'glove', reach: 1.05 },
  superman: { name: 'Супермен', wind: 0.18, ext: 0.28, rec: 0.32, dmg: 17, target: 'head', part: 'glove', reach: 1.2, hop: 0.9 },
  headbutt: { name: 'Удар головой', wind: 0.2, ext: 0.1, rec: 0.32, dmg: 12, target: 'head', part: 'head', reach: 0.95, daze: 1.6 },
  lowblow: { name: 'Ниже пояса', wind: 0.1, ext: 0.11, rec: 0.3, dmg: 6, target: 'low', part: 'glove', reach: 1.0, daze: 1.8 },
  execution: { name: 'Казнь', wind: 1.1, ext: 0.18, rec: 0.55, dmg: 34, target: 'head', part: 'glove', reach: 1.2, knockdown: true, signature: true, unblockable: false },
  cobra: { name: 'Кобра', wind: 0.24, ext: 0.36, rec: 0.4, dmg: 28, target: 'head', part: 'knee', reach: 1.0, hop: 1.6, knockdown: true, signature: true },
};

export const SIGNATURES = {
  choke: { name: 'Медвежьи объятия', desc: 'Сжимает соперника. Решает, кто быстрее жмёт □' },
  execution: { name: 'Казнь', desc: 'Медленный сокрушающий удар сверху. Можно увернуться или парировать' },
  cobra: { name: 'Кобра', desc: 'Колено в прыжке с дистанции' },
};

function loadSecrets() { try { return new Set(JSON.parse(localStorage.getItem('titleshot.secrets') || '[]')); } catch (e) { return new Set(); } }
export function discovered() { return loadSecrets(); }
function markDiscovered(id) {
  try { const s = loadSecrets(); s.add(id); localStorage.setItem('titleshot.secrets', JSON.stringify([...s])); } catch (e) { /* no storage in node */ }
}

const B = Brawler.prototype;

// called at the top of Brawler.update; returns true when it consumed the frame
B.preMoves = function (dt, inp, opp, ctx) {
  this.time = (this.time || 0) + dt;
  if (this.rageT > 0) this.rageT -= dt;
  if (this.state !== 'pull' && this.state !== 'choked') this.poseLift = approach(this.poseLift || 0, 0, 10, dt);
  // signature meter fills slowly over time as well
  if (!this.isDown && this.state !== 'choke' && this.state !== 'choked') this.sig = Math.min(100, (this.sig || 0) + dt * 0.3);

  // ---- token buffer
  const now = this.time;
  this.tokBuf = this.tokBuf || [];
  let fresh = false;
  for (const tk of inp.tokens || []) {
    if (MODS.has(tk)) continue;
    this.tokBuf.push({ t: tk, held: { ...(inp.held || {}) }, at: now });
    fresh = true;
  }
  while (this.tokBuf.length && now - this.tokBuf[0].at > 1.6) this.tokBuf.shift();
  let secret = inp.secret || null;
  if (!secret && fresh) {
    for (const S of SECRETS) {
      const n = S.seq.length;
      if (this.tokBuf.length < n) continue;
      const tail = this.tokBuf.slice(-n);
      let ok = true;
      for (let k = 0; k < n && ok; k++) {
        const e = S.seq[k], b = tail[k];
        if (e.t !== b.t) ok = false;
        else if (e.h) for (const h of e.h) if (!b.held[h]) ok = false;
        if (k > 0 && b.at - tail[k - 1].at > 0.5) ok = false;
      }
      if (ok) { secret = S.id; break; }
    }
  }
  if (secret && this.trySecret(secret, inp, opp, ctx)) {
    this.tokBuf.length = 0;
    inp.pressed = {};
    return false;
  }

  // ---- exhaustion: running the tank to zero drops you to a knee
  if (this.stamina <= 0.5 && (this.state === 'idle' || this.state === 'punch' || this.state === 'hit')) {
    this.gassedT = (this.gassedT || 0) + dt;
    if (this.gassedT > 0.3 && ctx && ctx.collapse) { this.gassedT = 0; ctx.collapse(this); return true; }
  } else this.gassedT = 0;

  // ---- signature attack
  if (inp.pressed.signature && this.state === 'idle') {
    this.trySignature(opp, ctx);
    inp.pressed = {};
    return false;
  }
  // ---- kicks
  const P = inp.pressed;
  if (P.kick && !this.weapon && (this.state === 'idle' || (this.state === 'punch' && this.canChain())) && this.stamina > 3) {
    this.startKick(P.kick, ctx);
    inp.pressed = {};
  }
  return false;
};

B.trySecret = function (id, inp, opp, ctx) {
  const d = opp ? Math.hypot(opp.pos.x - this.pos.x, opp.pos.z - this.pos.z) : 99;
  const free = this.state === 'idle' || (this.state === 'punch' && this.canChain()) || this.state === 'hit' && false;
  let ok = false;
  switch (id) {
    case 'weapon': {
      if (this.zone !== 'floor' || this.weapon || this.weaponOut || this.weaponCD > 0 || !(this.state === 'idle' || this.state === 'punch' || this.state === 'hit')) break;
      const W = this.world;
      const outside = Math.max(Math.abs(this.pos.x), Math.abs(this.pos.z)) - 3.3;
      if (outside > 1.0) break;
      // face the ring and dig under the apron
      const n = W.ropeNormal(this.pos.x, this.pos.z);
      this.yaw = Math.atan2(-n.x, -n.z);
      this.punch = null; this.buffer = null;
      this.setState('pull'); this.pullItem = null; this.pullT = 1.45; this.pullN = n.clone();
      ctx && ctx.emit({ type: 'pullStart', fighter: this });
      ok = true; break;
    }
    case 'backfist': if (free) { this.startSpecial('backfist', ctx); ok = true; } break;
    case 'superman': if (free && d < 2.6) { this.startSpecial('superman', ctx); ok = true; } break;
    case 'headbutt': if (free && d < 1.0) { this.startSpecial('headbutt', ctx); ok = true; } break;
    case 'lowblow': if ((free || this.state === 'punch') && !this.lowblowUsed && d < 1.05) { this.lowblowUsed = true; this.punch = null; this.startSpecial('lowblow', ctx); ok = true; } break;
    case 'hipthrow': if (this.state === 'grab' && this.grabbed) { this.hipThrow(ctx); ok = true; } break;
    case 'rage': if (free && this.hp < 40 && !this.rageUsed) { this.rageUsed = true; this.rageT = 8; this.setState('taunt'); ok = true; } break;
    case 'taunt': if (this.state === 'idle') { this.setState('taunt'); ctx && ctx.emit({ type: 'taunt', fighter: this }); ok = true; } break;
    default: break;
  }
  if (ok) {
    const S = SECRETS.find((x) => x.id === id);
    if (!inp.secret) markDiscovered(id);
    ctx && ctx.emit({ type: 'secret', id, name: S.name, fighter: this });
  }
  return ok;
};

// ------------------------------------------------------------------ kicks
let kickSerial = 1;
B.startKick = function (type, ctx) {
  const def = KICKS[type];
  const m = this.speedMul();
  this.punch = null; this.buffer = null;
  const leg = def.lead ? this.handIndex('lead') : this.handIndex('rear');
  this.kick = { serial: kickSerial++, type, def, leg, t: 0, phase: 'wind', wind: def.wind * m, ext: def.ext * m, rec: def.rec * m, hit: false, crit: this.counterWindow > 0 };
  this.counterWindow = 0;
  this.stamina = Math.max(0, this.stamina - def.cost);
  this.lastPunchT = 0;
  this.setState('kick');
  ctx && ctx.emit({ type: 'kickStart', fighter: this, kick: type });
};

B.updateKick = function (dt, inp, opp, ctx) {
  this.stateT += dt;
  const k = this.kick;
  k.t += dt;
  if (k.phase === 'wind' && k.t >= k.wind) { k.t -= k.wind; k.phase = 'ext'; ctx && ctx.emit({ type: 'whoosh', fighter: this, heavy: k.type === 'high' }); }
  if (k.phase === 'ext' && k.t >= k.ext) { k.t -= k.ext; k.phase = 'rec'; if (!k.hit) ctx && ctx.emit({ type: 'kickMiss', fighter: this }); }
  if (k.phase === 'rec' && k.t >= k.rec) { this.kick = null; this.setState('idle'); return; }
  const w = k.phase === 'wind' ? smooth(k.t / k.wind) : k.phase === 'ext' ? 1 : 1 - smooth(k.t / k.rec);
  // body balance: lean away from the kick
  this.lean.b = approach(this.lean.b, (k.type === 'high' ? -0.55 : k.type === 'front' ? -0.35 : k.type === 'knee' ? 0 : -0.1) * w, 16, dt);
  this.lean.d = approach(this.lean.d, (k.type === 'low' ? 0.55 : k.type === 'knee' ? 0.2 : 0) * w, 16, dt);
  this.lean.x = approach(this.lean.x, (k.type === 'high' ? 0.35 * (k.leg === 0 ? -1 : 1) : 0) * w, 14, dt);
  this.twist = approach(this.twist, (k.type === 'high' ? 0.9 : k.type === 'low' ? 0.5 : 0.2) * this.leadSign * w * (k.leg === this.handIndex('rear') ? 1 : -0.5), 14, dt);
  this.blockAmt = approach(this.blockAmt, 0, 12, dt);
  if (k.phase === 'ext' && k.type === 'front') this.pos.addScaledVector(this.forward(t1), dt * 0.4);
  const prev = this.pos.clone();
  this.world.constrain(this, prev);
  this.updateFacing(dt * 0.6, opp);
};

// target for the kicking foot (world)
B.kickFoot = function (opp) {
  const k = this.kick, P = this.pose;
  const i = k.leg, side = i === 0 ? 1 : -1;
  const fwd = this.forward(new V()), lft = this.left(new V());
  const hip = P.hip[i];
  const base = this.feet[i].pos.clone().setY(this.pos.y + this.dim.ankle);
  const chamber = hip.clone().addScaledVector(fwd, 0.3).addScaledVector(UP, -0.28).addScaledVector(lft, side * 0.05);
  let tgt;
  const legLen = this.dim.thigh + this.dim.shin;
  if (k.type === 'knee') {
    tgt = hip.clone().addScaledVector(fwd, 0.18).addScaledVector(UP, -0.42);
  } else if (opp) {
    if (k.type === 'front') tgt = opp.pose.bodyPoint.clone();
    else if (k.type === 'high') tgt = opp.pose.head.clone();
    else tgt = opp.pos.clone().setY(opp.pos.y + 0.12).addScaledVector(opp.left(t1), 0);
  } else tgt = hip.clone().addScaledVector(fwd, legLen * 0.9);
  // clamp to leg reach
  t2.subVectors(tgt, hip);
  const L = t2.length();
  if (L > legLen * 0.98) tgt.copy(hip).addScaledVector(t2, legLen * 0.98 / L);
  if (k.type === 'high') tgt.y = Math.max(tgt.y, hip.y + 0.1);
  let out;
  if (k.phase === 'wind') out = base.lerp(chamber, smooth(k.t / k.wind));
  else if (k.phase === 'ext') {
    const e = smooth(k.t / k.ext);
    out = chamber.clone().lerp(tgt, e);
    if (k.type === 'high' || k.type === 'low') out.addScaledVector(lft, side * 0.35 * Math.sin(Math.PI * e));
  } else out = tgt.lerp(base, smooth(k.t / k.rec));
  return out;
};

// ------------------------------------------------------------------ specials (secrets & signatures)
let specialSerial = 1;
B.startSpecial = function (id, ctx) {
  const def = SPECIALS[id];
  const m = def.signature ? 1 : this.speedMul();
  this.punch = null; this.buffer = null; this.kick = null;
  this.sp = { serial: specialSerial++, id, def, t: 0, phase: 'wind', wind: def.wind * m, ext: def.ext * m, rec: def.rec * m, hit: false, crit: this.counterWindow > 0, y0: this.pos.y };
  this.counterWindow = 0;
  this.stamina = Math.max(0, this.stamina - 8);
  this.setState('special');
  ctx && ctx.emit({ type: 'specialStart', fighter: this, id });
};

B.updateSpecial = function (dt, inp, opp, ctx) {
  this.stateT += dt;
  const s = this.sp, def = s.def;
  s.t += dt;
  if (s.phase === 'wind' && s.t >= s.wind) { s.t -= s.wind; s.phase = 'ext'; ctx && ctx.emit({ type: 'whoosh', fighter: this, heavy: true }); }
  if (s.phase === 'ext' && s.t >= s.ext) {
    s.t -= s.ext; s.phase = 'rec';
    if (!s.hit && def.signature) { this.sig = 0; ctx && ctx.emit({ type: 'sigFail', fighter: this, reason: 'miss' }); }
  }
  if (s.phase === 'rec' && s.t >= s.rec) { this.sp = null; this.pos.y = Math.max(this.pos.y, this.world.floorAt(this.pos.x, this.pos.z)); this.setState('idle'); return; }
  const w = s.phase === 'wind' ? smooth(s.t / s.wind) : s.phase === 'ext' ? 1 : 1 - smooth(s.t / s.rec);
  const fwd = this.forward(t1);
  switch (s.id) {
    case 'backfist': this.spin = s.phase === 'wind' ? smooth(s.t / s.wind) * Math.PI * 1.7 : s.phase === 'ext' ? Math.PI * 1.7 + (s.t / s.ext) * Math.PI * 0.3 : 0; break;
    case 'superman': case 'cobra': {
      if (s.phase === 'wind') this.lean.d = approach(this.lean.d, 0.6, 12, dt);
      if (s.phase === 'ext') {
        const e = s.t / s.ext;
        this.pos.addScaledVector(fwd, dt * def.hop / s.ext);
        this.pos.y = s.y0 + Math.sin(Math.PI * e) * (s.id === 'cobra' ? 0.55 : 0.35);
        this.lean.d = approach(this.lean.d, 0, 14, dt);
      }
      break;
    }
    case 'headbutt': this.lean.b = approach(this.lean.b, s.phase === 'wind' ? -0.7 : 0, 18, dt); this.lean.d = approach(this.lean.d, s.phase === 'ext' ? 0.9 : 0, 22, dt); break;
    case 'lowblow': this.lean.d = approach(this.lean.d, 0.5 * w, 16, dt); break;
    case 'execution': this.lean.b = approach(this.lean.b, s.phase === 'wind' ? -0.5 * w : 0, 8, dt); this.lean.d = approach(this.lean.d, s.phase === 'ext' ? 0.7 : 0, 16, dt); break;
    default: break;
  }
  if (s.phase !== 'ext' && s.id !== 'superman' && s.id !== 'cobra') this.pos.y = this.world.floorAt(this.pos.x, this.pos.z);
  this.blockAmt = 0;
  const prev = this.pos.clone();
  this.world.constrain(this, prev);
  if (s.phase === 'wind') this.updateFacing(dt, opp);
};

// world point that does the damage for a special
B.specialStrikePoint = function () {
  const s = this.sp, P = this.pose;
  if (!s) return null;
  if (s.def.part === 'head') return P.head.clone();
  if (s.def.part === 'knee') return P.knee[this.handIndex('rear')].clone();
  return P.glove[this.handIndex('rear')].clone();
};

B.specialGlove = function (i, side, isLead, fwd, lft) {
  const s = this.sp, P = this.pose;
  if (!s) return null;
  const rear = i === this.handIndex('rear');
  const w = s.phase === 'wind' ? smooth(s.t / s.wind) : s.phase === 'ext' ? 1 : 1 - smooth(s.t / s.rec);
  const sh = P.shoulder[i];
  if (s.id === 'execution') {
    if (rear) {
      if (s.phase === 'wind') return sh.clone().addScaledVector(UP, 0.45 * w).addScaledVector(fwd, -0.15 * w).addScaledVector(lft, side * 0.1);
      if (s.phase === 'ext') return sh.clone().addScaledVector(UP, 0.45 - 0.6 * (s.t / s.ext)).addScaledVector(fwd, 0.6 * (s.t / s.ext) + 0.05);
    }
    return null;
  }
  if (s.id === 'backfist' && rear && s.phase === 'ext') return sh.clone().addScaledVector(lft, side * 0.62).addScaledVector(fwd, 0.15);
  if (s.id === 'superman' && rear && s.phase === 'ext') return sh.clone().addScaledVector(fwd, 0.62).addScaledVector(UP, 0.08);
  if (s.id === 'lowblow' && rear && s.phase !== 'wind') return sh.clone().addScaledVector(fwd, 0.55 * w).addScaledVector(UP, -0.55 * w);
  if (s.id === 'cobra') return sh.clone().addScaledVector(UP, 0.15).addScaledVector(fwd, 0.2).addScaledVector(lft, side * 0.25);
  return null;
};

// ------------------------------------------------------------------ hip throw from a grab
B.hipThrow = function (ctx) {
  const o = this.grabbed;
  this.releaseGrab();
  this.setState('punch');
  this.startPunch('rhook', false, true, null);
  this.punch.resolved = true; this.punch.phase = 'ext'; this.punch.result = 'throw';
  o.launch(this.left(new V()).multiplyScalar(-this.leadSign * 1.2), 2.8, 'slam', this, ctx);
  o.slamDmg = 13;
  ctx && ctx.emit({ type: 'toss', fighter: this, target: o, hip: true });
};

// ------------------------------------------------------------------ signature attacks
B.trySignature = function (opp, ctx) {
  if ((this.sig || 0) < 100) { ctx && ctx.emit({ type: 'sigNotReady', fighter: this }); return; }
  const sigId = this.def.signature || 'execution';
  const d = opp ? Math.hypot(opp.pos.x - this.pos.x, opp.pos.z - this.pos.z) : 99;
  const sameLevel = opp && Math.abs(opp.pos.y - this.pos.y) < 0.4;
  const fail = (reason) => { this.sig = 60; ctx && ctx.emit({ type: 'sigFail', fighter: this, reason }); };
  if (!opp || opp.isDown || opp.airborne || !sameLevel) return fail('moment');
  if (sigId === 'choke') {
    if (d > 1.05) return fail('range');
    if (opp.parryT > 0 || opp.iframes > 0) { this.sig = 0; this.startDaze(1.2, ctx); ctx && ctx.emit({ type: 'sigCounter', fighter: this, by: opp }); return; }
    this.sig = 0;
    ctx && ctx.startTug && ctx.startTug(this, opp);
    return;
  }
  if (sigId === 'execution') { if (d > 1.9) return fail('range'); this.sig = 0; this.startSpecial('execution', ctx); }
  else if (sigId === 'cobra') { if (d > 3.2 || d < 0.7) return fail('range'); this.sig = 0; this.startSpecial('cobra', ctx); }
  ctx && ctx.emit({ type: 'sigStart', fighter: this, id: sigId, name: SIGNATURES[sigId].name });
};

// choke states (driven by the match's tug-of-war)
B.updateChoke = function (dt, opp) {
  this.stateT += dt;
  if (this.state === 'choke' && opp) {
    const fwd = this.forward(t1);
    const tgt = t2.copy(this.pos).addScaledVector(fwd, 0.5);
    opp.pos.x = approach(opp.pos.x, tgt.x, 14, dt); opp.pos.z = approach(opp.pos.z, tgt.z, 14, dt);
    opp.yaw = this.yaw + Math.PI;
    this.lean.b = approach(this.lean.b, -0.35, 6, dt);
    this.lean.d = approach(this.lean.d, 0, 6, dt);
  } else if (this.state === 'choked') {
    this.poseLift = approach(this.poseLift || 0, 0.14, 6, dt);
    this.lean.d = approach(this.lean.d, 0.1, 6, dt);
    this.lean.x = Math.sin(this.stateT * 9) * 0.25;
  }
  this.twist = approach(this.twist, 0, 6, dt);
  this.blockAmt = approach(this.blockAmt, 0, 8, dt);
};

// ------------------------------------------------------------------ pose hooks
B.poseMoves = function (opp) {
  const P = this.pose, d = this.dim;
  if (this.state === 'kick' && this.kick) {
    const i = this.kick.leg;
    const foot = this.kickFoot(opp);
    const fwd = this.forward(new V()), lft = this.left(new V());
    const side = i === 0 ? 1 : -1;
    const pole = this.kick.type === 'high' ? fwd.clone().addScaledVector(lft, side * 0.8).addScaledVector(UP, 0.3) : fwd.clone().addScaledVector(UP, 0.4);
    solveTwoBone(P.hip[i], foot, d.thigh, d.shin, pole, P.knee[i], P.ankle[i]);
    P.footLift[i] = 0.2;
    this.kickPoint = (this.kick.type === 'knee' ? P.knee[i] : P.ankle[i]).clone();
  } else this.kickPoint = null;
  if (this.state === 'special' && this.sp && this.sp.id === 'cobra') {
    const i = this.handIndex('rear');
    const fwd = this.forward(new V());
    const s = this.sp;
    const w = s.phase === 'wind' ? smooth(s.t / s.wind) : s.phase === 'ext' ? 1 : 1 - smooth(s.t / s.rec);
    const knee = P.hip[i].clone().addScaledVector(fwd, 0.1 + 0.35 * w).addScaledVector(UP, -0.4 + 0.45 * w);
    const ank = knee.clone().addScaledVector(UP, -0.35).addScaledVector(fwd, -0.15);
    solveTwoBone(P.hip[i], ank, d.thigh, d.shin, fwd.clone().addScaledVector(UP, 0.6), P.knee[i], P.ankle[i]);
  }
};
