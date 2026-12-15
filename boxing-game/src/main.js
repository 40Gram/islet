import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import { EffectComposer } from 'three/examples/jsm/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/examples/jsm/postprocessing/RenderPass.js';
import { UnrealBloomPass } from 'three/examples/jsm/postprocessing/UnrealBloomPass.js';
import { OutputPass } from 'three/examples/jsm/postprocessing/OutputPass.js';
import { SMAAPass } from 'three/examples/jsm/postprocessing/SMAAPass.js';
import { ROSTER, DEFAULT_SETTINGS, DIFFICULTY, STEP, TRAITS, STYLES, GAME_TITLE } from './config.js';
import { InputManager, padLabel } from './input.js';
import { blankInput } from './fighter.js';
import { Brawler } from './brawler.js';
import { BrawlMatch } from './brawlmatch.js';
import { World } from './world.js';
import { CHARACTERS, createCharacter, updateCharacter, loadGLTF } from './characters.js';
import { WEAPONS, WEAPON_LIST } from './weapons.js';
import { Props } from './props.js';
import { Arena } from './arena.js';
import { CameraDirector } from './camera.js';
import { Effects } from './effects.js';
import { Audio } from './audio.js';
import { injectCSS, el, esc, statRows, fmtClock, glyphs } from './ui.js';
import { chance, clamp } from './mathutil.js';
import { makeGradePass } from './grade.js';
import { SECRETS, SIGNATURES, KICKS, discovered } from './moves.js';
import { POWERS, POWER_LIST, POWER_INPUT } from './powers.js';
import { COMBOS } from './brawlmatch.js';

// ------------------------------------------------------------------ settings
function loadSettings() {
  try { return { ...DEFAULT_SETTINGS, voice: true, ...JSON.parse(localStorage.getItem('titleshot.settings') || '{}') }; }
  catch (e) { return { ...DEFAULT_SETTINGS, voice: true }; }
}
function saveSettings() { try { localStorage.setItem('titleshot.settings', JSON.stringify(S)); } catch (e) { /* ignore */ } }
const S = loadSettings();

// asset urls: embedded (single-file build) or relative files (dev)
const blobUrls = {};
function assetUrl(file) {
  if (blobUrls[file]) return blobUrls[file];
  const emb = window.__ASSET_DATA && window.__ASSET_DATA[file];
  if (emb) {
    if (!blobUrls[file]) {
      const bin = atob(emb);
      const bytes = new Uint8Array(bin.length);
      for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
      blobUrls[file] = URL.createObjectURL(new Blob([bytes], { type: 'model/gltf-binary' }));
      window.__ASSET_DATA[file] = null; // free memory
    }
    return blobUrls[file];
  }
  return (window.__ASSET_BASE || 'assets/') + file;
}

// ------------------------------------------------------------------ renderer
injectCSS();
const renderer = new THREE.WebGLRenderer({ antialias: false, powerPreference: 'high-performance' });
renderer.outputColorSpace = THREE.SRGBColorSpace;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.0;
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);
document.body.appendChild(el('div', 'vignette'));
const flashEl = el('div', 'flash');
document.body.appendChild(flashEl);
const uiRoot = el('div'); uiRoot.id = 'ui';
document.body.appendChild(uiRoot);

const scene = new THREE.Scene();
scene.background = new THREE.Color(0x05060a);
scene.fog = new THREE.FogExp2(0x05060a, 0.022);
const pmrem = new THREE.PMREMGenerator(renderer);
scene.environment = pmrem.fromScene(new RoomEnvironment(), 0.04).texture;
scene.environmentIntensity = 0.38;

const camera = new THREE.PerspectiveCamera(40, window.innerWidth / window.innerHeight, 0.05, 140);

// post-processing
const composer = new EffectComposer(renderer);
composer.addPass(new RenderPass(scene, camera));
const bloom = new UnrealBloomPass(new THREE.Vector2(window.innerWidth, window.innerHeight), 0.16, 0.4, 0.96);
composer.addPass(bloom);
composer.addPass(new OutputPass());
const grade = makeGradePass();
composer.addPass(grade);
let smaa = null;
function applyQuality() {
  const pr = S.quality === 'high' ? Math.min(2, window.devicePixelRatio) : S.quality === 'medium' ? Math.min(1.25, window.devicePixelRatio) : 0.85;
  renderer.setPixelRatio(pr);
  composer.setPixelRatio(pr);
  renderer.shadowMap.enabled = S.quality !== 'low';
  bloom.enabled = S.quality !== 'low';
  if (!smaa) { smaa = new SMAAPass(window.innerWidth * pr, window.innerHeight * pr); composer.addPass(smaa); }
  smaa.enabled = S.quality !== 'low';
}
applyQuality();
window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setSize(window.innerWidth, window.innerHeight);
  composer.setSize(window.innerWidth, window.innerHeight);
});

const arena = new Arena(scene, S.quality);
const director = new CameraDirector(camera);
const effects = new Effects(scene);
const audio = new Audio();
audio.setVolume(S.volume); audio.voice = S.voice;
const input = new InputManager();

// ------------------------------------------------------------------ app state
const app = {
  screen: 'loading',
  mode: 'pvc',
  slots: [null, null],
  sel: [{ idx: 0, w: 0, p: 0, ready: false }, { idx: 1, w: 1, p: 4, ready: false }],
  menuIndex: 0,
  match: null,
  chars: [null, null],
  preview: null,
  props: null,
  pending: null,
  acc: 0,
  paused: false,
  resultsShown: false,
  hudCache: {},
  last: null,
  loadToken: 0,
};

input.onConnect = (gp, on) => {
  const st = gp ? input.pads.get(gp.index) : null;
  toast(on ? `Подключён: ${padLabel(st ? st.kind : 'generic')}` : 'Геймпад отключён');
};

function toast(text) {
  const t = el('div', 'toast', esc(text));
  uiRoot.appendChild(t);
  setTimeout(() => t.remove(), 2600);
}
function devName(d) {
  if (!d) return '';
  if (d.type === 'kb') return 'Клавиатура';
  return padLabel(d.kind) + ` #${d.index + 1}`;
}
const sameDev = (a, b) => a && b && a.type === b.type && (a.type === 'kb' || a.index === b.index);
function allDevices() {
  const list = [{ type: 'kb' }];
  for (const p of input.connectedPads()) list.push({ type: 'pad', index: p.index, kind: p.kind });
  return list;
}
function menuAll(dt) {
  const out = { up: false, down: false, left: false, right: false, confirm: false, back: false, start: false, alt: false, alt2: false, dev: null };
  for (const d of allDevices()) {
    const m = input.menuInput(d, dt);
    for (const k of Object.keys(m)) if (m[k]) { out[k] = true; if (k === 'confirm' || !out.dev) out.dev = d; }
  }
  return out;
}

// ------------------------------------------------------------------ characters
// player markers: colored ring on the floor + label above the head
const markers = [];
function markerLabel(text, color) {
  const c = document.createElement('canvas'); c.width = 256; c.height = 96;
  const g = c.getContext('2d');
  g.fillStyle = color; g.beginPath(); g.roundRect(28, 10, 200, 64, 14); g.fill();
  g.beginPath(); g.moveTo(108, 74); g.lineTo(148, 74); g.lineTo(128, 94); g.fill();
  g.fillStyle = '#fff'; g.font = 'bold 44px Arial, sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle';
  g.fillText(text, 128, 44);
  const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace;
  const sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: t, depthTest: false, transparent: true }));
  sp.scale.set(0.42, 0.16, 1); sp.renderOrder = 20;
  return sp;
}
function clearMarkers() { for (const mk of markers) { scene.remove(mk.ring); scene.remove(mk.label); } markers.length = 0; }
function makeMarkers(m) {
  clearMarkers();
  for (let i = 0; i < 2; i++) {
    const color = i === 0 ? '#e0283a' : '#2a78ff';
    const ring = new THREE.Mesh(new THREE.RingGeometry(0.42, 0.5, 48), new THREE.MeshBasicMaterial({ color, transparent: true, opacity: 0.75, depthWrite: false, side: THREE.DoubleSide }));
    ring.rotation.x = -Math.PI / 2; ring.renderOrder = 4;
    const who = m.controllers[i].type === 'cpu' ? 'ИИ' : 'P' + (i + 1);
    const label = markerLabel(who, color);
    scene.add(ring); scene.add(label);
    markers.push({ ring, label, f: m.fighters[i] });
  }
}
function updateMarkers(t) {
  for (const mk of markers) {
    const f = mk.f;
    mk.ring.position.set(f.pos.x, f.pos.y + 0.015, f.pos.z);
    mk.ring.material.opacity = 0.55 + 0.2 * Math.sin(t * 4);
    mk.label.position.set(f.pose.head.x, f.pose.head.y + 0.38, f.pose.head.z);
    mk.label.visible = !f.koed;
  }
}

function removeChar(i) {
  const c = app.chars[i];
  if (c) scene.remove(c.root);
  app.chars[i] = null;
}
async function setChar(i, def, fighter) {
  const token = ++app.loadToken;
  const ch = await createCharacter(def.model, assetUrl);
  if (token !== app.loadToken && app.screen === 'select') {
    // a newer request superseded this one for preview: still fine to use if same def
  }
  removeChar(i);
  ch.fighter = fighter;
  app.chars[i] = ch;
  scene.add(ch.root);
  return ch;
}

