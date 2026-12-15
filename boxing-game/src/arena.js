// Arena: ring, ropes, corner pads, ringside, crowd, lights.
import * as THREE from 'three';
import { RING_HALF, GAME_TITLE } from './config.js';
import { ARENA } from './world.js';
import { rand } from './mathutil.js';
import { fabricMaps, paintWear, canvasRoughness, ropeMaps, leatherMaps, brushedRoughness, concreteMaps, paddedNormal, apronMap } from './textures.js';

function canvasTex(w, h, draw, repeat = null) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  const ctx = c.getContext('2d');
  draw(ctx, w, h);
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = 8;
  if (repeat) { t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(repeat[0], repeat[1]); }
  return t;
}

function matTexture() {
  return canvasTex(2048, 2048, (ctx, w, h) => {
    // canvas base
    const g = ctx.createRadialGradient(w / 2, h / 2, 100, w / 2, h / 2, w * 0.75);
    g.addColorStop(0, '#2b4a7c'); g.addColorStop(1, '#1d3459');
    ctx.fillStyle = g; ctx.fillRect(0, 0, w, h);
    // weave noise
    const img = ctx.getImageData(0, 0, w, h);
    for (let i = 0; i < img.data.length; i += 4) {
      const n = (Math.random() - 0.5) * 14;
      img.data[i] += n; img.data[i + 1] += n; img.data[i + 2] += n;
    }
    ctx.putImageData(img, 0, 0);
    // inner border
    ctx.strokeStyle = 'rgba(255,255,255,0.18)'; ctx.lineWidth = 10;
    ctx.strokeRect(140, 140, w - 280, h - 280);
    // corner triangles red / blue
    const tri = (x, y, sx, sy, col) => {
      ctx.fillStyle = col; ctx.beginPath(); ctx.moveTo(x, y); ctx.lineTo(x + sx * 260, y); ctx.lineTo(x, y + sy * 260); ctx.closePath(); ctx.fill();
    };
    tri(0, 0, 1, 1, 'rgba(200,30,40,0.55)');
    tri(w, h, -1, -1, 'rgba(30,90,220,0.6)');
    // center logo
    ctx.save();
    ctx.translate(w / 2, h / 2);
    ctx.globalAlpha = 0.85;
    ctx.fillStyle = 'rgba(255,255,255,0.08)';
    ctx.beginPath(); ctx.arc(0, 0, 430, 0, Math.PI * 2); ctx.fill();
    ctx.strokeStyle = 'rgba(255,255,255,0.35)'; ctx.lineWidth = 8;
    ctx.beginPath(); ctx.arc(0, 0, 430, 0, Math.PI * 2); ctx.stroke();
    ctx.fillStyle = '#ffffff';
    ctx.font = 'bold 190px Impact, "Arial Black", sans-serif';
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    ctx.fillText('TITLE', 0, -95);
    ctx.fillText('SHOT', 0, 105);
    ctx.font = 'bold 46px Arial, sans-serif';
    ctx.fillStyle = '#e0b84a';
    ctx.fillText('★  WORLD CHAMPIONSHIP  ★', 0, 270);
    ctx.restore();
    // sponsor-ish text near ropes
    ctx.fillStyle = 'rgba(255,255,255,0.4)';
    ctx.font = 'bold 70px Arial, sans-serif'; ctx.textAlign = 'center';
    ctx.fillText('FIGHT NIGHT', w / 2, 260);
    ctx.save(); ctx.translate(w / 2, h - 260); ctx.rotate(Math.PI); ctx.fillText('FIGHT NIGHT', 0, 0); ctx.restore();
    paintWear(ctx, w, h);
    // scuffs
    for (let i = 0; i < 90; i++) {
      ctx.fillStyle = `rgba(0,0,0,${Math.random() * 0.06})`;
      ctx.beginPath(); ctx.ellipse(Math.random() * w, Math.random() * h, rand(10, 70), rand(5, 30), Math.random() * 3, 0, Math.PI * 2); ctx.fill();
    }
  });
}

