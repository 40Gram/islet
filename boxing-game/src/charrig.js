// Drives a real rigged (or auto-rigged) 3D character from the procedural fighter pose.
import * as THREE from 'three';
import { solveTwoBone, clamp } from './mathutil.js';

const V = THREE.Vector3, Q = THREE.Quaternion, M = THREE.Matrix4;
const UP = new V(0, 1, 0), FWD = new V(0, 0, 1);
const tv = [new V(), new V(), new V(), new V(), new V(), new V()];
const tq = [new Q(), new Q(), new Q()];
const tm = new M();

// orthonormal basis quaternion from a primary direction d and a reference r (r is made perpendicular)
function basisQ(out, d, r) {
  const x = tv[0].copy(d).normalize();
  const y = tv[1].copy(r).addScaledVector(x, -r.dot(x));
  if (y.lengthSq() < 1e-8) { y.set(0, 1, 0).addScaledVector(x, -x.y); if (y.lengthSq() < 1e-8) y.set(0, 0, 1); }
  y.normalize();
  const z = tv[2].crossVectors(x, y);
  tm.makeBasis(x, y, z);
  return out.setFromRotationMatrix(tm);
}
function perp(out, v, d) { return out.copy(v).addScaledVector(d, -v.dot(d)); }

// ---------------------------------------------------------------- rig configs
// names are as three.js exposes them (dots stripped)
export const RIG_MAPS = {
  cc: {
    hips: 'Hip_02', spine: ['Waist_033', 'Spine01_034'], chest: 'Spine02_035', neck: ['NeckTwist01_036', 'NeckTwist02_037'], head: 'Head_038',
    L: { clav: 'L_Clavicle_049', upper: ['L_Upperarm_050'], fore: ['L_Forearm_051'], hand: 'L_Hand_055', thigh: ['L_Thigh_04'], calf: ['L_Calf_05'], foot: 'L_Foot_06' },
    R: { clav: 'R_Clavicle_077', upper: ['R_Upperarm_078'], fore: ['R_Forearm_079'], hand: 'R_Hand_083', thigh: ['R_Thigh_018'], calf: ['R_Calf_019'], foot: 'R_Foot_021' },
  },
  rigify: {
    hips: 'DEF-spine_6', spine: ['DEF-spine001_5', 'DEF-spine002_4'], chest: 'DEF-spine003_3', neck: ['DEF-spine004_2', 'DEF-spine005_1'], head: 'DEF-spine006_0',
    L: { clav: 'DEF-shoulderL_120', upper: ['DEF-upper_armL_230', 'DEF-upper_armL001_229'], fore: ['DEF-forearmL_228', 'DEF-forearmL001_227'], hand: 'DEF-handL_226', thigh: ['DEF-thighL_64', 'DEF-thighL001_63'], calf: ['DEF-shinL_62', 'DEF-shinL001_61'], foot: 'DEF-footL_60' },
    R: { clav: 'DEF-shoulderR_244', upper: ['DEF-upper_armR_354', 'DEF-upper_armR001_353'], fore: ['DEF-forearmR_352', 'DEF-forearmR001_351'], hand: 'DEF-handR_350', thigh: ['DEF-thighR_83', 'DEF-thighR001_82'], calf: ['DEF-shinR_81', 'DEF-shinR001_80'], foot: 'DEF-footR_79' },
  },
  auto: {
    hips: 'hips', spine: ['spine'], chest: 'chest', neck: ['neck'], head: 'head',
    L: { clav: 'clavL', upper: ['upperL'], fore: ['foreL'], hand: 'handL', thigh: ['thighL'], calf: ['calfL'], foot: 'footL' },
    R: { clav: 'clavR', upper: ['upperR'], fore: ['foreR'], hand: 'handR', thigh: ['thighR'], calf: ['calfR'], foot: 'footR' },
  },
};