async function preloadAll(onProgress) {
  const files = [...new Set(ROSTER.map((d) => CHARACTERS[d.model].file))];
  let done = 0;
  for (const f of files) {
    await loadGLTF(assetUrl(f));
    done++; onProgress && onProgress(done / files.length);
  }
  // measure skeleton dimensions once so gameplay matches the visuals
  for (const def of ROSTER) {
    const ch = await createCharacter(def.model, assetUrl);
    def.dims = ch.dims;
  }
}

// ------------------------------------------------------------------ screens
function show(screen) {
  app.screen = screen;
  app.menuIndex = 0;
  uiRoot.innerHTML = '';
  app.hudCache = {};
  menuItems = [];
  render[screen] && render[screen]();
}

let menuItems = [];
function drawMenu(container, items) {
  menuItems = items;
  const m = el('div', 'menu');
  items.forEach((it, i) => {
    const d = el('div', 'item' + (i === app.menuIndex ? ' sel' : ''));
    d.innerHTML = `<span>${esc(it.label)}</span>${it.value !== undefined ? `<span class="val">${esc(it.value())}</span>` : ''}`;
    d.addEventListener('mouseenter', () => { app.menuIndex = i; refreshMenu(); });
    d.addEventListener('click', (ev) => {
      audio.init(); app.menuIndex = i;
      if (it.onSelect) it.onSelect();
      else if (it.onLeft && ev.clientX < d.getBoundingClientRect().left + d.offsetWidth * 0.55) it.onLeft();
      else if (it.onRight) it.onRight();
      refreshMenu();
    });
    m.appendChild(d);
  });
  container.appendChild(m);
  app.menuEl = m;
}
function refreshMenu() {
  if (!app.menuEl) return;
  [...app.menuEl.children].forEach((d, i) => {
    const it = menuItems[i];
    if (!it) return;
    d.className = 'item' + (i === app.menuIndex ? ' sel' : '');
    if (it.value !== undefined) d.querySelector('.val').textContent = it.value();
  });
}
function navMenu(m, onBack) {
  if (!menuItems.length) { if (m.back && onBack) onBack(); return; }
  if (m.up) { app.menuIndex = (app.menuIndex - 1 + menuItems.length) % menuItems.length; refreshMenu(); audio.tick(); }
  if (m.down) { app.menuIndex = (app.menuIndex + 1) % menuItems.length; refreshMenu(); audio.tick(); }
  const it = menuItems[app.menuIndex];
  if (m.left && it.onLeft) { it.onLeft(); refreshMenu(); audio.tick(); }
  if (m.right && it.onRight) { it.onRight(); refreshMenu(); audio.tick(); }
  if (m.confirm) { (it.onSelect || it.onRight || (() => {}))(m.dev); refreshMenu(); }
  if (m.back && onBack) onBack();
}
const cycle = (arr, cur, dir) => arr[(arr.indexOf(cur) + dir + arr.length) % arr.length];
const DIFFS = Object.keys(DIFFICULTY);
const QUAL = ['high', 'medium', 'low'];
function toggle(k) { return () => { S[k] = !S[k]; if (k === 'voice') audio.voice = S.voice; saveSettings(); }; }
function settingsItems() {
  const vol = (d) => () => { S.volume = clamp(Math.round((S.volume + d) * 10) / 10, 0, 1); audio.setVolume(S.volume); saveSettings(); };
  return [
    { label: 'Сложность компьютера', value: () => DIFFICULTY[S.difficulty].name, onLeft: () => { S.difficulty = cycle(DIFFS, S.difficulty, -1); saveSettings(); }, onRight: () => { S.difficulty = cycle(DIFFS, S.difficulty, 1); saveSettings(); } },
    { label: 'Громкость', value: () => `${Math.round(S.volume * 100)}%`, onLeft: vol(-0.1), onRight: vol(0.1) },
    { label: 'Голос комментатора', value: () => (S.voice ? 'Вкл' : 'Выкл'), onLeft: toggle('voice'), onRight: toggle('voice') },
    { label: 'Вибрация геймпада', value: () => (S.rumble ? 'Вкл' : 'Выкл'), onLeft: toggle('rumble'), onRight: toggle('rumble') },
    { label: 'Подсказки кнопок', value: () => (S.hud === 'full' ? 'Вкл' : 'Выкл'), onLeft: () => { S.hud = S.hud === 'full' ? 'minimal' : 'full'; saveSettings(); }, onRight: () => { S.hud = S.hud === 'full' ? 'minimal' : 'full'; saveSettings(); } },
    { label: 'Качество графики', value: () => ({ high: 'Ультра', medium: 'Среднее', low: 'Низкое' }[S.quality]), onLeft: () => { S.quality = cycle(QUAL, S.quality, -1); saveSettings(); applyQuality(); }, onRight: () => { S.quality = cycle(QUAL, S.quality, 1); saveSettings(); applyQuality(); } },
  ];
}

const LOGO = `<div class="logo">${GAME_TITLE}<small>МЯСОРУБКА БЕЗ ПРАВИЛ</small></div>`;

