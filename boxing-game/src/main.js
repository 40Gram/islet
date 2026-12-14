import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import { ROSTER, DEFAULT_SETTINGS, DIFFICULTY, STEP, TRAITS, GAME_TITLE } from './config.js';
import { InputManager, padLabel } from './input.js';
import { Fighter, blankInput } from './fighter.js';
import { Match } from './match.js';
import { FighterModel } from './model.js';
import { Arena } from './arena.js';
import { CameraDirector } from './camera.js';
import { Effects } from './effects.js';
import { Audio } from './audio.js';
import { injectCSS, el, esc, fighterCard, rosterDots, fmtClock, glyphs } from './ui.js';
import { pick, chance, clamp } from './mathutil.js';

// ------------------------------------------------------------------ settings
function loadSettings() {
  try { return { ...DEFAULT_SETTINGS, voice: true, ...JSON.parse(localStorage.getItem('titleshot.settings') || '{}') }; }
  catch (e) { return { ...DEFAULT_SETTINGS, voice: true }; }
}
function saveSettings() { try { localStorage.setItem('titleshot.settings', JSON.stringify(S)); } catch (e) { /* ignore */ } }
const S = loadSettings();

// ------------------------------------------------------------------ renderer
injectCSS();
const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
renderer.outputColorSpace = THREE.SRGBColorSpace;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.05;
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
function applyQuality() {
  const pr = S.quality === 'high' ? Math.min(2, window.devicePixelRatio) : S.quality === 'medium' ? Math.min(1.25, window.devicePixelRatio) : 0.85;
  renderer.setPixelRatio(pr);
  renderer.shadowMap.enabled = S.quality !== 'low';
}
applyQuality();
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);
document.body.appendChild(el('div', 'vignette'));
const flashEl = el('div', 'flash');
document.body.appendChild(flashEl);
const uiRoot = el('div'); uiRoot.id = 'ui';
document.body.appendChild(uiRoot);

const scene = new THREE.Scene();
scene.background = new THREE.Color(0x05060a);
scene.fog = new THREE.FogExp2(0x05060a, 0.028);
const pmrem = new THREE.PMREMGenerator(renderer);
scene.environment = pmrem.fromScene(new RoomEnvironment(), 0.04).texture;
scene.environmentIntensity = 0.32;

const camera = new THREE.PerspectiveCamera(40, window.innerWidth / window.innerHeight, 0.05, 120);
window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setSize(window.innerWidth, window.innerHeight);
});

const arena = new Arena(scene, S.quality);
const director = new CameraDirector(camera);
const effects = new Effects(scene);
const audio = new Audio();
audio.setVolume(S.volume); audio.voice = S.voice;
const input = new InputManager();

// ------------------------------------------------------------------ app state
const app = {
  screen: 'splash',
  mode: 'pvc',
  slots: [null, null],   // {type:'human', device} | {type:'cpu'}
  sel: [{ idx: 0, ready: false }, { idx: 1, ready: false }],
  menuIndex: 0,
  match: null,
  models: [null, null, null],
  previewFighters: null,
  pending: null,         // accumulated pressed flags until a logic step consumes them
  acc: 0,
  paused: false,
  resultsShown: false,
  hudCache: {},
  lastDefs: null,
  breakSkipped: false,
};

