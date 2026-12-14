// Weapons: definitions and procedural PBR models.
import * as THREE from 'three';

export const WEAPONS = {
  chair: {
    id: 'chair', name: 'Стальной стул', desc: 'Широкий удар, громкий звон. Ломается после 1–2 ударов',
    dmg: 13, heavyDmg: 20, stun: 1.6, reach: 1.15, speed: 1.0, hp: 5, twoHanded: true, weight: 1.0, headLen: 0.62,
  },
  hammer: {
    id: 'hammer', name: 'Кувалда', desc: 'Медленно, но сносит с ног. Ломается после 1–2 ударов',
    dmg: 16, heavyDmg: 30, stun: 2.2, reach: 1.3, speed: 0.72, hp: 14, twoHanded: true, weight: 1.6, headLen: 0.86,
  },
  bat: {
    id: 'bat', name: 'Бита', desc: 'Быстрые хлёсткие удары',
    dmg: 10, heavyDmg: 17, stun: 1.2, reach: 1.25, speed: 1.3, hp: 8, twoHanded: true, weight: 0.8, headLen: 0.7,
  },
  pipe: {
    id: 'pipe', name: 'Стальная труба', desc: 'Быстро и больно, звенит на всю арену',
    dmg: 11, heavyDmg: 19, stun: 1.4, reach: 1.2, speed: 1.15, hp: 12, twoHanded: false, weight: 0.9, headLen: 0.8,
  },
};
export const WEAPON_LIST = ['chair', 'hammer', 'bat', 'pipe'];

const steel = () => new THREE.MeshStandardMaterial({ color: 0x9aa0a8, metalness: 0.9, roughness: 0.32 });
const darkSteel = () => new THREE.MeshStandardMaterial({ color: 0x3a3d42, metalness: 0.85, roughness: 0.45 });

// Each model: grip at origin, weapon extends along +Y. Returns Group with userData.head (local point of impact).
export function buildWeaponModel(id) {
  const g = new THREE.Group();
  if (id === 'chair') {
    const frame = steel(), seatM = new THREE.MeshStandardMaterial({ color: 0x2a2d33, metalness: 0.6, roughness: 0.5 });
    const tube = (len, x, y, z, rx = 0, rz = 0) => {
      const m = new THREE.Mesh(new THREE.CylinderGeometry(0.012, 0.012, len, 10), frame);
      m.position.set(x, y, z); m.rotation.set(rx, 0, rz); g.add(m);
    };
    // folded steel chair held by the back legs: seat and back stacked along +Y
    tube(0.9, -0.2, 0.45, 0); tube(0.9, 0.2, 0.45, 0);
    tube(0.4, 0, 0.88, 0, 0, Math.PI / 2); tube(0.4, 0, 0.12, 0, 0, Math.PI / 2);
    const back = new THREE.Mesh(new THREE.BoxGeometry(0.38, 0.28, 0.02), seatM); back.position.set(0, 0.74, 0.0); g.add(back);
    const seat = new THREE.Mesh(new THREE.BoxGeometry(0.4, 0.42, 0.025), seatM); seat.position.set(0, 0.4, 0.035); g.add(seat);
    tube(0.85, -0.18, 0.44, 0.06); tube(0.85, 0.18, 0.44, 0.06);
    g.userData.head = new THREE.Vector3(0, 0.6, 0.03);
  } else if (id === 'hammer') {
    const wood = new THREE.MeshStandardMaterial({ color: 0x8a5a32, roughness: 0.6 });
    const h = new THREE.Mesh(new THREE.CylinderGeometry(0.018, 0.022, 0.95, 12), wood); h.position.y = 0.4; g.add(h);
    const head = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.1, 0.24), darkSteel()); head.position.set(0, 0.86, 0); g.add(head);
    const face1 = new THREE.Mesh(new THREE.CylinderGeometry(0.055, 0.055, 0.03, 16), steel()); face1.rotation.x = Math.PI / 2; face1.position.set(0, 0.86, 0.12); g.add(face1);
    const face2 = face1.clone(); face2.position.z = -0.12; g.add(face2);
    const grip = new THREE.Mesh(new THREE.CylinderGeometry(0.024, 0.024, 0.2, 12), new THREE.MeshStandardMaterial({ color: 0x111111, roughness: 0.9 })); grip.position.y = 0.02; g.add(grip);
    g.userData.head = new THREE.Vector3(0, 0.86, 0);
  } else if (id === 'bat') {
    const wood = new THREE.MeshPhysicalMaterial({ color: 0xc89a5a, roughness: 0.35, clearcoat: 0.6 });
    const pts = [];
    for (let i = 0; i <= 20; i++) { const t = i / 20; pts.push(new THREE.Vector2(t < 0.05 ? 0.03 : 0.016 + 0.024 * Math.pow(Math.max(0, (t - 0.25) / 0.75), 1.6), t * 0.9 - 0.08)); }
    pts.push(new THREE.Vector2(0.0, 0.83));
    const bat = new THREE.Mesh(new THREE.LatheGeometry(pts, 18), wood); g.add(bat);
    const tape = new THREE.Mesh(new THREE.CylinderGeometry(0.019, 0.019, 0.18, 12), new THREE.MeshStandardMaterial({ color: 0x111111, roughness: 0.9 })); tape.position.y = 0.04; g.add(tape);
    g.userData.head = new THREE.Vector3(0, 0.7, 0);
  } else {
    const p = new THREE.Mesh(new THREE.CylinderGeometry(0.024, 0.024, 1.0, 14), steel()); p.position.y = 0.38; g.add(p);
    const elbow = new THREE.Mesh(new THREE.CylinderGeometry(0.032, 0.032, 0.08, 14), darkSteel()); elbow.position.y = 0.87; g.add(elbow);
    g.userData.head = new THREE.Vector3(0, 0.8, 0);
  }
  g.traverse((o) => { if (o.isMesh) { o.castShadow = true; o.receiveShadow = true; } });
  return g;
}