const render = {
  loading() {
    const s = el('div', 'screen');
    s.innerHTML = `${LOGO}<div class="splash" id="loadtxt">Загрузка бойцов… 0%</div>`;
    uiRoot.appendChild(s);
  },
  splash() {
    const s = el('div', 'screen');
    s.innerHTML = `${LOGO}<div class="splash">Нажмите любую кнопку на геймпаде, Enter или кликните</div>`;
    s.addEventListener('click', () => { audio.init(); show('menu'); });
    uiRoot.appendChild(s);
  },
  menu() {
    const s = el('div', 'screen');
    s.innerHTML = LOGO;
    drawMenu(s, [
      { label: 'Игрок против компьютера', onSelect: () => { app.mode = 'pvc'; show('join'); } },
      { label: 'Игрок против игрока', onSelect: () => { app.mode = 'pvp'; show('join'); } },
      { label: 'Компьютер против компьютера', onSelect: () => { app.mode = 'cvc'; app.slots = [{ type: 'cpu' }, { type: 'cpu' }]; startSelect(); } },
      { label: 'Управление', onSelect: () => show('controls') },
      { label: 'Настройки', onSelect: () => show('settings') },
    ]);
    const pads = input.connectedPads();
    s.appendChild(el('div', 'hint', pads.length ? `Геймпады: ${pads.map((p) => padLabel(p.kind)).join(', ')}` : 'Подключите DualSense / DualShock и нажмите любую кнопку на нём'));
    uiRoot.appendChild(s);
  },
  padtest() {
    const s = el('div', 'screen');
    s.innerHTML = `<div class="title">ПРОВЕРКА ГЕЙМПАДОВ</div><div class="sub">Нажимай кнопки и двигай стики — подсветка покажет, что видит игра. Esc / ○ — назад</div><div class="panel" id="padlist" style="margin-top:16px;min-width:760px;font-size:15px;line-height:1.6"></div>`;
    uiRoot.appendChild(s);
  },
  settings() {
    const s = el('div', 'screen');
    s.innerHTML = `<div class="title">НАСТРОЙКИ</div>`;
    drawMenu(s, [...settingsItems(), { label: 'Проверка геймпадов', onSelect: () => show('padtest') }, { label: 'Назад', onSelect: () => show('menu') }]);
    s.appendChild(el('div', 'hint', '◀ ▶ — изменить · <b>○ / Esc</b> — назад'));
    uiRoot.appendChild(s);
  },
  controls() {
    const found = discovered();
    const secretRows = SECRETS.map((x) => found.has(x.id)
      ? `<div class="row"><b>${esc(x.name)}</b><span>${esc(x.pad)} · <i>${esc(x.kb)}</i></span></div>`
      : `<div class="row"><b>???</b><span>Не открыт. Пробуй разные комбинации…</span></div>`).join('');
    const combos = COMBOS.map((c) => `<div class="row"><b>${esc(c.name)}</b><span>${esc(c.seq.map((t) => ({ jab: '□', cross: '△', lhook: '✕', rupper: '○', k_front: 'R1+□', k_high: 'R1+△', k_low: 'R1+✕', k_knee: 'R1+○' }[t] || t)).join(' → '))}</span></div>`).join('');
    const sigs = ROSTER.map((d) => `<div class="row"><b>${esc(d.nick)}: ${esc(SIGNATURES[d.signature].name)}</b><span>${esc(SIGNATURES[d.signature].desc)}</span></div>`).join('');
    const s = el('div', 'screen');
    s.innerHTML = `<div class="title">УПРАВЛЕНИЕ</div>
    <div class="panel controls" style="margin-top:12px;max-height:84vh;overflow:auto">
      <div>
        <h3>ГЕЙМПАД (PS5 / PS4)</h3>
        <div class="row"><b>Левый стик</b><span>Передвижение (вверх — к сопернику)</span></div>
        <div class="row"><b>Правый стик</b><span>Уклоны корпусом: ◀ ▶, ▼ нырок, ▲ отклон</span></div>
        <div class="row"><b>□ · △</b><span>Джеб · Кросс</span></div>
        <div class="row"><b>✕ · ○</b><span>Боковой · Апперкот</span></div>
        <div class="row"><b>L1 + удар</b><span>В корпус</span></div>
        <div class="row"><b>R2 + удар</b><span>Силовой удар (выбивает за канаты)</span></div>
        <div class="row"><b>R1 + □ / △</b><span>Прямой ногой (толчок) / Хай-кик</span></div>
        <div class="row"><b>R1 + ✕ / ○</b><span>Подсечка снизу / Колено</span></div>
        <div class="row"><b>L2</b><span>Блок. Нажать точно перед ударом — ПАРИРОВАНИЕ</span></div>
        <div class="row"><b>R3</b><span>Уворот; со стиком — ПЕРЕКАТ. Вовремя — КОНТРАТАКА</span></div>
        <div class="row"><b>L3</b><span>Действие: захват, канаты, угол, подобрать / бросить оружие</span></div>
        <div class="row"><b>L1 + R1</b><span>ФИРМЕННЫЙ приём (когда шкала полная)</span></div>
        <div class="row"><b>L2 + R2 + □</b><span>СУПЕРСПОСОБНОСТЬ (если выбрана активная)</span></div>
        <div class="row"><b>Крестовина</b><span>Только для секретных комбинаций</span></div>
        <h3 style="margin-top:12px">КЛАВИАТУРА</h3>
        <div class="row"><b>WASD · Q/E · C/X</b><span>Ходьба · уклоны · нырок/отклон</span></div>
        <div class="row"><b>J I K L</b><span>Джеб · Кросс · Боковой · Апперкот</span></div>
        <div class="row"><b>H Y N M</b><span>Ногой · Хай-кик · Подсечка · Колено</span></div>
        <div class="row"><b>Shift / V</b><span>Силовой / в корпус</span></div>
        <div class="row"><b>Пробел · F · G · R</b><span>Блок · Уворот · Действие · Фирменный</span></div>
        <div class="row"><b>Z</b><span>Суперспособность (активная)</span></div>
        <div class="row"><b>Стрелки</b><span>Секретные комбинации · T дразнилка · Esc пауза</span></div>
      </div>
      <div>
        <h3>СЕКРЕТНЫЕ ПРИЁМЫ (${[...found].length} / ${SECRETS.length})</h3>
        ${secretRows}
        <h3 style="margin-top:12px">КОМБО (попадания подряд)</h3>
        ${combos}
        <h3 style="margin-top:12px">ФИРМЕННЫЕ ПРИЁМЫ (у каждого бойца свой)</h3>
        ${sigs}
        <h3 style="margin-top:12px">СУПЕРСПОСОБНОСТИ (выбираются перед боем, любому бойцу)</h3>
        ${POWER_LIST.map((k) => `<div class="row"><b>${esc(POWERS[k].name)}</b><span>${POWERS[k].kind === 'active' ? '[' + POWER_INPUT.pad + ' / ' + POWER_INPUT.kb + '] ' : '[пассивная] '}${esc(POWERS[k].desc)}</span></div>`).join('')}
        <div style="opacity:.85;margin-top:8px;line-height:1.45">Шкала «ФИРМЕННЫЙ» копится от ударов. Не в тот момент — приём сорвётся. Соперник может отбить его парированием или увернуться. Удушение решает перетягивание: жмите □ быстрее друга.<br>
        Шкала сил кончилась — раунд проигран. Выносливость на нуле — боец падает отдышаться.</div>
      </div>
    </div>`;
    s.appendChild(el('div', 'hint', '<b>○ / Esc</b> — назад'));
    uiRoot.appendChild(s);
  },
  join() {
    app.slots = app.mode === 'pvp' ? [null, null] : [null, { type: 'cpu' }];
    const s = el('div', 'screen');
    s.innerHTML = `<div class="title">${app.mode === 'pvp' ? 'ИГРОК ПРОТИВ ИГРОКА' : 'ИГРОК ПРОТИВ КОМПЬЮТЕРА'}</div>
      <div class="sub">Нажмите <b>✕</b> на геймпаде (или <b>Enter</b>), чтобы занять угол${app.mode === 'pvc' ? ' · ◀ ▶ — сменить угол' : ''}</div>
      <div class="slots"><div class="slot red" id="slot0"></div><div class="slot blue" id="slot1"></div></div>`;
    s.appendChild(el('div', 'hint', '<b>○ / Esc</b> — выйти / назад · когда углы заняты — <b>✕ / Enter</b>'));
    uiRoot.appendChild(s);
    drawSlots();
  },
  select() {
    const s = el('div', 'select');
    s.innerHTML = `<div class="card" id="card0"></div><div class="card blue" id="card1"></div>`;
    uiRoot.appendChild(s);
    drawSelect();
  },
  prefight() {
    const s = el('div', 'screen');
    const a = ROSTER[app.sel[0].idx], b = ROSTER[app.sel[1].idx];
    s.innerHTML = `<div class="title">${esc(a.nick)} <span style="opacity:.5">vs</span> ${esc(b.nick)}</div><div class="sub">Бой без правил до нокаута</div>`;
    const RND = [1, 3, 5];
    const roundsItem = { label: 'Раунды', value: () => `${S.brawlRounds || 3} (до ${Math.ceil((S.brawlRounds || 3) / 2)} побед)`, onLeft: () => { S.brawlRounds = cycle(RND, S.brawlRounds || 3, -1); saveSettings(); }, onRight: () => { S.brawlRounds = cycle(RND, S.brawlRounds || 3, 1); saveSettings(); } };
    const items = [roundsItem, ...(app.slots.some((x) => x.type === 'cpu') ? [settingsItems()[0]] : [])];
    drawMenu(s, [...items, { label: '▶  В БОЙ!', onSelect: () => startFight() }]);
    app.menuIndex = items.length; refreshMenu();
    s.appendChild(el('div', 'hint', '<b>○ / Esc</b> — назад к выбору'));
    uiRoot.appendChild(s);
  },
  fight() {
    const h = el('div', 'hud');
    h.innerHTML = `
      <div class="top">
        <div class="side left" id="side0"></div>
        <div class="clock"><div class="rd" id="rdl">РАУНД 1</div><div class="tm" id="tm">0:00</div></div>
        <div class="side right" id="side1"></div>
      </div>
      <div class="pops"><div class="popcol" id="pop0"></div><div class="popcol right" id="pop1"></div></div>
      <div class="center" id="center"></div>
      <div class="prompt left" id="prompt0"></div><div class="prompt right" id="prompt1"></div>
      <div id="getup0"></div><div id="getup1"></div>
      <div id="tug"></div>
      <div id="overlay"></div>`;
    uiRoot.appendChild(h);
    for (let i = 0; i < 2; i++) {
      const side = document.getElementById('side' + i);
      const f = app.match.fighters[i];
      side.innerHTML = `
        <div class="name">${i === 0 ? '<span class="tag red">P1</span>' : ''}${esc(f.def.nick)}${i === 1 ? '<span class="tag blue">P2</span>' : ''}</div>
        <div class="pw" id="pw${i}"></div>
        <div class="bars">
          <div class="b hpbar" id="hpb${i}"><i class="ghost" id="hpg${i}"></i><i class="v" id="hp${i}"></i></div>
          <div class="b thin st" id="st${i}"><i class="cap" id="stc${i}"></i><i class="v" id="stv${i}"></i></div>
          <div class="sigrow"><span class="siglbl">ФИРМЕННЫЙ</span><div class="b thin sig" id="sg${i}"><i class="v" id="sgv${i}"></i></div></div>
          <div class="dots" id="dots${i}"></div>
          <div class="status" id="stat${i}"></div>
        </div>`;
    }
  },
};

function drawSlots() {
  for (let i = 0; i < 2; i++) {
    const d = document.getElementById('slot' + i);
    if (!d) continue;
    const sl = app.slots[i];
    const corner = `<div class="corner">${i === 0 ? 'ИГРОК 1' : 'ИГРОК 2'}</div>`;
    if (!sl) d.innerHTML = `${corner}<div class="wait">Нажмите ✕ / Enter</div>`;
    else if (sl.type === 'cpu') d.innerHTML = `${corner}<div class="dev">🤖 Компьютер</div><div class="sub">${esc(DIFFICULTY[S.difficulty].name)}</div>`;
    else d.innerHTML = `${corner}<div class="dev">🎮 ${esc(devName(sl.device))}</div>`;
  }
}

async function startSelect() {
  app.sel[0].ready = false; app.sel[1].ready = false;
  if (app.sel[0].idx === app.sel[1].idx) app.sel[1].idx = (app.sel[0].idx + 1) % ROSTER.length;
  cleanupMatch();
  show('select');
  await setupPreview();
}

