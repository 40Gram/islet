// Brawler: a Fighter with no-rules mechanics (weapons, ring exits, throws, dives, dodge, parry, daze).
import * as THREE from 'three';
import { Fighter, blankInput } from './fighter.js';
import { WEAPONS } from './weapons.js';
import { ROPE, APRON, FLOOR_Y, RING_Y } from './world.js';
import { clamp, lerp, smooth, approach, rand, angleWrap, UP } from './mathutil.js';

const V = THREE.Vector3;
const G = 13.5; // gravity (slightly heavier than real for a punchy feel)
const t1 = new V(), t2 = new V(), t3 = new V();

export const HP_PER_DMG = 0.32;

let swingSerial = 1;

export class Brawler extends Fighter {
  constructor(def, corner, world, weaponId) {
    super(def, corner);
    this.world = world;
    this.weaponChoice = weaponId || 'chair';
    this.resetBrawl();
  }

  resetBrawl() {
    this.hp = 100;
    this.vy = 0;
    this.airborne = false;
    this.weapon = null;           // {def, hp, model?}
    this.weaponOut = false;       // own weapon currently exists in the world
    this.weaponCD = 0;
    this.daze = 0; this.stunImmune = 0;
    this.iframes = 0; this.dodgeCD = 0; this.counterWindow = 0;
    this.parryT = 0; this.prevBlock = false;
    this.grabbed = null; this.grabT = 0; this.escape = 0;
    this.trav = null;
    this.downT = 0; this.getupInv = 0;
    this.swing = null;
    this.landing = 0;
    this.koed = false;
    this.kick = null; this.sp = null; this.spin = 0; this.poseLift = 0;
    this.rageT = 0; this.rageUsed = false; this.lowblowUsed = false;
    this.tokBuf = []; this.gassedT = 0; this.slamDmg = 0;
    if (this.resetPowerRound) this.resetPowerRound();
  }

  get isDown() { return this.state === 'down' || this.state === 'getup' || this.state === 'out'; }
  get busy() { return !['idle', 'punch', 'hit', 'feint', 'taunt'].includes(this.state); }
  get zone() {
    if (this.world.inRing(this.pos.x, this.pos.z)) return 'ring';
    if (this.world.onPlatform(this.pos.x, this.pos.z)) return 'apron';
    return 'floor';
  }

  // ----------------------------------------------------------------- update
  update(dt, inp, opp, ctx) {
    if (this.dodgeCD > 0) this.dodgeCD -= dt;
    if (this.iframes > 0) this.iframes -= dt;
    if (this.counterWindow > 0) this.counterWindow -= dt;
    if (this.parryT > 0) this.parryT -= dt;
    if (this.stunImmune > 0) this.stunImmune -= dt;
    if (this.weaponCD > 0) this.weaponCD -= dt;
    if (this.getupInv > 0) this.getupInv -= dt;
    if (this.landing > 0) this.landing -= dt;
    if (!['swing', 'pull', 'traverse', 'dodge', 'special', 'kick'].includes(this.state)) this.poseLift = approach(this.poseLift || 0, 0, 10, dt);
    // parry: a fresh block press opens a short window
    const blockEdge = inp.block && !this.prevBlock;
    this.prevBlock = inp.block;
    if (blockEdge && (this.state === 'idle' || this.state === 'hit')) this.parryT = 0.16;
    if (this.state !== 'special') this.spin = 0;
    if (this.powerTick && this.powerTick(dt, inp, opp, ctx)) { this.springs(dt); this.updateVertical(dt, ctx); return; }
    if (this.preMoves(dt, inp, opp, ctx)) { this.springs(dt); return; }

    switch (this.state) {
      case 'dazed': this.updateDazed(dt, inp, opp); this.springs(dt); this.updateVertical(dt, ctx); return;
      case 'dodge': this.updateDodge(dt, inp, opp); this.springs(dt); this.updateVertical(dt, ctx); return;
      case 'grab': this.updateGrab(dt, inp, opp, ctx); this.springs(dt); return;
      case 'grabbed': this.updateGrabbed(dt, inp, opp); this.springs(dt); return;
      case 'airborne': this.updateAirborne(dt, ctx); this.springs(dt); return;
      case 'traverse': this.updateTraverse(dt); this.springs(dt); return;
      case 'climb': this.updateClimb(dt, opp); this.springs(dt); return;
      case 'perched': this.updatePerched(dt, inp, opp, ctx); this.springs(dt); return;
      case 'pull': this.updatePull(dt, ctx); this.springs(dt); this.updateVertical(dt, ctx); return;
      case 'swing': this.updateSwing(dt, inp, opp, ctx); this.springs(dt); this.updateVertical(dt, ctx); return;
      case 'kick': this.updateKick(dt, inp, opp, ctx); this.springs(dt); this.updateVertical(dt, ctx); return;
      case 'special': this.updateSpecial(dt, inp, opp, ctx); this.springs(dt); return;
      case 'choke': case 'choked': this.updateChoke(dt, opp); this.springs(dt); return;
      case 'down': this.downT += dt; break;
      default: break;
    }
    // weapon attacks replace punches while holding a weapon
    if (this.weapon && (this.state === 'idle' || this.state === 'hit' && false)) {
      const P = inp.pressed;
      if (P.jab || P.cross || P.lhook || P.rhook) {
        const heavy = !P.jab || inp.power;
        this.startSwing(heavy, ctx);
        inp = { ...inp, pressed: {} };
      }
    }
    if (this.state === 'idle' || this.state === 'punch' || this.state === 'hit') {
      if (inp.pressed.dodge && this.dodgeCD <= 0 && this.stamina > 6 && (this.state !== 'punch' || this.canChain())) {
        this.startDodge(inp, opp, ctx);
        this.springs(dt);
        return;
      }
      if (inp.pressed.interact && this.state === 'idle') {
        if (this.interact(opp, ctx)) { this.springs(dt); return; }
      }
    }
    const prev = this.pos.clone();
    super.update(dt, inp, opp, ctx);
    if (!this.isDown) this.world.constrain(this, prev);
    this.updateVertical(dt, ctx);
    if (this.state === 'getup' && this.stateT < 0.05) this.getupInv = 1.2;
  }

