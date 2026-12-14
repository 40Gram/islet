// CPU brain for the brawl: boxing core + navigation, weapons, grabs, throws, dives, dodges.
import * as THREE from 'three';
import { AIController } from './ai.js';
import './moves.js';
import { blankInput } from './fighter.js';
import { APRON, ROPE } from './world.js';
import { rand, chance, clamp } from './mathutil.js';

const V = THREE.Vector3;

export class BrawlAI extends AIController {
  constructor(fighter, diffKey, match) {
    super(fighter, diffKey);
    this.match = match;
    this.goal = null; this.goalT = 0;
    this.decideT = rand(4, 9);
    this.actT = 0;
    this.wantWeapon = chance(0.35 + this.d.aggr * 0.3);
  }

  getupTime(f) {
    const base = { easy: 3.8, normal: 2.8, hard: 2.0, legend: 1.5 }[this.diffKey] || 3.4;
    return base * rand(0.8, 1.25) + f.kdTotal * 0.4 + (f.hp < 30 ? 1 : 0);
  }

  // convert a desired world direction into stick input relative to facing
  steer(inp, dir, speed = 1) {
    const f = this.f;
    const fwd = f.forward(new V()), lft = f.left(new V());
    inp.moveY = clamp(dir.dot(fwd) * speed, -1, 1);
    inp.moveX = clamp(-dir.dot(lft) * speed, -1, 1);
  }
  // floor navigation: go around the ring platform when it is in the way
  navTo(inp, target, stopDist = 0.15) {
    const f = this.f;
    if (f.zone === 'floor') {
      let blocked = false;
      for (let k = 1; k < 12; k++) {
        const x = f.pos.x + (target.x - f.pos.x) * k / 12, z = f.pos.z + (target.z - f.pos.z) * k / 12;
        if (Math.abs(x) < APRON + 0.22 && Math.abs(z) < APRON + 0.22) { blocked = true; break; }
      }
      if (blocked) {
        const a0 = Math.atan2(f.pos.z, f.pos.x), a1 = Math.atan2(target.z, target.x);
        let da = a1 - a0; while (da > Math.PI) da -= 2 * Math.PI; while (da < -Math.PI) da += 2 * Math.PI;
        const a = a0 + Math.sign(da || 1) * Math.min(Math.abs(da), 0.6);
        const r = 5.2;
        this.goTo(inp, new V(Math.cos(a) * r, 0, Math.sin(a) * r), 0.05);
        return false;
      }
    }
    return this.goTo(inp, target, stopDist);
  }

  goTo(inp, target, stopDist = 0.15) {
    const d = new V(target.x - this.f.pos.x, 0, target.z - this.f.pos.z);
    const L = d.length();
    if (L < stopDist) return true;
    this.steer(inp, d.divideScalar(L), Math.min(1, L * 2.5));
    return false;
  }