async function setupPreview() {
  const world = new World();
  const fs = [0, 1].map((i) => {
    const f = new Brawler(ROSTER[app.sel[i].idx], i, world, WEAPON_LIST[app.sel[i].w]);
    f.place(i === 0 ? -0.9 : 0.9, 0.1, i === 0 ? Math.PI / 2 - 0.45 : -Math.PI / 2 + 0.45);
    f.setState('scripted'); f.forcedMove = { target: null, faceYaw: f.yaw };
    return f;
  });
  app.preview = fs;
  for (let i = 0; i < 2; i++) await refreshPreviewFighter(i);
}

async function refreshPreviewFighter(i) {
  if (!app.preview) return;
  const old = app.preview[i];
  const f = new Brawler(ROSTER[app.sel[i].idx], i, old.world, WEAPON_LIST[app.sel[i].w]);
  f.place(old.pos.x, old.pos.z, old.yaw);
  f.setState('scripted'); f.forcedMove = { target: null, faceYaw: old.yaw };
  app.preview[i] = f;
  const req = (app.previewReq = app.previewReq || [0, 0]);
  const token = ++req[i];
  const ch = await createCharacter(ROSTER[app.sel[i].idx].model, assetUrl);
  if (token !== req[i] || app.screen !== 'select' && app.screen !== 'prefight') return;
  removeChar(i);
  ch.fighter = f;
  app.chars[i] = ch;
  scene.add(ch.root);
}

function updatePreview(dt, t) {
  if (!app.preview) return;
  for (const f of app.preview) { f.update(dt, blankInput(), null, null); f.computePose(null, t, dt); }
}

function selectController(i) {
  const sl = app.slots[i];
  if (sl.type === 'human') return sl.device;
  const humans = app.slots.map((x, k) => (x.type === 'human' ? k : -1)).filter((k) => k >= 0);
  if (humans.length === 0) return i === 0 || app.sel[0].ready ? 'any' : null;
  const h = humans[0];
  return app.sel[h].ready ? app.slots[h].device : null;
}

function drawSelect() {
  for (let i = 0; i < 2; i++) {
    const card = document.getElementById('card' + i);
    if (!card) continue;
    const ctrl = selectController(i);
    const sl = app.slots[i];
    const g = glyphs(ctrl && ctrl !== 'any' ? ctrl : null);
    const def = ROSTER[app.sel[i].idx];
    const w = WEAPONS[WEAPON_LIST[app.sel[i].w]];
    const pw = POWERS[POWER_LIST[app.sel[i].p]];
    const kb = ctrl && ctrl !== 'any' && ctrl.type === 'kb';
    const pk = kb || ctrl === 'any' ? 'Q / E' : 'L1 / R1';
    const ctrlName = sl.type === 'cpu' ? 'КОМПЬЮТЕР' : devName(sl.device).toUpperCase();
    const traits = def.traits.map((t) => `<span class="chip" title="${esc(TRAITS[t].desc)}">${esc(TRAITS[t].name)}</span>`).join('');
    card.innerHTML = `
      <div class="arrows"><span>◀</span><span class="who">${i === 0 ? 'ИГРОК 1' : 'ИГРОК 2'} · ${esc(ctrlName)}</span><span>▶</span></div>
      <div class="nm">${esc(def.name)}</div>
      <div class="nick">«${esc(def.nick)}» · ${esc(STYLES[def.style])}</div>
      <div class="meta"><span>${esc(def.weight)}</span><span>${def.look.height.toFixed(2)} м</span><span>${esc(def.record)}</span></div>

      ${statRows(def)}
      <div class="chips">${traits}</div>
      <div class="weapon"><span class="lbl">ОРУЖИЕ ПОД РИНГОМ ▲▼</span><b>${esc(w.name)}</b><span>${esc(w.desc)}</span></div>
      <div class="weapon power"><span class="lbl">СУПЕРСПОСОБНОСТЬ ${pk} · ${pw.kind === 'active' ? 'АКТИВНАЯ (' + (kb ? POWER_INPUT.kb : POWER_INPUT.pad) + ')' : 'ПАССИВНАЯ'}</span><b>${esc(pw.name)}</b><span>${esc(pw.desc)}</span></div>
      <div class="weapon sig"><span class="lbl">ФИРМЕННЫЙ (ТОЛЬКО У НЕГО)</span><b>${esc(SIGNATURES[def.signature].name)}</b><span>${esc(SIGNATURES[def.signature].desc)}</span></div>
      <div class="ready ${app.sel[i].ready ? 'on' : ''}">${app.sel[i].ready ? 'ГОТОВ' : ctrl ? `◀ ▶ боец · ▲ ▼ оружие · ${pk} сила · ${g.confirm} — готово` : 'ожидание…'}</div>`;
  }
}

// ------------------------------------------------------------------ fight
function cleanupMatch() {
  if (app.props) { app.props.dispose(); app.props = null; }
  app.match = null;
  removeChar(0); removeChar(1);
  app.preview = null;
}

async function startFight(same) {
  const defs = same ? same.defs : [ROSTER[app.sel[0].idx], ROSTER[app.sel[1].idx]];
  const weapons = same ? same.weapons : [WEAPON_LIST[app.sel[0].w], WEAPON_LIST[app.sel[1].w]];
  const powers = same ? same.powers : [POWER_LIST[app.sel[0].p], POWER_LIST[app.sel[1].p]];
  app.last = { defs, weapons, powers };
  cleanupMatch();
  show('loadingFight');
  uiRoot.innerHTML = `<div class="screen">${LOGO}<div class="splash">Выход на арену…</div></div>`;
  const controllers = app.slots.map((sl) => (sl.type === 'cpu' ? { type: 'cpu', difficulty: S.difficulty } : { type: 'human', device: sl.device }));
  const m = new BrawlMatch(defs, weapons, controllers, { difficulty: S.difficulty, rounds: S.brawlRounds || 3 }, powers);
  const chs = await Promise.all(defs.map((d) => createCharacter(d.model, assetUrl)));
  for (let i = 0; i < 2; i++) { removeChar(i); chs[i].fighter = m.fighters[i]; app.chars[i] = chs[i]; scene.add(chs[i].root); }
  makeMarkers(m);
  app.match = m;
  app.props = new Props(scene, m.world);
  app.acc = 0; app.paused = false; app.resultsShown = false; app.pending = null; app.resultT = 0;
  show('fight');
  showIntro();
}

function showIntro() {
  const m = app.match;
  const ov = document.getElementById('overlay');
  const [a, b] = m.fighters;
  ov.innerHTML = `<div class="intro">
    <div class="ic red"><div class="lbl">ИГРОК 1 · ${esc(WEAPONS[a.weaponChoice].name)}</div><div class="nm">${esc(a.def.name)}</div><div class="nick">«${esc(a.def.nick)}» · ${esc(a.def.record)}</div></div>
    <div class="ic blue"><div class="lbl">ИГРОК 2 · ${esc(WEAPONS[b.weaponChoice].name)}</div><div class="nm">${esc(b.def.name)}</div><div class="nick">«${esc(b.def.nick)}» · ${esc(b.def.record)}</div></div>
  </div>
  <div class="hint">Бой без правил до нокаута · ✕ / Enter — пропустить</div>`;
  audio.say(`Сегодня без правил! ${a.def.name}, ${a.def.nick}, против ${b.def.name}, ${b.def.nick}!`, { interrupt: true, rate: 1.1 });
  arena.cheer(0.9);
}

function humanDevices() { return app.slots.filter((s) => s && s.type === 'human').map((s) => s.device); }

function pop(side, text, cls = '') {
  const c = document.getElementById('pop' + side);
  if (!c) return;
  const p = el('div', 'pop ' + cls, esc(text));
  c.appendChild(p);
  setTimeout(() => p.remove(), 1000);
  while (c.children.length > 4) c.firstChild.remove();
}
function centerMsg(html, ms = 1500) {
  const c = document.getElementById('center');
  if (!c) return;
  c.innerHTML = html;
  clearTimeout(app.centerTimer);
  if (ms) app.centerTimer = setTimeout(() => { if (c) c.innerHTML = ''; }, ms * (window.__msgScale || 1));
}
function rumbleFor(i, strong, weak, ms) {
  if (!S.rumble || !app.match) return;
  const c = app.match.controllers[i];
  if (c.type === 'human') input.rumble(c.device, strong, weak, ms);
}
function hitFx(point, from, to, k, blood) {
  const dir = new THREE.Vector3().subVectors(to, from).setY(0).normalize();
  effects.burst(point, dir, 5 + Math.round(k * 9), 'sweat', 0.6 + k * 0.6);
  if (blood) effects.burst(point, dir, 3 + Math.round(k * 5), 'blood', 0.8);
}

const LINES = {
  ringOut: ['Его выбросили с ринга!', 'Полетел за канаты!', 'Вон с ринга!'],
  table: ['Через стол!', 'Стол в щепки!', 'Вот это приземление!'],
  dive: ['С угла! Полёт!', 'Прыжок с канатов!'],
  weapon: ['Кувалдой по голове!', 'Это уже не бокс!', 'Без правил!'],
  perfect: ['Ушёл!', 'Какая реакция!'],
};