  springs(dt) {
    this.stateT += 0; // stateT already advanced in helpers
    this.headSpring.update(dt); this.headRotSpring.update(dt); this.torsoSpring.update(dt);
  }

  // walking off the apron etc: simple gravity for non-airborne states
  updateVertical(dt, ctx) {
    if (this.airborne || this.state === 'traverse' || this.state === 'climb' || this.state === 'perched' || this.state === 'grabbed') return;
    const gy = this.world.floorAt(this.pos.x, this.pos.z);
    if (this.pos.y > gy + 0.01) {
      this.vy -= G * dt;
      this.pos.y += this.vy * dt;
      if (this.pos.y <= gy) {
        if (this.vy < -3.5 && !this.isDown) { this.landing = 0.3; this.torsoSpring.impulse(t1.set(3, 0, 0)); }
        this.pos.y = gy; this.vy = 0;
      }
    } else { this.pos.y = gy; this.vy = 0; }
  }

  // ----------------------------------------------------------------- interact (R3 / G)
  interact(opp, ctx) {
    const W = this.world;
    // drop weapon
    if (this.weapon) { this.dropWeapon(ctx); return true; }
    // pick up an item lying nearby
    for (const it of W.items) {
      if (it.held || !it.onGround) continue;
      if (Math.hypot(it.pos.x - this.pos.x, it.pos.z - this.pos.z) < 0.85 && Math.abs(it.pos.y - this.pos.y) < 0.6) {
        this.setState('pull'); this.pullItem = it; this.pullT = 0.45;
        return true;
      }
    }
    // grab the opponent
    if (opp && !opp.isDown && !opp.airborne && opp.state !== 'grabbed' && opp.state !== 'perched' && opp.state !== 'traverse' && opp.state !== 'climb') {
      const d = Math.hypot(opp.pos.x - this.pos.x, opp.pos.z - this.pos.z);
      if (d < 0.95 && Math.abs(opp.pos.y - this.pos.y) < 0.3) {
        if (opp.iframes > 0) return false;
        this.setState('grab'); opp.setState('grabbed');
        this.grabbed = opp; opp.grabbedBy = this; this.grabT = 2.6; opp.escape = 0;
        opp.punch = null; opp.buffer = null; this.punch = null; this.buffer = null;
        ctx && ctx.emit({ type: 'grab', fighter: this, target: opp });
        return true;
      }
    }
    const zone = this.zone;
    if (zone === 'ring') {
      const ci = W.nearCorner(this.pos, 0.85);
      if (ci >= 0) { this.startClimb(ci); return true; }
      if (W.ropeDist(this.pos.x, this.pos.z) < 0.5) { this.startTraverse('out'); return true; }
    } else if (zone === 'apron') {
      this.startTraverse('in');
      return true;
    } else {
      // near the apron edge: climb in
      const ex = APRON - Math.abs(this.pos.x), ez = APRON - Math.abs(this.pos.z);
      const outside = Math.max(Math.abs(this.pos.x), Math.abs(this.pos.z)) - APRON;
      if (outside < 0.6) { this.startTraverse('in'); return true; }
    }
    return false;
  }

  // ----------------------------------------------------------------- dodge
  startDodge(inp, opp, ctx) {
    let mx = inp.moveX, my = inp.moveY;
    this.rolling = Math.hypot(mx, my) >= 0.3;
    if (!this.rolling) { mx = 0; my = -1; }
    const fwd = this.forward(t1), lft = this.left(t2);
    const dir = new V().addScaledVector(fwd, my).addScaledVector(lft, -mx).normalize();
    this.dodgeDir = dir;
    this.punch = null; this.buffer = null;
    this.setState('dodge');
    this.iframes = 0.26;
    this.dodgeCD = 0.5;
    this.stamina -= 7;
    // perfect dodge: an incoming attack was about to land
    let perfect = false;
    if (opp) {
      const op = opp.punch, sw = opp.swing;
      if (opp.state === 'punch' && op && !op.resolved) {
        const left = op.phase === 'wind' ? op.wind - op.t + op.ext * 0.6 : (op.ext - op.t);
        if (left < 0.24 * (this.power === 'ghost' ? 2 : 1) && this.pos.distanceTo(opp.pos) < opp.reach + 0.6) perfect = true;
      }
      if (opp.state === 'swing' && sw && !sw.hit) {
        const left = sw.phase === 'wind' ? sw.wind - sw.t + sw.strike * 0.5 : sw.strike - sw.t;
        if (left < 0.28 * (this.power === 'ghost' ? 2 : 1) && this.pos.distanceTo(opp.pos) < (sw.def.reach + 0.8)) perfect = true;
      }
      if (opp.state === 'airborne' && opp.diving) perfect = true;
    }
    if (perfect) {
      this.counterWindow = 1.0;
      this.stamina += 5;
      ctx && ctx.emit({ type: 'perfectDodge', fighter: this });
    }
    ctx && ctx.emit({ type: 'dodge', fighter: this, perfect });
  }

  updateDodge(dt, inp, opp) {
    this.stateT += dt;
    const T = 0.34;
    const k = this.stateT / T;
    const sp = 5.2 * Math.max(0, 1 - k) * Math.max(0, 1 - k) + 0.4;
    const prev = this.pos.clone();
    this.pos.addScaledVector(this.dodgeDir, sp * dt);
    this.world.constrain(this, prev);
    // body language: lean into the dodge
    const fwd = this.forward(t1), lft = this.left(t2);
    const lx = this.dodgeDir.dot(lft), lz = this.dodgeDir.dot(fwd);
    this.lean.x = approach(this.lean.x, clamp(lx * 1.2, -1, 1), 18, dt);
    this.lean.d = approach(this.lean.d, this.rolling ? 1 : lz > 0.3 ? 0.6 : 0.25, 18, dt);
    // a roll tucks the whole body down low
    this.poseLift = this.rolling ? -0.32 * Math.sin(Math.PI * Math.min(1, k)) : 0;
    this.lean.b = approach(this.lean.b, lz < -0.3 ? -0.6 : 0, 18, dt);
    this.updateFacing(dt, opp);
    this.walk.copy(this.dodgeDir).multiplyScalar(sp);
    if (this.stateT >= T) { this.setState('idle'); }
  }