input.onConnect = (gp, on) => {
  toast(on ? `Подключён: ${padLabel(gp ? input.pads.get(gp.index)?.kind || 'generic' : 'generic')}` : 'Геймпад отключён');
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
// merged menu input from every device
function menuAll(dt) {
  const out = { up: false, down: false, left: false, right: false, confirm: false, back: false, start: false, alt: false, alt2: false, dev: null };
  for (const d of allDevices()) {
    const m = input.menuInput(d, dt);
    for (const k of Object.keys(m)) if (m[k]) { out[k] = true; if (k === 'confirm' || !out.dev) out.dev = d; }
  }
  return out;
}

// ------------------------------------------------------------------ models
function setModel(slot, fighter) {
  const old = app.models[slot];
  if (old) { scene.remove(old.group); old.dispose(); }
  if (!fighter) { app.models[slot] = null; return; }
  const m = new FighterModel(fighter, S.quality);
  scene.add(m.group);
  app.models[slot] = m;
}

function setupPreview() {
  const a = new Fighter(ROSTER[app.sel[0].idx], 0);
  const b = new Fighter(ROSTER[app.sel[1].idx], 1);
  a.place(-0.95, 0.2, Math.PI / 2 - 0.5);
  b.place(0.95, 0.2, -Math.PI / 2 + 0.5);
  for (const f of [a, b]) { f.setState('scripted'); f.forcedMove = { target: null, faceYaw: f.yaw }; }
  app.previewFighters = [a, b];
  setModel(0, a); setModel(1, b);
}

function updatePreview(dt, t) {
  const pf = app.previewFighters;
  if (!pf) return;
  for (let i = 0; i < 2; i++) {
    const f = pf[i];
    f.update(dt, blankInput(), null, null);
    f.computePose(null, t, dt);
  }
}

function refreshPreviewFighter(i) {
  const pf = app.previewFighters;
  if (!pf) return;
  const f = new Fighter(ROSTER[app.sel[i].idx], i);
  const old = pf[i];
  f.place(old.pos.x, old.pos.z, old.yaw);
  f.setState('scripted'); f.forcedMove = { target: null, faceYaw: old.yaw };
  pf[i] = f;
  setModel(i, f);
}

// ------------------------------------------------------------------ screens
function show(screen) {
  app.screen = screen;
  app.menuIndex = 0;
  uiRoot.innerHTML = '';
  app.hudCache = {};
  render[screen] && render[screen]();
}

let menuItems = [];
function drawMenu(container, items) {
  menuItems = items;
  const m = el('div', 'menu');
  items.forEach((it, i) => {
    const d = el('div', 'item' + (i === app.menuIndex ? ' sel' : '') + (it.disabled ? ' disabled' : ''));
    d.innerHTML = `<span>${esc(it.label)}</span>${it.value !== undefined ? `<span class="val">${esc(it.value())}</span>` : ''}`;
    d.addEventListener('mouseenter', () => { app.menuIndex = i; refreshMenu(); });
    d.addEventListener('click', () => { audio.init(); app.menuIndex = i; it.onSelect ? it.onSelect() : it.onRight && it.onRight(); refreshMenu(); });
    m.appendChild(d);
  });
  container.appendChild(m);
  app.menuEl = m;
}
function refreshMenu() {
  if (!app.menuEl) return;
  [...app.menuEl.children].forEach((d, i) => {
    const it = menuItems[i];
    d.className = 'item' + (i === app.menuIndex ? ' sel' : '') + (it.disabled ? ' disabled' : '');
    if (it.value !== undefined) d.querySelector('.val').textContent = it.value();
  });
}
function navMenu(m, onBack) {
  if (!menuItems.length) return;
  if (m.up) { app.menuIndex = (app.menuIndex - 1 + menuItems.length) % menuItems.length; refreshMenu(); audio.tick(); }
  if (m.down) { app.menuIndex = (app.menuIndex + 1) % menuItems.length; refreshMenu(); audio.tick(); }
  const it = menuItems[app.menuIndex];
  if (m.left && it.onLeft) { it.onLeft(); refreshMenu(); audio.tick(); }
  if (m.right && it.onRight) { it.onRight(); refreshMenu(); audio.tick(); }
  if (m.confirm && !it.disabled) { (it.onSelect || it.onRight || (() => {}))(m.dev); refreshMenu(); }
  if (m.back && onBack) onBack();
}

const cycle = (arr, cur, dir) => arr[(arr.indexOf(cur) + dir + arr.length) % arr.length];
const ROUNDS = [1, 3, 4, 6, 8, 10, 12];
const LENGTHS = [60, 90, 120, 180];
const DIFFS = Object.keys(DIFFICULTY);
const QUAL = ['high', 'medium', 'low'];

function settingsItems() {
  return [
    { label: 'Раунды', value: () => S.rounds, onLeft: () => { S.rounds = cycle(ROUNDS, S.rounds, -1); saveSettings(); }, onRight: () => { S.rounds = cycle(ROUNDS, S.rounds, 1); saveSettings(); } },
    { label: 'Длительность раунда', value: () => fmtClock(S.roundLength), onLeft: () => { S.roundLength = cycle(LENGTHS, S.roundLength, -1); saveSettings(); }, onRight: () => { S.roundLength = cycle(LENGTHS, S.roundLength, 1); saveSettings(); } },
    { label: 'Сложность компьютера', value: () => DIFFICULTY[S.difficulty].name, onLeft: () => { S.difficulty = cycle(DIFFS, S.difficulty, -1); saveSettings(); }, onRight: () => { S.difficulty = cycle(DIFFS, S.difficulty, 1); saveSettings(); } },
    { label: 'Интерфейс в бою', value: () => (S.hud === 'full' ? 'Полный' : 'Минимальный'), onLeft: () => { S.hud = S.hud === 'full' ? 'minimal' : 'full'; saveSettings(); }, onRight: () => { S.hud = S.hud === 'full' ? 'minimal' : 'full'; saveSettings(); } },
    { label: 'Громкость', value: () => `${Math.round(S.volume * 100)}%`, onLeft: () => { S.volume = clamp(Math.round((S.volume - 0.1) * 10) / 10, 0, 1); audio.setVolume(S.volume); saveSettings(); }, onRight: () => { S.volume = clamp(Math.round((S.volume + 0.1) * 10) / 10, 0, 1); audio.setVolume(S.volume); saveSettings(); } },
    { label: 'Голос диктора и рефери', value: () => (S.voice ? 'Вкл' : 'Выкл'), onLeft: () => { S.voice = !S.voice; audio.voice = S.voice; saveSettings(); }, onRight: () => { S.voice = !S.voice; audio.voice = S.voice; saveSettings(); } },
    { label: 'Вибрация геймпада', value: () => (S.rumble ? 'Вкл' : 'Выкл'), onLeft: () => { S.rumble = !S.rumble; saveSettings(); }, onRight: () => { S.rumble = !S.rumble; saveSettings(); } },
    { label: 'Качество графики', value: () => ({ high: 'Высокое', medium: 'Среднее', low: 'Низкое' }[S.quality]), onLeft: () => { S.quality = cycle(QUAL, S.quality, -1); saveSettings(); applyQuality(); }, onRight: () => { S.quality = cycle(QUAL, S.quality, 1); saveSettings(); applyQuality(); } },
  ];
}

const render = {
  splash() {
    const s = el('div', 'screen');
    s.innerHTML = `<div class="logo">${GAME_TITLE}<small>БОКС · ЛОКАЛЬНЫЙ МУЛЬТИПЛЕЕР</small></div><div class="splash">Нажмите любую кнопку на геймпаде, Enter или кликните</div>`;
    s.addEventListener('click', () => { audio.init(); show('menu'); });
    uiRoot.appendChild(s);
  },
  menu() {
    const s = el('div', 'screen');
    s.innerHTML = `<div class="logo">${GAME_TITLE}<small>БОКС · ЛОКАЛЬНЫЙ МУЛЬТИПЛЕЕР</small></div>`;
    drawMenu(s, [
      { label: 'Игрок против компьютера', onSelect: () => { app.mode = 'pvc'; show('join'); } },
      { label: 'Игрок против игрока', onSelect: () => { app.mode = 'pvp'; show('join'); } },
      { label: 'Компьютер против компьютера', onSelect: () => { app.mode = 'cvc'; app.slots = [{ type: 'cpu' }, { type: 'cpu' }]; startSelect(); } },
      { label: 'Управление', onSelect: () => show('controls') },
      { label: 'Настройки', onSelect: () => show('settings') },
    ]);
    const pads = input.connectedPads();
    const h = el('div', 'hint', pads.length ? `Геймпады: ${pads.map((p) => padLabel(p.kind)).join(', ')}` : 'Геймпад не найден — подключите DualSense/DualShock и нажмите любую кнопку на нём');
    s.appendChild(h);
    uiRoot.appendChild(s);
  },
  settings() {
    const s = el('div', 'screen');
    s.innerHTML = `<div class="title">НАСТРОЙКИ</div>`;
    drawMenu(s, [...settingsItems(), { label: 'Назад', onSelect: () => show(app.returnTo || 'menu') }]);
    s.appendChild(el('div', 'hint', '◀ ▶ — изменить значение · <b>○ / Esc</b> — назад'));
    uiRoot.appendChild(s);
  },
  controls() {
    const s = el('div', 'screen');
    s.innerHTML = `<div class="title">УПРАВЛЕНИЕ</div>
    <div class="panel controls" style="margin-top:18px">
      <div>
        <h3>ГЕЙМПАД (PS5 / PS4)</h3>
        <div class="row"><b>Левый стик</b><span>Передвижение по рингу</span></div>
        <div class="row"><b>Правый стик</b><span>Уклоны: ◀ ▶ в сторону, ▼ нырок, ▲ отклон назад</span></div>
        <div class="row"><b>□</b><span>Джеб</span></div>
        <div class="row"><b>△</b><span>Кросс (прямой задней)</span></div>
        <div class="row"><b>✕ / ○</b><span>Боковой передней / задней рукой</span></div>
        <div class="row"><b>R2 + □/✕ · △/○</b><span>Апперкот передней · задней</span></div>
        <div class="row"><b>L1 + удар</b><span>Удар в корпус</span></div>
        <div class="row"><b>R1 + удар</b><span>Силовой удар: медленнее, но мощнее</span></div>
        <div class="row"><b>L2</b><span>Блок головы · <b>L2 + L1</b> — блок корпуса</span></div>
        <div class="row"><b>L3 / R3</b><span>Финт / Клинч (вплотную)</span></div>
        <div class="row"><b>Крестовина ▲</b><span>Дразнилка (на дистанции)</span></div>
        <div class="row"><b>Share / Touchpad</b><span>Сменить камеру</span></div>
        <div class="row"><b>Options</b><span>Пауза</span></div>
      </div>
      <div>
        <h3>КЛАВИАТУРА</h3>
        <div class="row"><b>W A S D</b><span>Передвижение</span></div>
        <div class="row"><b>Q / E</b><span>Уклон влево / вправо</span></div>
        <div class="row"><b>C / X</b><span>Нырок / отклон назад</span></div>
        <div class="row"><b>J · I</b><span>Джеб · Кросс</span></div>
        <div class="row"><b>K · L</b><span>Боковой передней · задней</span></div>
        <div class="row"><b>U · O</b><span>Апперкот передней · задней</span></div>
        <div class="row"><b>Shift + удар</b><span>Силовой удар</span></div>
        <div class="row"><b>V + удар</b><span>Удар в корпус</span></div>
        <div class="row"><b>Пробел</b><span>Блок · <b>Пробел + V</b> — блок корпуса</span></div>
        <div class="row"><b>F · G · T</b><span>Финт · Клинч · Дразнилка</span></div>
        <div class="row"><b>Tab · Esc</b><span>Камера · Пауза</span></div>
        <h3 style="margin-top:14px">НОКДАУН</h3>
        <div style="opacity:.85">Держите <b>L2</b> и <b>R2</b> (на клавиатуре <b>Q</b> и <b>E</b>) так, чтобы белые метки были в зелёных зонах — тогда боксёр поднимется до счёта «10».</div>
        <h3 style="margin-top:14px">СОВЕТЫ</h3>
        <div style="opacity:.85">Удар во время замаха соперника — <b>контрудар</b> (больше урона). Промахи сжигают выносливость. Удары по корпусу снижают её максимум. Апперкот наказывает нырок, боковой — неподвижную голову.</div>
      </div>
    </div>`;
    s.appendChild(el('div', 'hint', '<b>○ / Esc</b> — назад'));
    uiRoot.appendChild(s);
  },
  join() {
    if (app.mode === 'pvp') app.slots = [null, null];
    else app.slots = [null, { type: 'cpu' }];
    const s = el('div', 'screen');
    s.innerHTML = `<div class="title">${app.mode === 'pvp' ? 'ИГРОК ПРОТИВ ИГРОКА' : 'ИГРОК ПРОТИВ КОМПЬЮТЕРА'}</div>
      <div class="sub">Нажмите <b>✕</b> на геймпаде (или <b>Enter</b> на клавиатуре), чтобы занять угол${app.mode === 'pvc' ? ' · ◀ ▶ — сменить угол' : ''}</div>
      <div class="slots"><div class="slot red" id="slot0"></div><div class="slot blue" id="slot1"></div></div>`;
    s.appendChild(el('div', 'hint', '<b>○ / Esc</b> — выйти из угла / назад · когда оба угла заняты — <b>✕ / Enter</b> для продолжения'));
    uiRoot.appendChild(s);
    drawSlots();
  },
  select() {
    const s = el('div', 'select');
    s.innerHTML = `<div class="card" id="card0"></div><div class="card blue" id="card1"></div>`;
    uiRoot.appendChild(s);
    const r = el('div', 'roster'); r.id = 'roster';
    uiRoot.appendChild(r);
    drawSelect();
  },
  prefight() {
    const s = el('div', 'screen');
    const a = ROSTER[app.sel[0].idx], b = ROSTER[app.sel[1].idx];
    s.innerHTML = `<div class="title">${esc(a.nick)} <span style="opacity:.5">vs</span> ${esc(b.nick)}</div><div class="sub">Параметры боя</div>`;
    const items = settingsItems().slice(0, 3);
    if (!app.slots.some((x) => x.type === 'cpu')) items.splice(2, 1);
    drawMenu(s, [...items, { label: '▶  В БОЙ!', onSelect: () => startFight() }]);
    app.menuIndex = items.length; refreshMenu();
    s.appendChild(el('div', 'hint', '<b>○ / Esc</b> — назад к выбору бойцов'));
    uiRoot.appendChild(s);
  },
  fight() {
    const h = el('div', 'hud');
    h.innerHTML = `
      <div class="top">
        <div class="side left" id="side0"></div>
        <div class="clock"><div class="rd" id="rd"></div><div class="tm" id="tm"></div></div>
        <div class="side right" id="side1"></div>
      </div>
      <div class="pops"><div class="popcol" id="pop0"></div><div class="popcol right" id="pop1"></div></div>
      <div class="center" id="center"></div>
      <div id="overlay"></div>`;
    uiRoot.appendChild(h);
    for (let i = 0; i < 2; i++) {
      const side = document.getElementById('side' + i);
      const f = app.match.fighters[i];
      side.innerHTML = `
        <div class="name">${i === 0 ? '<span class="tag red">КРАСНЫЙ</span>' : ''}${esc(f.def.nick)}${i === 1 ? '<span class="tag blue">СИНИЙ</span>' : ''}</div>
        <div class="bars">
          <div class="lbl">ВЫНОСЛИВОСТЬ</div>
          <div class="b st" id="st${i}"><i class="cap" id="stc${i}"></i><i class="v" id="stv${i}"></i></div>
          <div class="full-only" style="display:flex;flex-direction:column;gap:4px">
            <div class="lbl">ГОЛОВА</div><div class="b thin hp"><i class="v" id="hp${i}"></i></div>
            <div class="lbl">КОРПУС</div><div class="b thin bd"><i class="v" id="bd${i}"></i></div>
          </div>
        </div>`;
      if (S.hud !== 'full') side.querySelector('.full-only').style.display = 'none';
    }
  },
};

function drawSlots() {
  for (let i = 0; i < 2; i++) {
    const d = document.getElementById('slot' + i);
    if (!d) continue;
    const sl = app.slots[i];
    const corner = `<div class="corner">${i === 0 ? 'КРАСНЫЙ УГОЛ' : 'СИНИЙ УГОЛ'}</div>`;
    if (!sl) d.innerHTML = `${corner}<div class="wait">Нажмите ✕ / Enter</div>`;
    else if (sl.type === 'cpu') d.innerHTML = `${corner}<div class="dev">🤖 Компьютер</div><div class="sub">${esc(DIFFICULTY[S.difficulty].name)}</div>`;
    else d.innerHTML = `${corner}<div class="dev">🎮 ${esc(devName(sl.device))}</div><div class="sub">Игрок ${i + 1}</div>`;
  }
}

function startSelect() {
  app.sel[0].ready = false; app.sel[1].ready = false;
  if (app.sel[0].idx === app.sel[1].idx) app.sel[1].idx = (app.sel[0].idx + 1) % ROSTER.length;
  // clear any old match models
  app.match = null;
  setModel(2, null);
  setupPreview();
  show('select');
}

function selectController(i) {
  // returns the device that controls slot i in the select screen, or 'any'
  const sl = app.slots[i];
  if (sl.type === 'human') return sl.device;
  // CPU slot: controlled by the first human whose own pick is done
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
    const ctrlName = sl.type === 'cpu' ? 'КОМПЬЮТЕР' : devName(sl.device).toUpperCase();
    const prompt = ctrl ? `◀ ▶ выбор · ${g.confirm} — готово` : 'ожидание…';
    card.innerHTML = fighterCard(ROSTER[app.sel[i].idx], i, { ready: app.sel[i].ready, prompt, ctrl: ctrlName });
  }
  const r = document.getElementById('roster');
  if (r) r.innerHTML = rosterDots(app.sel[0].idx, app.sel[1].idx);
}