// ---------------------------------------------------------------- auto rig
// joints: model-space positions (after the model is scaled to meters, feet at y=0, facing +z)
export function autoRig(root, J) {
  const bones = {};
  const mk = (name, pos, parent) => {
    const b = new THREE.Bone(); b.name = name;
    const pw = parent ? parent.userData.wpos : new V();
    b.position.copy(pos).sub(pw);
    b.userData.wpos = pos.clone();
    if (parent) parent.add(b);
    bones[name] = b;
    return b;
  };
  const hips = mk('hips', J.pelvis, null);
  const spine = mk('spine', J.spine, hips);
  const chest = mk('chest', J.chest, spine);
  const neck = mk('neck', J.neck, chest);
  mk('head', J.head, neck);
  for (const S of ['L', 'R']) {
    const s = S === 'L' ? 1 : -1;
    const m = (v) => new V(v.x * s, v.y, v.z);
    const clav = mk('clav' + S, m(J.clav), chest);
    const up = mk('upper' + S, m(J.shoulder), clav);
    const fo = mk('fore' + S, m(J.elbow), up);
    mk('hand' + S, m(J.wrist), fo);
    const th = mk('thigh' + S, m(J.hip), hips);
    const ca = mk('calf' + S, m(J.knee), th);
    const ft = mk('foot' + S, m(J.ankle), ca);
    mk('toe' + S, m(J.toe), ft);
  }
  const list = Object.values(bones);
  // segments for weighting: [boneName, a, b, radius]
  const segs = [];
  const seg = (n, a, b, r, group, side = 0) => segs.push({ n, a: a.clone(), b: b.clone(), r, group, side, i: list.indexOf(bones[n]) });
  seg('hips', J.pelvis.clone().add(new V(0, -0.08, 0)), J.spine, 0.16, 'body');
  seg('spine', J.spine, J.chest, 0.15, 'body');
  seg('chest', J.chest, J.neck, 0.16, 'body');
  seg('neck', J.neck, J.head, 0.06, 'body');
  seg('head', J.head, J.head.clone().add(new V(0, 0.16, 0)), 0.1, 'head');
  for (const S of ['L', 'R']) {
    const s = S === 'L' ? 1 : -1;
    const m = (v) => new V(v.x * s, v.y, v.z);
    seg('clav' + S, m(J.clav), m(J.shoulder), 0.06, 'body', s);
    seg('upper' + S, m(J.shoulder), m(J.elbow), 0.055, 'arm', s);
    seg('fore' + S, m(J.elbow), m(J.wrist), 0.045, 'arm', s);
    seg('hand' + S, m(J.wrist), m(J.fist), 0.05, 'hand', s);
    seg('hips', J.pelvis, m(J.hip), 0.12, 'body', s);
    seg('thigh' + S, m(J.hip), m(J.knee), 0.08, 'leg', s);
    seg('calf' + S, m(J.knee), m(J.ankle), 0.05, 'leg', s);
    seg('foot' + S, m(J.ankle), m(J.toe), 0.04, 'leg', s);
  }
  const skeleton = new THREE.Skeleton(list);
  // weights
  const meshes = [];
  root.traverse((o) => { if (o.isMesh && !o.isSkinnedMesh) meshes.push(o); });
  root.updateMatrixWorld(true);
  const p = new V(), ab = new V(), ap = new V(), c = new V();
  const fistR = J.gloveR || 0.0;
  // Find the air gap between arm and torso per height band (A-pose models): vertices beyond the
  // gap belong to the arm, the rest to the body. Bands without a gap (shoulder/armpit) blend.
  const BAND = 0.02;
  const yLo = J.hip.y - 0.1, yHi = J.shoulder.y - 0.06;
  const nb = Math.max(1, Math.ceil((yHi - yLo) / BAND));
  const bandX = [[], []].map(() => Array.from({ length: nb }, () => []));
  for (const mesh of meshes) {
    const pa = mesh.geometry.attributes.position;
    const pp = new V();
    for (let i = 0; i < pa.count; i += 1) {
      pp.fromBufferAttribute(pa, i).applyMatrix4(mesh.matrixWorld);
      if (pp.y < yLo || pp.y >= yHi) continue;
      const b = Math.floor((pp.y - yLo) / BAND);
      bandX[pp.x > 0 ? 0 : 1][b].push(Math.abs(pp.x));
    }
  }
  const split = [[], []];
  for (let sd = 0; sd < 2; sd++) for (let b = 0; b < nb; b++) {
    const xs = bandX[sd][b].sort((u, v) => u - v);
    let bestGap = 0, at = null;
    for (let k = 1; k < xs.length; k++) {
      const a0 = xs[k - 1], a1 = xs[k];
      if (a0 < 0.1 || a1 > 0.55) continue;
      if (a1 - a0 > bestGap) { bestGap = a1 - a0; at = (a0 + a1) / 2; }
    }
    split[sd][b] = bestGap > 0.008 ? at : null;
  }
  const splitAt = (x, y) => {
    if (y < yLo || y >= yHi) return null;
    return split[x > 0 ? 0 : 1][Math.floor((y - yLo) / BAND)];
  };
  for (const mesh of meshes) {
    const g = mesh.geometry.clone();
    g.applyMatrix4(mesh.matrixWorld);
    const pos = g.attributes.position;
    const n = pos.count;
    const si = new Uint16Array(n * 4), sw = new Float32Array(n * 4);
    const groupOf = new Uint8Array(n); // 0 body/leg, 1 arm/hand
    const dist = new Float32Array(segs.length);
    for (let i = 0; i < n; i++) {
      p.fromBufferAttribute(pos, i);
      const side = p.x > 0.015 ? 1 : p.x < -0.015 ? -1 : 0;
      let best = 1e9;
      for (let k = 0; k < segs.length; k++) {
        const s = segs[k];
        if (s.side && side && s.side !== side) { dist[k] = 1e9; continue; }
        ab.subVectors(s.b, s.a); ap.subVectors(p, s.a);
        const t = clamp(ap.dot(ab) / Math.max(1e-9, ab.lengthSq()), 0, 1);
        c.copy(s.a).addScaledVector(ab, t);
        const d = Math.max(0.002, p.distanceTo(c) - s.r * 0.6);
        dist[k] = d;
        if (d < best) best = d;
      }
      // gloves: anything inside the glove radius is rigid to the hand
      let rigidHand = -1;
      if (fistR > 0) {
        for (const S of [1, -1]) {
          const f = new V(J.fist.x * S, J.fist.y, J.fist.z);
          if (p.distanceTo(f) < fistR && (side === S || side === 0)) rigidHand = list.indexOf(bones['hand' + (S > 0 ? 'L' : 'R')]);
        }
      }
      const cand = [];
      if (rigidHand >= 0) { cand.push([rigidHand, 1]); groupOf[i] = 1; }
      else {
        // decide arm vs body membership first (prevents shorts sticking to the arms)
        let bestArm = 1e9, bestBody = 1e9;
        for (let k = 0; k < segs.length; k++) {
          const gname = segs[k].group;
          if (gname === 'arm' || gname === 'hand') bestArm = Math.min(bestArm, dist[k]); else bestBody = Math.min(bestBody, dist[k]);
        }
        // near the shoulder arm and torso blend; elsewhere membership is exclusive
        let nearShoulder = false;
        for (const S of [1, -1]) if (p.distanceTo(new V(J.shoulder.x * S, J.shoulder.y, J.shoulder.z)) < 0.12) nearShoulder = true;
        const sx = splitAt(p.x, p.y);
        let armSide, bodySide;
        if (sx !== null) { armSide = Math.abs(p.x) > sx; bodySide = !armSide; }
        else if (p.y < yLo) { armSide = false; bodySide = true; }
        else { armSide = nearShoulder ? bestArm < bestBody * 0.8 : bestArm < bestBody * 0.7; bodySide = nearShoulder ? bestBody < bestArm * 0.8 : !armSide && bestBody < bestArm * 1.4; }
        groupOf[i] = sx !== null ? (armSide ? 1 : 0) : p.y < yLo ? 0 : (armSide ? 3 : 2);
        const allowed = (s) => {
          const isArm = s.group === 'arm' || s.group === 'hand';
          if (armSide && !isArm && s.n.indexOf('clav') !== 0) return false;
          if (bodySide && isArm) return false;
          return true;
        };
        let bestA = 1e9;
        for (let k = 0; k < segs.length; k++) if (allowed(segs[k]) && dist[k] < bestA) bestA = dist[k];
        const lim = bestA * 1.6 + 0.012;
        const acc = new Map();
        for (let k = 0; k < segs.length; k++) {
          const s = segs[k];
          if (dist[k] > lim || !allowed(s)) continue;
          const w = 1 / Math.pow(dist[k] + 0.004, 4);
          acc.set(s.i, (acc.get(s.i) || 0) + w);
        }
        for (const [bi, w] of acc) cand.push([bi, w]);
      }
      cand.sort((a, b) => b[1] - a[1]);
      let tot = 0;
      for (let k = 0; k < 4 && k < cand.length; k++) tot += cand[k][1];
      for (let k = 0; k < 4; k++) {
        if (k < cand.length) { si[i * 4 + k] = cand[k][0]; sw[i * 4 + k] = cand[k][1] / tot; }
      }
    }
    // remove triangles that bridge an arm/glove and the body (fused geometry)
    if (g.index) {
      const idx = g.index.array, keep = [];
      for (let t = 0; t < idx.length; t += 3) {
        const a = idx[t], b = idx[t + 1], d = idx[t + 2];
        const ga = groupOf[a], gb = groupOf[b], gd = groupOf[d];
        const has = (g) => ga === g || gb === g || gd === g;
        // cut triangles that bridge an arm/glove and the body through the air (fused scan geometry)
        const bridge = (has(1) && (has(0) || has(2))) || (has(3) && has(0));
        if (!bridge) keep.push(a, b, d);
      }
      g.setIndex(keep);
    }
    g.setAttribute('skinIndex', new THREE.Uint16BufferAttribute(si, 4));
    g.setAttribute('skinWeight', new THREE.Float32BufferAttribute(sw, 4));
    const sm = new THREE.SkinnedMesh(g, mesh.material);
    sm.castShadow = true; sm.receiveShadow = true;
    sm.frustumCulled = false;
    mesh.parent.remove(mesh);
    sm.userData.autoskin = true;
    root.add(sm);
  }
  // root holds the bone hierarchy so bones get the root's world transform
  root.add(hips);
  root.updateMatrixWorld(true);
  skeleton.calculateInverses();
  for (const sm of root.children.filter((o) => o.isSkinnedMesh)) sm.bind(skeleton, sm.matrixWorld);
  return bones;
}

