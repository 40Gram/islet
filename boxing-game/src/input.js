// Gamepad (PS5 DualSense / PS4 DualShock / Xbox / generic "standard" mapping) + keyboard.
import { blankInput } from './fighter.js';

const B = { CROSS: 0, CIRCLE: 1, SQUARE: 2, TRIANGLE: 3, L1: 4, R1: 5, L2: 6, R2: 7, SHARE: 8, OPTIONS: 9, L3: 10, R3: 11, UP: 12, DOWN: 13, LEFT: 14, RIGHT: 15, PS: 16, PAD: 17 };
export { B as BUTTONS };

function padKind(id) {
  const s = (id || '').toLowerCase();
  if (s.includes('dualsense') || s.includes('0ce6') || s.includes('0df2')) return 'ps5';
  if (s.includes('dualshock') || s.includes('wireless controller') || s.includes('05c4') || s.includes('09cc') || s.includes('054c')) return 'ps4';
  if (s.includes('xbox') || s.includes('xinput') || s.includes('045e')) return 'xbox';
  return 'generic';
}
export function padLabel(kind) {
  return { ps5: 'DualSense (PS5)', ps4: 'DualShock 4 (PS4)', xbox: 'Xbox', generic: 'Геймпад' }[kind] || 'Геймпад';
}

function dz(x, y, d = 0.22) {
  const m = Math.hypot(x, y);
  if (m < d) return [0, 0];
  const k = Math.min(1, (m - d) / (1 - d)) / m;
  return [x * k, y * k];
}

export class InputManager {
  constructor() {
    this.keys = new Set();
    this.keysPressed = new Set();
    this.pads = new Map();     // index -> {buttons:[], prev:[], axes:[], kind, id, connected}
    this.menuRepeat = new Map();
    this.onConnect = null;
    window.addEventListener('keydown', (e) => {
      if (['Space', 'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Tab'].includes(e.code)) e.preventDefault();
      if (!this.keys.has(e.code)) this.keysPressed.add(e.code);
      this.keys.add(e.code);
    });
    window.addEventListener('keyup', (e) => { this.keys.delete(e.code); });
    window.addEventListener('blur', () => { this.keys.clear(); });
    window.addEventListener('gamepadconnected', (e) => { this.onConnect && this.onConnect(e.gamepad, true); });
    window.addEventListener('gamepaddisconnected', (e) => { this.onConnect && this.onConnect(e.gamepad, false); });
  }

  poll() {
    const list = navigator.getGamepads ? navigator.getGamepads() : [];
    const seen = new Set();
    for (const gp of list) {
      if (!gp || !gp.connected) continue;
      seen.add(gp.index);
      let st = this.pads.get(gp.index);
      if (!st) { st = { prev: [], buttons: [], values: [], axes: [], kind: padKind(gp.id), id: gp.id }; this.pads.set(gp.index, st); }
      st.prev = st.buttons;
      st.buttons = gp.buttons.map((b) => b.pressed || b.value > 0.5);
      st.values = gp.buttons.map((b) => b.value);
      st.axes = Array.from(gp.axes);
      st.gp = gp;
      // Some drivers expose the d-pad as a hat axis (axes[9]) instead of buttons 12-15.
      if (st.buttons.length < 16 && st.axes.length > 9) {
        const h = st.axes[9];
        const near = (v) => Math.abs(h - v) < 0.1;
        st.buttons[12] = near(-1) || near(1) || near(-0.71);
        st.buttons[13] = near(0.14) || near(-0.14) || near(0.43);
        st.buttons[14] = near(0.71) || near(1) || near(0.43);
        st.buttons[15] = near(-0.43) || near(-0.71) || near(0.14);
      }
    }
    for (const k of [...this.pads.keys()]) if (!seen.has(k)) this.pads.delete(k);
  }

  endFrame() { this.keysPressed.clear(); }

  connectedPads() {
    return [...this.pads.entries()].map(([index, st]) => ({ index, kind: st.kind, id: st.id }));
  }

  btn(pad, i) { return !!(pad && pad.buttons[i]); }
  btnPressed(pad, i) { return !!(pad && pad.buttons[i] && !pad.prev[i]); }
  val(pad, i) { return pad && pad.values[i] !== undefined ? pad.values[i] : 0; }