// ------------------------------------------------------------------ fight
function startFight(sameDefs) {
  const defs = sameDefs || [ROSTER[app.sel[0].idx], ROSTER[app.sel[1].idx]];
  app.lastDefs = defs;
  const controllers = app.slots.map((sl) => (sl.type === 'cpu' ? { type: 'cpu', difficulty: S.difficulty } : { type: 'human', device: sl.device }));
  app.match = new Match(defs, controllers, { rounds: S.rounds, roundLength: S.roundLength, difficulty: S.difficulty });
  app.previewFighters = null;
  setModel(0, app.match.fighters[0]);
  setModel(1, app.match.fighters[1]);
  setModel(2, app.match.ref);
  app.acc = 0; app.paused = false; app.resultsShown = false; app.pending = null;
  director.mode = 'fight';
  show('fight');
  showIntro();
}

function showIntro() {
  const m = app.match;
  const ov = document.getElementById('overlay');
  const [a, b] = m.fighters;
  ov.innerHTML = `<div class="intro">
    <div class="ic red"><div class="lbl">КРАСНЫЙ УГОЛ</div><div class="nm">${esc(a.def.name)}</div><div class="nick">«${esc(a.def.nick)}» · ${esc(a.def.record)}</div></div>
    <div class="ic blue"><div class="lbl">СИНИЙ УГОЛ</div><div class="nm">${esc(b.def.name)}</div><div class="nick">«${esc(b.def.nick)}» · ${esc(b.def.record)}</div></div>
  </div>
  <div class="hint">${esc(S.rounds)} раунд(ов) по ${fmtClock(S.roundLength)} · ✕ / Enter — пропустить</div>`;
  audio.say(`В красном углу, ${a.def.name}, по прозвищу ${a.def.nick}! В синем углу, ${b.def.name}, ${b.def.nick}!`, { interrupt: true, rate: 1.1 });
  arena.cheer(0.8);
}

