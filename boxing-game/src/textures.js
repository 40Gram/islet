// Procedural PBR textures generated at startup: color, normal and roughness maps from canvases.
import * as THREE from 'three';

function mkCanvas(w, h) { const c = document.createElement('canvas'); c.width = w; c.height = h; return c; }

// cheap value noise (tileable)
function makeNoise(size, cells, seed = 1) {
  const g = new Float32Array(cells * cells);
  let s = seed * 9301 + 49297;
  for (let i = 0; i < g.length; i++) { s = (s * 9301 + 49297) % 233280; g[i] = s / 233280; }
  return (x, y) => {
    const fx = (x / size) * cells, fy = (y / size) * cells;
    const x0 = Math.floor(fx), y0 = Math.floor(fy), tx = fx - x0, ty = fy - y0;
    const at = (i, j) => g[((j % cells + cells) % cells) * cells + ((i % cells + cells) % cells)];
    const sx = tx * tx * (3 - 2 * tx), sy = ty * ty * (3 - 2 * ty);
    const a = at(x0, y0) + (at(x0 + 1, y0) - at(x0, y0)) * sx;
    const b = at(x0, y0 + 1) + (at(x0 + 1, y0 + 1) - at(x0, y0 + 1)) * sx;
    return a + (b - a) * sy;
  };
}
function fbm(size, seed) {
  const n = [makeNoise(size, 8, seed), makeNoise(size, 32, seed + 1), makeNoise(size, 128, seed + 2)];
  return (x, y) => n[0](x, y) * 0.55 + n[1](x, y) * 0.3 + n[2](x, y) * 0.15;
}

// height (Float32Array w*h, 0..1) -> tangent-space normal map texture
function normalFromHeight(hgt, w, h, strength, repeat) {
  const c = mkCanvas(w, h), ctx = c.getContext('2d');
  const img = ctx.createImageData(w, h), d = img.data;
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      const l = hgt[y * w + ((x - 1 + w) % w)], r = hgt[y * w + ((x + 1) % w)];
      const u = hgt[((y - 1 + h) % h) * w + x], dn = hgt[((y + 1) % h) * w + x];
      let nx = (l - r) * strength, ny = (u - dn) * strength, nz = 1;
      const L = Math.hypot(nx, ny, nz); nx /= L; ny /= L; nz /= L;
      const o = (y * w + x) * 4;
      d[o] = (nx * 0.5 + 0.5) * 255; d[o + 1] = (ny * 0.5 + 0.5) * 255; d[o + 2] = (nz * 0.5 + 0.5) * 255; d[o + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  if (repeat) t.repeat.set(repeat[0], repeat[1]);
  t.anisotropy = 8;
  return t;
}
function grayTex(fn, w, h, repeat) {
  const c = mkCanvas(w, h), ctx = c.getContext('2d');
  const img = ctx.createImageData(w, h), d = img.data;
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const v = Math.max(0, Math.min(255, fn(x, y) * 255)); const o = (y * w + x) * 4; d[o] = d[o + 1] = d[o + 2] = v; d[o + 3] = 255; }
  ctx.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  if (repeat) t.repeat.set(repeat[0], repeat[1]);
  return t;
}
function colorTex(c, repeat) {
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = 8;
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  if (repeat) t.repeat.set(repeat[0], repeat[1]);
  return t;
}

// ---------------------------------------------------------------- canvas (ring mat) fabric
export function fabricMaps(repeat = [14, 14]) {
  const S = 256;
  const h = new Float32Array(S * S);
  const n = makeNoise(S, 32, 7);
  for (let y = 0; y < S; y++) for (let x = 0; x < S; x++) {
    // plain weave: alternating over/under threads
    const tx = (x % 16) / 16, ty = (y % 16) / 16;
    const cx = Math.floor(x / 16), cy = Math.floor(y / 16);
    const over = (cx + cy) % 2 === 0;
    const warp = Math.sin(tx * Math.PI), weft = Math.sin(ty * Math.PI);
    h[y * S + x] = (over ? warp * 0.7 + weft * 0.3 : weft * 0.7 + warp * 0.3) + n(x, y) * 0.15;
  }
  return { normal: normalFromHeight(h, S, S, 2.2, repeat) };
}

