import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import { createCharacter, updateCharacter } from '../src/characters.js';
import { Fighter, blankInput } from '../src/fighter.js';
import { ROSTER } from '../src/config.js';
const q = new URLSearchParams(location.search);
const r = new THREE.WebGLRenderer({ antialias: true }); r.setSize(innerWidth, innerHeight); document.body.appendChild(r.domElement);
r.outputColorSpace = THREE.SRGBColorSpace; r.toneMapping = THREE.ACESFilmicToneMapping; r.shadowMap.enabled = true;
const s = new THREE.Scene(); s.background = new THREE.Color(0x303038);
s.environment = new THREE.PMREMGenerator(r).fromScene(new RoomEnvironment(), 0.04).texture; s.environmentIntensity = 0.5;
const l = new THREE.DirectionalLight(0xffffff, 2.2); l.position.set(2, 5, 4); l.castShadow = true; s.add(l);
const floor = new THREE.Mesh(new THREE.PlaneGeometry(20, 20), new THREE.MeshStandardMaterial({ color: 0x556677 })); floor.rotation.x = -Math.PI / 2; floor.receiveShadow = true; s.add(floor);
const cam = new THREE.PerspectiveCamera(35, innerWidth / innerHeight, 0.05, 100);
window.cam = cam;
const keys = (q.get('c') || 'borat,boxer,thai').split(',');
const mode = q.get('mode') || 'guard';
(async () => {
  try {
    const chars = [], fighters = [];
    for (let i = 0; i < keys.length; i++) {
      const ch = await createCharacter(keys[i], (f) => '/assets/' + f);
      s.add(ch.root);
      const def = { ...ROSTER[i], dims: ch.dims };
      const f = new Fighter(def, i);
      const x = (i - (keys.length - 1) / 2) * 1.3; if (q.get('norig')) ch.root.position.x = x;
      f.place(x, 0, mode === 'fight' ? (i % 2 ? -Math.PI / 2 : Math.PI / 2) : +(q.get('yaw') || 0) * (i + 1));
      if (mode === 'fight') f.place(i % 2 ? 0.5 : -0.5, 0, i % 2 ? -Math.PI / 2 : Math.PI / 2);
      chars.push(ch); fighters.push(f);
    }
    const dbg = chars.map(c => { const o = {}; let foreign = 0, tot = 0; c.root.traverse(n => { if (n.isSkinnedMesh) for (const b of n.skeleton.bones) { tot++; let a = b, ok = false; while (a) { if (a === c.root) ok = true; a = a.parent; } if (!ok) foreign++; } }); o.foreign = foreign + '/' + tot; o.skinned = []; c.root.traverse(n => { if (n.isSkinnedMesh) o.skinned.push(n.name + ':' + n.skeleton.bones.length); }); c.root.traverse(n => { if (n.isBone && ['hips','head','footL','handL'].includes(n.name)) o[n.name] = n.getWorldPosition(new THREE.Vector3()).toArray().map(v=>+v.toFixed(2)); if (n.isSkinnedMesh) { n.geometry.computeBoundingBox(); o.bb = [n.geometry.boundingBox.min.y.toFixed(2), n.geometry.boundingBox.max.y.toFixed(2)]; o.bm = n.bindMatrix.elements.slice(12,15); o.mw = n.matrixWorld.elements.slice(0,1).concat(n.matrixWorld.elements.slice(12,15)); } }); return o; });
    window.info = { dbg, dims: chars.map(c => Object.fromEntries(Object.entries(c.dims).map(([k, v]) => [k, +v.toFixed(3)]))) };
    let t = 0;
    const step = (dt, inpFn) => {
      for (let i = 0; i < fighters.length; i++) {
        const f = fighters[i], o = fighters[1 - i] || null;
        f.update(dt, inpFn ? inpFn(i) : blankInput(), mode === 'fight' ? o : null, null);
      }
      for (let i = 0; i < fighters.length; i++) fighters[i].computePose(mode === 'fight' ? fighters[1 - i] : null, t, dt);
      t += dt;
    };
    window.sim = (sec, action) => {
      const n = Math.round(sec * 120);
      for (let k = 0; k < n; k++) step(1 / 120, (i) => { const inp = blankInput(); if (action && k === 0 && action[i]) { const a = action[i]; inp.pressed[a.p] = true; inp.body = !!a.body; inp.upper = !!a.upper; inp.power = !!a.power; } if (action && action.block && action.block[i]) inp.block = true; if (action && action.head) { inp.headX = action.head[i][0]; inp.headY = action.head[i][1]; } if (action && action.move) { inp.moveX = action.move[i][0]; inp.moveY = action.move[i][1]; } return inp; });
      if (!q.get('norig')) for (let i = 0; i < chars.length; i++) updateCharacter(chars[i], fighters[i]);
      if (q.get('helper') && !window.helpers) { window.helpers = chars.map(c => { const h = new THREE.SkeletonHelper(c.root); s.add(h); return h; }); }
      r.render(s, cam);
    };
    window.fighters = fighters; window.chars = chars;
    cam.position.set(0, 1.5, 4.6); cam.lookAt(0, 1.1, 0);
    window.sim(0.6);
    window.done = true;
  } catch (e) { window.info = 'ERR ' + e.stack; window.done = true; }
})();
