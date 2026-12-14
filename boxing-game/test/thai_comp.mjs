import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
const io = new NodeIO().registerExtensions(ALL_EXTENSIONS);
const doc = await io.read('assets/thai.glb');
const root = doc.getRoot();
let P = [], I = [], off = 0;
for (const node of root.listNodes()) {
  const mesh = node.getMesh(); if (!mesh) continue;
  const wm = node.getWorldMatrix();
  for (const prim of mesh.listPrimitives()) {
    const pos = prim.getAttribute('POSITION').getArray();
    const n = pos.length / 3;
    for (let i = 0; i < n; i++) {
      const x = pos[i*3], y = pos[i*3+1], z = pos[i*3+2];
      P.push(wm[0]*x+wm[4]*y+wm[8]*z+wm[12], wm[1]*x+wm[5]*y+wm[9]*z+wm[13], wm[2]*x+wm[6]*y+wm[10]*z+wm[14]);
    }
    const idx = prim.getIndices().getArray();
    for (const k of idx) I.push(k + off);
    off += n;
  }
}
const n = P.length / 3;
// weld
const key = new Map(), weld = new Int32Array(n);
for (let i = 0; i < n; i++) { const k = `${Math.round(P[i*3]*1e4)},${Math.round(P[i*3+1]*1e4)},${Math.round(P[i*3+2]*1e4)}`; if (!key.has(k)) key.set(k, i); weld[i] = key.get(k); }
const par = Int32Array.from({ length: n }, (_, i) => i);
const f = (a) => { while (par[a] !== a) { par[a] = par[par[a]]; a = par[a]; } return a; };
for (let t = 0; t < I.length; t += 3) { const a = f(weld[I[t]]), b = f(weld[I[t+1]]), c = f(weld[I[t+2]]); par[b] = a; par[f(c)] = a; }
const comps = new Map();
for (let i = 0; i < n; i++) { const r = f(weld[i]); let c = comps.get(r); if (!c) { c = { n: 0, min: [9,9,9], max: [-9,-9,-9] }; comps.set(r, c); } c.n++; for (let k = 0; k < 3; k++) { c.min[k] = Math.min(c.min[k], P[i*3+k]); c.max[k] = Math.max(c.max[k], P[i*3+k]); } }
const list = [...comps.values()].sort((a, b) => b.n - a.n);
console.log('verts', n, 'tris', I.length/3, 'components', list.length);
for (const c of list.slice(0, 15)) console.log(c.n, c.min.map(v=>v.toFixed(2)).join(','), '|', c.max.map(v=>v.toFixed(2)).join(','));