  // ---------------------------------------------------------------- fight
  fightInput(device) {
    const inp = blankInput();
    if (!device) return inp;
    if (device.type === 'pad') {
      const p = this.pads.get(device.index);
      if (!p) return inp;
      const [mx, my] = dz(p.axes[0] || 0, p.axes[1] || 0);
      const [hx, hy] = dz(p.axes[2] || 0, p.axes[3] || 0, 0.25);
      inp.moveX = mx; inp.moveY = -my;
      inp.headX = hx; inp.headY = hy;
      inp.l2 = this.val(p, B.L2); inp.r2 = this.val(p, B.R2);
      inp.block = inp.l2 > 0.3;
      inp.body = this.btn(p, B.L1);
      inp.power = inp.r2 > 0.35;
      inp.kickMod = this.btn(p, B.R1);
      inp.pullCombo = false;
      const sigEdge = (this.btnPressed(p, B.R1) && this.btn(p, B.L1)) || (this.btnPressed(p, B.L1) && this.btn(p, B.R1));
      const P = inp.pressed;
      const sq = this.btnPressed(p, B.SQUARE), tr = this.btnPressed(p, B.TRIANGLE), cr = this.btnPressed(p, B.CROSS), ci = this.btnPressed(p, B.CIRCLE);
      const holdL2 = inp.l2 > 0.3, holdR2 = inp.r2 > 0.35;
      if (sq && holdL2 && holdR2) P.superpower = true;
      else if (sigEdge) P.signature = true;
      else if (inp.kickMod && !inp.body) {
        P.kick = sq ? 'front' : tr ? 'high' : cr ? 'low' : ci ? 'knee' : null;
        if (!P.kick) delete P.kick;
      } else {
        P.jab = sq; P.cross = tr; P.lhook = cr; P.uppercut = ci;
      }
      P.interact = this.btnPressed(p, B.L3);
      P.dodge = this.btnPressed(p, B.R3);
      // raw button presses for secret-move sequences
      const T = [];
      const map = [[B.UP, 'U'], [B.DOWN, 'D'], [B.LEFT, 'L'], [B.RIGHT, 'R'], [B.SQUARE, 'SQ'], [B.TRIANGLE, 'TR'], [B.CROSS, 'X'], [B.CIRCLE, 'O'], [B.L1, 'L1'], [B.R1, 'R1']];
      for (const [bi, tk] of map) if (this.btnPressed(p, bi)) T.push(tk);
      const l2 = inp.l2 > 0.3, r2 = inp.r2 > 0.35;
      if (l2 && !(p.prevL2)) T.push('L2');
      if (r2 && !(p.prevR2)) T.push('R2');
      p.prevL2 = l2; p.prevR2 = r2;
      inp.tokens = T;
      inp.held = { L1: this.btn(p, B.L1), R1: this.btn(p, B.R1), L2: l2, R2: r2 };
      P.pause = this.btnPressed(p, B.OPTIONS) || this.btnPressed(p, B.PS);
      P.confirm = this.btnPressed(p, B.CROSS);
      P.back = this.btnPressed(p, B.CIRCLE);

    } else if (device.type === 'kb') {
      const k = this.keys, kp = this.keysPressed;
      inp.moveX = (k.has('KeyD') ? 1 : 0) - (k.has('KeyA') ? 1 : 0);
      inp.moveY = (k.has('KeyW') ? 1 : 0) - (k.has('KeyS') ? 1 : 0);
      inp.headX = (k.has('KeyE') ? 1 : 0) - (k.has('KeyQ') ? 1 : 0);
      inp.headY = (k.has('KeyC') ? 1 : 0) - (k.has('KeyX') ? 1 : 0);
      inp.block = k.has('Space');
      inp.power = k.has('ShiftLeft') || k.has('ShiftRight');
      inp.body = k.has('KeyV');
      inp.pullCombo = false;
      inp.l2 = k.has('KeyQ') ? 1 : 0; inp.r2 = k.has('KeyE') ? 1 : 0;
      const P = inp.pressed;
      P.jab = kp.has('KeyJ');
      P.cross = kp.has('KeyI');
      P.lhook = kp.has('KeyK');
      P.uppercut = kp.has('KeyL') || kp.has('KeyO');
      if (kp.has('KeyU')) { P.jab = true; inp.upper = true; }
      if (kp.has('KeyH')) P.kick = 'front';
      if (kp.has('KeyY')) P.kick = 'high';
      if (kp.has('KeyN')) P.kick = 'low';
      if (kp.has('KeyM')) P.kick = 'knee';
      P.dodge = kp.has('KeyF');
      P.interact = kp.has('KeyG');
      P.taunt = kp.has('KeyT');
      P.signature = kp.has('KeyR');
      P.superpower = kp.has('KeyZ');
      const T = [];
      const kmap = [['ArrowUp', 'U'], ['ArrowDown', 'D'], ['ArrowLeft', 'L'], ['ArrowRight', 'R'], ['KeyJ', 'SQ'], ['KeyI', 'TR'], ['KeyK', 'X'], ['KeyL', 'O'], ['KeyV', 'L1'], ['KeyB', 'R1'], ['Space', 'L2'], ['ShiftLeft', 'R2']];
      for (const [kc, tk] of kmap) if (kp.has(kc)) T.push(tk);
      inp.tokens = T;
      inp.held = { L1: k.has('KeyV'), R1: k.has('KeyB'), L2: k.has('Space'), R2: k.has('ShiftLeft') || k.has('ShiftRight') };
      P.pause = kp.has('Escape') || kp.has('KeyP');
      P.confirm = kp.has('Enter');
      P.back = kp.has('Backspace');
    }
    return inp;
  }