// wear, stains and scuffs painted onto an existing 2D context (ring canvas)
export function paintWear(ctx, w, h) {
  const rnd = (a, b) => a + Math.random() * (b - a);
  // foot traffic: big soft darker zones, lighter in the center
  for (let i = 0; i < 160; i++) {
    const x = rnd(0, w), y = rnd(0, h), r = rnd(40, 220);
    const g = ctx.createRadialGradient(x, y, 0, x, y, r);
    g.addColorStop(0, `rgba(0,0,0,${rnd(0.02, 0.07)})`); g.addColorStop(1, 'rgba(0,0,0,0)');
    ctx.fillStyle = g; ctx.beginPath(); ctx.arc(x, y, r, 0, Math.PI * 2); ctx.fill();
  }
  // sweat marks (slightly glossy-dark)
  for (let i = 0; i < 40; i++) {
    const x = rnd(w * 0.2, w * 0.8), y = rnd(h * 0.2, h * 0.8);
    ctx.fillStyle = `rgba(10,20,35,${rnd(0.05, 0.12)})`;
    ctx.beginPath(); ctx.ellipse(x, y, rnd(8, 40), rnd(6, 25), rnd(0, 3), 0, Math.PI * 2); ctx.fill();
  }
  // old blood drops
  for (let i = 0; i < 26; i++) {
    const x = rnd(w * 0.15, w * 0.85), y = rnd(h * 0.15, h * 0.85);
    const k = rnd(2, 9);
    for (let j = 0; j < k; j++) {
      ctx.fillStyle = `rgba(${rnd(70, 110) | 0},8,10,${rnd(0.25, 0.55)})`;
      ctx.beginPath(); ctx.ellipse(x + rnd(-30, 30), y + rnd(-30, 30), rnd(2, 9), rnd(2, 6), rnd(0, 3), 0, Math.PI * 2); ctx.fill();
    }
  }
  // boot scuff streaks
  ctx.lineCap = 'round';
  for (let i = 0; i < 220; i++) {
    const x = rnd(0, w), y = rnd(0, h), a = rnd(0, Math.PI * 2), L = rnd(10, 60);
    ctx.strokeStyle = `rgba(0,0,0,${rnd(0.03, 0.1)})`; ctx.lineWidth = rnd(2, 6);
    ctx.beginPath(); ctx.moveTo(x, y); ctx.lineTo(x + Math.cos(a) * L, y + Math.sin(a) * L); ctx.stroke();
  }
}

export function canvasRoughness() {
  const S = 512, f = fbm(S, 3);
  return grayTex((x, y) => 0.72 + f(x, y) * 0.25, S, S, [1, 1]);
}

// ---------------------------------------------------------------- ropes
export function ropeMaps(colorHex) {
  const W = 256, H = 64;
  const c = mkCanvas(W, H), ctx = c.getContext('2d');
  const base = new THREE.Color(colorHex);
  const hgt = new Float32Array(W * H);
  const img = ctx.createImageData(W, H), d = img.data;
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
    // three twisted strands: diagonal stripes
    const s = ((x * 2 / W + y * 2 / H) % 1);
    const strand = Math.sin(s * Math.PI * 3 * 2);
    const fib = Math.sin((x * 2 / W + y * 2 / H) * Math.PI * 40) * 0.12;
    const hv = Math.abs(strand) * 0.85 + fib + Math.random() * 0.05;
    hgt[y * W + x] = hv;
    const shade = 0.72 + hv * 0.32;
    const o = (y * W + x) * 4;
    d[o] = Math.min(255, base.r * 255 * shade); d[o + 1] = Math.min(255, base.g * 255 * shade); d[o + 2] = Math.min(255, base.b * 255 * shade); d[o + 3] = 255;
  }
  ctx.putImageData(img, 0, 0);
  return { map: colorTex(c, [36, 1]), normal: normalFromHeight(hgt, W, H, 2.2, [36, 1]) };
}

// ---------------------------------------------------------------- leather corner pads
export function leatherMaps(colorHex) {
  const W = 512, H = 512;
  const c = mkCanvas(W, H), ctx = c.getContext('2d');
  const base = new THREE.Color(colorHex);
  const grain = makeNoise(W, 96, 11), big = makeNoise(W, 6, 12);
  const hgt = new Float32Array(W * H);
  const img = ctx.createImageData(W, H), d = img.data;
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
    let hv = grain(x, y) * 0.6 + big(x, y) * 0.3;
    // stitched seams (horizontal bands) + quilting
    const seamY = (y % 128);
    if (seamY < 6) hv -= 0.6;
    if (seamY > 8 && seamY < 11 && (x % 14) < 8) hv += 0.35; // stitches
    hgt[y * W + x] = hv;
    const shade = 0.78 + hv * 0.3 - (seamY < 6 ? 0.25 : 0);
    const o = (y * W + x) * 4;
    d[o] = Math.min(255, base.r * 255 * shade); d[o + 1] = Math.min(255, base.g * 255 * shade); d[o + 2] = Math.min(255, base.b * 255 * shade); d[o + 3] = 255;
  }
  ctx.putImageData(img, 0, 0);
  return { map: colorTex(c, [1, 1]), normal: normalFromHeight(hgt, W, H, 4, [1, 1]) };
}

