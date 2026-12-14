// TV-style camera director.
import * as THREE from 'three';
import { clamp, approach } from './mathutil.js';

const V = THREE.Vector3;

export class CameraDirector {
  constructor(camera) {
    this.cam = camera;
    this.pos = new V(0, 2.5, 7);
    this.look = new V(0, 1.2, 0);
    this.side = new V(0, 0, 1);
    this.shakeAmt = 0;
    this.preset = 0; // 0 broadcast, 1 close, 2 high
    this.orbitA = 0;
    this.mode = 'orbit';
  }

  shake(a) { this.shakeAmt = Math.min(0.12, this.shakeAmt + a); }
  cyclePreset() { this.preset = (this.preset + 1) % 3; return ['Телетрансляция', 'Близко', 'Сверху'][this.preset]; }

  update(dt, ctx) {
    const { mode, a, b, focus } = ctx;
    const tp = new V(), tl = new V();
    let rate = 3.2;
    if (mode === 'orbit') {
      this.orbitA += dt * 0.12;
      const r = ctx.radius || 8.5;
      tp.set(Math.sin(this.orbitA) * r, ctx.height || 3.2, Math.cos(this.orbitA) * r);
      tl.set(0, 1.0, 0);
      rate = 2;
    } else if (mode === 'select') {
      tp.set(0, 1.6, 3.2);
      tl.set(0, 1.15, 0);
      rate = 2.5;
    } else if (mode === 'fight' && a && b) {
      const mid = new V().addVectors(a.pos, b.pos).multiplyScalar(0.5);
      const ax = new V().subVectors(b.pos, a.pos).setY(0);
      const dist = ax.length();
      if (dist > 1e-4) ax.divideScalar(dist); else ax.set(1, 0, 0);
      let perp = new V(-ax.z, 0, ax.x);
      if (perp.dot(this.side) < 0) perp.negate();
      this.side.lerp(perp, 1 - Math.exp(-dt * 4)).normalize();
      const headY = (a.pose.head.y + b.pose.head.y) / 2;
      let d, h;
      if (this.preset === 0) { d = 3.4 + dist * 1.15; h = 2.05; }
      else if (this.preset === 1) { d = 2.3 + dist * 0.9; h = 1.6; }
      else { d = 3.3 + dist * 0.9; h = 4.6; }
      const baseY = Math.min(a.pos.y, b.pos.y);
      if (dist > 3) d += (dist - 3) * 0.6;
      tp.copy(mid).addScaledVector(this.side, d).setY(baseY + h + Math.max(0, dist - 3) * 0.25);
      // keep the camera above the crowd line
      const lim = 9.6;
      if (Math.abs(tp.x) > lim || Math.abs(tp.z) > lim) { tp.x = Math.max(-lim, Math.min(lim, tp.x)); tp.z = Math.max(-lim, Math.min(lim, tp.z)); tp.y += 1.0; }
      tl.copy(mid).setY(this.preset === 2 ? headY - 0.6 : headY - 0.28);
      rate = 3.6;
      this.refSideHint = perp;
    } else if (mode === 'focus' && focus) {
      const f = focus;
      const dir = new V().copy(this.side);
      tp.copy(f.pos).addScaledVector(dir, ctx.dist || 2.6).setY(f.pos.y + (ctx.height || 1.4));
      tl.copy(f.pose.pelvis).setY(Math.max(0.3, f.pose.head.y - 0.4));
      rate = 2.2;
    } else if (mode === 'winner' && focus) {
      this.orbitA += dt * 0.25;
      const r = 2.6;
      tp.set(focus.pos.x + Math.sin(this.orbitA) * r, focus.pos.y + 1.8, focus.pos.z + Math.cos(this.orbitA) * r);
      tl.copy(focus.pose.head).setY(focus.pose.head.y - 0.15);
      rate = 2;
    } else if (mode === 'corner' && a && b) {
      // between rounds: wide shot
      tp.set(0, 3.2, 0).addScaledVector(this.side, 7.2);
      tl.set(0, 1.0, 0);
      rate = 1.5;
    }
    if (ctx.snap) { this.pos.copy(tp); this.look.copy(tl); }
    this.pos.lerp(tp, 1 - Math.exp(-dt * rate));
    this.look.lerp(tl, 1 - Math.exp(-dt * rate * 1.4));
    this.cam.position.copy(this.pos);
    if (this.shakeAmt > 0.0005) {
      const s = this.shakeAmt;
      this.cam.position.x += (Math.random() - 0.5) * s;
      this.cam.position.y += (Math.random() - 0.5) * s;
      this.shakeAmt *= Math.exp(-dt * 9);
    }
    this.cam.lookAt(this.look);
  }
}
