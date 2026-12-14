// DOM overlay: styles and small helpers.
import { ROSTER, TRAITS, STYLES } from './config.js';

const CSS = `
:root { --red:#d22630; --blue:#1f6fe0; --gold:#e0b84a; --bg:rgba(8,10,18,.82); --line:rgba(255,255,255,.12); }
* { box-sizing:border-box; }
html,body { margin:0; height:100%; background:#000; overflow:hidden; font-family: 'Segoe UI', Roboto, Arial, sans-serif; color:#fff; user-select:none; }
canvas { display:block; }
#ui { position:fixed; inset:0; pointer-events:none; }
#ui .screen { position:absolute; inset:0; display:flex; flex-direction:column; align-items:center; justify-content:center; pointer-events:auto; }
.vignette { position:fixed; inset:0; pointer-events:none; background: radial-gradient(ellipse at center, rgba(0,0,0,0) 55%, rgba(0,0,0,.55) 100%); }
.flash { position:fixed; inset:0; pointer-events:none; background: radial-gradient(ellipse at center, rgba(255,40,40,0) 40%, rgba(255,30,30,.45) 100%); opacity:0; transition: opacity .25s; }
.logo { font-family: Impact, 'Arial Black', sans-serif; font-size: 108px; letter-spacing: 6px; line-height: .9; text-align:center;
  background: linear-gradient(180deg,#fff 0%,#e8e8e8 45%,#e0b84a 55%,#b88a2a 100%); -webkit-background-clip:text; background-clip:text; color:transparent;
  filter: drop-shadow(0 6px 18px rgba(0,0,0,.8)); }
.logo small { display:block; font-size: 22px; letter-spacing: 10px; color:#fff; -webkit-text-fill-color:#ddd; margin-top:10px; font-family: Arial, sans-serif; font-weight:700; }
.menu { margin-top: 34px; min-width: 420px; display:flex; flex-direction:column; gap:6px; }
.menu .item { padding: 13px 22px; background: rgba(10,12,22,.72); border-left: 4px solid transparent; font-size: 21px; font-weight: 600; letter-spacing:.5px;
  display:flex; justify-content:space-between; gap:24px; transition: all .12s; cursor:pointer; }
.menu .item.sel { background: linear-gradient(90deg, rgba(224,184,74,.95), rgba(224,184,74,.55)); color:#111; border-left-color:#fff; transform: translateX(8px); }
.menu .item .val { opacity:.9; }
.menu .item.sel .val::before { content:'◀  '; } .menu .item.sel .val::after { content:'  ▶'; }
.menu .item.disabled { opacity:.4; }
.title { font-family: Impact, 'Arial Black', sans-serif; font-size: 52px; letter-spacing: 3px; text-shadow: 0 4px 16px rgba(0,0,0,.8); }
.sub { opacity:.75; font-size: 16px; margin-top: 6px; text-align:center; }
.hint { position:absolute; bottom: 22px; left:0; right:0; text-align:center; font-size:15px; opacity:.85; text-shadow:0 2px 6px #000; }
.hint b { background: rgba(255,255,255,.14); padding: 2px 8px; border-radius: 4px; margin: 0 3px; }
.panel { background: var(--bg); border:1px solid var(--line); border-radius: 10px; padding: 22px 26px; backdrop-filter: blur(6px); }
.slots { display:flex; gap: 40px; margin-top: 30px; }
.slot { width: 360px; height: 220px; border-radius: 12px; display:flex; flex-direction:column; align-items:center; justify-content:center; gap:10px; background: var(--bg); border: 2px solid var(--line); }
.slot.red { border-color: rgba(210,38,48,.8); box-shadow: 0 0 40px rgba(210,38,48,.25) inset; }
.slot.blue { border-color: rgba(31,111,224,.8); box-shadow: 0 0 40px rgba(31,111,224,.25) inset; }
.slot .corner { font-weight:800; letter-spacing: 3px; font-size: 14px; opacity:.85; }
.slot .dev { font-size: 26px; font-weight: 700; }
.slot .wait { opacity:.6; font-size: 18px; animation: pulse 1.2s infinite; }
@keyframes pulse { 50% { opacity: .25; } }
.select { position:absolute; inset:0; display:flex; justify-content:space-between; align-items:stretch; padding: 20px 24px; pointer-events:auto; }
.card { width: 400px; max-height: calc(100vh - 40px); overflow:hidden; background: var(--bg); border-radius: 12px; padding: 14px 18px; border-top: 5px solid var(--red); display:flex; flex-direction:column; gap: 5px; align-self:center; }
.card.blue { border-top-color: var(--blue); }
.card .who { font-size: 13px; letter-spacing: 3px; opacity:.8; font-weight:700; }
.card .nm { font-family: Impact, 'Arial Black', sans-serif; font-size: 32px; letter-spacing: 1px; line-height: 1.05; }
.card .nick { color: var(--gold); font-weight: 700; font-size: 18px; }
.card .meta { font-size: 14px; opacity: .85; display:flex; flex-wrap:wrap; gap: 4px 14px; }
.card .stat { display:grid; grid-template-columns: 110px 1fr 34px; align-items:center; gap: 8px; font-size: 13px; }
.card .bar { height: 8px; background: rgba(255,255,255,.12); border-radius: 4px; overflow:hidden; }
.card .bar i { display:block; height:100%; background: linear-gradient(90deg, #e0b84a, #fff2b0); }
.card .traits { display:flex; flex-direction:column; gap: 6px; margin-top: 6px; }
.card .trait { background: rgba(255,255,255,.07); border-left: 3px solid var(--gold); padding: 4px 9px; border-radius: 4px; }
.card .trait b { display:block; font-size: 13px; } .card .trait span { font-size: 12px; opacity:.8; }
.card .arrows { display:flex; justify-content:space-between; align-items:center; font-size: 15px; margin-bottom: 4px; }
.card .ready { text-align:center; font-weight:800; font-size: 20px; padding: 8px; border-radius: 6px; background: rgba(255,255,255,.08); }
.card .ready.on { background: #2fb35a; }
.card .ctrl { font-size: 13px; opacity:.75; }
.roster { position:absolute; bottom: 24px; left: 50%; transform: translateX(-50%); display:flex; gap: 8px; }
.roster div { width: 46px; height: 8px; border-radius: 4px; background: rgba(255,255,255,.2); position:relative; }
.roster div.r::before, .roster div.b::after { content:''; position:absolute; left:0; right:0; height: 4px; border-radius: 2px; }
.roster div.r::before { top: -7px; background: var(--red); } .roster div.b::after { bottom: -7px; background: var(--blue); }
/* HUD */
.hud { position:absolute; inset:0; pointer-events:none; }
.hud .top { position:absolute; top: 18px; left: 24px; right: 24px; display:flex; align-items:flex-start; justify-content:space-between; }
.hud .side { width: 40%; display:flex; flex-direction:column; gap: 5px; }
.hud .side.right { align-items:flex-end; }
.hud .name { font-family: Impact, 'Arial Black', sans-serif; font-size: 24px; letter-spacing: 1px; text-shadow: 0 2px 8px #000; display:flex; gap: 10px; align-items:center; }
.hud .name .tag { font-family: Arial, sans-serif; font-size: 11px; font-weight: 800; letter-spacing: 2px; padding: 3px 7px; border-radius: 3px; }
.hud .tag.red { background: var(--red); } .hud .tag.blue { background: var(--blue); }
.hud .bars { width: 100%; display:flex; flex-direction:column; gap: 4px; }
.hud .b { height: 12px; background: rgba(0,0,0,.55); border: 1px solid rgba(255,255,255,.25); border-radius: 3px; overflow:hidden; position:relative; }
.hud .b.thin { height: 7px; }
.hud .b i { position:absolute; top:0; bottom:0; left:0; transition: width .12s linear; }
.hud .side.right .b i { left:auto; right:0; }
.hud .b .cap { background: rgba(255,255,255,.12); }
.hud .st i.v { background: linear-gradient(90deg,#2fd06a,#b6ff6a); }
.hud .st.low i.v { background: linear-gradient(90deg,#d0402f,#ffb36a); }
.hud .hp i.v { background: linear-gradient(90deg,#c92a2a,#ff6b6b); }
.hud .bd i.v { background: linear-gradient(90deg,#d07a1f,#ffc46b); }
.hud .lbl { font-size: 11px; opacity: .7; letter-spacing: 1px; }
.hud .clock { text-align:center; background: rgba(5,7,14,.85); padding: 8px 22px; border-radius: 8px; border:1px solid rgba(255,255,255,.15); }
.hud .clock .rd { font-size: 13px; letter-spacing: 3px; opacity: .8; font-weight: 700; }
.hud .clock .tm { font-family: Impact, 'Arial Black', sans-serif; font-size: 40px; letter-spacing: 2px; line-height: 1; }
.hud .pops { position:absolute; top: 165px; left: 0; right: 0; display:flex; justify-content:space-between; padding: 0 60px; }
.hud .popcol { display:flex; flex-direction:column; gap: 6px; width: 320px; }
.hud .popcol.right { align-items:flex-end; }
.pop { font-family: Impact, 'Arial Black', sans-serif; font-size: 28px; letter-spacing: 1px; text-shadow: 0 3px 10px #000; animation: popin .9s ease-out forwards; }
.pop.gold { color: var(--gold); } .pop.small { font-size: 20px; }
@keyframes popin { 0% { transform: scale(1.5); opacity: 0; } 12% { transform: scale(1); opacity: 1; } 75% { opacity: 1; } 100% { opacity: 0; transform: translateY(-10px); } }
.center { position:absolute; inset:0; display:flex; flex-direction:column; align-items:center; justify-content:center; pointer-events:none; }
.big { font-family: Impact, 'Arial Black', sans-serif; font-size: 120px; letter-spacing: 6px; text-shadow: 0 6px 30px rgba(0,0,0,.9); animation: bigin .5s ease-out; }
.big.gold { color: var(--gold); }
.big.red { color: #ff3b3b; }
@keyframes bigin { from { transform: scale(2.2); opacity:0; } to { transform: scale(1); opacity:1; } }
.count { font-family: Impact, 'Arial Black', sans-serif; font-size: 170px; text-shadow: 0 6px 30px #000; animation: bigin .35s ease-out; }
.getup { position:absolute; bottom: 80px; display:flex; gap: 40px; align-items:flex-end; background: var(--bg); padding: 18px 26px; border-radius: 12px; border: 1px solid var(--line); }
.getup .col { display:flex; flex-direction:column; align-items:center; gap: 8px; font-weight: 800; }
.getup .track { width: 46px; height: 220px; background: rgba(255,255,255,.08); border-radius: 6px; position:relative; overflow:hidden; border: 1px solid rgba(255,255,255,.2); }
.getup .zone { position:absolute; left:0; right:0; background: rgba(47,208,106,.55); border-top: 2px solid #5fff9a; border-bottom: 2px solid #5fff9a; }
.getup .marker { position:absolute; left: -4px; right: -4px; height: 6px; background: #fff; box-shadow: 0 0 10px #fff; border-radius: 3px; }
.getup .marker.in { background: #5fff9a; box-shadow: 0 0 14px #5fff9a; }
.getup .prog { width: 260px; display:flex; flex-direction:column; gap: 10px; align-self:center; }
.getup .prog .b { height: 16px; background: rgba(255,255,255,.12); border-radius: 8px; overflow:hidden; } .getup .prog .b i { display:block; height:100%; background: linear-gradient(90deg,#2fd06a,#b6ff6a); }
.intro { position:absolute; bottom: 70px; left: 0; right:0; display:flex; justify-content:space-between; padding: 0 60px; }
.intro .ic { background: var(--bg); padding: 16px 22px; border-radius: 10px; min-width: 340px; animation: slide .6s ease-out; }
.intro .ic.red { border-left: 6px solid var(--red); } .intro .ic.blue { border-right: 6px solid var(--blue); text-align:right; }
@keyframes slide { from { transform: translateY(40px); opacity:0; } to { transform:none; opacity:1; } }
.intro .ic .nm { font-family: Impact, 'Arial Black', sans-serif; font-size: 34px; } .intro .ic .nick { color: var(--gold); font-weight:700; }
.break { width: 880px; }
.break table, .results table { width:100%; border-collapse: collapse; font-size: 16px; }
.break td, .results td { padding: 6px 8px; border-bottom: 1px solid var(--line); text-align:center; }
.break td:first-child, .results td:first-child { color: #ff8080; font-weight:700; }
.break td:last-child, .results td:last-child { color: #8ab8ff; font-weight:700; }
.break td.k, .results td.k { color: #ccc; font-weight: 500; opacity: .85; }
.tip { margin-top: 14px; padding: 10px 14px; background: rgba(224,184,74,.12); border-left: 3px solid var(--gold); border-radius: 4px; font-size: 15px; }
.results { width: 900px; max-height: 92vh; overflow:auto; }
.results .win { font-family: Impact, 'Arial Black', sans-serif; font-size: 54px; text-align:center; color: var(--gold); }
.results .how { text-align:center; font-size: 20px; margin-bottom: 14px; }
.cards { display:flex; gap: 12px; justify-content:center; margin: 10px 0 14px; }
.cards div { background: rgba(255,255,255,.06); padding: 8px 14px; border-radius: 6px; text-align:center; font-size: 14px; }
.cards b { display:block; font-size: 20px; }
.controls { width: 980px; display:grid; grid-template-columns: 1fr 1fr; gap: 22px; font-size: 15px; }
.controls h3 { margin: 0 0 8px; color: var(--gold); letter-spacing: 1px; }
.controls .row { display:grid; grid-template-columns: 150px 1fr; gap: 10px; padding: 5px 0; border-bottom: 1px solid var(--line); }
.controls .row b { color: #fff; }
.pad-sym { display:inline-block; min-width: 22px; text-align:center; font-weight: 900; }
.toast { position:absolute; top: 18px; left: 50%; transform: translateX(-50%); background: var(--bg); padding: 10px 18px; border-radius: 8px; border: 1px solid var(--line); animation: popin 2.5s forwards; }
.splash { font-size: 20px; margin-top: 40px; animation: pulse 1.4s infinite; }

.hud .b.hpbar { height: 18px; border-radius: 4px; }
.hud .hpbar i.v { background: linear-gradient(90deg,#b81f1f,#ff5a3a 70%,#ffb36a); box-shadow: 0 0 12px rgba(255,80,40,.5); }
.hud .hpbar i.ghost { background: rgba(255,240,200,.55); }
.hud .status { min-height: 22px; display:flex; gap: 8px; font-weight: 800; font-size: 14px; letter-spacing: 1px; }
.hud .side.right .status { justify-content:flex-end; }
.hud .status .dz { color: #ffd84a; animation: pulse .5s infinite; }
.hud .status .cw { color: #5fff9a; }
.hud .status .wp { color: #ddd; background: rgba(255,255,255,.1); padding: 1px 8px; border-radius: 4px; }
.prompt { position:absolute; bottom: 26px; max-width: 46%; font-size: 17px; font-weight: 700; text-shadow: 0 2px 6px #000; padding: 6px 14px; border-radius: 6px; }
.prompt:empty { display:none; }
.prompt.left { left: 24px; background: rgba(210,38,48,.35); } .prompt.right { right: 24px; background: rgba(31,111,224,.35); }
.getup.gl { left: 40px; } .getup.gr { right: 40px; }
.card .weapon { margin-top: 8px; padding: 8px 10px; background: rgba(224,184,74,.12); border-left: 3px solid var(--gold); border-radius: 4px; display:flex; flex-direction:column; gap: 2px; }
.card .weapon .lbl { font-size: 11px; letter-spacing: 2px; opacity: .8; } .card .weapon b { font-size: 18px; } .card .weapon span { font-size: 13px; opacity: .85; }

.hud .sigrow { display:flex; align-items:center; gap: 6px; }
.hud .side.right .sigrow { flex-direction: row-reverse; }
.hud .siglbl { font-size: 10px; letter-spacing: 2px; opacity: .75; font-weight: 800; }
.hud .b.sig { flex: 1; height: 6px; }
.hud .sig i.v { background: linear-gradient(90deg,#7a4cff,#e0b84a); }
.hud .sig.full i.v { background: linear-gradient(90deg,#ffd84a,#fff2b0); box-shadow: 0 0 12px #ffd84a; animation: pulse .6s infinite; }
.hud .dots { display:flex; gap: 6px; } .hud .side.right .dots { justify-content:flex-end; }
.hud .dots i { width: 12px; height: 12px; border-radius: 50%; border: 2px solid rgba(255,255,255,.6); }
.hud .dots i.on { background: var(--gold); border-color: var(--gold); box-shadow: 0 0 8px var(--gold); }
.hud .status .rg { color: #ff4a3a; animation: pulse .4s infinite; }
.tug { position:absolute; left: 50%; top: 58%; transform: translate(-50%, -50%); width: 640px; background: var(--bg); border: 1px solid var(--line); border-radius: 12px; padding: 14px 18px; text-align:center; }
.tugtitle { font-family: Impact, 'Arial Black', sans-serif; font-size: 24px; letter-spacing: 1px; color: var(--gold); animation: pulse .5s infinite; }
.tugrow { display:flex; align-items:center; gap: 12px; margin-top: 10px; }
.tugrow b { width: 90px; font-size: 16px; } .tugrow .tl { color: #ff8080; text-align:right; } .tugrow .tr { color: #8ab8ff; text-align:left; }
.tugbar { position:relative; flex:1; height: 26px; border-radius: 6px; background: repeating-linear-gradient(90deg, rgba(255,255,255,.08) 0 calc(2.5% - 1px), rgba(255,255,255,.18) calc(2.5% - 1px) 2.5%); border: 1px solid rgba(255,255,255,.3); overflow:hidden; }
.tugfill { position:absolute; top:0; bottom:0; opacity: .75; }
.tugmid { position:absolute; left: 50%; top: -4px; bottom: -4px; width: 3px; margin-left: -1px; background: #fff; }
.tugmark { position:absolute; top: -2px; bottom: -2px; width: 8px; margin-left: -4px; background: var(--gold); box-shadow: 0 0 14px var(--gold); border-radius: 3px; transition: left .06s linear; }
.tugsub { margin-top: 8px; font-weight: 700; }
.hud .pw { font-size: 13px; font-weight: 700; color: #b9c8ff; text-shadow: 0 2px 6px #000; letter-spacing: .5px; }
.hud .side.right .pw { text-align: right; }
.hud .pw.on { color: #ffe36a; animation: pulse .9s infinite; }
.card .weapon.power { background: rgba(120,160,255,.12); border-left-color: #7aa2ff; }
.card .weapon.sig { background: rgba(210,38,48,.12); border-left-color: var(--red); }
.card .chips { display:flex; flex-wrap:wrap; gap: 5px; margin-top: 2px; }
.card .chip { font-size: 12px; font-weight: 700; padding: 3px 8px; border-radius: 10px; background: rgba(224,184,74,.16); border: 1px solid rgba(224,184,74,.45); }
.card .weapon { margin-top: 4px; padding: 5px 9px; }
.card .weapon b { font-size: 16px; } .card .weapon span { font-size: 12px; }
.card .stat { font-size: 12px; } .card .bar { height: 6px; }
`;

