// Selectable superpowers: one per player, any fighter can equip one.
// Passive ones work by themselves; activated ones use L2+R2+□ (keyboard Z) and have a cooldown.
import * as THREE from 'three';
import { Brawler } from './brawler.js';
import { approach, chance } from './mathutil.js';

const V = THREE.Vector3;

export const POWERS = {
  wind: { id: 'wind', name: 'Второе дыхание', kind: 'passive', desc: 'Раз за раунд: когда силы почти на нуле — мгновенно восстанавливает выносливость' },
  chin: { id: 'chin', name: 'Каменный подбородок', kind: 'passive', desc: 'Раз за раунд: вместо падения просто отшатывается' },
  berserk: { id: 'berserk', name: 'Берсерк', kind: 'passive', desc: 'Когда здоровья меньше 30% — +35% урона' },
  ghost: { id: 'ghost', name: 'Призрак', kind: 'passive', desc: 'Окно идеального уворота вдвое шире, после уворота — призрачный след' },
  vampire: { id: 'vampire', name: 'Вампир', kind: 'active', cd: 22, desc: '6 секунд: 25% нанесённого урона возвращается здоровьем' },
  storm: { id: 'storm', name: 'Ураган', kind: 'active', cd: 20, desc: 'Рывок и серия из 5 ударов, последний отбрасывает' },
  quake: { id: 'quake', name: 'Землетрясение', kind: 'active', cd: 24, desc: 'Удар ногой о пол: сбивает соперника рядом, если он не в прыжке и не в перекате' },
};
export const POWER_LIST = ['wind', 'chin', 'berserk', 'ghost', 'vampire', 'storm', 'quake'];
export const POWER_INPUT = { pad: 'L2 + R2 + □', kb: 'Z' };

const B = Brawler.prototype;

B.resetPowerRound = function () {
  this.windUsed = false;
  this.chinUsed = false;
  this.vampT = 0;
  this.storm = null;
  this.quakeT = 0;
  const p = POWERS[this.power];
  this.powerCD = p && p.kind === 'active' ? 8 : 0; // a short delay at the start of a round
};

B.powerReady = function () {
  const p = POWERS[this.power];
  return !!p && p.kind === 'active' && this.powerCD <= 0;
};

// damage multiplier from passives
B.powerDmgMul = function () {
  let m = 1;
  if (this.power === 'berserk' && this.hp < 30) m *= 1.35;
  return m;
};

// called every logic step from Brawler.update (before moves)
B.powerTick = function (dt, inp, opp, ctx) {
  if (this.powerCD === undefined) this.resetPowerRound();
  if (this.powerCD > 0) this.powerCD -= dt;
  if (this.vampT > 0) this.vampT -= dt;
  const p = POWERS[this.power];
  if (!p || this.koed) return false;
  // passive: second wind
  if (this.power === 'wind' && !this.windUsed && this.stamina < 12 && !this.isDown) {
    this.windUsed = true;
    this.stamina = this.maxStamina;
    ctx && ctx.emit({ type: 'power', fighter: this, id: 'wind', name: p.name });
  }
  // passive: berserk announce once when it kicks in
  if (this.power === 'berserk') {
    const on = this.hp < 30;
    if (on && !this.berserkOn) ctx && ctx.emit({ type: 'power', fighter: this, id: 'berserk', name: p.name });
    this.berserkOn = on;
  }
  // storm flurry in progress
  if (this.storm) return this.tickStorm(dt, inp, opp, ctx);
  if (this.state === 'stomp') return this.tickQuake(dt, opp, ctx);
  // activation
  if (inp.pressed.superpower) {
    inp.pressed = {};
    if (p.kind !== 'active') return false;
    if (this.powerCD > 0 || !(this.state === 'idle' || this.state === 'hit' && false)) {
      ctx && ctx.emit({ type: 'powerNotReady', fighter: this });
      return false;
    }
    this.powerCD = p.cd;
    ctx && ctx.emit({ type: 'power', fighter: this, id: p.id, name: p.name });
    if (p.id === 'vampire') this.vampT = 6;
    else if (p.id === 'storm') { this.storm = { n: 0, t: 0, gap: 0 }; this.stamina = Math.min(this.maxStamina, this.stamina + 20); }
    else if (p.id === 'quake') { this.punch = null; this.buffer = null; this.setState('stomp'); this.quakeT = 0; }
  }
  return false;
};