function humanDevices() {
  return app.slots.filter((s) => s && s.type === 'human').map((s) => s.device);
}

function pop(side, text, cls = '') {
  const c = document.getElementById('pop' + side);
  if (!c) return;
  const p = el('div', 'pop ' + cls, esc(text));
  c.appendChild(p);
  setTimeout(() => p.remove(), 950);
  while (c.children.length > 4) c.firstChild.remove();
}

function centerMsg(html, ms = 1500) {
  const c = document.getElementById('center');
  if (!c) return;
  c.innerHTML = html;
  clearTimeout(app.centerTimer);
  if (ms) app.centerTimer = setTimeout(() => { if (c) c.innerHTML = ''; }, ms);
}

function rumbleFor(fIdx, strong, weak, ms) {
  if (!S.rumble || !app.match) return;
  const c = app.match.controllers[fIdx];
  if (c.type === 'human') input.rumble(c.device, strong, weak, ms);
}

const COUNT_WORDS = ['', 'Раз', 'Два', 'Три', 'Четыре', 'Пять', 'Шесть', 'Семь', 'Восемь', 'Девять', 'Десять'];

function handleEvents() {
  const m = app.match;
  for (const e of m.events) {
    switch (e.type) {
      case 'hit': {
        const di = m.idx(e.defender), ai = 1 - di;
        const k = e.dmg / 12;
        audio.punch(k, e.punch.body, false);
        const dir = new THREE.Vector3().subVectors(e.defender.pose.head, e.attacker.pose.head).setY(0).normalize();
        if (!e.punch.body) {
          effects.burst(e.point, dir, 4 + Math.round(k * 8), 'sweat', 0.6 + k * 0.6);
          if (e.defender.cut > 0.3 && e.dmg > 10) effects.burst(e.point, dir, 3 + Math.round(k * 4), 'blood', 0.7);
        } else effects.burst(e.point, dir, 3, 'sweat', 0.5);
        director.shake(Math.min(0.06, 0.01 + e.dmg * 0.0025));
        arena.cheer(0.05 + e.dmg * 0.012 + (e.counter ? 0.15 : 0));
        rumbleFor(di, Math.min(1, 0.3 + k * 0.6), 0.6, 90 + e.dmg * 6);
        rumbleFor(ai, 0.1, 0.35, 50);
        if (e.counter) pop(ai, 'КОНТРУДАР!', 'gold');
        else if (e.dmg > 16) pop(ai, e.punch.power ? 'СИЛОВОЙ!' : 'ТОЧНО!', 'small');
        if (e.defender.rocked && !e.knockdown && chance(0.3)) pop(di, 'ПОТРЯСЁН', 'small');
        if (m.isHuman(di) && e.dmg > 12) { flashEl.style.opacity = Math.min(0.9, e.dmg / 30); setTimeout(() => (flashEl.style.opacity = 0), 120); }
        break;
      }
      case 'block':
        audio.punch(e.dmg / 12, e.punch.body, true);
        rumbleFor(m.idx(e.defender), 0.1, 0.25, 50);
        break;
      case 'miss':
        audio.whiff(e.punch.power ? 1 : 0.4);
        break;
      case 'slip':
        pop(m.idx(e.fighter), 'УКЛОН', 'small');
        break;
      case 'knockdown':
        audio.roar(1.2); arena.cheer(1.2);
        centerMsg(`<div class="big red">НОКДАУН!</div>`, 1600);
        audio.say(e.fighter.def.nick + ' на канвасе!', { interrupt: true });
        rumbleFor(m.idx(e.fighter), 1, 1, 600);
        director.shake(0.1);
        break;
      case 'count':
        centerMsg(`<div class="count">${e.n}</div>`, 900);
        audio.tick();
        audio.say(COUNT_WORDS[e.n] || String(e.n), { rate: 1.2, pitch: 0.7 });
        break;
      case 'getup':
        pop(m.idx(e.fighter), 'ПОДНИМАЕТСЯ!', 'gold');
        arena.cheer(0.6);
        break;
      case 'box':
        centerMsg(`<div class="big">БОКС!</div>`, 900);
        audio.say('Бокс!', { interrupt: true, rate: 1.2 });
        break;
      case 'clinch':
        pop(m.idx(e.fighter), 'КЛИНЧ', 'small');
        break;
      case 'break':
        audio.say('Брейк!', { rate: 1.3 });
        break;
      case 'secondWind':
        pop(m.idx(e.fighter), 'ВТОРОЕ ДЫХАНИЕ!', 'gold');
        break;
      case 'taunt':
        arena.cheer(0.35);
        break;
      case 'feint':
        break;
      case 'bell':
        audio.bell(e.count);
        break;
      case 'roundStart':
        centerMsg(`<div class="big gold">РАУНД ${e.round}</div>`, 2200);
        audio.say(`Раунд ${e.round}!`, { interrupt: true });
        document.getElementById('overlay').innerHTML = '';
        break;
      case 'roundEnd':
        centerMsg(`<div class="big">КОНЕЦ РАУНДА ${e.round}</div>`, 2600);
        arena.cheer(0.4);
        break;
      case 'ko':
        centerMsg(`<div class="big red">НОКАУТ!</div>`, 4000);
        audio.roar(1.6); arena.cheer(1.5); audio.bell(4);
        audio.say(`Нокаут! Побеждает ${e.winner.def.name}!`, { interrupt: true });
        break;
      case 'tko':
        centerMsg(`<div class="big red">ТЕХНИЧЕСКИЙ НОКАУТ!</div>`, 4000);
        audio.roar(1.4); arena.cheer(1.4); audio.bell(4);
        audio.say(`Рефери останавливает бой! Побеждает ${e.winner.def.name}!`, { interrupt: true });
        break;
      case 'decision': {
        const r = e.result;
        audio.say(r.winner ? `${r.method}. Победитель — ${r.winner.def.name}!` : 'Ничья!', { interrupt: true });
        audio.roar(1.2); arena.cheer(1.2);
        break;
      }
    }
  }
  m.events.length = 0;
}