  // ----------------------------------------------------------------- daze
  startDaze(dur, ctx) {
    this.punch = null; this.buffer = null; this.swing = null;
    if (this.state === 'grab' && this.grabbed) this.releaseGrab();
    this.setState('dazed');
    this.daze = dur;
    this.blockAmt = 0;
    ctx && ctx.emit({ type: 'dazed', fighter: this, dur });
  }

  updateDazed(dt, inp, opp) {
    this.stateT += dt;
    this.daze -= dt;
    this.rocked = true;
    // mashing buttons shortens the daze a bit
    const P = inp.pressed;
    if (P.jab || P.cross || P.lhook || P.rhook || P.dodge || P.interact) this.daze -= 0.08;
    // stagger around
    const lft = this.left(t1);
    const wob = Math.sin(this.stateT * 3.1 + this.seed) * 0.35;
    this.pos.addScaledVector(lft, wob * dt);
    const prev = this.pos.clone();
    this.world.constrain(this, prev);
    this.lean.x = approach(this.lean.x, Math.sin(this.stateT * 2.3) * 0.5, 4, dt);
    this.lean.d = approach(this.lean.d, 0.25, 4, dt);
    this.blockAmt = approach(this.blockAmt, 0, 8, dt);
    this.twist = approach(this.twist, -this.leadSign * 0.2, 4, dt);
    this.updateFacing(dt * 0.3, opp);
    this.lastHitT += dt;
    if (this.daze <= 0) {
      this.stun *= 0.35;
      this.stunImmune = 2.5;
      this.rocked = false;
      this.setState('idle');
    }
  }

  // ----------------------------------------------------------------- grab / throw
  updateGrab(dt, inp, opp, ctx) {
    this.stateT += dt;
    this.grabT -= dt;
    const o = this.grabbed;
    if (!o || o.state !== 'grabbed') { this.releaseGrab(); this.setState('idle'); return; }
    // hold the opponent in front
    const fwd = this.forward(t1);
    const target = t2.copy(this.pos).addScaledVector(fwd, 0.62);
    o.pos.x = approach(o.pos.x, target.x, 14, dt);
    o.pos.z = approach(o.pos.z, target.z, 14, dt);
    o.yaw = this.yaw + Math.PI;
    // allow slow turning to aim the throw
    let mx = inp.moveX, my = inp.moveY;
    if (Math.hypot(mx, my) > 0.4) {
      const lft = this.left(t3);
      const dir = new V().addScaledVector(fwd, my).addScaledVector(lft, -mx);
      const want = Math.atan2(dir.x, dir.z);
      this.yaw += angleWrap(want - this.yaw) * (1 - Math.exp(-4 * dt));
    }
    this.lean.d = approach(this.lean.d, 0.2, 6, dt);
    this.twist = approach(this.twist, 0, 6, dt);
    const P = inp.pressed;
    if (P.jab || P.cross || P.lhook || P.rhook) {
      this.throwOpponent(ctx);
      return;
    }
    if (this.grabT <= 0 || o.escape >= 1) {
      ctx && ctx.emit({ type: 'grabBreak', fighter: o });
      this.releaseGrab();
      this.setState('idle');
      o.walk.copy(fwd).multiplyScalar(1.6);
      this.walk.copy(fwd).multiplyScalar(-1.2);
    }
  }

  updateGrabbed(dt, inp, opp) {
    this.stateT += dt;
    const P = inp.pressed;
    let presses = 0;
    for (const k of ['jab', 'cross', 'lhook', 'rhook', 'dodge', 'interact']) if (P[k]) presses++;
    this.escape += presses * (0.09 + 0.05 * this.s.power);
    if (inp.cpuEscape) this.escape += dt * inp.cpuEscape;
    this.lean.d = approach(this.lean.d, 0.3, 6, dt);
    this.blockAmt = approach(this.blockAmt, 0, 6, dt);
    const g = this.grabbedBy;
    if (!g || g.state !== 'grab') { this.grabbedBy = null; this.setState('idle'); }
  }

  releaseGrab() {
    const o = this.grabbed;
    if (o) { o.grabbedBy = null; if (o.state === 'grabbed') o.setState('idle'); }
    this.grabbed = null;
  }

  throwOpponent(ctx) {
    const o = this.grabbed;
    this.releaseGrab();
    this.setState('punch');
    // reuse a cross animation for the shove
    this.startPunch('cross', false, true, null);
    this.punch.resolved = true; this.punch.phase = 'ext'; this.punch.result = 'throw';
    const dir = this.forward(new V());
    const nearRopes = this.world.inRing(o.pos.x, o.pos.z) && this.world.ropeDist(o.pos.x, o.pos.z) < 1.1;
    const n = this.world.ropeNormal(o.pos.x, o.pos.z);
    const outward = nearRopes && dir.dot(n) > 0.5;
    const power = 0.85 + 0.3 * this.s.power;
    if (outward) {
      o.launch(t1.copy(dir).multiplyScalar(3.6 * power), 4.4, 'ringout', this, ctx);
      ctx && ctx.emit({ type: 'throwOut', fighter: this, target: o });
    } else {
      o.launch(t1.copy(dir).multiplyScalar(3.1 * power), 3.2, 'throw', this, ctx);
      ctx && ctx.emit({ type: 'toss', fighter: this, target: o });
    }
  }