  think(dt, opp) {
    const f = this.f, d = this.d, W = this.match.world;
    let inp = blankInput();
    this.decideT -= dt; this.actT -= dt;
    if (!opp) return inp;
    const st = f.state;
    if (['down', 'getup', 'out', 'scripted', 'airborne', 'traverse', 'climb', 'pull', 'choke', 'choked', 'kick', 'special'].includes(st)) return inp;
    if (st === 'grabbed') { inp.cpuEscape = 0.6 + d.combo * 1.6; return inp; }
    if (st === 'dazed') { if (chance(0.25 + d.combo * 0.3)) inp.pressed.jab = true; return inp; }
    if (st === 'grab') {
      if (f.stateT > 0.3 && chance(0.02)) { inp.secret = 'hipthrow'; return inp; }
      if (f.stateT > rand(0.25, 0.7)) {
        // throw toward the nearest ropes if close, otherwise toward the ring center
        const n = W.ropeNormal(opp.pos.x, opp.pos.z);
        const nearRopes = W.inRing(opp.pos.x, opp.pos.z) && W.ropeDist(opp.pos.x, opp.pos.z) < 1.1;
        const dir = nearRopes ? n : new V(-f.pos.x, 0, -f.pos.z).normalize();
        this.steer(inp, dir);
        inp.pressed.cross = true;
      }
      return inp;
    }
    if (st === 'perched') {
      const dist = Math.hypot(opp.pos.x - f.pos.x, opp.pos.z - f.pos.z);
      if (f.stateT > 0.5 && dist < 4 && !opp.airborne) inp.pressed.jab = true;
      else if (f.stateT > 2.5) inp.pressed.interact = true;
      return inp;
    }

    const myZone = f.zone, oppZone = opp.zone;
    const dist = Math.hypot(opp.pos.x - f.pos.x, opp.pos.z - f.pos.z);

    // ------------------------------------------------ navigation between ring and floor
    const sameLevel = (myZone === 'ring') === (oppZone === 'ring');
    this.apartT = sameLevel ? 0 : (this.apartT || 0) + dt;
    if (!sameLevel && !opp.airborne && opp.state !== 'traverse' && this.apartT > 0.9) {
      if (myZone === 'ring') {
        // go to the ropes nearest the opponent and climb out
        const tx = clamp(opp.pos.x, -ROPE + 0.4, ROPE - 0.4), tz = clamp(opp.pos.z, -ROPE + 0.4, ROPE - 0.4);
        const n = W.ropeNormal(opp.pos.x, opp.pos.z);
        const target = new V(tx, 0, tz);
        if (Math.abs(n.x) > 0) target.x = n.x * (ROPE - 0.3); else target.z = n.z * (ROPE - 0.3);
        if (this.goTo(inp, target, 0.2) || W.ropeDist(f.pos.x, f.pos.z) < 0.4) inp.pressed.interact = true;
        return this.defendWhileMoving(inp, opp, dist);
      }
      if (myZone === 'apron') { inp.pressed.interact = true; return inp; }
      // on the floor: walk to the apron edge and climb in
      const n = W.ropeNormal(f.pos.x, f.pos.z);
      const target = f.pos.clone();
      if (Math.abs(n.x) > 0) target.x = n.x * (APRON + 0.35); else target.z = n.z * (APRON + 0.35);
      if (this.goTo(inp, target, 0.2)) inp.pressed.interact = true;
      return this.defendWhileMoving(inp, opp, dist);
    }
    // both on the arena floor but the ring platform is in the way: walk around it
    if (myZone === 'floor' && oppZone === 'floor' && !opp.airborne && dist > 1.0) {
      const probe = blankInput();
      this.navTo(probe, opp.pos, 0.9);
      let blocked = false;
      for (let k = 1; k < 12; k++) {
        const x = f.pos.x + (opp.pos.x - f.pos.x) * k / 12, z = f.pos.z + (opp.pos.z - f.pos.z) * k / 12;
        if (Math.abs(x) < APRON + 0.22 && Math.abs(z) < APRON + 0.22) { blocked = true; break; }
      }
      if (blocked) { inp.moveX = probe.moveX; inp.moveY = probe.moveY; return this.defendWhileMoving(inp, opp, dist); }
    }
    if (myZone === 'apron' && oppZone !== 'ring') {
      // step off the apron toward the opponent
      const n = W.ropeNormal(f.pos.x, f.pos.z);
      this.steer(inp, n);
      return inp;
    }

    // ------------------------------------------------ opponent down: weapon smash, dive, or wait
    if (opp.isDown) {
      if (f.weapon && dist < 1.4) {
        if (this.goTo(inp, opp.pos, 0.95) && this.actT <= 0) { inp.pressed.cross = true; this.actT = 1.2; }
        return inp;
      }
      if (myZone === 'ring' && chance(0.6 * d.aggr) && dist > 1.4 && dist < 4) {
        const ci = W.nearCorner(f.pos, 2.0);
        if (ci >= 0) {
          if (this.goTo(inp, W.corners[ci], 0.3)) inp.pressed.interact = true;
          return inp;
        }
      }
      // keep a little distance, taunt sometimes
      if (dist < 1.3) this.steer(inp, new V(f.pos.x - opp.pos.x, 0, f.pos.z - opp.pos.z).normalize(), 0.6);
      else if (chance(0.0015)) inp.pressed.taunt = true;
      return inp;
    }

    // ------------------------------------------------ fetch a weapon now and then
    if (!f.weapon && this.decideT <= 0) {
      this.decideT = rand(8, 16);
      if (this.wantWeapon && !f.weaponOut && f.weaponCD <= 0 && chance(0.5)) this.goal = 'weapon';
      // pick up a weapon lying around
      for (const it of W.items) if (!it.held && it.onGround) this.goal = 'item';
    }
    if (this.goal === 'item') {
      const it = W.items.find((x) => !x.held && x.onGround);
      if (!it || f.weapon) this.goal = null;
      else {
        const itZone = W.inRing(it.pos.x, it.pos.z) ? 'ring' : 'floor';
        if ((itZone === 'ring') === (myZone === 'ring')) {
          if (this.navTo(inp, it.pos, 0.55)) inp.pressed.interact = true;
          return this.defendWhileMoving(inp, opp, dist);
        }
        this.goal = null;
      }
    }
    this.goalT = this.goal ? (this.goalT || 0) + dt : 0;
    if (this.goalT > 12) { this.goal = null; this.goalT = 0; }
    if (this.goal === 'weapon') {
      if (f.weapon || f.weaponOut || f.weaponCD > 0) this.goal = null;
      else if (myZone === 'ring') {
        // head out through the nearest ropes
        const n = W.ropeNormal(f.pos.x, f.pos.z);
        const target = f.pos.clone();
        if (Math.abs(n.x) > 0) target.x = n.x * (ROPE - 0.3); else target.z = n.z * (ROPE - 0.3);
        if (this.goTo(inp, target, 0.2) || W.ropeDist(f.pos.x, f.pos.z) < 0.4) inp.pressed.interact = true;
        return this.defendWhileMoving(inp, opp, dist);
      } else {
        let best = null, bd = 1e9;
        for (const sp of W.weaponSpots) { const dd = f.pos.distanceTo(sp.pos); if (dd < bd) { bd = dd; best = sp; } }
        if (this.navTo(inp, best.pos, 0.6)) { inp.secret = 'weapon'; this.goal = null; }
        return this.defendWhileMoving(inp, opp, dist);
      }
    }

    // ------------------------------------------------ weapon combat
    if (f.weapon) {
      const reach = f.weapon.def.reach;
      if (dist > reach * 0.85) this.goTo(inp, opp.pos, reach * 0.8);
      else if (dist < 0.75) this.steer(inp, new V(f.pos.x - opp.pos.x, 0, f.pos.z - opp.pos.z).normalize(), 0.5);
      if (dist < reach && this.actT <= 0 && f.state === 'idle') {
        const heavy = opp.state === 'dazed' || chance(0.3);
        if (heavy) inp.pressed.cross = true; else inp.pressed.jab = true;
        this.actT = rand(0.7, 1.6) / (0.6 + d.aggr * 0.6);
      }
      this.reactDodge(inp, opp, dist);
      return inp;
    }

    // ------------------------------------------------ opportunities: grab a dazed opponent near the ropes
    if (opp.state === 'dazed' && dist < 0.95 && f.state === 'idle' && chance(0.04 + d.combo * 0.05)) {
      inp.pressed.interact = true;
      return inp;
    }
    if (dist < 0.9 && f.state === 'idle' && this.actT <= 0 && chance(0.0012 + d.combo * 0.001)) {
      inp.pressed.interact = true; this.actT = 3;
      return inp;
    }

    // ------------------------------------------------ signature attack when the meter is full
    if ((f.sig || 0) >= 100 && f.state === 'idle' && !opp.isDown && !opp.airborne && chance(0.03 + d.combo * 0.04)) {
      const sigId = f.def.signature;
      const ok = sigId === 'choke' ? dist < 0.95 : sigId === 'cobra' ? dist > 1.1 && dist < 2.8 : dist < 1.4;
      if (ok) { inp.pressed.signature = true; return inp; }
      if (sigId === 'choke' || sigId === 'execution') { this.goTo(inp, opp.pos, 0.8); return inp; }
    }
    // ------------------------------------------------ the odd dirty trick
    if (f.state === 'idle' && dist < 1.0 && chance(0.0025 + d.combo * 0.002)) {
      inp.secret = ['headbutt', 'backfist', 'lowblow', 'superman'][(Math.random() * 4) | 0];
      return inp;
    }
    if (f.state === 'idle' && f.hp < 40 && !f.rageUsed && chance(0.01)) { inp.secret = 'rage'; return inp; }

    // ------------------------------------------------ boxing core
    inp = super.think(dt, opp);
    this.reactDodge(inp, opp, dist);
    // outside the ring the base AI's rope logic doesn't apply: clamp lateral drift
    if (myZone !== 'ring') inp.moveX *= 0.6;
    return inp;
  }

