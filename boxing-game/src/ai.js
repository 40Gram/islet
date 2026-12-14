// CPU boxer brain: produces the same input structure a controller would.
import { blankInput } from './fighter.js';
import { DIFFICULTY, STYLE_RANGE, RING_HALF } from './config.js';
import { rand, chance, pick, clamp } from './mathutil.js';

const COMBOS = {
  base: [
    ['jab'], ['jab'], ['jab', 'jab'], ['jab', 'cross'], ['jab', 'cross', 'lhook'],
    ['cross', 'lhook'], ['jab', 'b:jab'], ['lhook', 'cross'], ['jab', 'cross', 'lhook', 'cross'],
  ],
  swarmer: [['b:lhook', 'lhook'], ['jab', 'b:cross', 'lhook'], ['lhook', 'rupper', 'lhook'], ['b:rhook', 'b:lhook', 'lhook'], ['lupper', 'cross']],
  slugger: [['p:cross'], ['jab', 'p:rhook'], ['p:lhook'], ['jab', 'cross', 'p:lhook'], ['p:rupper']],
  outboxer: [['jab', 'jab', 'cross'], ['jab'], ['jab', 'b:jab'], ['jab', 'cross']],
  counter: [['cross', 'lhook'], ['lhook', 'cross'], ['rupper', 'lhook']],
  boxerpuncher: [['jab', 'cross', 'lhook'], ['jab', 'p:cross'], ['b:jab', 'lhook']],
  finish: [['p:rhook', 'p:lhook'], ['cross', 'lhook', 'p:cross'], ['lupper', 'p:rhook'], ['p:cross', 'lhook', 'rupper']],
};

const BTN = { jab: 'jab', cross: 'cross', lhook: 'lhook', rhook: 'rhook', lupper: 'jab', rupper: 'cross' };

export class AIController {
  constructor(fighter, diffKey = 'normal') {
    this.f = fighter;
    this.setDifficulty(diffKey);
    this.style = fighter.def.style;
    this.range = (fighter.reach + 0.3) * (STYLE_RANGE[this.style] || 0.95);
    this.guardT = 0; this.guardCD = rand(0.5, 2);
    this.queue = [];
    this.attackCD = rand(0.4, 1.2);
    this.strafeDir = chance(0.5) ? 1 : -1;
    this.strafeT = rand(1, 3);
    this.reaction = null; // pending defensive reaction
    this.seenPunch = 0;
    this.defense = { block: 0, headX: 0, headY: 0, t: 0 };
    this.counterArmed = 0;
    this.rangeJitter = 0; this.rangeJitterT = 0;
    this.clinchCD = 0;
  }

  setDifficulty(k) { this.diffKey = k; this.d = DIFFICULTY[k] || DIFFICULTY.normal; }

