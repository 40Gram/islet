import * as THREE from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
const q = new URLSearchParams(location.search);
new GLTFLoader().load(q.get('f'), (g) => {
  const o = g.scene; o.updateMatrixWorld(true);
  const out = { bones: {}, meshes: [] };
  o.traverse((n) => { if (n.isSkinnedMesh) { if (q.get("pose")) n.skeleton.pose(); out.meshes.push([n.name, n.geometry.attributes.position.count, n.material.name]); } else if (n.isMesh) out.meshes.push([n.name, n.geometry.attributes.position.count, n.material.name, 'static']); });
  o.updateMatrixWorld(true);
  const re = new RegExp(q.get('re') || '.');
  o.traverse((n) => { if (n.isBone && re.test(n.name)) { const p = new THREE.Vector3(); n.getWorldPosition(p); out.bones[n.name] = p.toArray().map(v => +v.toFixed(3)); } });
  window.info = out; window.done = true;
}, undefined, (e) => { window.info = 'ERR ' + e; window.done = true; });