  pickCombo(pool) {
    const c = super.pickCombo(pool);
    // mix in kicks
    const r = Math.random();
    if (r < 0.12) return ['k:front'];
    if (r < 0.2) return ['jab', 'k:high'];
    if (r < 0.27) return ['k:low'];
    if (r < 0.34 && this.dist < 0.9) return ['k:knee', 'k:knee'];
    if (r < 0.4) return ['cross', 'cross', 'k:front'];
    return c;
  }

  defendWhileMoving(inp, opp, dist) {
    if (dist < 1.4) this.reactDodge(inp, opp, dist);
    return inp;
  }

  reactDodge(inp, opp, dist) {
    const d = this.d;
    const op = opp.punch, sw = opp.swing;
    const threat = (opp.state === 'punch' && op && op.phase !== 'rec' && (op.power || op.def.dmg > 9)) || (opp.state === 'swing' && sw && sw.phase === 'wind') || (opp.state === 'airborne' && opp.diving);
    if (!threat || dist > 2.2 || this.f.dodgeCD > 0) return;
    const serial = op ? 'p' + op.serial : sw ? 's' + sw.serial : 'dive';
    if (this.lastThreat === serial) return;
    this.lastThreat = serial;
    if (chance(d.slip * 0.9 + (sw ? 0.15 : 0))) {
      this.pendingDodge = { at: d.react * rand(0.6, 1.2), side: chance(0.5) ? 1 : -1 };
    } else if (chance(d.block * 0.3)) {
      this.pendingParry = d.react * rand(0.9, 1.6);
    }
    void inp;
  }

