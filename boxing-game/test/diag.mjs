import { Match } from '../src/match.js';
import { ROSTER, STEP } from '../src/config.js';
const m = new Match([ROSTER[+process.argv[2]||0], ROSTER[+process.argv[3]||1]], [{ type: 'cpu' }, { type: 'cpu' }], { rounds: 2, roundLength: 60, difficulty: 'normal' });
m.skipIntro = true;
const bins = {};
let t = 0;
const track = new Map();
while (m.phase !== 'result' && t < 200) {
  m.update(STEP, [null, null], [[0,0],[0,0]]);
  if (m.phase === 'break') m.skipBreak = true;
  for (const f of m.fighters) {
    const p = f.punch; if (!p || p.phase !== 'ext' || p.resolved) continue;
    const o = m.opp(f);
    const g = f.pose.glove[f.handIndex(p.def.hand)];
    const tgt = p.body ? o.pose.bodyPoint : p.def.path === 'upper' ? o.pose.chin : o.pose.head;
    const d = g.distanceTo(tgt);
    const k = p.serial;
    const cur = track.get(k) || { min: 9, dist: f.pos.distanceTo(o.pos), id: p.def.id + (p.body ? 'B' : '') , aimErr: p.aim.distanceTo(tgt)};
    cur.min = Math.min(cur.min, d); track.set(k, cur);
  }
  for (const e of m.events) if (e.type === 'miss' || e.type === 'hit' || e.type==='block') {
    const c = track.get(e.punch.serial); if (!c) continue;
    const key = e.attacker.def.id + ' ' + e.type + ' ' + c.id;
    (bins[key] = bins[key] || []).push(`${c.dist.toFixed(2)}/${c.min.toFixed(2)}/${c.aimErr.toFixed(2)}`);
  }
  m.events.length = 0; t += STEP;
}
for (const [k, v] of Object.entries(bins)) console.log(k, v.length, v.slice(0, 12).join(' '));