function apronTexture(text) {
  return canvasTex(2048, 256, (ctx, w, h) => {
    const g = ctx.createLinearGradient(0, 0, 0, h);
    g.addColorStop(0, '#111a2e'); g.addColorStop(1, '#070b14');
    ctx.fillStyle = g; ctx.fillRect(0, 0, w, h);
    ctx.fillStyle = '#c41e2a'; ctx.fillRect(0, 0, w, 18);
    ctx.fillStyle = '#e0b84a'; ctx.fillRect(0, 18, w, 6);
    ctx.font = 'bold 110px Impact, "Arial Black", sans-serif';
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    ctx.fillStyle = '#ffffff';
    ctx.fillText(text, w / 2, h / 2 + 15);
    ctx.font = 'bold 44px Arial, sans-serif';
    ctx.fillStyle = 'rgba(255,255,255,0.55)';
    ctx.fillText('★ ★ ★', 200, h / 2 + 15);
    ctx.fillText('★ ★ ★', w - 200, h / 2 + 15);
  });
}

export class Arena {
  constructor(scene, quality = 'high') {
    this.scene = scene;
    this.quality = quality;
    this.group = new THREE.Group();
    scene.add(this.group);
    this.buildLights();
    this.buildRing();
    this.buildRingside();
    this.buildCrowd();
    this.excite = 0.2;
    this.flashT = 0;
  }

  buildLights() {
    const s = this.scene;
    s.add(new THREE.HemisphereLight(0x8090b0, 0x101015, 0.45));
    const key = new THREE.SpotLight(0xfff4e8, 520, 30, Math.PI / 5.2, 0.55, 1.6);
    key.position.set(0.5, 11, 1.2);
    key.target.position.set(0, 0, 0);
    key.castShadow = true;
    const sm = this.quality === 'low' ? 1024 : 2048;
    key.shadow.mapSize.set(sm, sm);
    key.shadow.camera.near = 5; key.shadow.camera.far = 16;
    key.shadow.bias = -0.0002;
    key.shadow.normalBias = 0.02;
    key.shadow.radius = 4;
    s.add(key); s.add(key.target);
    this.key = key;
    // angled rim / fill lights from the 4 corners
    const cols = [0xffe2c8, 0xc8dcff, 0xffe2c8, 0xc8dcff];
    const pts = [[-1, -1], [1, 1], [1, -1], [-1, 1]];
    pts.forEach(([x, z], i) => {
      const l = new THREE.SpotLight(cols[i], 160, 25, Math.PI / 6, 0.7, 1.7);
      l.position.set(x * 7, 7.5, z * 7);
      l.target.position.set(0, 1.0, 0);
      s.add(l); s.add(l.target);
    });
    // a soft fill from the camera sides
    const fill = new THREE.DirectionalLight(0xdfe8ff, 0.35);
    fill.position.set(0, 4, 10);
    s.add(fill);
  }