  // apply pending timed reactions (called every frame through think's wrapper)
}

// timed reactions are applied by wrapping think
const baseThink = BrawlAI.prototype.think;
BrawlAI.prototype.think = function (dt, opp) {
  const inp = baseThink.call(this, dt, opp);
  if (this.pendingDodge) {
    this.pendingDodge.at -= dt;
    if (this.pendingDodge.at <= 0) {
      inp.pressed.dodge = true;
      inp.moveX = this.pendingDodge.side; inp.moveY = -0.3;
      this.pendingDodge = null;
    }
  }
  if (this.pendingParry !== undefined && this.pendingParry !== null) {
    this.pendingParry -= dt;
    if (this.pendingParry <= 0) { inp.block = true; this.pendingParry = null; this.parryHold = 0.25; }
  }
  if (this.parryHold > 0) { this.parryHold -= dt; inp.block = true; }
  // activated superpower
  const f = this.f;
  if (opp && f.powerReady && f.powerReady() && f.state === 'idle' && !opp.isDown) {
    const d = Math.hypot(opp.pos.x - f.pos.x, opp.pos.z - f.pos.z);
    const same = Math.abs(opp.pos.y - f.pos.y) < 0.4;
    let want = false;
    if (f.power === 'vampire') want = d < 1.6 && f.hp < 85;
    else if (f.power === 'storm') want = d < 1.9 && same;
    else if (f.power === 'quake') want = d < 1.8 && same && !opp.airborne && opp.state !== 'dodge';
    if (want && Math.random() < dt * (0.6 + this.d.aggr)) inp.pressed.superpower = true;
  }
  return inp;
};
