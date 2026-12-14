// Visuals for world props: breakable tables, weapons (held / on the ground), debris.
import * as THREE from 'three';
import { buildWeaponModel } from './weapons.js';

const V = THREE.Vector3;

function tableModel() {
  const g = new THREE.Group();
  const top = new THREE.Mesh(new THREE.BoxGeometry(2.2, 0.05, 0.76), new THREE.MeshStandardMaterial({ color: 0x0c0f1a, roughness: 0.55 }));
  top.position.y = 0.76; g.add(top);
  const skirt = new THREE.Mesh(new THREE.BoxGeometry(2.18, 0.35, 0.02), new THREE.MeshStandardMaterial({ color: 0x8a1a22, roughness: 0.8 }));
  skirt.position.set(0, 0.57, 0.37); g.add(skirt);
  const legM = new THREE.MeshStandardMaterial({ color: 0x777b82, metalness: 0.8, roughness: 0.35 });
  for (const x of [-1, 1]) for (const z of [-1, 1]) {
    const leg = new THREE.Mesh(new THREE.CylinderGeometry(0.018, 0.018, 0.74, 8), legM);
    leg.position.set(x * 1.0, 0.37, z * 0.32); g.add(leg);
  }
  // a monitor and a bell on top
  const mon = new THREE.Mesh(new THREE.BoxGeometry(0.42, 0.28, 0.03), new THREE.MeshStandardMaterial({ color: 0x111111, emissive: 0x2244aa, emissiveIntensity: 0.5 }));
  mon.position.set(-0.5, 0.93, 0); mon.rotation.x = -0.15; g.add(mon);
  const bell = new THREE.Mesh(new THREE.SphereGeometry(0.08, 16, 10, 0, Math.PI * 2, 0, Math.PI / 2), new THREE.MeshStandardMaterial({ color: 0xd4af37, metalness: 0.9, roughness: 0.25 }));
  bell.position.set(0.6, 0.785, 0); g.add(bell);
  g.traverse((o) => { if (o.isMesh) { o.castShadow = true; o.receiveShadow = true; } });
  return g;
}

export class Props {
  constructor(scene, world) {
    this.scene = scene;
    this.world = world;
    this.tables = world.tables.map((t) => {
      const m = tableModel();
      m.position.copy(t.pos);
      m.rotation.y = t.yaw;
      scene.add(m);
      return { t, m, broken: false };
    });
    this.items = new Map();
    this.debris = [];
    const dm = new THREE.MeshStandardMaterial({ color: 0x1a1d26, roughness: 0.6 });
    this.debrisMat = dm;
  }

  dispose() {
    for (const tv of this.tables) this.scene.remove(tv.m);
    for (const [, v] of this.items) this.scene.remove(v);
    for (const d of this.debris) this.scene.remove(d.m);
  }

  burstDebris(pos, n, color, size = 0.12, power = 3) {
    for (let i = 0; i < n; i++) {
      const s = size * (0.4 + Math.random());
      const m = new THREE.Mesh(new THREE.BoxGeometry(s, s * 0.25, s * (0.5 + Math.random())), new THREE.MeshStandardMaterial({ color, roughness: 0.6, metalness: color === 0x8a9099 ? 0.8 : 0.1 }));
      m.position.copy(pos);
      m.castShadow = true;
      this.scene.add(m);
      const vel = new V((Math.random() - 0.5) * power, Math.random() * power * 0.8 + 1, (Math.random() - 0.5) * power);
      const spin = new V(Math.random() * 10, Math.random() * 10, Math.random() * 10);
      this.debris.push({ m, vel, spin, life: 30 });
    }
  }

  breakTable(t) {
    const tv = this.tables.find((x) => x.t === t);
    if (!tv || tv.broken) return;
    tv.broken = true;
    tv.m.visible = false;
    // two halves folded in the middle
    for (const s of [-1, 1]) {
      const half = new THREE.Mesh(new THREE.BoxGeometry(1.1, 0.05, 0.76), new THREE.MeshStandardMaterial({ color: 0x0c0f1a, roughness: 0.55 }));
      half.position.copy(t.pos).add(new V(Math.cos(t.yaw) * s * 0.5, 0.12, -Math.sin(t.yaw) * s * 0.5));
      half.rotation.set(0, t.yaw, s * 0.5);
      half.castShadow = true; half.receiveShadow = true;
      this.scene.add(half);
    }
    this.burstDebris(t.pos.clone().add(new V(0, 0.6, 0)), 18, 0x1a1d26, 0.16, 4);
    this.burstDebris(t.pos.clone().add(new V(0, 0.6, 0)), 6, 0x8a9099, 0.08, 3);
  }

  update(dt, fighters) {
    // weapons
    const seen = new Set();
    for (const it of this.world.items) {
      seen.add(it.id);
      let m = this.items.get(it.id);
      if (!m) { m = buildWeaponModel(it.def.id); this.scene.add(m); this.items.set(it.id, m); }
      if (it.held) {
        const f = it.held;
        if (f.wGrip && f.wDir) {
          m.position.copy(f.wGrip);
          m.quaternion.setFromUnitVectors(new V(0, 1, 0), f.wDir);
          // keep chair seat facing forward
          const fwd = f.forward(new V());
          const q2 = new THREE.Quaternion().setFromAxisAngle(f.wDir, Math.atan2(fwd.x, fwd.z) * 0);
          m.quaternion.premultiply(q2);
        }
      } else {
        m.position.copy(it.pos);
        m.quaternion.setFromEuler(new THREE.Euler(Math.PI / 2, it.yaw || 0, 0, 'YXZ'));
        m.position.y = it.pos.y + 0.03;
      }
    }
    for (const [id, m] of this.items) if (!seen.has(id)) { this.scene.remove(m); this.items.delete(id); }
    // debris physics
    for (const d of this.debris) {
      if (d.life <= 0) continue;
      d.life -= dt;
      const floor = this.world.floorAt(d.m.position.x, d.m.position.z);
      if (d.m.position.y > floor + 0.02 || d.vel.y > 0) {
        d.vel.y -= 9.8 * dt;
        d.m.position.addScaledVector(d.vel, dt);
        d.m.rotation.x += d.spin.x * dt; d.m.rotation.y += d.spin.y * dt; d.m.rotation.z += d.spin.z * dt;
        if (d.m.position.y < floor + 0.02) {
          d.m.position.y = floor + 0.02;
          d.vel.y *= -0.3; d.vel.x *= 0.5; d.vel.z *= 0.5; d.spin.multiplyScalar(0.4);
          if (Math.abs(d.vel.y) < 0.5) d.vel.set(0, 0, 0);
        }
      }
    }
  }
}