function hudUpdate() {
  const m = app.match;
  const c = app.hudCache;
  const set = (id, prop, val) => {
    const key = id + prop;
    if (c[key] === val) return;
    c[key] = val;
    const e = document.getElementById(id);
    if (e) { if (prop === 'text') e.textContent = val; else e.style[prop] = val; }
  };
  set('rd', 'text', m.round ? `РАУНД ${m.round} / ${m.totalRounds}` : 'ПРЕДСТАВЛЕНИЕ');
  set('tm', 'text', fmtClock(m.clock));
  for (let i = 0; i < 2; i++) {
    const f = m.fighters[i];
    set('stv' + i, 'width', `${Math.round(f.stamina)}%`);
    set('stc' + i, 'width', `${Math.round(f.maxStamina)}%`);
    set('hp' + i, 'width', `${Math.max(0, Math.round(f.headHP))}%`);
    set('bd' + i, 'width', `${Math.max(0, Math.round(f.bodyHP))}%`);
    const low = f.stamina < 25;
    if (c['low' + i] !== low) { c['low' + i] = low; const e = document.getElementById('st' + i); if (e) e.classList.toggle('low', low); }
  }
  // knockdown mini-game
  const ov = document.getElementById('overlay');
  if (!ov) return;
  const K = m.kd;
  if (m.phase === 'knockdown' && K && K.human && !K.success && K.count >= 2 && !K.tko) {
    if (!document.getElementById('getup')) {
      ov.innerHTML = `<div class="center" style="justify-content:flex-end"><div class="getup" id="getup">
        <div class="col"><div class="track"><div class="zone" id="gz0"></div><div class="marker" id="gm0"></div></div>L2</div>
        <div class="prog"><div style="text-align:center;font-weight:800;font-size:18px">ПОДНИМАЙСЯ!</div><div class="b"><i id="gp"></i></div><div style="font-size:13px;opacity:.8;text-align:center">Держи обе метки в зелёных зонах<br>(L2 / R2 · клавиши Q / E)</div></div>
        <div class="col"><div class="track"><div class="zone" id="gz1"></div><div class="marker" id="gm1"></div></div>R2</div>
      </div></div>`;
    }
    for (let i = 0; i < 2; i++) {
      const z = K.zones[i];
      const zone = document.getElementById('gz' + i), mk = document.getElementById('gm' + i);
      zone.style.bottom = `${(z.c - K.width) * 100}%`; zone.style.height = `${K.width * 200}%`;
      mk.style.bottom = `calc(${(z.v || 0) * 100}% - 3px)`;
      mk.classList.toggle('in', !!z.in);
    }
    document.getElementById('gp').style.width = `${Math.round(K.progress * 100)}%`;
  } else if (document.getElementById('getup')) ov.innerHTML = '';

  // between rounds
  if (m.phase === 'break' && !document.getElementById('breakp')) showBreak();
  if (m.phase !== 'break' && document.getElementById('breakp')) ov.innerHTML = '';
  if (m.phase === 'break') {
    const t = document.getElementById('breakt');
    if (t) t.textContent = Math.max(0, Math.ceil(12 - m.phaseT));
  }
}