// ---------------------------------------------------------------- rig driver
export class CharacterRig {
  // root: Object3D (already scaled so that it is in meters, facing +z, feet at y=0)
  constructor(root, mapKey, opts = {}) {
    this.root = root;
    this.opts = opts;
    const map = RIG_MAPS[mapKey];
    const byName = {};
    root.traverse((o) => { if (o.isBone || o.type === 'Bone' || o.isObject3D) byName[o.name] = byName[o.name] || o; });
    const get = (n) => { const b = byName[n]; if (!b) throw new Error('bone not found: ' + n); return b; };
    root.updateMatrixWorld(true);
    // entries in driving order
    this.entries = [];
    const add = (name, kind, extra = {}) => {
      const bone = get(name);
      const e = { bone, kind, ...extra };
      e.restQ = bone.getWorldQuaternion(new Q());
      e.restP = bone.getWorldPosition(new V());
      this.entries.push(e);
      return e;
    };
    const hips = add(map.hips, 'hips');
    let prev = hips;
    map.spine.forEach((n, i) => { prev = add(n, 'spine', { t: (i + 1) / (map.spine.length + 1), lp: prev }); });
    const chest = add(map.chest, 'chest', { lp: prev });
    prev = chest;
    map.neck.forEach((n) => { prev = add(n, 'neck', { lp: prev }); });
    const head = add(map.head, 'head', { lp: prev });
    this.sides = [];
    for (const S of ['L', 'R']) {
      const m = map[S];
      const side = {};
      side.clav = add(m.clav, 'clav', { lp: chest });
      let p2 = side.clav;
      side.upper = m.upper.map((n) => (p2 = add(n, 'upper', { lp: p2, S })));
      side.fore = m.fore.map((n) => (p2 = add(n, 'fore', { lp: p2, S })));
      side.hand = add(m.hand, 'hand', { lp: p2, S });
      p2 = hips;
      side.thigh = m.thigh.map((n) => (p2 = add(n, 'thigh', { lp: p2, S })));
      side.calf = m.calf.map((n) => (p2 = add(n, 'calf', { lp: p2, S })));
      side.foot = add(m.foot, 'foot', { lp: p2, S });
      // rest geometry
      side.S = side.upper[0].restP.clone();
      side.E = side.fore[0].restP.clone();
      side.W = side.hand.restP.clone();
      side.H = side.thigh[0].restP.clone();
      side.K = side.calf[0].restP.clone();
      side.A = side.foot.restP.clone();
      side.a = side.S.distanceTo(side.E);
      side.b = side.E.distanceTo(side.W);
      side.thighL = side.H.distanceTo(side.K);
      side.shinL = side.K.distanceTo(side.A);
      side.d0u = new V().subVectors(side.E, side.S).normalize();
      side.d0f = new V().subVectors(side.W, side.E).normalize();
      side.d0t = new V().subVectors(side.K, side.H).normalize();
      side.d0c = new V().subVectors(side.A, side.K).normalize();
      side.r0u = perp(new V(), FWD, side.d0u).normalize();
      side.r0f = perp(new V(), FWD, side.d0f).normalize();
      side.r0t = perp(new V(), FWD, side.d0t).normalize();
      side.r0c = perp(new V(), FWD, side.d0c).normalize();
      side.B0u = basisQ(new Q(), side.d0u, side.r0u);
      side.B0f = basisQ(new Q(), side.d0f, side.r0f);
      side.B0t = basisQ(new Q(), side.d0t, side.r0t);
      side.B0c = basisQ(new Q(), side.d0c, side.r0c);
      side.sign = S === 'L' ? 1 : -1;
      this.sides.push(side);
    }
    this.hips = hips; this.chest = chest; this.head = head;
    this.adoptOrphans(root);
    // logical-parent rest-relative positions
    for (const e of this.entries) {
      if (!e.lp) continue;
      const inv = new M().compose(e.lp.restP, e.lp.restQ, new V(1, 1, 1)).invert();
      e.relP = e.restP.clone().applyMatrix4(inv);
    }
    this.fistOff = opts.fistOff ?? 0.075;
    // fold the hands a bit so fingers sit inside the gloves
    if (opts.handScale) for (const sd of this.sides) sd.hand.bone.scale.multiplyScalar(opts.handScale);
    this.curP = new Map();
    this.curQ = new Map();
  }