function handleEvents() {
  const m = app.match;
  for (const e of m.events) {
    switch (e.type) {
      case 'hit': {
        const di = m.idx(e.defender), ai = 1 - di;
        const k = e.dmg / 12;
        audio.punch(k, e.punch.body, false);
        hitFx(e.point, e.attacker.pose.head, e.defender.pose.head, k, e.defender.cut > 0.3 && e.dmg > 10);
        director.shake(Math.min(0.07, 0.01 + e.dmg * 0.003));
        if (e.dmg > 12) impactFx(e.dmg / 40);
        arena.cheer(0.05 + e.dmg * 0.012 + (e.counter ? 0.15 : 0));
        rumbleFor(di, Math.min(1, 0.3 + k * 0.6), 0.6, 90 + e.dmg * 6);
        rumbleFor(ai, 0.1, 0.35, 50);
        if (e.crit) pop(ai, 'КОНТРАТАКА!', 'gold');
        else if (e.counter) pop(ai, 'ВСТРЕЧНЫЙ!', 'gold');
        if (m.isHuman(di) && e.dmg > 12) flash(Math.min(0.9, e.dmg / 30));
        break;
      }
      case 'block': audio.punch(e.dmg / 12, e.punch.body, true); rumbleFor(m.idx(e.defender), 0.1, 0.25, 50); break;
      case 'miss': audio.whiff(e.punch.power ? 1 : 0.4); break;
      case 'parry':
        audio.punch(0.8, false, true); audio.clang && audio.clang(0.6);
        pop(m.idx(e.fighter), 'ПАРИРОВАНИЕ!', 'gold');
        effects.burst(e.point, new THREE.Vector3(0, 1, 0), 8, 'sweat', 0.8);
        rumbleFor(m.idx(e.fighter), 0.5, 0.8, 120);
        break;
      case 'power': {
        const fi = m.idx(e.fighter);
        pop(fi, `⚡ ${e.name.toUpperCase()}!`, 'gold');
        arena.cheer(0.6);
        audio.roar(0.5);
        if (e.id === 'berserk' || e.id === 'vampire') flash(0.5);
        if (e.id === 'storm' || e.id === 'quake') audio.say(e.name + '!', { interrupt: true, rate: 1.15 });
        effects.burst(e.fighter.pose.chest, new THREE.Vector3(0, 1, 0), 14, e.id === 'vampire' || e.id === 'berserk' ? 'blood' : 'sweat', 0.7);
        rumbleFor(fi, 0.6, 0.6, 200);
        break;
      }
      case 'powerNotReady': pop(m.idx(e.fighter), 'СПОСОБНОСТЬ ЕЩЁ НЕ ГОТОВА', 'small'); break;
      case 'quake':
        director.shake(0.16); impactFx(0.8); audio.crash && audio.crash(0.8); audio.punch(1.6, true, false);
        app.props && app.props.burstDebris(e.point.clone().add(new THREE.Vector3(0, 0.05, 0)), 12, 0x2b3550, 0.1, 3);
        break;
      case 'quakeHit': pop(m.idx(e.fighter), 'ЗЕМЛЕТРЯСЕНИЕ!', 'gold'); arena.cheer(1); break;
      case 'stormEnd': pop(m.idx(e.fighter), 'УРАГАН!', 'gold'); director.shake(0.08); arena.cheer(0.8); break;
      case 'perfectDodge':
        if (e.fighter.power === 'ghost') ghostTrail(e.fighter);
        pop(m.idx(e.fighter), 'ИДЕАЛЬНЫЙ УВОРОТ — БЕЙ!', 'gold');
        audio.whiff(1.2); m.slow(0.3, 0.45);
        if (chance(0.3)) audio.say(LINES.perfect[(Math.random() * 2) | 0], { rate: 1.2 });
        break;
      case 'dodge': if (!e.perfect) audio.whiff(0.5); break;
      case 'dazed':
        pop(m.idx(e.fighter), `ОГЛУШЁН ${e.dur.toFixed(1)}с`, 'small');
        arena.cheer(0.3);
        break;
      case 'grab': pop(m.idx(e.fighter), 'ЗАХВАТ', 'small'); audio.punch(0.3, true, true); break;
      case 'grabBreak': pop(m.idx(e.fighter), 'ВЫРВАЛСЯ', 'small'); break;
      case 'toss': pop(m.idx(e.fighter), 'БРОСОК!', 'gold'); audio.whiff(1); arena.cheer(0.5); break;
      case 'throwOut': pop(m.idx(e.fighter), 'ЗА КАНАТЫ!', 'gold'); arena.cheer(1); break;
      case 'ringOut':
        centerMsg(`<div class="big red">ВЫЛЕТ С РИНГА!</div>`, 1600);
        audio.roar(1.2); arena.cheer(1.3);
        audio.say(LINES.ringOut[(Math.random() * 3) | 0], { interrupt: true });
        break;
      case 'ropeBounce': audio.thudRope && audio.thudRope(); break;
      case 'land': {
        audio.punch(1.3, true, false);
        director.shake(e.table ? 0.12 : 0.06);
        rumbleFor(m.idx(e.fighter), 1, 1, 400);
        effects.burst(e.fighter.pose.pelvis, new THREE.Vector3(0, 1, 0), 10, 'sweat', 0.5);
        break;
      }
      case 'tableBreak':
        app.props && app.props.breakTable(e.table);
        impactFx(1);
        audio.crash && audio.crash();
        centerMsg(`<div class="big gold">ЧЕРЕЗ СТОЛ!</div>`, 1800);
        audio.roar(1.5); arena.cheer(1.5);
        audio.say(LINES.table[(Math.random() * 3) | 0], { interrupt: true });
        m.stats[1 - m.idx(e.fighter)].tables++;
        break;
      case 'dive': pop(m.idx(e.fighter), 'ПРЫЖОК!', 'gold'); arena.cheer(1); audio.say(LINES.dive[(Math.random() * 2) | 0], { interrupt: true }); break;
      case 'diveHit':
        audio.punch(1.6, true, false); director.shake(0.12); centerMsg(`<div class="big gold">В ЯБЛОЧКО!</div>`, 1500); audio.roar(1.4);
        rumbleFor(m.idx(e.target), 1, 1, 500);
        break;
      case 'diveMiss': audio.punch(1.2, true, false); pop(m.idx(e.fighter), 'МИМО…', 'small'); director.shake(0.08); break;
      case 'pullWeapon': pop(m.idx(e.fighter), `ДОСТАЛ: ${e.item.def.name.toUpperCase()}`, 'gold'); arena.cheer(0.8); audio.roar(0.6); break;
      case 'pickup': pop(m.idx(e.fighter), `ПОДОБРАЛ: ${e.item.def.name.toUpperCase()}`, 'small'); break;
      case 'drop': break;
      case 'whoosh': audio.whiff(e.heavy ? 1.4 : 0.9); break;
      case 'weaponHit': {
        const di = m.idx(e.defender), ai = 1 - di;
        audio.weapon ? audio.weapon(e.weapon, e.raw / 20) : audio.punch(1.4, false, false);
        hitFx(e.point, e.attacker.pose.chest, e.defender.pose.chest, e.raw / 10, e.raw > 12);
        director.shake(Math.min(0.14, 0.03 + e.raw * 0.004));
        impactFx(0.4 + e.raw / 40);
        arena.cheer(0.4 + e.raw * 0.03);
        rumbleFor(di, 1, 1, 250); rumbleFor(ai, 0.4, 0.6, 120);
        if (m.isHuman(di)) flash(0.9);
        if (e.heavy && e.raw > 22) { audio.say(LINES.weapon[(Math.random() * 3) | 0], { interrupt: true }); pop(ai, 'СОКРУШАЮЩИЙ!', 'gold'); }
        break;
      }
      case 'weaponBlock': audio.weapon ? audio.weapon(e.weapon, 0.4) : audio.punch(0.8, false, true); break;
      case 'weaponBreak':
        pop(m.idx(e.fighter), 'ОРУЖИЕ СЛОМАНО!', 'small');
        app.props && app.props.burstDebris(e.point, 10, 0x8a9099, 0.1, 3);
        audio.crash && audio.crash(0.6);
        break;
      case 'knockdown':
        audio.roar(1.2); arena.cheer(1.2);
        centerMsg(`<div class="big red">НОКДАУН!</div>`, 1400);
        rumbleFor(m.idx(e.fighter), 1, 1, 600);
        director.shake(0.1);
        break;
      case 'getup': pop(m.idx(e.fighter), 'ВСТАЛ!', 'gold'); arena.cheer(0.5); break;
      case 'taunt': arena.cheer(0.4); break;
      case 'bell': audio.bell(e.count); break;
      case 'fightStart': centerMsg(`<div class="big gold">ДЕРИТЕСЬ!</div>`, 1500); audio.say('Деритесь!', { interrupt: true }); document.getElementById('overlay').innerHTML = ''; break;
      case 'secret':
        centerMsg(`<div class="big gold" style="font-size:64px">СЕКРЕТНЫЙ ПРИЁМ:<br>${esc(e.name.toUpperCase())}!</div>`, 2400);
        audio.roar(0.8); arena.cheer(0.9);
        if (e.id === 'rage') { audio.say('Он в ярости!', { interrupt: true }); impactFx(0.8); }
        break;
      case 'combo':
        pop(m.idx(e.fighter), `КОМБО «${e.name}»!`, 'gold');
        audio.roar(0.7); arena.cheer(0.8); impactFx(0.4);
        break;
      case 'kickStart': break;
      case 'kickMiss': audio.whiff(0.8); break;
      case 'kickHit': {
        const di = m.idx(e.defender);
        audio.punch(e.raw / 10, e.kick !== 'high', false);
        hitFx(e.point, e.attacker.pose.pelvis, e.defender.pose.chest, e.raw / 10, false);
        director.shake(0.02 + e.raw * 0.003);
        rumbleFor(di, 0.8, 0.8, 150);
        if (e.kick === 'high') { pop(1 - di, 'ХАЙ-КИК!', 'gold'); impactFx(0.5); }
        if (e.kick === 'low') pop(1 - di, 'ПОДСЕЧКА!', 'small');
        break;
      }
      case 'kickBlock': audio.punch(0.6, true, true); break;
      case 'specialStart': if (e.id === 'execution') { audio.say('Казнь!', { interrupt: true }); } break;
      case 'specialHit':
        audio.punch(1.6, false, false); audio.roar(1.2); arena.cheer(1.3);
        hitFx(e.point, e.attacker.pose.chest, e.defender.pose.head, e.raw / 9, true);
        director.shake(0.1); impactFx(0.9);
        centerMsg(`<div class="big ${e.signature ? 'red' : 'gold'}">${esc(e.name.toUpperCase())}!</div>`, 1500);
        rumbleFor(m.idx(e.defender), 1, 1, 400);
        break;
      case 'sigStart':
        centerMsg(`<div class="big gold" style="font-size:70px">ФИРМЕННЫЙ:<br>${esc(e.name.toUpperCase())}</div>`, 1400);
        audio.roar(1); impactFx(0.6);
        break;
      case 'sigFail': pop(m.idx(e.fighter), e.reason === 'range' ? 'ФИРМЕННЫЙ: СЛИШКОМ ДАЛЕКО' : e.reason === 'block' ? 'ФИРМЕННЫЙ ЗАБЛОКИРОВАН' : 'ФИРМЕННЫЙ СОРВАЛСЯ', 'small'); break;
      case 'sigCounter': pop(1 - m.idx(e.fighter), 'ФИРМЕННЫЙ ОТБИТ!', 'gold'); audio.roar(1); break;
      case 'sigNotReady': break;
      case 'tugStart': audio.say('Медвежьи объятия!', { interrupt: true }); break;
      case 'tugPress': audio.tick(); break;
      case 'tugEnd':
        centerMsg(`<div class="big ${e.att ? 'red' : 'gold'}">${e.att ? 'ЗАДУШИЛ!' : 'ВЫРВАЛСЯ!'}</div>`, 1500);
        audio.roar(1.2); arena.cheer(1.2);
        break;
      case 'collapse': pop(m.idx(e.fighter), 'ВЫДОХСЯ!', 'small'); arena.cheer(0.5); break;
      case 'roundStart':
        centerMsg(`<div class="big gold">РАУНД ${e.round}</div>`, 2200);
        audio.bell(2); audio.say(`Раунд ${e.round}!`, { interrupt: true });
        break;
      case 'ko':
        centerMsg(`<div class="big red">НОКАУТ!</div>`, 4500);
        audio.roar(1.8); arena.cheer(1.6); audio.bell(4);
        audio.say(`Нокаут! Раунд за ${e.winner.def.nick}!`, { interrupt: true });
        break;
    }
  }
  m.events.length = 0;
}