  buildRing() {
    const G = this.group;
    const H = RING_HALF;
    const ap = H + 0.55;  // apron edge
    // canvas
    const fab = fabricMaps([18, 18]);
    const mat = new THREE.MeshStandardMaterial({ map: matTexture(), roughness: 1.0, roughnessMap: canvasRoughness(), normalMap: fab.normal, normalScale: new THREE.Vector2(0.55, 0.55) });
    const floor = new THREE.Mesh(new THREE.PlaneGeometry(ap * 2, ap * 2), mat);
    floor.rotation.x = -Math.PI / 2;
    floor.receiveShadow = true;
    G.add(floor);
    // platform with skirts
    const skirtTex = apronMap('TITLE SHOT');
    const skirtMat = new THREE.MeshStandardMaterial({ map: skirtTex, roughness: 0.82, normalMap: fab.normal, normalScale: new THREE.Vector2(0.3, 0.3) });
    for (let i = 0; i < 4; i++) {
      const sk = new THREE.Mesh(new THREE.PlaneGeometry(ap * 2, 1.0), skirtMat);
      const a = (i * Math.PI) / 2;
      sk.position.set(Math.sin(a) * ap, -0.5, Math.cos(a) * ap);
      sk.rotation.y = a;
      G.add(sk);
    }
    // edge trim
    const trimMat = new THREE.MeshStandardMaterial({ color: 0x111111, roughness: 0.5 });
    for (let i = 0; i < 4; i++) {
      const t = new THREE.Mesh(new THREE.BoxGeometry(ap * 2 + 0.06, 0.06, 0.06), trimMat);
      const a = (i * Math.PI) / 2;
      t.position.set(Math.sin(a) * ap, -0.01, Math.cos(a) * ap);
      t.rotation.y = a;
      G.add(t);
    }
    // posts
    const postMat = new THREE.MeshStandardMaterial({ color: 0xb8bcc4, metalness: 0.9, roughness: 1.0, roughnessMap: brushedRoughness() });
    const leather = {};
    const P = H + 0.18;
    const corners = [[-P, -P, 0xc41e2a], [P, P, 0x1b5fd6], [P, -P, 0xf2f2f2], [-P, P, 0xf2f2f2]];
    for (const [x, z, col] of corners) {
      const post = new THREE.Mesh(new THREE.CylinderGeometry(0.055, 0.055, 1.6, 16), postMat);
      post.position.set(x, 0.7, z);
      post.castShadow = true;
      G.add(post);
      if (!leather[col]) { const lm = leatherMaps(col); leather[col] = new THREE.MeshPhysicalMaterial({ map: lm.map, normalMap: lm.normal, normalScale: new THREE.Vector2(0.8, 0.8), roughness: 0.48, clearcoat: 0.35, clearcoatRoughness: 0.5 }); }
      const pad = new THREE.Mesh(new THREE.CapsuleGeometry(0.11, 1.05, 8, 20), leather[col]);
      // pad sits on the inner side of the post
      const inward = new THREE.Vector3(-Math.sign(x), 0, -Math.sign(z)).normalize();
      pad.position.set(x + inward.x * 0.07, 0.92, z + inward.z * 0.07);
      pad.castShadow = true;
      G.add(pad);
    }
    // ropes
    const heights = [0.46, 0.79, 1.12, 1.44];
    const ropeCols = [0xc2222c, 0xcfcfcf, 0x1b5fd6, 0xcfcfcf];
    const R = H + 0.1;
    this.ropes = [];
    for (let side = 0; side < 4; side++) {
      for (let k = 0; k < 4; k++) {
        const y = heights[k];
        const a = new THREE.Vector3(), b = new THREE.Vector3();
        if (side === 0) { a.set(-R, y, -R); b.set(R, y, -R); }
        if (side === 1) { a.set(R, y, -R); b.set(R, y, R); }
        if (side === 2) { a.set(R, y, R); b.set(-R, y, R); }
        if (side === 3) { a.set(-R, y, R); b.set(-R, y, -R); }
        const pts = [];
        for (let i = 0; i <= 12; i++) {
          const t = i / 12;
          const p = a.clone().lerp(b, t);
          p.y -= Math.sin(t * Math.PI) * 0.035;
          pts.push(p);
        }
        const curve = new THREE.CatmullRomCurve3(pts);
        const geo = new THREE.TubeGeometry(curve, 40, 0.028, 10, false);
        if (!this.ropeMats) this.ropeMats = {};
        if (!this.ropeMats[ropeCols[k]]) { const rm = ropeMaps(ropeCols[k]); this.ropeMats[ropeCols[k]] = new THREE.MeshPhysicalMaterial({ map: rm.map, normalMap: rm.normal, normalScale: new THREE.Vector2(1.2, 1.2), roughness: 0.55, clearcoat: 0.25, clearcoatRoughness: 0.5 }); }
        const rope = new THREE.Mesh(geo, this.ropeMats[ropeCols[k]]);
        rope.castShadow = true;
        G.add(rope);
        this.ropes.push(rope);
        // tape wraps near the posts
        if (!this.tapeMat) this.tapeMat = new THREE.MeshStandardMaterial({ color: 0xe8e8e8, roughness: 0.75 });
        for (const t of [0.035, 0.965]) {
          const sleeve = new THREE.Mesh(new THREE.CylinderGeometry(0.034, 0.034, 0.16, 12), this.tapeMat);
          sleeve.position.copy(curve.getPoint(t));
          sleeve.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), curve.getTangent(t));
          G.add(sleeve);
        }
      }
      // vertical spacer straps
      for (const t of [0.33, 0.66]) {
        const strap = new THREE.Mesh(new THREE.BoxGeometry(0.06, 1.02, 0.03), new THREE.MeshStandardMaterial({ color: 0x0d1424, roughness: 0.8 }));
        let x = 0, z = 0;
        const v = -R + 2 * R * t;
        if (side === 0) { x = v; z = -R; } else if (side === 1) { x = R; z = v; } else if (side === 2) { x = -v; z = R; } else { x = -R; z = -v; }
        strap.position.set(x, 0.95, z);
        strap.rotation.y = side % 2 ? Math.PI / 2 : 0;
        G.add(strap);
      }
    }
  }

  buildRingside() {
    const G = this.group;
    // arena floor
    const cm = concreteMaps();
    const floor = new THREE.Mesh(new THREE.PlaneGeometry(80, 80), new THREE.MeshStandardMaterial({ map: cm.map, normalMap: cm.normal, normalScale: new THREE.Vector2(0.6, 0.6), roughness: 1.0, roughnessMap: cm.roughness }));
    floor.rotation.x = -Math.PI / 2;
    floor.position.y = -1.0;
    floor.receiveShadow = true;
    G.add(floor);
    // padded barrier around the fighting area
    const barTex = canvasTex(1024, 128, (ctx, w, h) => {
      ctx.fillStyle = '#0b0e18'; ctx.fillRect(0, 0, w, h);
      ctx.fillStyle = '#c41e2a'; ctx.fillRect(0, 0, w, 10);
      ctx.font = '900 60px "Arial Black", Impact, Arial, sans-serif'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
      ctx.fillStyle = '#e0b84a'; ctx.fillText('NO RULES  ★  TITLE SHOT  ★  NO MERCY', w / 2, h / 2 + 6);
    });
    barTex.wrapS = THREE.RepeatWrapping; barTex.repeat.set(3, 1);
    const barMat = new THREE.MeshStandardMaterial({ map: barTex, roughness: 0.55, normalMap: paddedNormal([3, 1]), normalScale: new THREE.Vector2(1.2, 1.2) });
    for (let i = 0; i < 4; i++) {
      const a2 = (i * Math.PI) / 2;
      const wall = new THREE.Mesh(new THREE.BoxGeometry(ARENA * 2 + 0.3, 1.1, 0.15), barMat);
      wall.position.set(Math.sin(a2) * (ARENA + 0.08), -0.45, Math.cos(a2) * (ARENA + 0.08));
      wall.rotation.y = a2;
      wall.receiveShadow = true;
      G.add(wall);
    }
    // lighting rig above the ring
    const trussMat = new THREE.MeshStandardMaterial({ color: 0x2a2a2e, metalness: 0.7, roughness: 0.4 });
    const T = 3.4, y = 7.5;
    for (let i = 0; i < 4; i++) {
      const bar = new THREE.Mesh(new THREE.BoxGeometry(T * 2 + 0.3, 0.3, 0.3), trussMat);
      const a = (i * Math.PI) / 2;
      bar.position.set(Math.sin(a) * T, y, Math.cos(a) * T);
      bar.rotation.y = a + Math.PI / 2;
      G.add(bar);
    }
    const lampMat = new THREE.MeshStandardMaterial({ color: 0xffffff, emissive: 0xfff3dd, emissiveIntensity: 3 });
    // fake volumetric light shafts in the arena haze
    const coneGeo = new THREE.ConeGeometry(1.1, 7.6, 24, 1, true);
    coneGeo.translate(0, -3.8, 0);
    const cc = coneGeo.attributes.position;
    const cols = new Float32Array(cc.count * 3);
    for (let i = 0; i < cc.count; i++) { const k = 1 - Math.min(1, -cc.getY(i) / 7.6); cols[i * 3] = cols[i * 3 + 1] = cols[i * 3 + 2] = k * k; }
    coneGeo.setAttribute('color', new THREE.BufferAttribute(cols, 3));
    const coneMat = new THREE.MeshBasicMaterial({ color: 0xfff1dc, vertexColors: true, transparent: true, opacity: 0.05, blending: THREE.AdditiveBlending, depthWrite: false, side: THREE.DoubleSide, fog: false });
    for (const [x, z] of [[-2.6, -3.4], [0, -3.4], [2.6, -3.4], [-2.6, 3.4], [0, 3.4], [2.6, 3.4], [-3.4, 0], [3.4, 0]]) {
      const cone = new THREE.Mesh(coneGeo, coneMat);
      cone.position.set(x, y - 0.2, z);
      cone.lookAt(x * 0.15, -1, z * 0.15);
      cone.rotateX(-Math.PI / 2);
      cone.renderOrder = 5;
      G.add(cone);
    }
    for (let i = -2; i <= 2; i++) for (const s of [-1, 1]) {
      const l1 = new THREE.Mesh(new THREE.CylinderGeometry(0.13, 0.13, 0.08, 14), lampMat);
      l1.position.set(i * 1.3, y - 0.2, s * T);
      G.add(l1);
      const l2 = l1.clone(); l2.position.set(s * T, y - 0.2, i * 1.3); G.add(l2);
    }
    // big hanging screen (scoreboard cube)
    const cubeMat = new THREE.MeshStandardMaterial({ color: 0x050608, roughness: 0.4 });
    const cube = new THREE.Mesh(new THREE.BoxGeometry(2.6, 1.5, 2.6), cubeMat);
    cube.position.set(0, 11.5, 0);
    G.add(cube);
    const scrTex = canvasTex(512, 256, (ctx, w, h) => {
      ctx.fillStyle = '#05070f'; ctx.fillRect(0, 0, w, h);
      ctx.fillStyle = '#e0b84a'; ctx.font = 'bold 90px Impact, Arial Black, sans-serif';
      ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
      ctx.fillText('TITLE SHOT', w / 2, h / 2);
    });
    const scrMat = new THREE.MeshBasicMaterial({ map: scrTex });
    for (let i = 0; i < 4; i++) {
      const p = new THREE.Mesh(new THREE.PlaneGeometry(2.4, 1.3), scrMat);
      const a = (i * Math.PI) / 2;
      p.position.set(Math.sin(a) * 1.31, 11.5, Math.cos(a) * 1.31);
      p.rotation.y = a;
      G.add(p);
    }
  }

  buildCrowd() {
    // one merged low-poly spectator, instanced
    const body = new THREE.CapsuleGeometry(0.2, 0.5, 3, 8);
    body.translate(0, 0.45, 0);
    const head = new THREE.SphereGeometry(0.12, 8, 6);
    head.translate(0, 1.02, 0);
    const merged = mergeGeos([body, head]);
    const mat = new THREE.MeshLambertMaterial({ color: 0xffffff });
    const seats = [];
    const rowsPerSide = this.quality === 'low' ? 8 : 13;
    for (let side = 0; side < 4; side++) {
      for (let r = 0; r < rowsPerSide; r++) {
        const d = ARENA + 1.1 + r * 0.95;
        const width = d * 2 + 1;
        const n = Math.floor(width / 0.62);
        for (let k = 0; k < n; k++) {
          if (Math.random() < 0.06) continue;
          const t = -width / 2 + (k + 0.5) * (width / n) + rand(-0.1, 0.1);
          const a = (side * Math.PI) / 2;
          const x = Math.sin(a) * d + Math.cos(a) * t;
          const z = Math.cos(a) * d - Math.sin(a) * t;
          const y = -0.6 + r * 0.42;
          seats.push({ x, y, z, rot: a + Math.PI + rand(-0.3, 0.3), s: rand(0.9, 1.1), ph: Math.random() * 10 });
        }
      }
    }
    const inst = new THREE.InstancedMesh(merged, mat, seats.length);
    const m = new THREE.Matrix4(), q = new THREE.Quaternion(), sc = new THREE.Vector3(), p = new THREE.Vector3();
    const palette = [0x1a1a1a, 0x2a2a35, 0x3a2020, 0x203040, 0x4a4a4a, 0x6a6a70, 0x7a1a1a, 0x1a3a6a, 0xd0d0d0, 0x2e4a2e, 0x5a4030, 0x8a7a5a];
    const col = new THREE.Color();
    seats.forEach((st, i) => {
      q.setFromAxisAngle(new THREE.Vector3(0, 1, 0), st.rot);
      sc.set(st.s, st.s, st.s);
      p.set(st.x, st.y, st.z);
      m.compose(p, q, sc);
      inst.setMatrixAt(i, m);
      col.setHex(palette[(Math.random() * palette.length) | 0]).multiplyScalar(rand(0.5, 1));
      inst.setColorAt(i, col);
    });
    inst.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    this.group.add(inst);
    this.crowd = inst; this.seats = seats;
    // tiered stands under the crowd
    const standMat = new THREE.MeshStandardMaterial({ color: 0x0d0e12, roughness: 0.9 });
    for (let side = 0; side < 4; side++) {
      const a = (side * Math.PI) / 2;
      for (let r = 0; r < rowsPerSide; r++) {
        const d = ARENA + 1.1 + r * 0.95;
        const hh = 0.4 + 0.42 * r;
        const step = new THREE.Mesh(new THREE.BoxGeometry(d * 2 + 2, hh, 0.95), standMat);
        step.position.set(Math.sin(a) * (d + 0.1), -1.0 + hh / 2, Math.cos(a) * (d + 0.1));
        step.rotation.y = a;
        this.group.add(step);
      }
    }
    // camera flashes
    const fl = new THREE.BufferGeometry();
    const N = 60;
    fl.setAttribute('position', new THREE.Float32BufferAttribute(new Float32Array(N * 3), 3));
    this.flashGeo = fl;
    this.flashes = new THREE.Points(fl, new THREE.PointsMaterial({ color: 0xffffff, size: 0.5, sizeAttenuation: true, transparent: true, opacity: 1, depthWrite: false, blending: THREE.AdditiveBlending }));
    this.group.add(this.flashes);
    this.flashSlots = Array.from({ length: N }, () => ({ t: 0 }));
  }

  cheer(amount) { this.excite = Math.min(1.5, this.excite + amount); }

  update(dt, time) {
    this.excite += (0.18 - this.excite) * (1 - Math.exp(-dt * 0.6));
    // crowd bob: update a slice each frame
    const inst = this.crowd, seats = this.seats;
    const m = new THREE.Matrix4(), q = new THREE.Quaternion(), sc = new THREE.Vector3(), p = new THREE.Vector3();
    const ex = this.excite;
    const n = seats.length;
    const step = 3;
    const off = ((Math.floor(time * 60) % step) + step) % step;
    for (let i = off; i < n; i += step) {
      const st = seats[i];
      const jump = Math.max(0, Math.sin(time * (5 + (st.ph % 3)) + st.ph)) * 0.18 * Math.max(0, ex - 0.25 - (st.ph % 1) * 0.6);
      q.setFromAxisAngle(new THREE.Vector3(0, 1, 0), st.rot);
      sc.set(st.s, st.s * (1 + (ex > 0.6 ? 0.05 : 0)), st.s);
      p.set(st.x, st.y + jump, st.z);
      m.compose(p, q, sc);
      inst.setMatrixAt(i, m);
    }
    inst.instanceMatrix.needsUpdate = true;
    // flashes
    const pos = this.flashGeo.attributes.position;
    const rate = 4 + ex * 30;
    for (let i = 0; i < this.flashSlots.length; i++) {
      const f = this.flashSlots[i];
      f.t -= dt;
      if (f.t <= 0) {
        if (Math.random() < rate * dt / this.flashSlots.length * 6) {
          const st = seats[(Math.random() * n) | 0];
          pos.setXYZ(i, st.x, st.y + 1.0, st.z);
          f.t = 0.06;
        } else pos.setXYZ(i, 0, -100, 0);
      }
    }
    pos.needsUpdate = true;
  }
}

function mergeGeos(geos) {
  let total = 0, itot = 0;
  for (const g of geos) { total += g.attributes.position.count; itot += g.index ? g.index.count : g.attributes.position.count; }
  const pos = new Float32Array(total * 3), nor = new Float32Array(total * 3), idx = [];
  let off = 0;
  for (const g of geos) {
    pos.set(g.attributes.position.array, off * 3);
    nor.set(g.attributes.normal.array, off * 3);
    const ix = g.index.array;
    for (let i = 0; i < ix.length; i++) idx.push(ix[i] + off);
    off += g.attributes.position.count;
  }
  const out = new THREE.BufferGeometry();
  out.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  out.setAttribute('normal', new THREE.BufferAttribute(nor, 3));
  out.setIndex(idx);
  return out;
}