  // analog trigger values for the get-up mini game
  triggers(device) {
    if (!device) return [0, 0];
    if (device.type === 'pad') {
      const p = this.pads.get(device.index);
      if (!p) return [0, 0];
      return [this.val(p, B.L2), this.val(p, B.R2)];
    }
    if (device.type === 'kb') return [this.keys.has('KeyQ') ? 1 : 0, this.keys.has('KeyE') ? 1 : 0];
    return [0, 0];
  }

  // ---------------------------------------------------------------- menus
  // Returns {up,down,left,right,confirm,back,start,alt,alt2} edges for a device.
  menuInput(device, dt) {
    const out = { up: false, down: false, left: false, right: false, confirm: false, back: false, start: false, alt: false, alt2: false, prev: false, next: false };
    if (!device) return out;
    let dirs = { up: false, down: false, left: false, right: false };
    const key = device.type === 'pad' ? 'p' + device.index : 'kb';
    if (device.type === 'pad') {
      const p = this.pads.get(device.index);
      if (!p) return out;
      const ax = p.axes[0] || 0, ay = p.axes[1] || 0;
      dirs.up = this.btn(p, B.UP) || ay < -0.6;
      dirs.down = this.btn(p, B.DOWN) || ay > 0.6;
      dirs.left = this.btn(p, B.LEFT) || ax < -0.6;
      dirs.right = this.btn(p, B.RIGHT) || ax > 0.6;
      out.confirm = this.btnPressed(p, B.CROSS);
      out.back = this.btnPressed(p, B.CIRCLE);
      out.start = this.btnPressed(p, B.OPTIONS);
      out.alt = this.btnPressed(p, B.TRIANGLE);
      out.alt2 = this.btnPressed(p, B.SQUARE);
      out.prev = this.btnPressed(p, B.L1);
      out.next = this.btnPressed(p, B.R1);
    } else {
      const k = this.keys, kp = this.keysPressed;
      const any = (a, b) => k.has(a) || k.has(b) || kp.has(a) || kp.has(b);
      dirs.up = any('ArrowUp', 'KeyW');
      dirs.down = any('ArrowDown', 'KeyS');
      dirs.left = any('ArrowLeft', 'KeyA');
      dirs.right = any('ArrowRight', 'KeyD');
      // quick taps (press + release within one frame) still count
      for (const [d, a, b] of [['up', 'ArrowUp', 'KeyW'], ['down', 'ArrowDown', 'KeyS'], ['left', 'ArrowLeft', 'KeyA'], ['right', 'ArrowRight', 'KeyD']]) {
        if (kp.has(a) || kp.has(b)) out[d] = true;
      }
      out.confirm = kp.has('Enter') || kp.has('Space');
      out.back = kp.has('Escape') || kp.has('Backspace');
      out.start = kp.has('Escape');
      out.alt = kp.has('KeyR');
      out.alt2 = kp.has('KeyT');
      out.prev = kp.has('KeyQ');
      out.next = kp.has('KeyE');
    }
    // repeat handling
    let rep = this.menuRepeat.get(key);
    if (!rep) { rep = { dir: null, t: 0 }; this.menuRepeat.set(key, rep); }
    const cur = dirs.up ? 'up' : dirs.down ? 'down' : dirs.left ? 'left' : dirs.right ? 'right' : null;
    if (cur !== rep.dir) { rep.dir = cur; rep.t = 0; if (cur) out[cur] = true; }
    else if (cur) {
      rep.t += dt;
      if (rep.t > 0.38) { rep.t -= 0.12; out[cur] = true; }
    }
    return out;
  }

  // Which device just pressed "join" (✕ / Enter)? returns device or null
  joinPressed() {
    const res = [];
    for (const [index, p] of this.pads) {
      if (this.btnPressed(p, B.CROSS) || this.btnPressed(p, B.OPTIONS)) res.push({ type: 'pad', index, kind: p.kind });
    }
    if (this.keysPressed.has('Enter') || this.keysPressed.has('Space')) res.push({ type: 'kb' });
    return res;
  }

  rumble(device, strong, weak, ms) {
    if (!device || device.type !== 'pad') return;
    const p = this.pads.get(device.index);
    const act = p && p.gp && p.gp.vibrationActuator;
    if (!act || !act.playEffect) return;
    try { act.playEffect('dual-rumble', { startDelay: 0, duration: ms, strongMagnitude: strong, weakMagnitude: weak }); } catch (e) { /* ignore */ }
  }
}
