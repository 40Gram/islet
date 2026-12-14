import * as THREE from 'three';

export const V3 = THREE.Vector3;
export const UP = new THREE.Vector3(0, 1, 0);
export const AX = new THREE.Vector3(1, 0, 0);
export const AZ = new THREE.Vector3(0, 0, 1);

export const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
export const lerp = (a, b, t) => a + (b - a) * t;
export const smooth = (t) => { t = clamp(t, 0, 1); return t * t * (3 - 2 * t); };
export const easeOut = (t) => { t = clamp(t, 0, 1); return 1 - (1 - t) * (1 - t); };
export const easeIn = (t) => { t = clamp(t, 0, 1); return t * t; };
// frame-rate independent exponential approach
export const approach = (cur, target, rate, dt) => cur + (target - cur) * (1 - Math.exp(-rate * dt));
export const rand = (a, b) => a + Math.random() * (b - a);
export const chance = (p) => Math.random() < p;
export const pick = (arr) => arr[(Math.random() * arr.length) | 0];

export function angleWrap(a) {
  while (a > Math.PI) a -= Math.PI * 2;
  while (a < -Math.PI) a += Math.PI * 2;
  return a;
}

const _q = new THREE.Quaternion();
// q = qBase * Ry(yaw) * Rz(roll) * Rx(pitch)
export function composeYRZX(out, qBase, yaw, roll, pitch) {
  out.copy(qBase);
  if (yaw) out.multiply(_q.setFromAxisAngle(UP, yaw));
  if (roll) out.multiply(_q.setFromAxisAngle(AZ, roll));
  if (pitch) out.multiply(_q.setFromAxisAngle(AX, pitch));
  return out;
}

const _d = new THREE.Vector3();
const _n = new THREE.Vector3();
// Two-bone IK. Writes elbow/knee into outMid and the reachable end into outEnd.
export function solveTwoBone(S, T, a, b, pole, outMid, outEnd) {
  _d.subVectors(T, S);
  let dist = _d.length();
  if (dist < 1e-6) { _d.set(0, -1, 0); dist = 1e-3; } else _d.divideScalar(dist);
  const maxD = (a + b) * 0.999;
  const minD = Math.abs(a - b) + 0.02;
  dist = clamp(dist, minD, maxD);
  const cosA = clamp((a * a + dist * dist - b * b) / (2 * a * dist), -1, 1);
  const sinA = Math.sqrt(1 - cosA * cosA);
  _n.copy(pole).addScaledVector(_d, -pole.dot(_d));
  if (_n.lengthSq() < 1e-8) {
    _n.set(0, 1, 0).addScaledVector(_d, -_d.y);
    if (_n.lengthSq() < 1e-8) _n.set(1, 0, 0);
  }
  _n.normalize();
  outMid.copy(S).addScaledVector(_d, a * cosA).addScaledVector(_n, a * sinA);
  outEnd.copy(S).addScaledVector(_d, dist);
}

// Simple 1D value noise for organic idle motion.
export function noise1(x, seed = 0) {
  const i = Math.floor(x), f = x - i;
  const h = (n) => { const s = Math.sin((n + seed * 57.13) * 127.1) * 43758.5453; return s - Math.floor(s); };
  const u = f * f * (3 - 2 * f);
  return lerp(h(i), h(i + 1), u) * 2 - 1;
}

// critically damped-ish spring for vectors
export class Spring3 {
  constructor(k = 160, d = 16) { this.p = new THREE.Vector3(); this.v = new THREE.Vector3(); this.k = k; this.d = d; }
  impulse(vec, s = 1) { this.v.addScaledVector(vec, s); }
  update(dt) {
    this.v.addScaledVector(this.p, -this.k * dt);
    this.v.multiplyScalar(Math.exp(-this.d * dt));
    this.p.addScaledVector(this.v, dt);
  }
  reset() { this.p.set(0, 0, 0); this.v.set(0, 0, 0); }
}