  think(dt, opp) {
    const f = this.f, d = this.d;
    const inp = blankInput();
    if (!opp || f.state === 'down' || f.state === 'getup' || f.state === 'out' || f.state === 'scripted') return inp;

    const dist = f.pos.distanceTo(opp.pos);
    this.dist = dist;
    const stam = f.stamina / 100;
    const oppStam = opp.stamina / 100;
    this.attackCD -= dt;
    this.strafeT -= dt;
    this.clinchCD -= dt;
    this.rangeJitterT -= dt;
    if (this.rangeJitterT <= 0) { this.rangeJitter = rand(-0.12, 0.12); this.rangeJitterT = rand(0.6, 1.8); }
    if (this.strafeT <= 0) { this.strafeDir = chance(0.5) ? 1 : -1; this.strafeT = rand(1, 3.5); if (chance(0.3)) this.strafeDir = 0; }

    // --------------------------------------------------- defence: react to incoming punch
    const op = opp.punch;
    if (op && opp.state === 'punch' && op.phase !== 'rec' && op.serial !== this.seenPunch) {
      this.seenPunch = op.serial;
      const dl = d.react * rand(0.7, 1.3) * (f.rocked ? 1.5 : 1) * (op.power ? 0.7 : 1);
      // decide reaction now, apply after delay
      let kind = 'none';
      const r = Math.random();
      const slipP = d.slip * (f.traits.has('slick') ? 1.4 : 1) * (this.style === 'counter' || this.style === 'outboxer' ? 1.3 : 1);
      const blockP = d.block * (f.traits.has('rockSolid') ? 1.2 : 1);
      if (dist < 1.45) {
        if (r < slipP) kind = 'slip';
        else if (r < slipP + blockP) kind = 'block';
      }
      if (f.stamina < 12 && kind === 'slip') kind = 'block';
      this.reaction = { kind, delay: dl, punch: op, hold: 0 };
    }
    if (this.reaction) {
      const R = this.reaction;
      R.delay -= dt;
      if (R.delay <= 0 && R.kind !== 'none') {
        const p = R.punch;
        if (R.kind === 'block') { this.defense.block = rand(0.35, 0.7); this.defense.low = p.body; }
        else if (R.kind === 'slip') {
          if (p.body) { this.defense.headY = -1; }
          else if (p.def.path === 'hook') { this.defense.headY = 1; this.defense.headX = 0; }
          else if (p.def.path === 'upper') { this.defense.headY = -1; }
          else {
            // slip to the outside of the punching hand
            const side = opp.side(p.def.hand); // attacker's left/right
            this.defense.headX = chance(0.5) ? side : -side;
            this.defense.headX *= -1;
          }
          this.defense.t = rand(0.28, 0.45);
          this.counterArmed = 0.6 * (this.style === 'counter' ? 1.5 : 1);
        }
        this.reaction = null;
      } else if (R.delay <= 0) this.reaction = null;
    }
    // keep the guard up for a while when in range (anticipation)
    this.guardCD -= dt;
    if (this.guardT > 0) { this.guardT -= dt; inp.block = true; }
    else if (this.guardCD <= 0) {
      this.guardCD = rand(0.4, 1.4);
      if (dist < f.reach + 0.5 && chance(d.block * 0.85)) this.guardT = rand(0.35, 1.1);
    }
    if (this.defense.block > 0) {
      this.defense.block -= dt;
      inp.block = true;
      inp.body = !!this.defense.low;
    }
    if (this.defense.t > 0) {
      this.defense.t -= dt;
      inp.headX = this.defense.headX; inp.headY = this.defense.headY;
      if (this.defense.t <= 0) { this.defense.headX = 0; this.defense.headY = 0; }
    }

    // --------------------------------------------------- movement
    let want = this.range + this.rangeJitter * 0.6;
    if (stam < 0.3) want += 0.25;               // tired: keep distance
    if (opp.rocked) want = f.reach + 0.22;
    if (f.rocked) want = 1.7;                    // survive
    if (this.style === 'swarmer' && oppStam < 0.4) want -= 0.08;
    let my = clamp((dist - want) * 3, -1, 1);
    if (Math.abs(dist - want) < 0.06) my = 0;
    let mx = this.strafeDir * (this.style === 'outboxer' ? 0.8 : 0.5);
    // avoid ropes: if near edge, circle toward center
    const edge = Math.max(Math.abs(f.pos.x), Math.abs(f.pos.z));
    if (edge > RING_HALF - 0.7) {
      // determine which strafe direction moves toward center
      const lft = f.left();
      const toCenter = -(f.pos.x * lft.x + f.pos.z * lft.z); // positive -> left is toward center
      mx = toCenter > 0 ? -1 : 1;
      if (my < 0) my *= 0.3;
    }
    inp.moveX = mx; inp.moveY = my;

    // --------------------------------------------------- clinch when hurt
    if (f.rocked && dist < 0.95 && this.clinchCD <= 0 && chance(0.02 + d.combo * 0.03)) {
      inp.pressed.clinch = true; this.clinchCD = 4;
    }

    // --------------------------------------------------- offence
    const inRange = dist < f.reach + 0.42;
    this.longRange = dist > f.reach + 0.3;
    if (this.counterArmed > 0) {
      this.counterArmed -= dt;
      if (inRange && this.counterArmed < 0.45 && f.state === 'idle' && chance(d.combo)) {
        this.queue = this.pickCombo('counter');
        this.counterArmed = 0;
        this.attackCD = 0;
      }
    }
    if (this.queue.length === 0 && this.attackCD <= 0 && inRange && !f.rocked) {
      this.guardT = 0;
      const staminaOk = stam > 0.3 || chance(0.2);
      if (staminaOk && chance(d.aggr)) {
        let pool = this.style;
        if (opp.rocked && chance(0.7)) pool = 'finish';
        if (chance(0.06 + d.combo * 0.05) && f.state === 'idle' && dist < 1.3) inp.pressed.feint = true;
        else this.queue = this.pickCombo(pool);
        if (!chance(d.combo)) this.queue = this.queue.slice(0, 1 + ((Math.random() * 2) | 0));
      }
      const base = 1.25 * (this.style === 'swarmer' ? 0.95 : this.style === 'outboxer' ? 1.15 : this.style === 'counter' ? 1.8 : 1.3);
      this.attackCD = base * rand(0.6, 1.6) / (0.6 + d.aggr * 0.5) * (stam < 0.35 ? 2.2 : stam < 0.55 ? 1.4 : 1);
    }
    if (dist > 1.9) this.queue.length = 0;
    if (this.queue.length && (f.state === 'idle' || (f.state === 'punch' && f.canChain()))) {
      if (!f.buffer) {
        const tok = this.queue.shift();
        this.press(inp, tok);
        inp.block = false; this.guardT = 0;
      }
    }
    if (dist > 1.9) this.queue.length = 0;

    // taunt occasionally if showman and far
    if (f.traits.has('showman') && dist > 1.6 && f.state === 'idle' && chance(0.002)) inp.pressed.taunt = true;
    return inp;
  }

  pickCombo(pool) {
    const own = COMBOS[pool] || [];
    const src = chance(0.55) && own.length ? own : COMBOS.base;
    let c = [...pick(src)];
    // at the edge of range lead with a straight shot
    if (this.longRange && !/jab|cross/.test(c[0])) c.unshift('jab');
    return c;
  }

  press(inp, tok) {
    if (tok.startsWith('k:')) { inp.pressed.kick = tok.slice(2); return; }
    let body = false, power = false, id = tok;
    if (tok.startsWith('b:')) { body = true; id = tok.slice(2); }
    if (tok.startsWith('p:')) { power = true; id = tok.slice(2); }
    if (this.f.stamina < 20) power = false;
    // hooks and uppercuts are short-range punches
    if (this.dist > this.f.reach + 0.24) {
      if (id === 'lhook' || id === 'lupper') id = 'jab';
      else if (id === 'rhook' || id === 'rupper') id = 'cross';
    }
    inp.body = body; inp.power = power;
    inp.upper = id === 'lupper' || id === 'rupper';
    inp.pressed[BTN[id]] = true;
  }

  // chance to beat the get-up count, evaluated by the match
  getupPlan(fighter) {
    const d = this.d;
    let p = d.getup;
    p += 0.1 + 0.05 * (fighter.headHP / 100) + (fighter.traits.has('heart') ? 0.06 : 0);
    p -= (fighter.kdRound - 1) * 0.25;
    p -= (fighter.kdTotal - 1) * 0.07;
    p = clamp(p, 0.05, 0.97);
    const success = Math.random() < p;
    return { success, at: success ? rand(4.5, 8.8) : 99 };
  }
}