// ---------------------------------------------------------------- brushed metal
export function brushedRoughness() {
  const W = 256, H = 256;
  const n = makeNoise(W, 4, 21);
  const lines = new Float32Array(H);
  for (let i = 0; i < H; i++) lines[i] = Math.random();
  return grayTex((x, y) => 0.22 + lines[y] * 0.15 + n(x, y) * 0.1, W, H, [1, 4]);
}

// ---------------------------------------------------------------- concrete floor
export function concreteMaps() {
  const S = 1024, f = fbm(S, 31), spots = makeNoise(S, 64, 33);
  const c = mkCanvas(S, S), ctx = c.getContext('2d');
  const img = ctx.createImageData(S, S), d = img.data;
  const hgt = new Float32Array(S * S);
  for (let y = 0; y < S; y++) for (let x = 0; x < S; x++) {
    const v = f(x, y), sp = spots(x, y);
    hgt[y * S + x] = v * 0.5 + (sp > 0.8 ? 0.2 : 0);
    const g = 14 + v * 18 + (sp > 0.82 ? -6 : 0);
    const o = (y * S + x) * 4;
    d[o] = g; d[o + 1] = g + 1; d[o + 2] = g + 4; d[o + 3] = 255;
  }
  ctx.putImageData(img, 0, 0);
  // expansion joints
  ctx.strokeStyle = 'rgba(0,0,0,0.6)'; ctx.lineWidth = 3;
  for (let i = 0; i <= 4; i++) { ctx.beginPath(); ctx.moveTo(i * S / 4, 0); ctx.lineTo(i * S / 4, S); ctx.stroke(); ctx.beginPath(); ctx.moveTo(0, i * S / 4); ctx.lineTo(S, i * S / 4); ctx.stroke(); }
  return {
    map: colorTex(c, [10, 10]),
    normal: normalFromHeight(hgt, S, S, 1.5, [10, 10]),
    roughness: grayTex((x, y) => 0.55 + f(x, y) * 0.4, 512, 512, [20, 20]),
  };
}

// ---------------------------------------------------------------- padded barrier quilting
export function paddedNormal(repeat) {
  const W = 256, H = 128;
  const hgt = new Float32Array(W * H);
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
    const u = (x % 64) / 64, v = y / H;
    hgt[y * W + x] = Math.sin(u * Math.PI) * Math.sin(Math.min(1, v * 1.15) * Math.PI);
  }
  return normalFromHeight(hgt, W, H, 6, repeat);
}

// apron skirt with sponsor panels
export function apronMap(title) {
  const c = mkCanvas(4096, 512), ctx = c.getContext('2d');
  const w = c.width, h = c.height;
  const g = ctx.createLinearGradient(0, 0, 0, h);
  g.addColorStop(0, '#141d33'); g.addColorStop(1, '#060a13');
  ctx.fillStyle = g; ctx.fillRect(0, 0, w, h);
  ctx.fillStyle = '#c41e2a'; ctx.fillRect(0, 0, w, 30);
  ctx.fillStyle = '#e0b84a'; ctx.fillRect(0, 30, w, 10);
  const panels = [['IRON GYM', '#e0b84a'], [title, '#ffffff'], ['KNOCKOUT ENERGY', '#ff5a3a'], [title, '#ffffff'], ['STREET KINGS', '#59a6ff']];
  const pw = w / panels.length;
  panels.forEach(([txt, col], i) => {
    const x = i * pw;
    ctx.fillStyle = 'rgba(255,255,255,0.04)'; ctx.fillRect(x + 16, 70, pw - 32, h - 110);
    ctx.strokeStyle = 'rgba(255,255,255,0.12)'; ctx.lineWidth = 4; ctx.strokeRect(x + 16, 70, pw - 32, h - 110);
    ctx.font = `900 ${txt === title ? 150 : 96}px "Arial Black", Impact, Arial, sans-serif`;
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    ctx.fillStyle = col; ctx.fillText(txt, x + pw / 2, h / 2 + 20, pw - 60);
  });
  // dirt at the bottom
  const dg = ctx.createLinearGradient(0, h * 0.7, 0, h);
  dg.addColorStop(0, 'rgba(0,0,0,0)'); dg.addColorStop(1, 'rgba(0,0,0,0.55)');
  ctx.fillStyle = dg; ctx.fillRect(0, 0, w, h);
  const t = colorTex(c, [1, 1]);
  t.wrapS = t.wrapT = THREE.ClampToEdgeWrapping;
  return t;
}
