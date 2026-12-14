// Sweat spray / blood droplets on impacts.
import * as THREE from 'three';

export class Effects {
  constructor(scene) {
    const N = 400;
    this.N = N;
    const geo = new THREE.SphereGeometry(0.008, 6, 4);
    const mat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.1, metalness: 0.0, transparent: true, opacity: 0.85 });
    this.mesh = new THREE.InstancedMesh(geo, mat, N);
    this.mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    this.mesh.frustumCulled = false;
    this.p = Array.from({ length: N }, () => ({ life: 0, pos: new THREE.Vector3(), vel: new THREE.Vector3(), s: 1 }));
    this.next = 0;
    const m = new THREE.Matrix4().makeScale(0, 0, 0);
    const c = new THREE.Color(0xffffff);
    for (let i = 0; i < N; i++) { this.mesh.setMatrixAt(i, m); this.mesh.setColorAt(i, c); }
    scene.add(this.mesh);
    this.tmpM = new THREE.Matrix4();
    this.tmpC = new THREE.Color();
  }

  burst(point, dir, count, kind = 'sweat', power = 1) {
    for (let k = 0; k < count; k++) {
      const p = this.p[this.next];
      const idx = this.next;
      this.next = (this.next + 1) % this.N;
      p.life = 0.5 + Math.random() * 0.6;
      p.pos.copy(point);
      p.vel.copy(dir).multiplyScalar((1.2 + Math.random() * 2.2) * power);
      p.vel.x += (Math.random() - 0.5) * 1.6; p.vel.y += Math.random() * 1.4; p.vel.z += (Math.random() - 0.5) * 1.6;
      p.s = kind === 'blood' ? 0.7 + Math.random() * 0.9 : 0.5 + Math.random() * 0.8;
      if (kind === 'blood') this.tmpC.setRGB(0.5 + Math.random() * 0.2, 0.02, 0.02);
      else if (kind === 'ghost') { this.tmpC.setRGB(0.55, 0.85, 1.0); p.s = 2.2 + Math.random() * 1.5; p.life = 0.45; }
      else this.tmpC.setRGB(0.92, 0.95, 1.0);
      this.mesh.setColorAt(idx, this.tmpC);
    }
    this.mesh.instanceColor.needsUpdate = true;
  }

  update(dt) {
    const m = this.tmpM;
    for (let i = 0; i < this.N; i++) {
      const p = this.p[i];
      if (p.life <= 0) continue;
      p.life -= dt;
      p.vel.y -= 9.8 * dt;
      p.pos.addScaledVector(p.vel, dt);
      if (p.pos.y < 0.005) { p.pos.y = 0.005; p.vel.set(0, 0, 0); }
      const s = p.life > 0 ? p.s * Math.min(1, p.life * 4) : 0;
      m.makeScale(s, s, s).setPosition(p.pos);
      this.mesh.setMatrixAt(i, m);
    }
    this.mesh.instanceMatrix.needsUpdate = true;
  }
}