  // Bones (and rigid meshes) that are neither driven nor below a driven bone would stay
  // frozen at the rest pose: re-parent them to the nearest driven bone.
  adoptOrphans(root) {
    const driven = new Set(this.entries.map((e) => e.bone));
    const ancestors = new Set();
    for (const b of driven) { let a = b.parent; while (a && a !== root) { ancestors.add(a); a = a.parent; } }
    const underDriven = (o) => { let a = o.parent; while (a && a !== root) { if (driven.has(a)) return true; a = a.parent; } return false; };
    const orphans = [];
    root.traverse((o) => {
      if (o === root || driven.has(o) || ancestors.has(o)) return;
      if (!(o.isBone || (o.isMesh && !o.isSkinnedMesh))) return;
      if (underDriven(o)) return;
      // only subtree roots: the parent must be an ancestor-of-driven or a non-bone
      if (o.parent && !(ancestors.has(o.parent) || !o.parent.isBone) && !o.isMesh) return;
      orphans.push(o);
    });
    const p = new V(), q = new V();
    for (const o of orphans) {
      if (o.isMesh) { o.geometry.computeBoundingSphere(); p.copy(o.geometry.boundingSphere.center).applyMatrix4(o.matrixWorld); }
      else o.getWorldPosition(p);
      let best = null, bd = 1e9;
      for (const e of this.entries) { const d = e.restP.distanceTo(p); if (d < bd) { bd = d; best = e; } }
      if (best) best.bone.attach(o);
    }
    this.orphans = orphans.length;
  }

