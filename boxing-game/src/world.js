// Brawl world: ring on a 1 m platform, ropes, apron, arena floor, breakable tables, weapon spots.
import * as THREE from 'three';
import { RING_HALF } from './config.js';
import { clamp } from './mathutil.js';

const V = THREE.Vector3;
export const RING_Y = 0;          // ring canvas height
export const FLOOR_Y = -1.0;      // arena floor height
export const APRON = RING_HALF + 0.55; // outer edge of the apron
export const ROPE = RING_HALF + 0.05;  // rope line
export const ARENA = RING_HALF + 4.4;  // barrier (walkable floor limit)
export const TOP_ROPE_Y = 1.44;

export class World {
  constructor() {
    // ringside tables (breakable): center, half extents, yaw
    this.tables = [];
    const d = APRON + 1.35;
    const add = (x, z, yaw) => this.tables.push({ pos: new V(x, FLOOR_Y, z), yaw, hx: 1.1, hz: 0.38, h: 0.78, broken: false, id: this.tables.length });
    add(0, d, 0); add(0, -d, 0); add(d, 0, Math.PI / 2); add(-d, 0, Math.PI / 2);
    // corners: turnbuckles you can climb (inside corner positions)
    const c = RING_HALF - 0.12;
    this.corners = [new V(-c, 0, -c), new V(c, 0, c), new V(c, 0, -c), new V(-c, 0, c)];
    // weapon spots under the apron (outside, one per side)
    this.weaponSpots = [
      { pos: new V(0, FLOOR_Y, -(APRON + 0.25)), side: 'n' },
      { pos: new V(0, FLOOR_Y, APRON + 0.25), side: 's' },
      { pos: new V(APRON + 0.25, FLOOR_Y, 0), side: 'e' },
      { pos: new V(-(APRON + 0.25), FLOOR_Y, 0), side: 'w' },
    ];
    this.items = []; // weapons lying around {def, pos, vel, yaw, hp, held:null, onGround}
  }

  inRing(x, z) { return Math.abs(x) < ROPE && Math.abs(z) < ROPE; }
  onPlatform(x, z) { return Math.abs(x) < APRON && Math.abs(z) < APRON; }
  groundAt(x, z) {
    if (this.onPlatform(x, z)) return RING_Y;
    for (const t of this.tables) if (!t.broken && this.inTable(t, x, z, 0)) return t.pos.y + t.h;
    return FLOOR_Y;
  }
  floorAt(x, z) { return this.onPlatform(x, z) ? RING_Y : FLOOR_Y; }
  inTable(t, x, z, pad) {
    const dx = x - t.pos.x, dz = z - t.pos.z;
    const c = Math.cos(t.yaw), s = Math.sin(t.yaw);
    const lx = dx * c - dz * s, lz = dx * s + dz * c;
    return Math.abs(lx) < t.hx + pad && Math.abs(lz) < t.hz + pad;
  }
  // nearest rope point / distance to rope line from inside
  ropeDist(x, z) { return ROPE - Math.max(Math.abs(x), Math.abs(z)); }
  // which side normal (outward) is closest
  ropeNormal(x, z) {
    if (Math.abs(x) > Math.abs(z)) return new V(Math.sign(x), 0, 0);
    return new V(0, 0, Math.sign(z) || 1);
  }
  nearCorner(p, r = 0.75) {
    for (let i = 0; i < this.corners.length; i++) if (Math.hypot(p.x - this.corners[i].x, p.z - this.corners[i].z) < r) return i;
    return -1;
  }

  // keep a walking fighter in valid space. returns true if blocked by ropes/walls
  constrain(f, prev) {
    const p = f.pos;
    const inside = this.inRing(prev.x, prev.z);
    const onApron = !inside && this.onPlatform(prev.x, prev.z);
    const r = 0.28;
    if (f.airborne) {
      // airborne bodies only collide with the arena wall
      p.x = clamp(p.x, -ARENA + r, ARENA - r); p.z = clamp(p.z, -ARENA + r, ARENA - r);
      return false;
    }
    let blocked = false;
    if (inside) {
      const lim = ROPE - r;
      if (Math.abs(p.x) > lim) { p.x = Math.sign(p.x) * lim; blocked = true; }
      if (Math.abs(p.z) > lim) { p.z = Math.sign(p.z) * lim; blocked = true; }
    } else if (onApron) {
      // can't walk back through the ropes (needs the climb action); can step off the apron
      const lim = ROPE + r * 0.6;
      if (Math.abs(p.x) < lim && Math.abs(p.z) < lim) {
        // push out along the smallest penetration
        const ox = lim - Math.abs(p.x), oz = lim - Math.abs(p.z);
        if (ox < oz) p.x = Math.sign(p.x || 1) * lim; else p.z = Math.sign(p.z || 1) * lim;
        blocked = true;
      }
    } else {
      // on the floor: platform edge is a wall (needs climb), plus the barrier and tables
      const lim = APRON + r;
      if (Math.abs(p.x) < lim && Math.abs(p.z) < lim) {
        const ox = lim - Math.abs(p.x), oz = lim - Math.abs(p.z);
        if (ox < oz) p.x = Math.sign(p.x || 1) * lim; else p.z = Math.sign(p.z || 1) * lim;
        blocked = true;
      }
      p.x = clamp(p.x, -ARENA + r, ARENA - r); p.z = clamp(p.z, -ARENA + r, ARENA - r);
      for (const t of this.tables) {
        if (t.broken) continue;
        if (this.inTable(t, p.x, p.z, r)) {
          // push out in table local space
          const dx = p.x - t.pos.x, dz = p.z - t.pos.z;
          const c = Math.cos(t.yaw), s = Math.sin(t.yaw);
          let lx = dx * c - dz * s, lz = dx * s + dz * c;
          const ox = t.hx + r - Math.abs(lx), oz = t.hz + r - Math.abs(lz);
          if (ox < oz) lx = Math.sign(lx || 1) * (t.hx + r); else lz = Math.sign(lz || 1) * (t.hz + r);
          p.x = t.pos.x + lx * c + lz * s; p.z = t.pos.z - lx * s + lz * c;
          blocked = true;
        }
      }
    }
    return blocked;
  }
}