export function injectCSS() {
  const st = document.createElement('style');
  st.textContent = CSS;
  document.head.appendChild(st);
}

export function el(tag, cls, html) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (html !== undefined) e.innerHTML = html;
  return e;
}

export const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

export function statRows(def) {
  const names = { power: 'Сила удара', speed: 'Скорость', stamina: 'Выносливость', chin: 'Подбородок', defense: 'Защита', footwork: 'Работа ног' };
  return Object.entries(names).map(([k, n]) => {
    const v = def.stats[k];
    return `<div class="stat"><span>${n}</span><div class="bar"><i style="width:${v}%"></i></div><b>${v}</b></div>`;
  }).join('');
}

export function fighterCard(def, corner, state) {
  const traits = def.traits.map((t) => `<div class="trait"><b>${esc(TRAITS[t].name)}</b><span>${esc(TRAITS[t].desc)}</span></div>`).join('');
  return `
    <div class="arrows"><span>◀</span><span class="who">${corner === 0 ? 'КРАСНЫЙ УГОЛ' : 'СИНИЙ УГОЛ'} · ${esc(state.ctrl)}</span><span>▶</span></div>
    <div class="nm">${esc(def.name)}</div>
    <div class="nick">«${esc(def.nick)}»</div>
    <div class="meta"><span>${esc(def.weight)}</span><span>${esc(STYLES[def.style])}</span><span>${def.stance === 'orthodox' ? 'Правша' : 'Левша'}</span><span>${def.look.height.toFixed(2)} м</span><span>Рекорд ${esc(def.record)}</span></div>
    ${statRows(def)}
    <div class="traits">${traits}</div>
    <div class="ready ${state.ready ? 'on' : ''}">${state.ready ? 'ГОТОВ' : state.prompt}</div>
  `;
}

export function rosterDots(a, b) {
  return ROSTER.map((_, i) => `<div class="${i === a ? 'r' : ''} ${i === b ? 'b' : ''}"></div>`).join('');
}

export function fmtClock(sec) {
  sec = Math.max(0, Math.ceil(sec));
  return `${Math.floor(sec / 60)}:${String(sec % 60).padStart(2, '0')}`;
}

export function glyphs(dev) {
  if (!dev || dev.type === 'kb') return { confirm: 'Enter', back: 'Esc', start: 'Esc', alt: 'R' };
  if (dev.kind === 'xbox') return { confirm: 'A', back: 'B', start: 'Menu', alt: 'Y' };
  return { confirm: '✕', back: '○', start: 'Options', alt: '△' };
}