// ghostly afterimage: a short burst of pale particles along the body
function ghostTrail(f) {
  const P = f.pose;
  for (const pt of [P.head, P.chest, P.pelvis, P.glove[0], P.glove[1], P.knee[0], P.knee[1]]) effects.burst(pt, new THREE.Vector3(0, 0.2, 0), 4, 'ghost', 0.15);
}
function impactFx(a) { grade.uniforms.impact.value = Math.min(1, grade.uniforms.impact.value + a); }
function flash(a) { flashEl.style.opacity = a; setTimeout(() => (flashEl.style.opacity = 0), 120); }

// context prompt for a human player
function promptFor(f, opp) {
  const W = app.match.world;
  const dev = app.match.controllers[app.match.idx(f)].device;
  const act = dev && dev.type === 'kb' ? 'G' : 'L3';
  const atk = dev && dev.type === 'kb' ? 'J' : '□';
  if (f.state === 'perched') return `${atk} — ПРЫЖОК на соперника · ${act} — спрыгнуть`;
  if (f.state === 'grab') return `Направление + ${atk} — БРОСОК`;
  if (f.state === 'choke' || f.state === 'choked') return 'ЖМИ □ / J КАК МОЖНО БЫСТРЕЕ!';
  if ((f.sig || 0) >= 100 && f.state === 'idle') return `${dev && dev.type === 'kb' ? 'R' : 'L1+R1'} — ФИРМЕННЫЙ: ${SIGNATURES[f.def.signature].name}`;
  if (f.state === 'grabbed') return 'Жми кнопки, чтобы вырваться!';
  if (f.state === 'dazed') return 'Оглушён! Жми кнопки!';
  if (f.state !== 'idle') return '';
  if (f.weapon) return `${atk} — удар · ${dev && dev.type === 'kb' ? 'I' : '△'} — мощный удар · ${act} — бросить оружие`;
  for (const it of W.items) if (!it.held && it.onGround && Math.hypot(it.pos.x - f.pos.x, it.pos.z - f.pos.z) < 0.85) return `${act} — подобрать: ${it.def.name}`;
  if (opp && !opp.isDown && Math.hypot(opp.pos.x - f.pos.x, opp.pos.z - f.pos.z) < 0.95) return `${act} — ЗАХВАТ`;
  const z = f.zone;
  if (z === 'floor') {
    const outside = Math.max(Math.abs(f.pos.x), Math.abs(f.pos.z)) - (3.3);
    if (outside < 0.6) return `${act} — залезть на ринг · под рингом что-то лежит…`;
  }
  if (z === 'apron') return `${act} — пролезть на ринг`;
  if (z === 'ring') {
    if (W.nearCorner(f.pos, 0.85) >= 0) return `${act} — залезть на угол`;
    if (W.ropeDist(f.pos.x, f.pos.z) < 0.5) return `${act} — вылезти с ринга`;
  }
  return '';
}