  // ----------------------------------------------------------------- airborne
  launch(hvel, vy, kind, by, ctx) {
    if (this.state === 'grab') this.releaseGrab();
    if (this.weapon && Math.random() < 0.7) this.dropWeapon(ctx);
    this.punch = null; this.buffer = null; this.swing = null;
    this.setState('airborne');
    this.airborne = true;
    this.vel.copy(hvel); this.vel.y = 0;
    this.vy = vy;
    this.airKind = kind;
    this.airBy = by;
    this.fallType = 'back';
    this.diving = false;
    // face away from the direction of flight (flying backwards)
    if (hvel.lengthSq() > 0.01) this.yaw = Math.atan2(-hvel.x, -hvel.z);
  }

  updateAirborne(dt, ctx) {
    this.stateT += dt;
    this.vy -= G * dt;
    const prev = this.pos.clone();
    this.pos.addScaledVector(this.vel, dt);
    this.pos.y += this.vy * dt;
    // the ropes stop low flights (bounce back into the ring)
    if (this.world.inRing(prev.x, prev.z) && !this.world.inRing(this.pos.x, this.pos.z) && this.pos.y < RING_Y + 1.05 && !this.diving) {
      const n = this.world.ropeNormal(prev.x, prev.z);
      const vn = this.vel.dot(n);
      if (vn > 0) this.vel.addScaledVector(n, -1.7 * vn);
      this.pos.x = prev.x; this.pos.z = prev.z;
      ctx && ctx.emit({ type: 'ropeBounce', fighter: this });
    }
    this.world.constrain(this, prev);
    if (this.diving || this.airKind === 'hop') {
      this.fall = 0; // dive pose handled in pose code
    } else this.fall = Math.min(1, this.fall + dt * 2.6);
    const ground = this.world.groundAt(this.pos.x, this.pos.z);
    if (this.pos.y <= ground && this.vy < 0) {
      this.pos.y = ground;
      this.land(ctx);
    }
  }

  land(ctx) {
    const W = this.world;
    const speed = -this.vy;
    this.airborne = false;
    this.vy = 0;
    // tables break under falling bodies
    let table = null;
    for (const t of W.tables) if (!t.broken && W.inTable(t, this.pos.x, this.pos.z, 0.1) && this.pos.y > FLOOR_Y + 0.3) table = t;
    if (table) {
      table.broken = true;
      this.pos.y = FLOOR_Y;
      ctx && ctx.emit({ type: 'tableBreak', table, fighter: this });
    }
    if (this.diving) {
      ctx && ctx.diveLanded && ctx.diveLanded(this);
      this.diving = false;
      return;
    }
    if (this.airKind === 'hop') {
      this.vel.set(0, 0, 0); this.fall = 0; this.hopping = false;
      this.landing = 0.3;
      this.setState('idle');
      return;
    }
    let dmg = this.slamDmg || (this.airKind === 'ringout' ? 12 : 6);
    this.slamDmg = 0;
    if (table) dmg += 15;
    dmg += Math.max(0, speed - 5) * 1.5;
    this.applyHP(dmg, ctx, this.airBy);
    this.vel.set(0, 0, 0);
    this.punch = null;
    this.setState(this.koed ? 'out' : 'down');
    this.fall = 1; this.fallType = 'back';
    this.downT = 0;
    ctx && ctx.emit({ type: 'land', fighter: this, dmg, kind: this.airKind, table: !!table });
    if (this.hp > 0) ctx && ctx.onDown && ctx.onDown(this, 'land');
  }

  // ----------------------------------------------------------------- traverse ring
  startTraverse(dir) {
    const p = this.pos.clone();
    const W = this.world;
    let n;
    if (dir === 'out') n = W.ropeNormal(p.x, p.z);
    else n = W.ropeNormal(p.x, p.z).multiplyScalar(-1); // inward
    const T = { dir, n, p0: p, t: 0, seg: 0, pts: [p], dur: [], ys: [RING_Y], kinds: [] };
    const add = (pt, y, dur, kind) => { T.pts.push(pt); T.ys.push(y); T.dur.push(dur); T.kinds.push(kind); };
    const edge = () => Math.max(Math.abs(p.x), Math.abs(p.z));
    if (dir === 'out') {
      // walk up to the ropes, duck between the 2nd and 3rd rope, stand on the apron, jump down
      const atRope = p.clone().addScaledVector(n, (ROPE - edge()) - 0.32);
      const apron = atRope.clone().addScaledVector(n, 0.78);
      const floor = apron.clone().addScaledVector(n, 0.8);
      T.ys[0] = RING_Y;
      add(atRope, RING_Y, 0.25, 'walk');
      add(apron, RING_Y, 1.15, 'duck');
      add(apron.clone(), RING_Y, 0.2, 'pause');
      add(floor, FLOOR_Y, 0.55, 'drop');
    } else if (this.zone === 'floor') {
      // hands on the apron, climb up, then duck through the ropes into the ring
      T.ys[0] = FLOOR_Y;
      const atEdge = p.clone().addScaledVector(n, edge() - (APRON + 0.25));
      const apron = atEdge.clone().addScaledVector(n, APRON - ROPE - 0.15 + 0.25);
      const inside = apron.clone().addScaledVector(n, 0.85);
      add(atEdge, FLOOR_Y, 0.25, 'walk');
      add(apron, RING_Y, 0.95, 'climb');
      add(apron.clone(), RING_Y, 0.15, 'pause');
      add(inside, RING_Y, 1.1, 'duck');
    } else {
      T.ys[0] = RING_Y;
      const inside = p.clone().addScaledVector(n, 0.85);
      add(inside, RING_Y, 1.1, 'duck');
    }
    // rope crossing point (for the hands)
    const c = p.clone();
    if (Math.abs(n.x) > 0) c.x = Math.sign(dir === 'out' ? n.x : -n.x) * ROPE; else c.z = Math.sign(dir === 'out' ? n.z : -n.z) * ROPE;
    T.ropePt = c;
    this.trav = T;
    this.punch = null; this.buffer = null; this.swing = null;
    this.yaw = Math.atan2(n.x, n.z);
    this.setState('traverse');
  }