  // measurements for Fighter.dim (meters)
  measure() {
    const L = this.sides[0];
    const hipsY = this.hips.restP.y;
    const shoulderY = L.S.y;
    const shoulderUp = 0.1;
    const chestY = shoulderY - shoulderUp;
    const neckE = this.entries.find((e) => e.kind === 'neck') || this.head;
    const headCenterY = this.head.restP.y + (this.opts.headCenterUp ?? 0.085);
    return {
      ankle: L.A.y,
      shin: L.shinL,
      thigh: L.thighL,
      hipToPelvis: Math.max(0.01, hipsY - L.H.y),
      hipW: Math.abs(L.H.x),
      spine: chestY - hipsY,
      shoulderUp,
      shoulderW: Math.abs(L.S.x),
      neckBase: neckE.restP.y - chestY,
      headUp: headCenterY - neckE.restP.y,
      upper: L.a,
      fore: L.b + this.fistOff,
      headR: 0.11,
    };
  }

  setWorld(e, wpos, wq) {
    const b = e.bone, parent = b.parent;
    parent.updateWorldMatrix(true, false);
    const pq = parent.getWorldQuaternion(tq[2]);
    b.quaternion.copy(pq).invert().multiply(wq);
    if (wpos) {
      const lp = tv[5].copy(wpos);
      parent.worldToLocal(lp);
      b.position.copy(lp);
    }
    b.updateMatrixWorld(true);
    this.curP.set(e, wpos ? wpos.clone() : b.getWorldPosition(new V()));
    this.curQ.set(e, wq.clone());
  }