function hudUpdate() {
  const m = app.match;
  const c = app.hudCache;
  const set = (id, prop, val) => {
    const key = id + prop;
    if (c[key] === val) return;
    c[key] = val;
    const e = document.getElementById(id);
    if (e) { if (prop === 'text') e.textContent = val; else if (prop === 'html') e.innerHTML = val; else e.style[prop] = val; }
  };
  set('tm', 'text', fmtClock(m.fightTime));
  set('rdl', 'text', `РАУНД ${m.round} · ДО ${m.toWin} ${m.toWin === 1 ? 'ПОБЕДЫ' : 'ПОБЕД'}`);
  // shared tug-of-war bar for the choke
  const tugEl = document.getElementById('tug');
  if (m.tug && tugEl) {
    const T = m.tug;
    if (!tugEl.firstChild) {
      const [a, b] = m.fighters;
      tugEl.innerHTML = `<div class="tug"><div class="tugtitle">МЕДВЕЖЬИ ОБЪЯТИЯ — ЖМИ □ (J) БЫСТРЕЕ!</div>
        <div class="tugrow"><b class="tl">${esc(a.def.nick)}</b><div class="tugbar"><div class="tugfill" id="tugfill"></div><div class="tugmid"></div><div class="tugmark" id="tugmark"></div></div><b class="tr">${esc(b.def.nick)}</b></div>
        <div class="tugsub" id="tugsub"></div></div>`;
    }
    // bar coordinate: -20 = fully to fighter 0 (left), +20 = fighter 1 (right)
    const bar = m.idx(T.att) === 0 ? -T.pos : T.pos;
    const pct = 50 + (bar / 20) * 50;
    document.getElementById('tugmark').style.left = `${pct}%`;
    const fill = document.getElementById('tugfill');
    fill.style.left = `${Math.min(50, pct)}%`; fill.style.width = `${Math.abs(pct - 50)}%`;
    fill.style.background = bar < 0 ? 'var(--red)' : 'var(--blue)';
    document.getElementById('tugsub').textContent = `${Math.abs(T.pos)} / 20 · ${T.pos >= 0 ? T.att.def.nick + ' душит' : T.def.def.nick + ' вырывается'}`;
  } else if (tugEl && tugEl.firstChild) tugEl.innerHTML = '';
  for (let i = 0; i < 2; i++) {
    const f = m.fighters[i], o = m.fighters[1 - i];
    set('hp' + i, 'width', `${Math.round(f.hp)}%`);
    f.ghostHP = f.ghostHP === undefined ? f.hp : Math.max(f.hp, f.ghostHP - 0.25);
    set('hpg' + i, 'width', `${Math.round(f.ghostHP)}%`);
    set('stv' + i, 'width', `${Math.round(f.stamina)}%`);
    set('stc' + i, 'width', `${Math.round(f.maxStamina)}%`);
    set('sgv' + i, 'width', `${Math.round(f.sig || 0)}%`);
    const full = (f.sig || 0) >= 100;
    if (c['sgf' + i] !== full) { c['sgf' + i] = full; const e = document.getElementById('sg' + i); if (e) e.classList.toggle('full', full); }
    set('dots' + i, 'html', Array.from({ length: m.toWin }, (_, k) => `<i class="${k < m.wins[i] ? 'on' : ''}"></i>`).join(''));
    let status = '';
    if (f.state === 'dazed') status = `<span class="dz">ОГЛУШЁН ${Math.max(0, f.daze).toFixed(1)}с</span>`;
    if (f.rageT > 0) status += `<span class="rg">ЯРОСТЬ ${f.rageT.toFixed(0)}с</span>`;
    if ((f.sig || 0) >= 100) status += `<span class="cw">ФИРМЕННЫЙ ГОТОВ</span>`;
    else if (f.counterWindow > 0) status = '<span class="cw">КОНТРАТАКА ГОТОВА</span>';
    if (f.weapon) status += `<span class="wp">${esc(f.weapon.def.name)} ${'▮'.repeat(Math.max(0, f.weapon.hp))}</span>`;
    set('stat' + i, 'html', status);
    const P = POWERS[f.power];
    if (P) {
      let pl = `⚡ ${P.name}`;
      if (P.kind === 'active') pl += f.powerCD > 0 ? ` · ${Math.ceil(f.powerCD)}с` : ' · ГОТОВО';
      else if (f.power === 'wind') pl += f.windUsed ? ' · использовано' : '';
      else if (f.power === 'chin') pl += f.chinUsed ? ' · использовано' : '';
      else if (f.power === 'berserk' && f.hp < 30) pl += ' · АКТИВЕН';
      if (f.vampT > 0) pl += ` · ${f.vampT.toFixed(0)}с`;
      set('pw' + i, 'text', pl);
      const on = (P.kind === 'active' && f.powerCD <= 0) || (f.power === 'berserk' && f.hp < 30) || f.vampT > 0;
      if (c['pwon' + i] !== on) { c['pwon' + i] = on; const e = document.getElementById('pw' + i); if (e) e.classList.toggle('on', on); }
    }
    if (m.isHuman(i) && S.hud === 'full') set('prompt' + i, 'text', promptFor(f, o));
    else set('prompt' + i, 'text', '');
    // get-up mini game
    const g = m.getups[i];
    const box = document.getElementById('getup' + i);
    if (g && g.human && !g.quick && g.t > 0.8) {
      if (!box.firstChild) {
        box.innerHTML = `<div class="getup ${i === 0 ? 'gl' : 'gr'}">
          <div class="col"><div class="track"><div class="zone" id="gz${i}0"></div><div class="marker" id="gm${i}0"></div></div>L2</div>
          <div class="prog"><div style="text-align:center;font-weight:800;font-size:18px">ВСТАВАЙ!</div><div class="b"><i id="gp${i}"></i></div><div style="font-size:12px;opacity:.8;text-align:center">Метки в зелёные зоны<br>(L2 / R2 · Q / E)</div></div>
          <div class="col"><div class="track"><div class="zone" id="gz${i}1"></div><div class="marker" id="gm${i}1"></div></div>R2</div></div>`;
      }
      for (let k = 0; k < 2; k++) {
        const z = g.zones[k];
        const zone = document.getElementById(`gz${i}${k}`), mk = document.getElementById(`gm${i}${k}`);
        zone.style.bottom = `${(z.c - g.width) * 100}%`; zone.style.height = `${g.width * 200}%`;
        mk.style.bottom = `calc(${(z.v || 0) * 100}% - 3px)`;
        mk.classList.toggle('in', !!z.in);
      }
      document.getElementById('gp' + i).style.width = `${Math.round(g.progress * 100)}%`;
    } else if (box && box.firstChild) box.innerHTML = '';
  }
}

function statLines(s) {
  return [`${s.landed} / ${s.thrown}`, Math.round(s.dmg), s.kicks, s.combos, s.signatures, s.counters, s.weaponHits, s.ringouts, s.dives, s.tables, s.parries, s.kd];
}
const STAT_NAMES = ['Попаданий / ударов', 'Урон', 'Удары ногами', 'Комбо', 'Фирменные', 'Встречные', 'Удары оружием', 'Вылеты с ринга', 'Прыжки с угла', 'Сломано столов', 'Парирования', 'Нокдауны'];

function showResults() {
  const m = app.match;
  const r = m.result;
  app.resultsShown = true;
  uiRoot.innerHTML = '';
  const s = el('div', 'screen');
  const p = el('div', 'panel results');
  const rows = STAT_NAMES.map((n, i) => `<tr><td>${statLines(m.stats[0])[i]}</td><td class="k">${n}</td><td>${statLines(m.stats[1])[i]}</td></tr>`).join('');
  p.innerHTML = `<div class="sub">ПОБЕДИТЕЛЬ</div><div class="win">${esc(r.winner.def.name)} «${esc(r.winner.def.nick)}»</div>
    <div class="how">Счёт по раундам ${m.wins[0]} : ${m.wins[1]} · последний раунд — ${esc(r.method.toLowerCase())}, ${fmtClock(r.time)}</div>
    <table><tr><td style="font-size:18px">${esc(m.fighters[0].def.nick)}</td><td class="k">ИТОГИ</td><td style="font-size:18px">${esc(m.fighters[1].def.nick)}</td></tr>${rows}</table>`;
  s.appendChild(p);
  drawMenu(s, [
    { label: 'Реванш', onSelect: () => startFight(app.last) },
    { label: 'Выбрать других бойцов', onSelect: () => startSelect() },
    { label: 'Главное меню', onSelect: () => toMenu() },
  ]);
  uiRoot.appendChild(s);
}

function toMenu() {
  cleanupMatch();
  director.mode = 'orbit';
  show('menu');
}

function pauseMenu() {
  app.paused = true;
  const s = el('div', 'screen');
  s.style.background = 'rgba(0,0,0,.55)';
  s.innerHTML = `<div class="title">ПАУЗА</div>`;
  s.id = 'pausep';
  uiRoot.appendChild(s);
  drawMenu(s, [
    { label: 'Продолжить', onSelect: () => resume() },
    { label: 'Камера: сменить вид', onSelect: () => toast('Камера: ' + director.cyclePreset()) },
    { label: 'Громкость', value: () => `${Math.round(S.volume * 100)}%`, onLeft: () => { S.volume = clamp(Math.round((S.volume - 0.1) * 10) / 10, 0, 1); audio.setVolume(S.volume); saveSettings(); }, onRight: () => { S.volume = clamp(Math.round((S.volume + 0.1) * 10) / 10, 0, 1); audio.setVolume(S.volume); saveSettings(); } },
    { label: 'Реванш (начать заново)', onSelect: () => startFight(app.last) },
    { label: 'Выйти в главное меню', onSelect: () => toMenu() },
  ]);
}
function resume() {
  app.paused = false;
  const p = document.getElementById('pausep');
  if (p) p.remove();
  menuItems = [];
}

// ------------------------------------------------------------------ per-screen input
function screenInput(dt) {
  const scr = app.screen;
  if (scr === 'loading' || scr === 'loadingFight') return;
  if (scr === 'splash') {
    const any = input.joinPressed().length || input.keysPressed.size || [...input.pads.values()].some((p) => p.buttons.some((b, i) => b && !p.prev[i]));
    if (any) { audio.init(); show('menu'); }
    return;
  }
  if (scr === 'menu') { navMenu(menuAll(dt)); return; }
  if (scr === 'padtest') {
    const NAMES = ['✕', '○', '□', '△', 'L1', 'R1', 'L2', 'R2', 'Share', 'Options', 'L3', 'R3', '↑', '↓', '←', '→', 'PS', 'Touch'];
    const box = document.getElementById('padlist');
    const pads = input.allPads();
    if (box) box.innerHTML = pads.length ? pads.map((p) => `<div style="margin-bottom:10px"><b>#${p.index + 1} ${esc(padLabel(p.kind))}</b> ${p.active ? '<span style="color:#5fff9a">активен</span>' : p.known ? '<span style="color:#ffd84a">нажми любую кнопку</span>' : '<span style="color:#ff8080">неизвестное устройство (игнорируется, пока не нажата кнопка)</span>'}<br><span style="opacity:.7;font-size:12px">${esc(p.id)} · mapping: ${esc(p.mapping || 'нет')}</span><br>${NAMES.map((n, i) => `<span style="display:inline-block;min-width:44px;margin:2px;padding:2px 6px;border-radius:4px;background:${p.buttons[i] ? '#e0b84a' : 'rgba(255,255,255,.08)'};color:${p.buttons[i] ? '#111' : '#ddd'}">${n}</span>`).join('')}<br>Стики: ${(p.axes || []).slice(0, 4).map((a) => a.toFixed(2)).join(' · ')}</div>`).join('') : 'Геймпады не найдены. Подключи DualSense / DualShock по USB или Bluetooth и нажми на нём любую кнопку.';
    if (input.keysPressed.has('Escape') || input.keysPressed.has('Backspace') || [...input.pads.values()].some((p) => p.buttons[1] && !p.prev[1])) show('settings');
    return;
  }
  if (scr === 'settings') { navMenu(menuAll(dt), () => show('menu')); return; }
  if (scr === 'controls') { const m = menuAll(dt); if (m.back || m.confirm) show('menu'); return; }
  if (scr === 'prefight') { navMenu(menuAll(dt), () => { show('select'); app.sel[0].ready = app.sel[1].ready = false; drawSelect(); }); return; }
  if (scr === 'join') { joinInput(dt); return; }
  if (scr === 'select') { selectInput(dt); return; }
  if (scr === 'fight') { fightScreenInput(dt); return; }
}