function roundStatsTable(rows, colsA, colsB) {
  return rows.map((r, i) => `<tr><td>${colsA[i]}</td><td class="k">${r}</td><td>${colsB[i]}</td></tr>`).join('');
}

function statLines(s) {
  return [`${s.landed} / ${s.thrown}`, `${s.jabL} / ${s.jabT}`, `${s.powL} / ${s.powT}`, s.head, s.body, s.counters, s.blocked, s.kd];
}
const STAT_NAMES = ['Попаданий / ударов', 'Джебы', 'Силовые', 'В голову', 'В корпус', 'Контрудары', 'Заблокировано', 'Нокдауны'];

function cornerTip(f, s, o) {
  const tips = [];
  if (f.stamina < 40) tips.push('Ты устал — меньше махай впустую, работай джебом и держи дистанцию.');
  if (s.body < 3) tips.push('Бей по корпусу! Это снижает его выносливость к поздним раундам.');
  if (o.counters > 3) tips.push('Он ловит тебя на встречных — финти (L3) и не бросай одиночные силовые.');
  if (s.thrown > 0 && s.landed / s.thrown < 0.25) tips.push('Слишком много промахов. Подойди ближе и бросай комбинации.');
  if (f.headHP < 45) tips.push('Тебя потрясли. Закрывайся (L2), двигайся, при опасности — клинч (R3).');
  if (o.rocked || o.headHP < 40) tips.push('Он еле стоит! Дави, бросай силовые (R1) — время для нокаута.');
  if (!tips.length) tips.push('Всё по плану. Работай джебом, ищи контрудар после его промаха.');
  return tips[0];
}

function showBreak() {
  const m = app.match;
  const r = m.round - 1;
  const [a, b] = m.fighters;
  const sa = m.stats[0][r], sb = m.stats[1][r];
  const ov = document.getElementById('overlay');
  const tipA = cornerTip(a, sa, sb), tipB = cornerTip(b, sb, sa);
  const cards = m.judges.map((j) => { const c = j.cards[r]; return `<div>${esc(j.name)}<b>${c[0]} – ${c[1]}</b></div>`; }).join('');
  const humanTips = [0, 1].filter((i) => m.isHuman(i));
  ov.innerHTML = `<div class="center" style="pointer-events:auto"><div class="panel break" id="breakp">
    <div class="title" style="text-align:center;font-size:34px">ПЕРЕРЫВ · РАУНД ${m.round} ИЗ ${m.totalRounds}</div>
    <table>
      <tr><td style="font-size:20px">${esc(a.def.nick)}</td><td class="k"></td><td style="font-size:20px">${esc(b.def.nick)}</td></tr>
      ${roundStatsTable(STAT_NAMES, statLines(sa), statLines(sb))}
    </table>
    <div class="sub" style="margin-top:12px">Судейские записки за раунд</div>
    <div class="cards">${cards}</div>
    ${humanTips.map((i) => `<div class="tip"><b>Тренер (${i === 0 ? 'красный' : 'синий'} угол):</b> ${esc(i === 0 ? tipA : tipB)}</div>`).join('')}
    <div class="sub" style="margin-top:14px">Следующий раунд через <b id="breakt">12</b> · ✕ / Enter — начать сразу</div>
  </div></div>`;
}