// five fast punches while rushing forward; the last one is a power cross that shoves
B.tickStorm = function (dt, inp, opp, ctx) {
  const s = this.storm;
  s.t += dt;
  if (this.isDown || this.airborne || this.state === 'dazed' || this.state === 'grabbed' || s.t > 4) { this.storm = null; return false; }
  if (opp) {
    const d = Math.hypot(opp.pos.x - this.pos.x, opp.pos.z - this.pos.z);
    if (d > this.reach + 0.25) { inp.moveY = 1; inp.moveX = 0; }
  }
  const ready = this.state === 'idle' || (this.state === 'punch' && this.canChain());
  if (ready) {
    const seq = ['jab', 'cross', 'lhook', 'rupper', 'cross'];
    const id = seq[s.n];
    const last = s.n === 4;
    this.startPunch(id, false, last, ctx);
    this.punch.wind *= 0.6; this.punch.ext *= 0.8; this.punch.rec *= 0.55;
    this.punch.storm = true; this.punch.stormEnd = last;
    this.stamina = Math.max(5, this.stamina + this.punch.cost * 0.7); // the storm is cheap on stamina
    s.n++;
    if (last) this.storm = null;
  }
  inp.pressed = {};
  return false;
};

B.tickQuake = function (dt, opp, ctx) {
  this.stateT += dt;
  this.quakeT += dt;
  const T = 0.75;
  // raise the lead knee, then slam it down
  const k = this.quakeT / T;
  this.poseLift = k < 0.6 ? -0.06 * (k / 0.6) : -0.22;
  this.lean.d = approach(this.lean.d, k < 0.6 ? 0.1 : 0.7, 14, dt);
  this.lean.b = approach(this.lean.b, k < 0.6 ? -0.3 : 0, 14, dt);
  if (k >= 0.6 && !this.quakeHit) {
    this.quakeHit = true;
    ctx && ctx.emit({ type: 'quake', fighter: this, point: this.pos.clone() });
    if (opp) {
      const d = Math.hypot(opp.pos.x - this.pos.x, opp.pos.z - this.pos.z);
      const sameLevel = Math.abs(opp.pos.y - this.pos.y) < 0.4;
      const immune = opp.airborne || opp.state === 'dodge' || opp.iframes > 0 || opp.isDown || opp.koed || opp.state === 'perched' || opp.state === 'climb' || opp.state === 'traverse';
      if (d < 2.3 && sameLevel && !immune) {
        opp.applyHP(7, ctx, this);
        if (!opp.koed && ctx && ctx.knockDown) { opp.quickUp = 1.5; ctx.knockDown(opp, this, 'back'); }
        ctx && ctx.emit({ type: 'quakeHit', fighter: this, target: opp });
      }
    }
  }
  if (k >= 1) { this.quakeHit = false; this.poseLift = 0; this.setState('idle'); }
  return true;
};

// hooks used by brawler / match
export function wrapPowers() {
  const origApply = B.applyHP;
  B.applyHP = function (amount, ctx, by) {
    if (by && by !== this && by.powerDmgMul) amount *= by.powerDmgMul();
    if (by && by !== this && by.vampT > 0 && !this.koed) {
      const heal = Math.min(amount, this.hp) * 0.25;
      by.hp = Math.min(100, by.hp + heal);
    }
    return origApply.call(this, amount, ctx, by);
  };
}
wrapPowers();
