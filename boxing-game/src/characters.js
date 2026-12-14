// Real 3D characters: loading, normalization to meters, rigging and gloves.
import * as THREE from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { CharacterRig, autoRig } from './charrig.js';
import { buildGlove } from './model.js';

const V = THREE.Vector3;

export const CHARACTERS = {
  borat: { file: 'borat.glb', rig: 'cc', srcHeight: 1.856, srcMinY: 0.0068, height: 1.84, gloves: '#c41e2a', handScale: 0.75, headCenterUp: 0.085 },
  boxer: { file: 'boxer.glb', rig: 'rigify', usePose: true, srcHeight: null, height: 1.9, gloves: '#1a1a1a', handScale: 0.75, headCenterUp: 0.06 },
  thai: {
    file: 'thai.glb', rig: 'auto', srcHeight: 2.0, srcMinY: -1.0, height: 1.76, gloves: null, headCenterUp: 0.09,
    joints: {
      pelvis: [0, -0.19, -0.03], spine: [0, 0.08, -0.03], chest: [0, 0.38, -0.03], neck: [0, 0.68, -0.02], head: [0, 0.8, 0.02],
      clav: [0.06, 0.6, -0.04], shoulder: [0.25, 0.56, -0.05], elbow: [0.38, 0.27, -0.05], wrist: [0.38, 0.02, 0.02], fist: [0.37, -0.08, 0.1],
      hip: [0.12, -0.27, -0.03], knee: [0.19, -0.53, -0.06], ankle: [0.22, -0.84, -0.09], toe: [0.22, -0.97, 0.1],
    },
    gloveR: 0.13,
  },
};

const cache = new Map();
export function loadGLTF(url) {
  if (!cache.has(url)) cache.set(url, new Promise((res, rej) => new GLTFLoader().load(url, res, undefined, rej)));
  return cache.get(url);
}

// cloning a skinned glTF properly
import { clone as skelClone } from 'three/examples/jsm/utils/SkeletonUtils.js';

export async function createCharacter(key, urlResolver) {
  const cfg = CHARACTERS[key];
  const gltf = await loadGLTF(urlResolver(cfg.file));
  const scene = skelClone(gltf.scene);
  const root = new THREE.Group();
  root.name = 'char_' + key;
  root.add(scene);
  scene.updateMatrixWorld(true);
  if (cfg.usePose) scene.traverse((o) => { if (o.isSkinnedMesh) o.skeleton.pose(); });
  scene.updateMatrixWorld(true);
  let srcH = cfg.srcHeight, minY = cfg.srcMinY;
  if (srcH == null) {
    const box = new THREE.Box3();
    scene.traverse((o) => { if (o.isMesh) { o.geometry.computeBoundingBox(); const b = o.geometry.boundingBox.clone().applyMatrix4(o.matrixWorld); box.union(b); } });
    srcH = box.max.y - box.min.y; minY = box.min.y;
  }
  const k = cfg.height / srcH;
  scene.scale.multiplyScalar(k);
  scene.position.y -= minY * k;
  scene.updateMatrixWorld(true);
  if (cfg.rig === 'auto') {
    const J = {};
    for (const [n, p] of Object.entries(cfg.joints)) J[n] = new V(p[0] * k, (p[1] - minY) * k, p[2] * k);
    J.gloveR = cfg.gloveR * k;
    autoRig(root, J);
  }
  const skinMats = [];
  root.traverse((o) => {
    if (o.isMesh) {
      o.castShadow = true; o.receiveShadow = true; o.frustumCulled = false;
      const mats = Array.isArray(o.material) ? o.material : [o.material];
      for (let k = 0; k < mats.length; k++) {
        let m = mats[k];
        if (m.map) m.map.anisotropy = 8;
        // per-instance copies so sweat / damage don't leak between two copies of the same fighter
        m = m.clone();
        if (Array.isArray(o.material)) o.material[k] = m; else o.material = m;
        const n = (m.name || '').toLowerCase();
        if (n.includes('skin') || cfg.rig !== 'cc') skinMats.push({ m, r: m.roughness ?? 0.6, e: m.envMapIntensity ?? 1 });
      }
    }
  });
  root.updateMatrixWorld(true);
  const rig = new CharacterRig(root, cfg.rig, { handScale: cfg.handScale, headCenterUp: cfg.headCenterUp });
  const dims = rig.measure();
  const gloves = [];
  if (cfg.gloves) {
    for (let i = 0; i < 2; i++) {
      const g = buildGlove(new THREE.Color(cfg.gloves), 'high', i === 0 ? 1 : -1);
      g.scale.setScalar(1.05);
      root.add(g);
      gloves.push(g);
    }
  }
  return { key, root, rig, dims, gloves, cfg, skinMats };
}

const _y = new V(), _z = new V(), _x = new V(), _m = new THREE.Matrix4();
export function updateCharacter(ch, fighter) {
  ch.rig.update(fighter);
  // sweat builds up during the fight: glossier skin
  const sw = fighter.sweat || 0;
  for (const s of ch.skinMats) { s.m.roughness = s.r * (1 - 0.35 * sw); s.m.envMapIntensity = s.e * (1 + 0.6 * sw); }
  for (let i = 0; i < ch.gloves.length; i++) {
    const sd = ch.rig.sides[i];
    const g = ch.gloves[i];
    g.position.copy(sd.curT);
    _y.copy(sd.curDf);
    // back of the hand faces away from the elbow crease
    _z.crossVectors(sd.curDf, sd.curRf).multiplyScalar(sd.sign).negate();
    _z.addScaledVector(_y, -_z.dot(_y)).normalize();
    _x.crossVectors(_y, _z);
    _m.makeBasis(_x, _y, _z);
    g.quaternion.setFromRotationMatrix(_m);
    g.position.addScaledVector(_y, -0.02);
  }
}