  chainPos(e) {
    const p = this.curP.get(e.lp), q = this.curQ.get(e.lp);
    return e.relP.clone().applyQuaternion(q).add(p);
  }

  update(f) {
    const P = f.pose;
    const wq = new Q();
    // torso
    for (const e of this.entries) {
      switch (e.kind) {
        case 'hips': this.setWorld(e, P.pelvis, wq.copy(P.qPelvis).multiply(e.restQ)); break;
        case 'spine': this.setWorld(e, this.chainPos(e), wq.copy(P.qPelvis).slerp(P.qChest, e.t).multiply(e.restQ)); break;
        case 'chest': this.setWorld(e, this.chainPos(e), wq.copy(P.qChest).multiply(e.restQ)); break;
        case 'neck': this.setWorld(e, this.chainPos(e), wq.copy(P.qChest).slerp(P.qHead, 0.5).multiply(e.restQ)); break;
        case 'head': this.setWorld(e, this.chainPos(e), wq.copy(P.qHead).multiply(e.restQ)); break;
        default: break;
      }
    }
    for (let i = 0; i < 2; i++) {
      const sd = this.sides[i];
      const pi = sd.sign > 0 ? 0 : 1; // fighter pose index 0 = left
      // clavicle follows chest (slight shrug while guarding)
      this.setWorld(sd.clav, this.chainPos(sd.clav), wq.copy(P.qChest).multiply(sd.clav.restQ));
      // arm IK
      const S = this.chainPos(sd.upper[0]);
      const T = P.glove[pi];
      const pole = tv[3].copy(P.elbow[pi]).sub(tv[4].addVectors(P.shoulder[pi], P.glove[pi]).multiplyScalar(0.5));
      const E = new V(), Tend = new V();
      solveTwoBone(S, T, sd.a, sd.b + this.fistOff, pole, E, Tend);
      const du = new V().subVectors(E, S).normalize();
      const df = new V().subVectors(Tend, E).normalize();
      // crease of the elbow faces the forearm; fall back to the opposite of the pole
      const cu = perp(new V(), df, du);
      const fb = perp(new V(), pole, du).negate();
      if (fb.lengthSq() > 1e-8) fb.normalize();
      const ru = cu.lengthSq() > 0.02 ? cu.normalize().lerp(fb, 0.2) : fb;
      const cf = perp(new V(), du, df).negate();
      const fbf = perp(new V(), pole, df).negate();
      if (fbf.lengthSq() > 1e-8) fbf.normalize();
      const rf = cf.lengthSq() > 0.02 ? cf.normalize().lerp(fbf, 0.2) : fbf;
      const Qu = basisQ(new Q(), du, ru).multiply(tq[0].copy(sd.B0u).invert());
      const Qf = basisQ(new Q(), df, rf).multiply(tq[0].copy(sd.B0f).invert());
      for (const e of sd.upper) this.setWorld(e, this.chainPos(e), wq.copy(Qu).multiply(e.restQ));
      for (const e of sd.fore) this.setWorld(e, this.chainPos(e), wq.copy(Qf).multiply(e.restQ));
      this.setWorld(sd.hand, this.chainPos(sd.hand), wq.copy(Qf).multiply(sd.hand.restQ));
      sd.curE = E; sd.curT = Tend; sd.curDf = df; sd.curRf = rf;
      sd.curW = this.curP.get(sd.hand);

      // leg IK
      const H = this.chainPos(sd.thigh[0]);
      const A = P.ankle[pi];
      const kpole = tv[3].copy(P.knee[pi]).sub(tv[4].addVectors(P.hip[pi], P.ankle[pi]).multiplyScalar(0.5));
      if (kpole.lengthSq() < 1e-6) kpole.copy(f.forward(new V()));
      const K = new V(), Aend = new V();
      solveTwoBone(H, A, sd.thighL, sd.shinL, kpole, K, Aend);
      const dt = new V().subVectors(K, H).normalize();
      const dc = new V().subVectors(Aend, K).normalize();
      const kp = perp(new V(), kpole, dt); if (kp.lengthSq() > 1e-8) kp.normalize();
      const ct = perp(new V(), dc, dt).negate();
      const rt = ct.lengthSq() > 0.02 ? ct.normalize().lerp(kp, 0.3) : kp;
      const cc = perp(new V(), dt, dc);
      const kp2 = perp(new V(), kpole, dc); if (kp2.lengthSq() > 1e-8) kp2.normalize();
      const rc = cc.lengthSq() > 0.02 ? cc.normalize().lerp(kp2, 0.3) : kp2;
      const Qt = basisQ(new Q(), dt, rt).multiply(tq[0].copy(sd.B0t).invert());
      const Qc = basisQ(new Q(), dc, rc).multiply(tq[0].copy(sd.B0c).invert());
      for (const e of sd.thigh) this.setWorld(e, this.chainPos(e), wq.copy(Qt).multiply(e.restQ));
      for (const e of sd.calf) this.setWorld(e, this.chainPos(e), wq.copy(Qc).multiply(e.restQ));
      // foot flat on the floor, turned with the stance
      const fq = tq[1].setFromAxisAngle(UP, P.footYaw[pi]);
      if (f.fall > 0.6 && f.fallType === 'back') fq.multiply(tq[0].setFromAxisAngle(new V(1, 0, 0), -0.5 * (f.fall - 0.6) / 0.4));
      this.setWorld(sd.foot, this.chainPos(sd.foot), wq.copy(fq).multiply(sd.foot.restQ));
    }
  }
}