function showResults() {
  const m = app.match;
  const r = m.result;
  app.resultsShown = true;
  uiRoot.innerHTML = '';
  const tot = [0, 1].map((i) => m.stats[i].reduce((acc, s) => {
    for (const k of Object.keys(s)) acc[k] = (acc[k] || 0) + s[k];
    return acc;
  }, {}));
  const s = el('div', 'screen');
  const winName = r.winner ? `${r.winner.def.name} «${r.winner.def.nick}»` : 'НИЧЬЯ';
  const how = r.byKO ? `${r.method} · раунд ${r.round}, ${fmtClock(r.time)}` : r.method;
  const cards = r.totals ? `<div class="cards">${m.judges.map((j, i) => `<div>${esc(j.name)}<b>${r.totals[i][0]} – ${r.totals[i][1]}</b></div>`).join('')}</div>` : '';
  const p = el('div', 'panel results');
  p.innerHTML = `<div class="sub">ПОБЕДИТЕЛЬ</div><div class="win">${esc(winName)}</div><div class="how">${esc(how)}${r.detail ? ' · ' + esc(r.detail) : ''}</div>
    ${cards}
    <table>
      <tr><td style="font-size:18px">${esc(m.fighters[0].def.nick)}</td><td class="k">ИТОГИ БОЯ</td><td style="font-size:18px">${esc(m.fighters[1].def.nick)}</td></tr>
      ${roundStatsTable(STAT_NAMES, statLines(tot[0]), statLines(tot[1]))}
    </table>`;
  s.appendChild(p);
  drawMenu(s, [
    { label: 'Реванш', onSelect: () => { startFight(app.lastDefs); } },
    { label: 'Выбрать других бойцов', onSelect: () => { startSelect(); } },
    { label: 'Главное меню', onSelect: () => { toMenu(); } },
  ]);
  uiRoot.appendChild(s);
  menuItems = menuItems; // keep
}

function toMenu() {
  app.match = null;
  setModel(0, null); setModel(1, null); setModel(2, null);
  app.previewFighters = null;
  director.mode = 'orbit';
  show('menu');
}

function pauseMenu() {
  app.paused = true;
  const ov = document.getElementById('overlay');
  if (!ov) return;
  ov.innerHTML = '';
  const s = el('div', 'screen');
  s.style.background = 'rgba(0,0,0,.55)';
  s.innerHTML = `<div class="title">ПАУЗА</div>`;
  drawMenu(s, [
    { label: 'Продолжить', onSelect: () => resume() },
    { label: 'Камера: сменить вид', onSelect: () => toast('Камера: ' + director.cyclePreset()) },
    { label: 'Громкость', value: () => `${Math.round(S.volume * 100)}%`, onLeft: () => { S.volume = clamp(Math.round((S.volume - 0.1) * 10) / 10, 0, 1); audio.setVolume(S.volume); saveSettings(); }, onRight: () => { S.volume = clamp(Math.round((S.volume + 0.1) * 10) / 10, 0, 1); audio.setVolume(S.volume); saveSettings(); } },
    { label: 'Начать бой заново', onSelect: () => startFight(app.lastDefs) },
    { label: 'Выйти в главное меню', onSelect: () => toMenu() },
  ]);
  s.id = 'pausep';
  uiRoot.appendChild(s);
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
  if (scr === 'splash') {
    const any = input.joinPressed().length || input.keysPressed.size || [...input.pads.values()].some((p) => p.buttons.some((b, i) => b && !p.prev[i]));
    if (any) { audio.init(); show('menu'); }
    return;
  }
  if (scr === 'menu') { navMenu(menuAll(dt)); return; }
  if (scr === 'settings') { navMenu(menuAll(dt), () => show(app.returnTo || 'menu')); return; }
  if (scr === 'controls') { const m = menuAll(dt); if (m.back || m.confirm) show('menu'); return; }
  if (scr === 'prefight') { navMenu(menuAll(dt), () => startSelect()); return; }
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
      if (slotIdx >= 0) { app.slots[slotIdx] = app.mode === 'pvp' ? null : (slotIdx === 0 ? null : null); if (app.mode === 'pvc') app.slots = [null, { type: 'cpu' }]; changed = true; }
      else { show('menu'); return; }
    }
    if (app.mode === 'pvc' && slotIdx >= 0 && (m.left || m.right)) {
      app.slots = [app.slots[1], app.slots[0]];
      changed = true;
    }
  }
  if (changed) {
    drawSlots();
    const full = app.slots.every((s) => s);
    const sub = document.querySelector('.screen .sub');
    if (sub && full) sub.innerHTML = 'Готово! Нажмите <b>✕ / Enter</b>, чтобы перейти к выбору бойцов';
  }
}