  updateTraverse(dt) {
    this.stateT += dt;
    const T = this.trav;
    T.t += dt;
    const i = T.seg;
    const k = clamp(T.t / T.dur[i], 0, 1);
    const a = T.pts[i], b = T.pts[i + 1];
    const kind = T.kinds[i];
    const ks = kind === 'duck' ? k : smooth(k);
    this.pos.x = lerp(a.x, b.x, ks);
    this.pos.z = lerp(a.z, b.z, ks);
    const y0 = T.ys[i], y1 = T.ys[i + 1];
    if (kind === 'drop') this.pos.y = lerp(y0, y1, k * k) + Math.sin(Math.PI * k) * 0.22; // hop off the apron
    else if (kind === 'climb') this.pos.y = lerp(y0, y1, smooth(clamp((k - 0.15) / 0.75, 0, 1)));
    else this.pos.y = y0;
    T.kind = kind; T.k = k;
    // body: deep duck while passing the ropes, crouch when climbing / landing
    let duck = 0, lift = 0, pitchB = 0;
    if (kind === 'duck') { const w = Math.sin(Math.PI * Math.min(1, k * 1.1)); duck = 0.95 * w; lift = -0.18 * w; }
    if (kind === 'climb') { duck = 0.6 * Math.sin(Math.PI * k); lift = -0.15 * Math.sin(Math.PI * k); }
    if (kind === 'drop') { lift = k > 0.75 ? -0.2 * Math.sin(Math.PI * (k - 0.75) / 0.25) : 0; }
    this.lean.d = approach(this.lean.d, duck, 14, dt);
    this.lean.b = approach(this.lean.b, pitchB, 10, dt);
    this.lean.x = approach(this.lean.x, 0, 10, dt);
    this.poseLift = approach(this.poseLift || 0, lift, 12, dt);
    this.blockAmt = approach(this.blockAmt, 0, 10, dt);
    this.climbing = kind === 'climb' ? Math.sin(Math.PI * k) : 0;
    this.walk.set(b.x - a.x, 0, b.z - a.z).multiplyScalar(1 / T.dur[i]);
    if (k >= 1) {
      T.seg++; T.t = 0;
      if (kind === 'drop') { this.landing = 0.3; this.torsoSpring.impulse(t1.set(2.5, 0, 0)); }
      if (T.seg >= T.pts.length - 1) {
        this.trav = null; this.climbing = 0; this.poseLift = 0;
        this.pos.y = this.world.floorAt(this.pos.x, this.pos.z);
        this.walk.set(0, 0, 0);
        this.setState('idle');
      }
    }
  }

  // ----------------------------------------------------------------- corner climb & dive
  startClimb(ci) {
    const c = this.world.corners[ci];
    this.climbCorner = ci;
    this.climbFrom = this.pos.clone();
    this.climbTo = new V(c.x, 1.0, c.z);
    this.punch = null; this.buffer = null;
    this.yaw = Math.atan2(c.x, c.z); // face the corner while climbing
    this.setState('climb');
  }

  updateClimb(dt, opp) {
    this.stateT += dt;
    const k = clamp(this.stateT / 0.9, 0, 1);
    this.pos.x = lerp(this.climbFrom.x, this.climbTo.x, smooth(k));
    this.pos.z = lerp(this.climbFrom.z, this.climbTo.z, smooth(k));
    this.pos.y = lerp(this.climbFrom.y, this.climbTo.y, smooth(k));
    this.climbing = Math.sin(Math.PI * k);
    this.lean.d = approach(this.lean.d, 0.3 * Math.sin(Math.PI * k), 10, dt);
    if (k >= 1) {
      this.climbing = 0;
      this.setState('perched');
      // turn around to face the ring
      this.yaw = Math.atan2(-this.climbTo.x, -this.climbTo.z);
    }
  }

  updatePerched(dt, inp, opp, ctx) {
    this.stateT += dt;
    // aim at the opponent
    if (opp) {
      const want = Math.atan2(opp.pos.x - this.pos.x, opp.pos.z - this.pos.z);
      this.yaw += angleWrap(want - this.yaw) * (1 - Math.exp(-5 * dt));
    }
    this.lean.d = approach(this.lean.d, 0.15, 6, dt);
    const P = inp.pressed;
    if (P.jab || P.cross || P.lhook || P.rhook) this.dive(opp, ctx);
    else if (P.interact || P.dodge || this.stateT > 6) {
      // hop back down into the ring
      const fwd = this.forward(t1);
      this.launch(fwd.multiplyScalar(1.2), 2.5, 'hop', null, ctx);
      this.fall = 0;
      this.hopping = true;
    }
  }

  dive(opp, ctx) {
    const from = this.pos.clone();
    let target;
    if (opp && Math.hypot(opp.pos.x - from.x, opp.pos.z - from.z) < 4.2) target = opp.pos.clone();
    else target = from.clone().addScaledVector(this.forward(t1), 2.4);
    target.y = this.world.floorAt(target.x, target.z);
    const T = 0.72;
    const hv = new V(target.x - from.x, 0, target.z - from.z).multiplyScalar(1 / T);
    const vy = (target.y - from.y + 0.5 * G * T * T) / T;
    this.setState('airborne');
    this.airborne = true;
    this.diving = true;
    this.vel.copy(hv);
    this.vy = vy;
    this.yaw = Math.atan2(hv.x, hv.z);
    this.airKind = 'dive';
    ctx && ctx.emit({ type: 'dive', fighter: this });
  }