function joinInput(dt) {
  let changed = false;
  for (const d of allDevices()) {
    const m = input.menuInput(d, dt);
    const slotIdx = app.slots.findIndex((s) => s && s.type === 'human' && sameDev(s.device, d));
    if (m.confirm) {
      const full = app.slots.every((s) => s);
      if (slotIdx >= 0 && full) { startSelect(); return; }
      if (slotIdx < 0) {
        const free = app.slots.findIndex((s) => !s);
        if (free >= 0) { app.slots[free] = { type: 'human', device: d }; changed = true; audio.tick(); }
      }
    }
    if (m.back) {
      if (slotIdx >= 0) { if (app.mode === 'pvc') app.slots = [null, { type: 'cpu' }]; else app.slots[slotIdx] = null; changed = true; }
      else { show('menu'); return; }
    }
    if (app.mode === 'pvc' && slotIdx >= 0 && (m.left || m.right)) { app.slots = [app.slots[1], app.slots[0]]; changed = true; }
  }
  if (changed) {
    drawSlots();
    const sub = document.querySelector('.screen .sub');
    if (sub && app.slots.every((s) => s)) sub.innerHTML = 'Готово! <b>✕ / Enter</b> — к выбору бойцов';
  }
}

function selectInput(dt) {
  let changed = false;
  const per = new Map();
  for (const d of allDevices()) per.set(d.type === 'kb' ? 'kb' : 'p' + d.index, input.menuInput(d, dt));
  const anyM = { up: false, down: false, left: false, right: false, confirm: false, back: false };
  for (const m of per.values()) for (const k of Object.keys(anyM)) anyM[k] = anyM[k] || m[k];
  const used = new Set();
  for (let i = 0; i < 2; i++) {
    const ctrl = selectController(i);
    if (!ctrl) continue;
    const key = ctrl === 'any' ? 'any' : ctrl.type === 'kb' ? 'kb' : 'p' + ctrl.index;
    if (used.has(key)) continue;
    const m = ctrl === 'any' ? anyM : per.get(key);
    if (!m) continue;
    const st = app.sel[i];
    if (!st.ready) {
      if (m.left || m.right) { st.idx = (st.idx + (m.right ? 1 : -1) + ROSTER.length) % ROSTER.length; refreshPreviewFighter(i); changed = true; audio.tick(); used.add(key); }
      if (m.up || m.down) { st.w = (st.w + (m.down ? 1 : -1) + WEAPON_LIST.length) % WEAPON_LIST.length; changed = true; audio.tick(); used.add(key); }
      if (m.prev || m.next) { st.p = (st.p + (m.next ? 1 : -1) + POWER_LIST.length) % POWER_LIST.length; changed = true; audio.tick(); used.add(key); }
      if (m.confirm) { st.ready = true; changed = true; audio.punch(0.6, false, false); used.add(key); }
      if (m.back) {
        used.add(key);
        const other = app.sel[1 - i];
        const otherCtrl = selectController(1 - i);
        if (other.ready && (otherCtrl === ctrl || (ctrl !== 'any' && otherCtrl && otherCtrl !== 'any' && sameDev(otherCtrl, ctrl)) || app.mode === 'cvc')) { other.ready = false; changed = true; }
        else { cleanupMatch(); show(app.mode === 'cvc' ? 'menu' : 'join'); return; }
      }
    } else if (m.back && app.slots[i].type === 'human') { st.ready = false; changed = true; used.add(key); }
  }
  if (changed) drawSelect();
  if (app.sel[0].ready && app.sel[1].ready) show('prefight');
}

function fightScreenInput(dt) {
  const m = app.match;
  if (!m) return;
  const devs = humanDevices();
  const ctrlDevs = devs.length ? devs : allDevices();
  if (app.resultsShown) { navMenu(menuAll(dt)); return; }
  if (app.paused) {
    const mm = { up: false, down: false, left: false, right: false, confirm: false, back: false, start: false };
    for (const d of ctrlDevs) { const x = input.menuInput(d, dt); for (const k in mm) mm[k] = mm[k] || x[k]; if (x.confirm) mm.dev = d; }
    if (mm.start || mm.back) { resume(); return; }
    navMenu(mm);
    return;
  }
  for (const d of ctrlDevs) {
    const fi = input.fightInput(d);
    if (fi.pressed.pause) { pauseMenu(); return; }
    let cam = false;
    if (d.type === 'kb') cam = input.keysPressed.has('Tab');
    else { const p = input.pads.get(d.index); cam = p && (input.btnPressed(p, 8) || input.btnPressed(p, 17)); }
    if (cam) toast('Камера: ' + director.cyclePreset());
    if ((fi.pressed.confirm || (d.type === 'kb' && input.keysPressed.has('Enter'))) && m.phase === 'intro') m.skipIntro = true;
  }
}

function buildHumanInputs() {
  const m = app.match;
  const res = [null, null], trig = [[0, 0], [0, 0]];
  for (let i = 0; i < 2; i++) {
    const c = m.controllers[i];
    if (c.type !== 'human') continue;
    res[i] = input.fightInput(c.device);
    trig[i] = input.triggers(c.device);
  }
  if (app.pending) for (let i = 0; i < 2; i++) if (res[i] && app.pending[i]) for (const k in app.pending[i]) res[i].pressed[k] = res[i].pressed[k] || app.pending[i][k];
  if (app.pendingTok) for (let i = 0; i < 2; i++) if (res[i] && app.pendingTok[i]) res[i].tokens = [...app.pendingTok[i], ...(res[i].tokens || [])];
  return { res, trig };
}

// ------------------------------------------------------------------ main loop
let last = performance.now();
let time = 0;
function frame(now) {
  requestAnimationFrame(frame);
  const dt = Math.max(0, Math.min(0.05, (now - last) / 1000));
  last = now;
  time += dt;
  input.poll();
  screenInput(dt);
  const m = app.match;
  if (m && app.screen === 'fight' && !app.paused) {
    const { res, trig } = buildHumanInputs();
    app.acc += dt * m.timeScale;
    let steps = 0;
    while (app.acc >= STEP && steps < 12) {
      m.update(STEP, res, trig);
      for (const r of res) if (r) { r.pressed = {}; r.tokens = []; }
      app.acc -= STEP; steps++;
    }
    app.pending = steps === 0 ? res.map((r) => (r ? { ...r.pressed } : null)) : null;
    app.pendingTok = steps === 0 ? res.map((r) => (r ? [...(r.tokens || [])] : [])) : null;
    if (app.acc > STEP * 12) app.acc = 0;
    handleEvents();
    if (!app.resultsShown) hudUpdate();
    if (m.phase === 'result' && !app.resultsShown) { app.resultT += dt; if (app.resultT > 1.0) showResults(); }
    audio.setCrowd(arena.excite);
  } else if (app.preview) updatePreview(dt, time);

  // camera
  if (m && app.screen === 'fight') {
    const ctx = { a: m.fighters[0], b: m.fighters[1] };
    if (m.phase === 'intro') { ctx.mode = 'orbit'; ctx.radius = 5.0; ctx.height = 2.1; }
    else if ((m.phase === 'ko' && m.phaseT > 1.5) || m.phase === 'result') { ctx.mode = 'winner'; ctx.focus = m.result.winner; }
    else ctx.mode = 'fight';
    director.update(dt, ctx);
  } else if (app.screen === 'select' || app.screen === 'prefight') director.update(dt, { mode: 'select' });
  else director.update(dt, { mode: 'orbit' });

  for (const ch of app.chars) if (ch && ch.fighter) updateCharacter(ch, ch.fighter);
  if (app.match) updateMarkers(time); else if (markers.length) clearMarkers();
  if (app.props && m) app.props.update(dt, m.fighters);
  arena.update(dt, time);
  effects.update(dt);
  grade.uniforms.time.value = time;
  grade.uniforms.impact.value = Math.max(0, grade.uniforms.impact.value - dt * 3);
  composer.render(dt);
  input.endFrame();
}

show('loading');
requestAnimationFrame(frame);
preloadAll((p) => { const t = document.getElementById('loadtxt'); if (t) t.textContent = `Загрузка бойцов… ${Math.round(p * 100)}%`; })
  .then(() => show('splash'))
  .catch((e) => { uiRoot.innerHTML = `<div class="screen"><div class="title">Ошибка загрузки</div><div class="sub">${esc(e.message || e)}</div></div>`; console.error(e); });

window.__game = { app, S, startFight, startSelect, show, director, input, ROSTER };