function selectInput(dt) {
  let changed = false;
  // menu inputs per device, computed once per frame
  const per = new Map();
  for (const d of allDevices()) per.set(d.type === 'kb' ? 'kb' : 'p' + d.index, input.menuInput(d, dt));
  const anyM = { up: false, down: false, left: false, right: false, confirm: false, back: false };
  for (const m of per.values()) for (const k of Object.keys(anyM)) anyM[k] = anyM[k] || m[k];
  const used = new Set();
  for (let i = 0; i < 2; i++) {
    const ctrl = selectController(i);
    if (!ctrl) continue;
    const key = ctrl === 'any' ? 'any' : ctrl.type === 'kb' ? 'kb' : 'p' + ctrl.index;
    if (used.has(key)) continue; // one action per device per frame
    const m = ctrl === 'any' ? anyM : per.get(key);
    if (!m) continue;
    const st = app.sel[i];
    if (!st.ready) {
      if (m.left || m.right) {
        st.idx = (st.idx + (m.right ? 1 : -1) + ROSTER.length) % ROSTER.length;
        refreshPreviewFighter(i); changed = true; audio.tick(); used.add(key);
      }
      if (m.confirm) { st.ready = true; changed = true; audio.punch(0.6, false, false); used.add(key); }
      if (m.back) {
        used.add(key);
        // back out: unready the other slot this device controls, or leave the screen
        const other = app.sel[1 - i];
        const otherCtrl = selectController(1 - i);
        if (other.ready && (otherCtrl === ctrl || (ctrl !== 'any' && otherCtrl && otherCtrl !== 'any' && sameDev(otherCtrl, ctrl)) || app.mode === 'cvc')) { other.ready = false; changed = true; }
        else if (app.mode === 'cvc') { show('menu'); setModel(0, null); setModel(1, null); app.previewFighters = null; return; }
        else { show('join'); setModel(0, null); setModel(1, null); app.previewFighters = null; return; }
      }
    } else if (m.back && app.slots[i].type === 'human') {
      st.ready = false; changed = true; used.add(key);
    }
  }
  if (changed) drawSelect();
  if (app.sel[0].ready && app.sel[1].ready) { show('prefight'); }
}

function fightScreenInput(dt) {
  const m = app.match;
  if (!m) return;
  const devs = humanDevices();
  const ctrlDevs = devs.length ? devs : allDevices();
  if (app.resultsShown) { navMenu(menuAll(dt)); return; }
  if (app.paused) {
    let mm = { up: false, down: false, left: false, right: false, confirm: false, back: false, start: false };
    for (const d of ctrlDevs) { const x = input.menuInput(d, dt); for (const k in mm) mm[k] = mm[k] || x[k]; if (x.confirm) mm.dev = d; }
    if (mm.start || mm.back) { resume(); return; }
    navMenu(mm);
    return;
  }
  // global: pause / camera / skip
  for (const d of ctrlDevs) {
    const fi = input.fightInput(d);
    if (fi.pressed.pause) { pauseMenu(); return; }
    let cam = false;
    if (d.type === 'kb') cam = input.keysPressed.has('Tab');
    else { const p = input.pads.get(d.index); cam = p && (input.btnPressed(p, 8) || input.btnPressed(p, 17)); }
    if (cam) toast('Камера: ' + director.cyclePreset());
    if (fi.pressed.confirm || (d.type === 'kb' && input.keysPressed.has('Space'))) {
      if (m.phase === 'intro') m.skipIntro = true;
      if (m.phase === 'break') m.skipBreak = true;
    }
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
  // merge pressed flags so a slow-motion frame (no logic step) doesn't drop them
  if (app.pending) {
    for (let i = 0; i < 2; i++) if (res[i] && app.pending[i]) for (const k in app.pending[i]) res[i].pressed[k] = res[i].pressed[k] || app.pending[i][k];
  }
  return { res, trig };
}

// ------------------------------------------------------------------ main loop
let last = performance.now();
let time = 0;
function frame(now) {
  requestAnimationFrame(frame);
  const dt = Math.min(0.05, (now - last) / 1000);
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
      // pressed edges only on the first step
      for (const r of res) if (r) r.pressed = {};
      app.acc -= STEP; steps++;
    }
    if (steps === 0) app.pending = res.map((r) => (r ? { ...r.pressed } : null));
    else app.pending = null;
    if (app.acc > STEP * 12) app.acc = 0;
    handleEvents();
    if (!app.resultsShown) hudUpdate();
    if (m.phase === 'result' && !app.resultsShown) {
      if (!app.resultT) app.resultT = 0;
      app.resultT += dt;
      if (app.resultT > 2.5) { app.resultT = 0; showResults(); }
    }
    audio.setCrowd(arena.excite);
  } else if (app.previewFighters) {
    updatePreview(dt, time);
  }

  // camera
  if (m && app.screen === 'fight') {
    const ctx = { a: m.fighters[0], b: m.fighters[1] };
    if (m.phase === 'intro') { ctx.mode = 'orbit'; ctx.radius = 5.5; ctx.height = 2.3; }
    else if (m.phase === 'knockdown' && m.kd) { ctx.mode = 'focus'; ctx.focus = m.kd.fighter; ctx.dist = 2.4; ctx.height = 1.3; }
    else if ((m.phase === 'stoppage' || m.phase === 'result' || m.phase === 'decision') && m.result && m.result.winner) { ctx.mode = 'winner'; ctx.focus = m.result.winner; }
    else if (m.phase === 'roundEnd' || m.phase === 'break') ctx.mode = 'corner';
    else ctx.mode = 'fight';
    director.update(dt, ctx);
    // ref goes to the side opposite the camera
    if (director.refSideHint) {
      const a = m.fighters[0], b = m.fighters[1];
      const ax = new THREE.Vector3().subVectors(b.pos, a.pos).setY(0).normalize();
      const perp = new THREE.Vector3(-ax.z, 0, ax.x);
      m.refSide = perp.dot(director.side) > 0 ? -1 : 1;
    }
  } else if (app.screen === 'select' || app.screen === 'prefight') {
    director.update(dt, { mode: 'select' });
  } else {
    director.update(dt, { mode: 'orbit' });
  }

  for (const md of app.models) if (md) md.update(dt);
  arena.update(dt, time);
  effects.update(dt);
  renderer.render(scene, camera);
  input.endFrame();
}

show('splash');
requestAnimationFrame(frame);

// debug hook for automated checks
window.__game = { app, S, startFight, startSelect, show, director, input, ROSTER };