  // ----------------------------------------------------------------- weapons
  updatePull(dt, ctx) {
    this.stateT += dt;
    const k = this.stateT / this.pullT;
    if (this.pullItem) {
      // quick pickup from the floor
      this.poseLift = -0.3 * Math.sin(Math.PI * Math.min(1, k));
      this.lean.d = approach(this.lean.d, 0.7 * Math.sin(Math.PI * Math.min(1, k)), 10, dt);
    } else {
      // kneel by the apron, reach under the skirt, drag the weapon out, stand up raising it
      const kneel = smooth(k / 0.2) * (1 - smooth((k - 0.72) / 0.22));
      this.poseLift = -0.48 * kneel;
      this.lean.d = approach(this.lean.d, k < 0.7 ? 0.75 : 0.0, 9, dt);
      this.lean.b = approach(this.lean.b, k > 0.78 ? -0.25 : 0, 8, dt);
      this.twist = approach(this.twist, k > 0.3 && k < 0.7 ? -this.leadSign * 0.5 : 0, 8, dt);
      if (k >= 0.55 && !this.weapon) {
        const it = ctx && ctx.spawnWeapon ? ctx.spawnWeapon(this, this.weaponChoice) : null;
        if (it) { it.held = this; it.onGround = false; this.weapon = it; this.weaponOut = true; it.owner = this; ctx.emit({ type: 'pullWeapon', fighter: this, item: it }); }
      }
    }
    this.blockAmt = approach(this.blockAmt, 0, 10, dt);
    if (this.stateT >= this.pullT) {
      if (this.pullItem) {
        const it = this.pullItem;
        if (!it.held && it.onGround) { it.held = this; it.onGround = false; this.weapon = it; ctx && ctx.emit({ type: 'pickup', fighter: this, item: it }); }
      }
      this.pullItem = null;
      this.poseLift = 0;
      this.setState('idle');
    }
  }

  // point under the apron skirt in front of the fighter (world)
  apronPoint(depth, y) {
    const n = this.pullN || this.world.ropeNormal(this.pos.x, this.pos.z);
    const p = this.pos.clone();
    if (Math.abs(n.x) > 0.5) p.x = n.x * (APRON - depth); else p.z = n.z * (APRON - depth);
    p.y = y;
    return p;
  }

  dropWeapon(ctx) {
    const it = this.weapon;
    if (!it) return;
    it.held = null; it.onGround = true;
    it.pos.copy(this.pos).addScaledVector(this.forward(t1), 0.45);
    it.pos.y = this.world.floorAt(it.pos.x, it.pos.z) + 0.03;
    it.yaw = this.yaw + 1.2;
    this.weapon = null;
    ctx && ctx.emit({ type: 'drop', fighter: this, item: it });
  }

  startSwing(heavy, ctx) {
    const def = this.weapon.def;
    const sp = def.speed * (0.85 + 0.3 * this.s.speed);
    this.swing = {
      serial: swingSerial++, def, heavy,
      wind: (heavy ? 0.42 : 0.2) / sp, strike: (heavy ? 0.16 : 0.12) / sp, rec: (heavy ? 0.45 : 0.3) / sp,
      t: 0, phase: 'wind', hit: false, crit: this.counterWindow > 0,
    };
    this.counterWindow = 0;
    this.stamina -= heavy ? 12 * def.weight : 6 * def.weight;
    this.lastPunchT = 0;
    this.punch = null; this.buffer = null;
    this.setState('swing');
    ctx && ctx.emit({ type: 'swingStart', fighter: this, heavy });
  }

  updateSwing(dt, inp, opp, ctx) {
    this.stateT += dt;
    const s = this.swing;
    s.t += dt;
    if (s.phase === 'wind' && s.t >= s.wind) { s.t -= s.wind; s.phase = 'strike'; ctx && ctx.emit({ type: 'whoosh', fighter: this, heavy: s.heavy }); }
    if (s.phase === 'strike') {
      const fwd = this.forward(t1);
      this.pos.addScaledVector(fwd, dt * (s.heavy ? 0.5 : 0.35));
      if (s.t >= s.strike) { s.t -= s.strike; s.phase = 'rec'; }
    }
    if (s.phase === 'rec' && s.t >= s.rec) { this.swing = null; this.setState('idle'); }
    const prev = this.pos.clone();
    this.world.constrain(this, prev);
    this.updateFacing(dt * 0.5, opp);
    // body follows the swing
    const k = s.phase === 'wind' ? smooth(s.t / s.wind) : s.phase === 'strike' ? 1 : 1 - smooth(s.t / s.rec);
    // weight shift: load the rear side in the wind-up, unwind through the strike, follow through
    const tw = s.phase === 'wind' ? 0.75 * k : s.phase === 'strike' ? lerp(0.75, -0.7, s.t / s.strike) : -0.7 * k;
    this.twist = approach(this.twist, tw * (s.heavy ? 0.45 : 1) * this.leadSign, 18, dt);
    this.lean.d = approach(this.lean.d, s.heavy && s.phase !== 'wind' ? 0.5 * k : 0.1 * k, 14, dt);
    this.lean.b = approach(this.lean.b, s.heavy && s.phase === 'wind' ? -0.45 * k : 0, 14, dt);
    this.lean.x = approach(this.lean.x, !s.heavy ? (s.phase === 'wind' ? -0.25 : 0.25) * k * this.leadSign : 0, 10, dt);
    this.poseLift = approach(this.poseLift || 0, s.heavy && s.phase !== 'wind' ? -0.17 * k : -0.04 * k, 12, dt);
    if (s.phase === 'rec' && s.t + dt >= s.rec) this.poseLift = 0;
    this.blockAmt = 0;
  }

