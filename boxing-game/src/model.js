// Procedural boxer model: sculpted head, skinned torso, muscled limbs, trunks, gloves, boots.
import * as THREE from 'three';
import { clamp, lerp, smooth } from './mathutil.js';

const V = THREE.Vector3;
const tmpM = new THREE.Matrix4();
const tv1 = new V(), tv2 = new V(), tv3 = new V(), tv4 = new V();
const tq = new THREE.Quaternion();

const g1 = (v, c, w) => Math.exp(-((v - c) * (v - c)) / (2 * w * w));

function interpKeys(keys, u) {
  if (u <= keys[0][0]) return keys[0].slice(1);
  for (let i = 1; i < keys.length; i++) {
    if (u <= keys[i][0]) {
      const a = keys[i - 1], b = keys[i];
      const t = smooth((u - a[0]) / (b[0] - a[0]));
      return a.slice(1).map((v, k) => lerp(v, b[k + 1], t));
    }
  }
  return keys[keys.length - 1].slice(1);
}

// Tube along +Y from 0..len. prof(t) -> [rx, rz, ox, oz]
export function tubeGeometry(len, prof, radial = 18, rings = 14, caps = true) {
  const pos = [], idx = [];
  for (let j = 0; j <= rings; j++) {
    const t = j / rings;
    const [rx, rz, ox = 0, oz = 0] = prof(t);
    for (let i = 0; i < radial; i++) {
      const th = (i / radial) * Math.PI * 2;
      pos.push(ox + Math.sin(th) * rx, t * len, oz + Math.cos(th) * rz);
    }
  }
  for (let j = 0; j < rings; j++) {
    for (let i = 0; i < radial; i++) {
      const a = j * radial + i, b = j * radial + (i + 1) % radial;
      const c = a + radial, d = b + radial;
      idx.push(a, c, b, b, c, d);
    }
  }
  if (caps) {
    const p0 = prof(0), p1 = prof(1);
    const bi = pos.length / 3; pos.push(p0[2] || 0, -Math.min(p0[0], p0[1]) * 0.45, p0[3] || 0);
    const ti = pos.length / 3; pos.push(p1[2] || 0, len + Math.min(p1[0], p1[1]) * 0.45, p1[3] || 0);
    for (let i = 0; i < radial; i++) {
      idx.push(bi, i, (i + 1) % radial);
      const top = rings * radial;
      idx.push(ti, top + (i + 1) % radial, top + i);
    }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setIndex(idx);
  g.computeVertexNormals();
  return g;
}

function ellipsoid(rx, ry, rz, ws = 20, hs = 14) {
  const g = new THREE.SphereGeometry(1, ws, hs);
  g.scale(rx, ry, rz);
  return g;
}

// ------------------------------------------------------------------ head
function headShape(d, out) {
  let { x, y, z } = d;
  let px = x * 0.84, py = y * 1.07, pz = z * 0.97;
  if (y < 0) {
    const k = smooth(-y / 0.95);
    px *= 1 - 0.27 * k * (0.55 + 0.45 * Math.max(0, z));
    pz *= 1 - 0.12 * k * Math.max(0, -z);
  }
  if (z < 0 && y > -0.45) pz *= 1.07;
  if (z > 0) pz *= 1 - 0.07 * z * z * (1 - Math.abs(y));
  // neck side under the jaw
  if (y < -0.55 && z < 0.4) { py *= 0.97; }
  return out.set(px, py, pz);
}

function faceOffset(d) {
  const { x, y, z } = d;
  const f = Math.max(0, z);
  const ax = Math.abs(x);
  let o = 0;
  o += 0.045 * g1(y, 0.27, 0.07) * g1(x, 0, 0.42) * f * f;            // brow ridge
  o -= 0.05 * g1(ax, 0.32, 0.12) * g1(y, 0.12, 0.075) * f;            // eye sockets
  o += 0.065 * g1(x, 0, 0.065) * Math.pow(f, 4) * (g1(y, -0.07, 0.11)); // nose
  o += 0.02 * g1(x, 0, 0.07) * Math.pow(f, 4) * g1(y, 0.1, 0.07);      // bridge
  o += 0.028 * g1(ax, 0.085, 0.045) * g1(y, -0.16, 0.04) * Math.pow(f, 3); // nostril wings
  o += 0.03 * g1(ax, 0.5, 0.13) * g1(y, -0.02, 0.1) * f;               // cheekbones
  o += 0.022 * g1(y, -0.3, 0.032) * g1(x, 0, 0.2) * f;                 // upper lip
  o += 0.026 * g1(y, -0.4, 0.035) * g1(x, 0, 0.18) * f;                // lower lip
  o -= 0.016 * g1(y, -0.35, 0.013) * g1(x, 0, 0.2) * f;                // mouth line
  o += 0.04 * g1(y, -0.64, 0.1) * g1(x, 0, 0.17) * f;                  // chin
  o += 0.015 * g1(ax, 0.55, 0.1) * g1(y, -0.55, 0.12);                 // jaw angle
  return o;
}

function hexColor(h) { return new THREE.Color(h); }

function buildHead(look, R, quality) {
  const ws = quality === 'low' ? 32 : 56, hs = quality === 'low' ? 24 : 44;
  const g = new THREE.SphereGeometry(1, ws, hs);
  const pos = g.attributes.position;
  const n = pos.count;
  const dirs = new Float32Array(n * 3);
  const d = new V(), p = new V();
  for (let i = 0; i < n; i++) {
    d.fromBufferAttribute(pos, i).normalize();
    dirs[i * 3] = d.x; dirs[i * 3 + 1] = d.y; dirs[i * 3 + 2] = d.z;
    headShape(d, p);
    const o = faceOffset(d);
    p.addScaledVector(d, o);
    pos.setXYZ(i, p.x * R, p.y * R, p.z * R);
  }
  g.computeVertexNormals();
  g.userData.dirs = dirs;
  // colors
  const col = new Float32Array(n * 3);
  g.setAttribute('color', new THREE.BufferAttribute(col, 3));
  return g;
}

function scalpMask(x, y, z) {
  const edge = z > 0 ? 0.46 - 0.36 * (1 - z) : 0.1 + 0.52 * z;
  let m = smooth((y - edge + 0.04) / 0.1);
  // around the ears
  if (Math.abs(x) > 0.8 && y < 0.25 && y > -0.3 && z > -0.5) m *= smooth((Math.abs(y - 0.25)) / 0.1) < 1 ? 0.0 + smooth((y - 0.15) / 0.1) : 1;
  return clamp(m, 0, 1);
}

function beardMask(style, x, y, z) {
  const ax = Math.abs(x);
  const lips = g1(y, -0.35, 0.07) * g1(x, 0, 0.17) > 0.35 && z > 0.6;
  const mous = (y > -0.31 && y < -0.2 && ax < 0.27 && z > 0.55) ? 1 : 0;
  if (style === 'moustache') return lips ? 0 : mous * smooth((0.27 - ax) / 0.05);
  if (style === 'goatee') {
    if (lips) return 0;
    const chin = (y < -0.44 && ax < 0.26 && z > 0.3) ? smooth((0.26 - ax) / 0.06) * smooth((-0.44 - y) / 0.05) : 0;
    return Math.max(mous, chin);
  }
  if (style === 'full' || style === 'stubble') {
    if (lips) return 0;
    if (z < -0.2) return 0;
    let m = smooth((-0.05 - y) / 0.12);                 // lower face
    m *= smooth((z + 0.2) / 0.25);                       // not the back
    // keep cheeks clear above the cheek line
    const cheekLine = -0.12 - 0.12 * Math.max(0, z);
    m *= smooth((cheekLine - y + 0.06) / 0.12);
    m = Math.max(m, mous);
    // under chin onto the neck
    if (y < -0.75) m *= smooth((z + 0.4) / 0.3);
    return clamp(m, 0, 1);
  }
  return 0;
}

function buildShell(headGeo, maskFn, thickFn, R) {
  const g = headGeo.clone();
  g.deleteAttribute('color');
  const pos = g.attributes.position, nor = g.attributes.normal;
  const dirs = headGeo.userData.dirs;
  const n = pos.count;
  const mask = new Float32Array(n);
  for (let i = 0; i < n; i++) {
    const x = dirs[i * 3], y = dirs[i * 3 + 1], z = dirs[i * 3 + 2];
    const m = maskFn(x, y, z);
    mask[i] = m;
    const t = thickFn(x, y, z, m) * R + 0.0012;
    pos.setXYZ(i, pos.getX(i) + nor.getX(i) * t, pos.getY(i) + nor.getY(i) * t, pos.getZ(i) + nor.getZ(i) * t);
  }
  const idx = g.index.array;
  const keep = [];
  for (let i = 0; i < idx.length; i += 3) {
    const a = idx[i], b = idx[i + 1], c = idx[i + 2];
    if (mask[a] > 0.25 || mask[b] > 0.25 || mask[c] > 0.25) keep.push(a, b, c);
  }
  g.setIndex(keep);
  g.computeVertexNormals();
  return g;
}

function hairStyle(look) {
  const s = look.hair;
  if (s === 'bald' || s === 'buzz') return null;
  return {
    short: { mask: (x, y, z) => scalpMask(x, y, z), thick: (x, y, z, m) => m * (0.03 + 0.05 * Math.max(0, y)) },
    fade: { mask: (x, y, z) => scalpMask(x, y, z) * smooth((y - 0.32 + 0.15 * Math.max(0, -z)) / 0.12), thick: (x, y, z, m) => m * (0.05 + 0.06 * Math.max(0, y)) },
    curly: { mask: (x, y, z) => scalpMask(x, y, z), thick: (x, y, z, m) => m * (0.08 + 0.06 * Math.max(0, y) + 0.03 * Math.sin(x * 37) * Math.sin(y * 41) * Math.sin(z * 29)) },
    mohawk: { mask: (x, y, z) => scalpMask(x, y, z) * smooth((0.2 - Math.abs(x)) / 0.06), thick: (x, y, z, m) => m * (0.1 + 0.2 * Math.max(0, y) * (0.85 + 0.15 * Math.sin(z * 30))) },
  }[s] || null;
}

// ------------------------------------------------------------------ torso
function buildTorso(dim, look, quality, opts = {}) {
  const s = dim.s, W = dim.W, musc = look.muscle ?? 0.6, belly = look.belly || 0;
  const ybot = -0.15 * s, ytop = dim.spine + dim.neckBase;
  const R = quality === 'low' ? 24 : 40, N = quality === 'low' ? 20 : 36;
  // u: width a, depth b  (meters for W=1)
  const keys = [
    [0.0, 0.165, 0.118],
    [0.16, 0.158, 0.112],
    [0.34, 0.142, 0.106],
    [0.52, 0.152, 0.112],
    [0.68, 0.178, 0.124],
    [0.8, 0.188, 0.13],
    [0.89, 0.176, 0.11],
    [0.95, 0.12, 0.085],
    [1.0, 0.062, 0.06],
  ];
  const pos = [], weights = [], idx = [];
  for (let j = 0; j <= N; j++) {
    const u = j / N;
    const y = lerp(ybot, ytop, u);
    let [a, b] = interpKeys(keys, u);
    a *= W; b *= W;
    b += belly * 0.055 * g1(u, 0.36, 0.12);
    a += belly * 0.02 * g1(u, 0.36, 0.14);
    const w = smooth((y - 0.08 * s) / (dim.spine * 0.75));
    for (let i = 0; i < R; i++) {
      const th = (i / R) * Math.PI * 2;
      const sn = Math.sin(th), c = Math.cos(th);
      let x = a * Math.sign(sn) * Math.pow(Math.abs(sn), 0.88);
      let z = b * Math.sign(c) * Math.pow(Math.abs(c), 0.88);
      const front = Math.max(0, c), back = Math.max(0, -c);
      const ax = Math.abs(x);
      // pecs
      z += front * musc * 0.024 * W * g1(u, 0.79, 0.055) * g1(ax, 0.075 * W, 0.045);
      z -= front * musc * 0.006 * g1(u, 0.735, 0.012) * g1(ax, 0.07, 0.05); // lower pec line
      // abs
      if (u > 0.36 && u < 0.7 && ax < 0.07) {
        const rows = 0.5 + 0.5 * Math.cos(((u - 0.37) / 0.085) * Math.PI * 2);
        z += front * musc * (1 - belly) * 0.006 * rows * Math.cos((ax / 0.07) * Math.PI / 2);
        z -= front * musc * 0.004 * g1(x, 0, 0.005);
      }
      // obliques / serratus
      z += front * musc * 0.004 * g1(ax, 0.11 * W, 0.02) * g1(u, 0.6, 0.06);
      // back: spine groove + shoulder blades
      z -= back * 0.008 * g1(x, 0, 0.018) * g1(u, 0.6, 0.25);
      z -= back * musc * 0.01 * g1(ax, 0.08 * W, 0.04) * g1(u, 0.82, 0.05) * -1;
      // traps slope toward neck
      if (u > 0.88) { const k = smooth((u - 0.88) / 0.12); x *= 1 - 0.0 * k; }
      pos.push(x, y, z);
      weights.push(w);
    }
  }
  for (let j = 0; j < N; j++) for (let i = 0; i < R; i++) {
    const a = j * R + i, b = j * R + (i + 1) % R, c = a + R, d = b + R;
    idx.push(a, c, b, b, c, d);
  }
  const bi = pos.length / 3; pos.push(0, ybot - 0.02, 0); weights.push(0);
  const ti = pos.length / 3; pos.push(0, ytop + 0.01, 0); weights.push(1);
  for (let i = 0; i < R; i++) { idx.push(bi, i, (i + 1) % R); idx.push(ti, N * R + (i + 1) % R, N * R + i); }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setIndex(idx);
  g.computeVertexNormals();
  g.userData.rest = Float32Array.from(pos);
  g.userData.restN = Float32Array.from(g.attributes.normal.array);
  g.userData.weights = Float32Array.from(weights);
  g.userData.spine = dim.spine;
  return g;
}

function buildTrunks(dim, look, opts) {
  const s = dim.s, W = dim.W;
  const top = opts.referee ? 0.13 * s : 0.11 * s;
  const bot = opts.referee ? -0.2 * s : -0.36 * s;
  const len = top - bot;
  const R = 36, N = 16;
  const belly = look.belly || 0;
  const g = tubeGeometry(len, (t) => {
    const u = 1 - t; // 0 at top
    const a = (0.168 + 0.045 * smooth(u * 1.4) + belly * 0.02) * W;
    const b = (0.124 + 0.03 * smooth(u * 1.4) + belly * 0.045 * (1 - u)) * W;
    return [a, b, 0, 0.004];
  }, R, N, false);
  g.translate(0, bot, 0);
  // vertex colors: waistband + side stripe
  const main = hexColor(look.trunks), trim = hexColor(look.trim);
  const pos = g.attributes.position;
  const col = new Float32Array(pos.count * 3);
  for (let i = 0; i < pos.count; i++) {
    const y = pos.getY(i), x = pos.getX(i), z = pos.getZ(i);
    const th = Math.atan2(x, z);
    let c = main;
    if (y > top - 0.065 * s) c = trim;
    else if (!opts.referee && Math.abs(Math.abs(th) - Math.PI / 2) < 0.12) c = trim;
    else if (!opts.referee && y < bot + 0.025) c = trim;
    col[i * 3] = c.r; col[i * 3 + 1] = c.g; col[i * 3 + 2] = c.b;
  }
  g.setAttribute('color', new THREE.BufferAttribute(col, 3));
  return g;
}

export function buildGlove(color, quality, thumbSign = 1) {
  const grp = new THREE.Group();
  const seg = quality === 'low' ? 14 : 24;
  const main = new THREE.MeshPhysicalMaterial({ color, roughness: 0.32, clearcoat: 0.9, clearcoatRoughness: 0.25, metalness: 0.0 });
  const white = new THREE.MeshStandardMaterial({ color: 0xf4f4f4, roughness: 0.5 });
  // fist: rounded box made from a displaced sphere
  const g = new THREE.SphereGeometry(1, seg, Math.round(seg * 0.75));
  const p = g.attributes.position;
  for (let i = 0; i < p.count; i++) {
    let x = p.getX(i), y = p.getY(i), z = p.getZ(i);
    // squarer shape
    const k = 0.82;
    x = Math.sign(x) * Math.pow(Math.abs(x), k); y = Math.sign(y) * Math.pow(Math.abs(y), k); z = Math.sign(z) * Math.pow(Math.abs(z), k);
    x *= 0.074; y *= 0.088; z *= 0.064;
    // knuckle side fuller, palm side flatter
    if (z < 0) z *= 0.82;
    y += 0.02;
    p.setXYZ(i, x, y, z);
  }
  g.computeVertexNormals();
  const fist = new THREE.Mesh(g, main);
  grp.add(fist);
  // thumb
  const th = new THREE.Mesh(new THREE.CapsuleGeometry(0.024, 0.05, 6, 10), main);
  th.position.set(0.055 * thumbSign, 0.0, 0.035); th.rotation.z = 0.35 * thumbSign; th.rotation.x = -0.25;
  grp.add(th);
  // cuff
  const cuff = new THREE.Mesh(new THREE.CylinderGeometry(0.057, 0.052, 0.12, 18, 1, true), main);
  cuff.position.y = -0.1;
  grp.add(cuff);
  const band = new THREE.Mesh(new THREE.CylinderGeometry(0.0585, 0.0585, 0.03, 18, 1, true), white);
  band.position.y = -0.085;
  grp.add(band);
  grp.userData.mat = main;
  grp.traverse((o) => { if (o.isMesh) { o.castShadow = true; } });
  return grp;
}

function buildFoot(dim, color) {
  const s = dim.s;
  const g = new THREE.SphereGeometry(1, 18, 12);
  const p = g.attributes.position;
  for (let i = 0; i < p.count; i++) {
    let x = p.getX(i), y = p.getY(i), z = p.getZ(i);
    x *= 0.048 * s; y *= 0.042 * s; z *= 0.13 * s;
    if (y < -0.02 * s) y = -0.02 * s - (y + 0.02 * s) * 0.15; // flat sole
    z += 0.05 * s;
    if (z > 0.09 * s) y *= 0.8;
    p.setXYZ(i, x, y, z);
  }
  g.computeVertexNormals();
  const m = new THREE.Mesh(g, new THREE.MeshStandardMaterial({ color, roughness: 0.6 }));
  m.castShadow = true;
  return m;
}

// ------------------------------------------------------------------ model
export class FighterModel {
  constructor(fighter, quality = 'high', opts = {}) {
    this.f = fighter;
    const look = fighter.def.look;
    this.look = look;
    const dim = fighter.dim;
    const s = dim.s, W = dim.W;
    const referee = look.outfit === 'referee';
    this.referee = referee;
    this.group = new THREE.Group();
    const radial = quality === 'low' ? 12 : 20;
    const rings = quality === 'low' ? 8 : 14;

    // materials
    const skinCol = hexColor(look.skin);
    this.skinMat = new THREE.MeshPhysicalMaterial({ color: skinCol, roughness: 0.55, clearcoat: 0.15, clearcoatRoughness: 0.45, sheen: 0.3, sheenColor: new THREE.Color(0xffd8c0), sheenRoughness: 0.6 });
    this.headMat = new THREE.MeshPhysicalMaterial({ color: 0xffffff, vertexColors: true, roughness: 0.5, clearcoat: 0.15, clearcoatRoughness: 0.4, sheen: 0.3, sheenColor: new THREE.Color(0xffd8c0), sheenRoughness: 0.6 });
    this.hairMat = new THREE.MeshStandardMaterial({ color: hexColor(look.hairColor), roughness: 0.92, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
    this.beardMat = new THREE.MeshStandardMaterial({ color: hexColor(look.beardColor), roughness: 0.95, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
    this.trunksMat = new THREE.MeshPhysicalMaterial({ color: 0xffffff, vertexColors: true, roughness: referee ? 0.8 : 0.38, sheen: referee ? 0 : 1, sheenColor: new THREE.Color(0xffffff), sheenRoughness: 0.35, side: THREE.DoubleSide });
    const shirtMat = referee ? new THREE.MeshStandardMaterial({ color: hexColor(look.shirt), roughness: 0.85 }) : null;
    const pantsMat = referee ? new THREE.MeshStandardMaterial({ color: 0x151515, roughness: 0.8 }) : null;
    this.bootMat = new THREE.MeshStandardMaterial({ color: hexColor(look.boots), roughness: referee ? 0.35 : 0.55 });
    const sockMat = new THREE.MeshStandardMaterial({ color: hexColor(look.socks), roughness: 0.9 });

    const add = (geo, mat, shadow = true) => {
      const m = new THREE.Mesh(geo, mat);
      m.castShadow = shadow; m.receiveShadow = false;
      m.matrixAutoUpdate = true;
      this.group.add(m);
      return m;
    };

    // torso (CPU skinned)
    this.torsoGeo = buildTorso(dim, look, quality, { referee });
    this.torso = add(this.torsoGeo, referee ? shirtMat : this.skinMat);
    this.torso.frustumCulled = false;
    this.trunks = add(buildTrunks(dim, look, { referee }), this.trunksMat);
    if (referee) {
      // collar + bow tie
      this.bow = add(new THREE.BoxGeometry(0.07, 0.025, 0.02), new THREE.MeshStandardMaterial({ color: 0x0a0a0a, roughness: 0.6 }));
    }

    // neck
    const neckLen = 0.16 * s;
    this.neckLen = neckLen;
    this.neck = add(tubeGeometry(neckLen, (t) => [lerp(0.066, 0.055, t) * W, lerp(0.062, 0.052, t) * W, 0, lerp(-0.004, 0.006, t)], radial, 6), this.skinMat);

    // head
    const R = dim.headR / 1.07;
    this.headR = R;
    this.headGeo = buildHead(look, R, quality);
    this.head = add(this.headGeo, this.headMat);
    this.paintHead(0, 0);
    const hs = hairStyle(look);
    if (hs) this.head.add(new THREE.Mesh(buildShell(this.headGeo, hs.mask, hs.thick, R), this.hairMat));
    if (look.beard === 'full' || look.beard === 'goatee' || look.beard === 'moustache') {
      const thick = look.beard === 'full' ? 0.045 : 0.03;
      this.head.add(new THREE.Mesh(buildShell(this.headGeo, (x, y, z) => beardMask(look.beard, x, y, z), (x, y, z, m) => m * thick, R), this.beardMat));
    }
    // ears
    const earGeo = ellipsoid(0.016, 0.032, 0.022, 12, 10);
    for (const sx of [1, -1]) {
      const ear = new THREE.Mesh(earGeo, this.headMat.clone());
      ear.material.vertexColors = false; ear.material.color = skinCol.clone().multiplyScalar(0.95);
      ear.position.set(sx * R * 0.83, -0.01 * R, -0.08 * R);
      ear.rotation.y = sx * 0.3;
      ear.castShadow = true;
      this.head.add(ear);
    }
    // eyes
    const eyeWhite = new THREE.MeshStandardMaterial({ color: 0xeee8e0, roughness: 0.2 });
    const irisMat = new THREE.MeshStandardMaterial({ color: hexColor(look.eye), roughness: 0.15 });
    const pupilMat = new THREE.MeshStandardMaterial({ color: 0x050505, roughness: 0.1 });
    this.eyes = [];
    for (const sx of [1, -1]) {
      const d = new V(sx * 0.32, 0.12, 0.94).normalize();
      const p = headShape(d, new V()).multiplyScalar(R);
      p.z -= 0.012 * R / 0.1 * 0.1; p.multiplyScalar(0.9);
      const eye = new THREE.Mesh(new THREE.SphereGeometry(0.0125, 14, 10), eyeWhite);
      eye.position.copy(p).add(new V(0, 0, -0.004));
      const iris = new THREE.Mesh(new THREE.SphereGeometry(0.0062, 10, 8), irisMat);
      iris.position.set(0, 0, 0.0095);
      const pupil = new THREE.Mesh(new THREE.SphereGeometry(0.003, 8, 6), pupilMat);
      pupil.position.set(0, 0, 0.0128);
      eye.add(iris); eye.add(pupil);
      this.head.add(eye);
      this.eyes.push(eye);
      // brow
      const brow = new THREE.Mesh(new THREE.CapsuleGeometry(0.004, 0.026, 4, 6), this.hairMat);
      const bd = new V(sx * 0.3, 0.27, 0.92).normalize();
      const bp = headShape(bd, new V()).multiplyScalar(R);
      bp.addScaledVector(bd, 0.045 * R * 0.6);
      brow.position.copy(bp);
      brow.rotation.z = Math.PI / 2 + sx * 0.12;
      brow.rotation.y = sx * 0.25;
      this.head.add(brow);
    }

    // arms
    const armMat = this.skinMat;
    const upperGeo = tubeGeometry(dim.upper, (t) => {
      const r = lerp(0.056, 0.043, smooth(t)) * W;
      const bi = (look.muscle ?? 0.6) * 0.012 * W * g1(t, 0.45, 0.2);
      return [r, r + bi * 0.6, 0, bi];
    }, radial, rings);
    const foreGeo = tubeGeometry(dim.fore - 0.06, (t) => {
      const r = (lerp(0.043, 0.034, smooth(t)) + 0.007 * g1(t, 0.22, 0.15)) * W;
      return [r * 1.05, r * 0.92, 0, 0];
    }, radial, rings);
    this.upper = [add(upperGeo, referee ? shirtMat : armMat), add(upperGeo, referee ? shirtMat : armMat)];
    this.fore = [add(foreGeo, armMat), add(foreGeo, armMat)];
    const delt = ellipsoid(0.068 * W, 0.085 * s, 0.066 * W, 18, 14);
    this.delt = [add(delt, referee ? shirtMat : armMat), add(delt, referee ? shirtMat : armMat)];
    const elbowG = new THREE.SphereGeometry(0.043 * W, 12, 10);
    this.elbowJ = [add(elbowG, armMat), add(elbowG, armMat)];
    if (referee) {
      const hand = ellipsoid(0.035, 0.05, 0.028, 12, 10);
      this.gloves = [add(hand, this.skinMat), add(hand, this.skinMat)];
    } else {
      this.gloves = [buildGlove(hexColor(look.gloves), quality, 1), buildGlove(hexColor(look.gloves), quality, -1)];
      for (const gl of this.gloves) this.group.add(gl);
    }

    // legs
    const legMat = referee ? pantsMat : this.skinMat;
    const thighGeo = tubeGeometry(dim.thigh, (t) => {
      const r = lerp(0.088, 0.054, smooth(t)) * W;
      const q = (look.muscle ?? 0.6) * 0.012 * g1(t, 0.55, 0.2) * W;
      return [r, r + q * 0.5, 0, q];
    }, radial, rings);
    const shinGeo = tubeGeometry(dim.shin, (t) => {
      const r = (lerp(0.05, 0.031, smooth(t)) + 0.01 * g1(t, 0.25, 0.14)) * W;
      return [r * 0.95, r, 0, -0.008 * g1(t, 0.25, 0.15)];
    }, radial, rings);
    this.thigh = [add(thighGeo, legMat), add(thighGeo, legMat)];
    this.shin = [add(shinGeo, legMat), add(shinGeo, legMat)];
    const kneeG = new THREE.SphereGeometry(0.052 * W, 12, 10);
    this.kneeJ = [add(kneeG, legMat), add(kneeG, legMat)];
    // boots
    const bootLen = referee ? 0.06 * s : 0.19 * s;
    const bootGeo = tubeGeometry(bootLen, (t) => [lerp(0.05, 0.047, t) * W, lerp(0.055, 0.05, t) * W, 0, 0.004], radial, 4, false);
    this.bootShaft = [add(bootGeo, this.bootMat), add(bootGeo, this.bootMat)];
    this.bootLen = bootLen;
    if (!referee) {
      const sockGeo = tubeGeometry(0.03 * s, () => [0.05 * W, 0.054 * W, 0, 0.003], radial, 2, false);
      this.socks = [add(sockGeo, sockMat), add(sockGeo, sockMat)];
    }
    this.feet = [buildFoot(dim, look.boots), buildFoot(dim, look.boots)];
    for (const f of this.feet) { f.material = this.bootMat; this.group.add(f); }

    this.lastDamage = -1;
    this.lastCut = -1;
  }

  paintHead(damage, cut) {
    const look = this.look;
    const geo = this.headGeo;
    const dirs = geo.userData.dirs;
    const col = geo.attributes.color;
    const skin = hexColor(look.skin);
    const lipC = skin.clone().lerp(new THREE.Color(0x8a3a3a), 0.35).multiplyScalar(0.85);
    const hairC = hexColor(look.hairColor);
    const beardC = hexColor(look.beardColor);
    const bruise = new THREE.Color(0x6a2a4a);
    const red = new THREE.Color(0xb02020);
    const blood = new THREE.Color(0x7a0808);
    const c = new THREE.Color();
    for (let i = 0; i < col.count; i++) {
      const x = dirs[i * 3], y = dirs[i * 3 + 1], z = dirs[i * 3 + 2];
      const ax = Math.abs(x);
      c.copy(skin);
      const f = Math.max(0, z);
      // subtle skin variation: redder cheeks, nose
      c.lerp(new THREE.Color(0xc05050), 0.06 * g1(ax, 0.45, 0.15) * g1(y, -0.1, 0.12) * f);
      c.lerp(new THREE.Color(0xc06060), 0.05 * g1(x, 0, 0.07) * g1(y, -0.08, 0.1) * f);
      // eye sockets slightly darker
      c.multiplyScalar(1 - 0.12 * g1(ax, 0.32, 0.12) * g1(y, 0.12, 0.07) * f);
      // lips
      const lip = Math.max(g1(y, -0.3, 0.03), g1(y, -0.4, 0.035)) * g1(x, 0, 0.16) * Math.pow(f, 2);
      c.lerp(lipC, clamp(lip * 1.4, 0, 0.85));
      // buzz cut / fade sides
      const scalp = scalpMask(x, y, z);
      if (look.hair === 'buzz' || look.hair === 'fade' || look.hair === 'mohawk') c.lerp(hairC, scalp * (look.hair === 'buzz' ? 0.72 : 0.55));
      else if (look.hair !== 'bald') c.lerp(hairC, scalp * 0.8);
      if (look.beard === 'stubble') c.lerp(beardC, beardMask('stubble', x, y, z) * 0.42);
      else if (look.beard !== 'none') c.lerp(beardC, beardMask(look.beard, x, y, z) * 0.6);
      // damage: swelling around eyes/cheekbones
      if (damage > 0) {
        const sw = (g1(ax, 0.38, 0.13) * g1(y, 0.08, 0.12) + 0.6 * g1(ax, 0.5, 0.15) * g1(y, -0.05, 0.12)) * f;
        c.lerp(red, clamp(damage * 0.55 * sw, 0, 0.5));
        c.lerp(bruise, clamp((damage - 0.4) * 0.8 * g1(ax, 0.33, 0.09) * g1(y, 0.04, 0.06) * f, 0, 0.55));
      }
      if (cut > 0.2) {
        // cut over the left eyebrow with a trickle of blood
        const cx = 0.34;
        const k = g1(x, cx, 0.07) * g1(y, 0.3, 0.035) * f + g1(x, cx + 0.02, 0.03) * smooth((0.3 - y) / 0.05) * smooth((y + 0.1) / 0.1) * f * clamp(cut - 0.3, 0, 1);
        c.lerp(blood, clamp(k * cut * 1.2, 0, 0.9));
      }
      col.setXYZ(i, c.r, c.g, c.b);
    }
    col.needsUpdate = true;
  }

  // ---------------------------------------------------------------- per frame
  update(dt) {
    const f = this.f, P = f.pose, dim = f.dim;
    const fwd = f.forward(tv4);

    // torso skinning between pelvis and chest frames
    const g = this.torsoGeo, ud = g.userData;
    const rest = ud.rest, restN = ud.restN, w = ud.weights;
    const pos = g.attributes.position.array, nor = g.attributes.normal.array;
    const qP = P.qPelvis, qC = P.qChest;
    const spine = ud.spine;
    const v = tv1, a = tv2, b = tv3;
    const qMid = tq;
    for (let i = 0, n = w.length; i < n; i++) {
      const k = w[i], o = i * 3;
      v.set(rest[o], rest[o + 1], rest[o + 2]);
      if (k <= 0.001) {
        a.copy(v).applyQuaternion(qP).add(P.pelvis);
        pos[o] = a.x; pos[o + 1] = a.y; pos[o + 2] = a.z;
        v.set(restN[o], restN[o + 1], restN[o + 2]).applyQuaternion(qP);
      } else if (k >= 0.999) {
        v.y -= spine;
        a.copy(v).applyQuaternion(qC).add(P.chest);
        pos[o] = a.x; pos[o + 1] = a.y; pos[o + 2] = a.z;
        v.set(restN[o], restN[o + 1], restN[o + 2]).applyQuaternion(qC);
      } else {
        a.copy(v).applyQuaternion(qP).add(P.pelvis);
        v.y -= spine;
        b.copy(v).applyQuaternion(qC).add(P.chest);
        a.lerp(b, k);
        pos[o] = a.x; pos[o + 1] = a.y; pos[o + 2] = a.z;
        qMid.copy(qP).slerp(qC, k);
        v.set(restN[o], restN[o + 1], restN[o + 2]).applyQuaternion(qMid);
      }
      nor[o] = v.x; nor[o + 1] = v.y; nor[o + 2] = v.z;
    }
    g.attributes.position.needsUpdate = true;
    g.attributes.normal.needsUpdate = true;
    g.computeBoundingSphere();

    // trunks follow the pelvis
    this.trunks.position.copy(P.pelvis);
    this.trunks.quaternion.copy(P.qPelvis);

    // neck: from neck base to under the head
    const headBottom = tv1.copy(P.head).add(tv2.set(0, -0.075, -0.02).applyQuaternion(P.qHead));
    const neckStart = tv3.copy(P.neck).add(tv2.set(0, -0.06, 0).applyQuaternion(P.qChest));
    placeSegment(this.neck, neckStart, headBottom, fwd);
    this.head.position.copy(P.head);
    this.head.quaternion.copy(P.qHead);
    if (this.bow) {
      this.bow.position.copy(P.neck).add(tv2.set(0, -0.02, 0.07).applyQuaternion(P.qChest));
      this.bow.quaternion.copy(P.qChest);
    }

    for (let i = 0; i < 2; i++) {
      // arms
      const S = P.shoulder[i], E = P.elbow[i], T = P.glove[i];
      placeSegment(this.upper[i], S, E, tv1.subVectors(T, E));
      const foreEnd = tv2.subVectors(T, E);
      const fl = foreEnd.length();
      foreEnd.multiplyScalar(Math.max(0, fl - 0.06) / Math.max(fl, 1e-5)).add(E);
      placeSegment(this.fore[i], E, foreEnd, tv3.subVectors(S, E));
      this.elbowJ[i].position.copy(E);
      // deltoid sits on the shoulder, oriented along the upper arm
      const armDir = tv1.subVectors(E, S).normalize();
      this.delt[i].position.copy(S).addScaledVector(armDir, 0.035);
      orientY(this.delt[i], armDir, fwd);
      // glove
      const gl = this.gloves[i];
      gl.position.copy(T);
      const fd = tv2.subVectors(T, E).normalize();
      orientY(gl, fd, tv3.set(0, 1, 0), i === 0 ? 1 : -1);

      // legs
      const H = P.hip[i], K = P.knee[i], A = P.ankle[i];
      placeSegment(this.thigh[i], H, K, fwd);
      placeSegment(this.shin[i], K, A, fwd);
      this.kneeJ[i].position.copy(K);
      const sd = tv1.subVectors(K, A).normalize();
      const bootTop = tv2.copy(A).addScaledVector(sd, this.bootLen);
      placeSegment(this.bootShaft[i], tv3.copy(A).addScaledVector(sd, -0.02), bootTop, fwd);
      if (this.socks) placeSegment(this.socks[i], tv3.copy(bootTop).addScaledVector(sd, -0.012), tv1.copy(bootTop).addScaledVector(sd, 0.02), fwd);
      const ft = this.feet[i];
      ft.position.copy(A).setY(Math.max(0.035 * dim.s, A.y - 0.04 * dim.s));
      ft.rotation.set(0, P.footYaw[i], 0);
      if (f.fall > 0.6 && f.fallType === 'back') ft.rotation.x = -0.4 * (f.fall - 0.6) / 0.4;
    }

    // materials: sweat sheen, damage
    const sweat = 0.15 + f.sweat * 0.7;
    this.skinMat.clearcoat = sweat; this.headMat.clearcoat = sweat;
    this.skinMat.clearcoatRoughness = 0.45 - f.sweat * 0.25;
    this.headMat.clearcoatRoughness = this.skinMat.clearcoatRoughness;
    const dmgQ = Math.round(f.faceDamage * 20), cutQ = Math.round(f.cut * 8);
    if (dmgQ !== this.lastDamage || cutQ !== this.lastCut) {
      this.lastDamage = dmgQ; this.lastCut = cutQ;
      this.paintHead(dmgQ / 20, cutQ / 8);
    }
    // eyes close when knocked out
    const closed = f.state === 'out' || (f.state === 'down' && f.fall > 0.8);
    for (const e of this.eyes) e.scale.y = closed ? 0.15 : 1;
  }

  dispose() {
    this.group.traverse((o) => {
      if (o.geometry) o.geometry.dispose();
      if (o.material) { (Array.isArray(o.material) ? o.material : [o.material]).forEach((m) => m.dispose()); }
    });
  }
}

const _x = new V(), _y = new V(), _z = new V();
function placeSegment(obj, a, b, ref) {
  _y.subVectors(b, a);
  const len = _y.length();
  if (len < 1e-6) return;
  _y.divideScalar(len);
  _z.copy(ref).addScaledVector(_y, -ref.dot(_y));
  if (_z.lengthSq() < 1e-8) { _z.set(0, 0, 1).addScaledVector(_y, -_y.z); if (_z.lengthSq() < 1e-8) _z.set(1, 0, 0); }
  _z.normalize();
  _x.crossVectors(_y, _z);
  tmpM.makeBasis(_x, _y, _z);
  obj.quaternion.setFromRotationMatrix(tmpM);
  obj.position.copy(a);
}

function orientY(obj, dir, ref, mirror = 1) {
  _y.copy(dir);
  _z.copy(ref).addScaledVector(_y, -ref.dot(_y));
  if (_z.lengthSq() < 1e-8) { _z.set(0, 0, 1).addScaledVector(_y, -_y.z); if (_z.lengthSq() < 1e-8) _z.set(1, 0, 0); }
  _z.normalize();
  _x.crossVectors(_y, _z);
  tmpM.makeBasis(_x, _y, _z);
  obj.quaternion.setFromRotationMatrix(tmpM);
}