  // weapon grip/direction in world: returns {grip, dir}
  weaponFrame() {
    const P = this.pose, ls = this.leadSign;
    const fwd = this.forward(new V()), lft = this.left(new V());
    const base = P.chest;
    const toW = (x, y, z) => new V().copy(base).addScaledVector(lft, x * ls).addScaledVector(UP, y).addScaledVector(fwd, z);
    const dirW = (x, y, z) => new V().addScaledVector(lft, x * ls).addScaledVector(UP, y).addScaledVector(fwd, z).normalize();
    // carry: held across the body, head of the weapon over the rear shoulder (never through the head)
    let grip = toW(-0.06, -0.3, 0.3), dir = dirW(-0.5, 0.78, 0.18);
    if (this.state === 'pull' && !this.pullItem) {
      const k = this.stateT / this.pullT;
      const under = this.apronPoint(0.25, this.world.floorAt(this.pos.x, this.pos.z) + 0.2);
      const side = toW(-0.32, -0.55, 0.15);
      const over = toW(-0.1, 0.42, 0.12);
      if (k < 0.75) { const u = smooth((k - 0.55) / 0.2); grip = under.clone().lerp(side, u); dir = fwd.clone().multiplyScalar(-1).lerp(dirW(-0.3, -0.2, -1), u).normalize(); dir.y -= 0.2; dir.normalize(); }
      else { const u = smooth((k - 0.75) / 0.25); grip = side.clone().lerp(over, u); dir = dirW(-0.3, -0.2, -1).lerp(dirW(-0.2, 1, 0.1), u).normalize(); }
      return { grip, dir };
    }
    const s = this.swing;
    if (this.state === 'swing' && s) {
      // u: 0 carry -> -1 wound up -> +1 follow-through -> 0 carry
      let u, carryW;
      if (s.phase === 'wind') { u = -smooth(s.t / s.wind); carryW = 1 - smooth(s.t / s.wind); }
      else if (s.phase === 'strike') { const q = s.t / s.strike; u = -1 + 2 * (q * q * (3 - 2 * q)); carryW = 0; }
      else { const q = smooth(s.t / s.rec); u = 1 - q; carryW = q; }
      let g, d;
      if (s.heavy) {
        // vertical overhead smash, hands start behind the head on the rear side
        const phi = THREE.MathUtils.degToRad(u < 0 ? lerp(70, 155, -u) : lerp(70, -30, u));
        d = new V().addScaledVector(fwd, Math.cos(phi)).addScaledVector(UP, Math.sin(phi)).addScaledVector(lft, -ls * 0.12).normalize();
        g = toW(-0.16, 0.1 + 0.32 * Math.max(0, Math.sin(phi)), 0.18 + 0.25 * Math.max(0, Math.cos(phi)));
      } else {
        // horizontal swing from the rear side around the front to the lead side
        const th = THREE.MathUtils.degToRad(u < 0 ? lerp(0, -115, -u) : lerp(0, 80, u));
        const dh = new V().addScaledVector(fwd, Math.cos(th)).addScaledVector(lft, ls * Math.sin(th));
        d = dh.clone().addScaledVector(UP, 0.22).normalize();
        g = new V().copy(base).addScaledVector(UP, -0.14).addScaledVector(dh, 0.3).addScaledVector(lft, -ls * 0.05);
      }
      grip = g.lerp(grip, carryW);
      dir = d.lerp(dir, carryW).normalize();
    }
    return { grip, dir };
  }

  // ----------------------------------------------------------------- punches (brawl rules)
  startPunch(id, body, power, ctx) {
    super.startPunch(id, body, power, ctx);
    if (this.counterWindow > 0) { this.punch.crit = true; this.counterWindow = 0; }
  }

  static untouchable(o) {
    return o.iframes > 0 || o.getupInv > 0 || o.state === 'choke' || o.state === 'choked' || o.state === 'traverse' || o.state === 'climb' || o.state === 'perched' || (o.state === 'airborne' && !o.diving) || o.koed;
  }

  checkPunch(opp) {
    if (Brawler.untouchable(opp) && this.punch && this.punch.phase === 'ext' && !this.punch.resolved) {
      // the punch sails through
      return null;
    }
    return super.checkPunch(opp);
  }

  resolveContact(opp, glove) {
    const ev = super.resolveContact(opp, glove);
    const toAtt = t1.subVectors(this.pos, opp.pos).setY(0).normalize();
    if (opp.parryT > 0 && toAtt.dot(opp.forward(t2)) > 0.3 && (opp.state === 'idle' || opp.state === 'hit')) {
      ev.type = 'parry';
    }
    return ev;
  }

  receiveWeapon(att, raw, heavy, point, ctx) {
    const res = { raw, knockdown: null, daze: 0 };
    const dir = t1.subVectors(this.pos, att.pos).setY(0).normalize();
    this.lastHitT = 0; this.flash = 0.15;
    this.applyHP(raw, ctx, att);
    this.headHP -= raw * 0.4;
    this.stun += raw * 1.25;
    this.faceDamage = Math.min(1, this.faceDamage + raw * 0.006);
    if (raw > 15 && Math.random() < 0.5) this.cut = Math.min(1, this.cut + 0.3);
    const k = 1 + raw * 0.1;
    this.headSpring.impulse(dir, k);
    this.headRotSpring.impulse(t2.set(-k * 6, (Math.random() - 0.5) * k * 10, (Math.random() - 0.5) * k * 6));
    this.torsoSpring.impulse(t2.set(-k * 1.5, 0, 0));
    this.pos.addScaledVector(dir, 0.06 + raw * 0.006);
    this.punch = null; this.buffer = null; this.swing = null;
    if (this.isDown) return res;
    const thr = this.stunThreshold;
    if (this.headHP <= 0 || this.stun > thr || (heavy && raw >= 24)) res.knockdown = 'back';
    else if (this.state !== 'dazed' && this.stunImmune <= 0 && (heavy || this.stun > thr * 0.55)) res.daze = clamp(1.3 + raw * 0.04, 1.3, 2.6);
    else { this.hitstun = 0.35; if (this.state !== 'dazed') this.setState('hit'); }
    return res;
  }

  // ----------------------------------------------------------------- damage
  applyHP(amount, ctx, by) {
    if (this.koed) return;
    this.hp = Math.max(0, this.hp - amount);
    if (this.hp <= 0) {
      this.koed = true;
      ctx && ctx.onKO && ctx.onKO(this, by);
    }
  }

  receive(ev) {
    super.receive(ev);
    const thr = this.stunThreshold;
    const blocked = ev.type === 'block';
    if (ev.attacker.counterWindowUsed) { ev.dmg *= 1.0; }
    this.applyHP(ev.dmg * (blocked ? 0.08 : HP_PER_DMG) * (ev.attacker.rageT > 0 ? 1.4 : 1), ev.ctx, ev.attacker);
    if (!blocked && !ev.knockdown && !this.koed && this.state !== 'dazed' && this.stunImmune <= 0 && (this.stun > thr * 0.62 || ev.crit)) {
      ev.daze = clamp(1.2 + this.stun / thr * 1.2, 1.2, 2.6);
    }
    return ev;
  }

  // ----------------------------------------------------------------- pose additions
  computePose(opp, time, dt) {
    // dive & perched & climbing tweaks drive generic pose parameters
    const savedFall = this.fall, savedYaw = this.yaw;
    if (this.state === 'airborne' && this.diving) { this.fall = 0; }
    if (this.spin) this.yaw += this.spin;
    super.computePose(opp, time, dt);
    this.fall = savedFall; this.yaw = savedYaw;
    this.poseMoves(opp);
    const P = this.pose;
    const fwd = this.forward(t1), lft = this.left(t2);
    if (this.state === 'airborne' && this.diving) {
      // superman dive: body tilts forward, fists out front
      const k = clamp(this.stateT / 0.35, 0, 1);
      for (let i = 0; i < 2; i++) {
        const side = i === 0 ? 1 : -1;
        const g = new V().copy(P.head).addScaledVector(fwd, 0.55 * k + 0.2).addScaledVector(lft, side * 0.12).addScaledVector(UP, -0.05);
        P.glove[i].lerp(g, k);
      }
    }
  }

  computeGloveTarget(i, side, isLead, opp, fwd, lft, time, fallK, fallG) {
    if (this.weapon && !this.isDown && this.state !== 'airborne' && this.state !== 'grabbed') {
      const { grip, dir } = this.weaponFrame();
      this.wGrip = grip; this.wDir = dir;
      const lead = isLead;
      if (this.weapon.def.twoHanded || this.state === 'swing') {
        return lead ? grip.clone().addScaledVector(dir, 0.14) : grip.clone();
      }
      if (!lead) return grip.clone();
    }
    if (this.state === 'pull' && !this.weapon) {
      const k = this.stateT / this.pullT;
      if (!this.pullItem && !isLead) {
        // rear hand lifts the skirt and digs under the apron
        const reach = smooth((k - 0.12) / 0.25);
        const dig = Math.sin(k * 18) * 0.05 * reach;
        const start = new V().copy(this.pose.shoulder[i]).addScaledVector(UP, -0.35).addScaledVector(fwd, 0.2);
        const under = this.apronPoint(0.25 + dig, this.pos.y + 0.2).addScaledVector(lft, side * 0.12);
        return start.lerp(under, reach);
      }
      if (!this.pullItem && isLead) {
        // lead hand braces on the apron edge
        const edge = this.apronPoint(-0.02, 0.02).addScaledVector(lft, side * 0.28);
        const start = new V().copy(this.pose.shoulder[i]).addScaledVector(UP, -0.3).addScaledVector(fwd, 0.25);
        return start.lerp(edge, smooth((k - 0.05) / 0.2));
      }
      return new V().copy(this.pose.chest).addScaledVector(fwd, 0.5).addScaledVector(lft, side * 0.18).addScaledVector(UP, -0.55);
    }
    if (this.state === 'special' && this.sp) {
      const g = this.specialGlove(i, side, isLead, fwd, lft);
      if (g) return g;
    }
    if (this.state === 'choke' && this.chokeTarget) {
      const o = this.chokeTarget;
      return new V().copy(o.pose.chest).addScaledVector(o.forward(new V()), -0.12).addScaledVector(lft, side * 0.1).addScaledVector(UP, isLead ? 0.05 : -0.1);
    }
    if (this.state === 'choked') {
      return new V().copy(this.pose.chest).addScaledVector(fwd, 0.28).addScaledVector(lft, side * 0.2).addScaledVector(UP, 0.12 + 0.04 * Math.sin(time * 14 + side));
    }
    if (this.state === 'grab' && this.grabbed) {
      const o = this.grabbed;
      return new V().copy(o.pose.chest).addScaledVector(lft, side * 0.2).addScaledVector(UP, isLead ? 0.12 : -0.05);
    }
    if (this.state === 'grabbed') {
      return new V().copy(this.pose.chest).addScaledVector(fwd, 0.3).addScaledVector(lft, side * 0.12).addScaledVector(UP, 0.05);
    }
    if (this.state === 'traverse' && this.trav && this.trav.kind === 'duck') {
      // one hand lifts the top rope, the other presses the middle rope down
      const rp = this.trav.ropePt;
      const g = new V(rp.x, 0, rp.z).addScaledVector(lft, side * 0.22);
      g.y = isLead ? 1.2 + 0.1 * Math.sin(Math.PI * this.trav.k) : 0.72;
      return g;
    }
    if (this.state === 'traverse' && this.trav && this.trav.kind === 'climb') {
      const k = this.trav.k;
      const g = new V().copy(this.pos).addScaledVector(fwd, 0.35).addScaledVector(lft, side * 0.25);
      g.y = Math.max(this.pos.y + 0.3, 0.05 + 0.25 * k);
      return g;
    }
    if (this.state === 'climb' || this.state === 'traverse' && this.climbing > 0.05) {
      return new V().copy(this.pose.shoulder[i]).addScaledVector(fwd, 0.4).addScaledVector(UP, 0.15 + 0.1 * Math.sin(time * 8 + side)).addScaledVector(lft, side * 0.1);
    }
    if (this.state === 'perched') {
      // arms raised, playing to the crowd
      const pump = Math.abs(Math.sin(time * 4)) * 0.08;
      return new V().copy(this.pose.shoulder[i]).addScaledVector(UP, 0.42 + pump).addScaledVector(lft, side * 0.22).addScaledVector(fwd, 0.05);
    }
    if (this.state === 'dazed') {
      const g = super.computeGloveTarget(i, side, isLead, opp, fwd, lft, time, fallK, fallG);
      return g.addScaledVector(UP, -0.28 - 0.05 * Math.sin(time * 3 + side)).addScaledVector(lft, side * 0.06);
    }
    return super.computeGloveTarget(i, side, isLead, opp, fwd, lft, time, fallK, fallG);
  }
}
