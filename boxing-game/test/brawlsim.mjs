import { BrawlMatch } from '../src/brawlmatch.js';
import { ROSTER, STEP } from '../src/config.js';
const W = ['chair', 'hammer', 'bat', 'pipe'];
const n = +(process.argv[2] || 6);
for (let k = 0; k < n; k++) {
  const a = k % ROSTER.length, b = (k + 1) % ROSTER.length;
  const m = new BrawlMatch([ROSTER[a], ROSTER[b]], [W[k % 4], W[(k + 2) % 4]], [{ type: 'cpu', difficulty: 'normal' }, { type: 'cpu', difficulty: 'hard' }], { difficulty: 'normal', rounds: 3 });
  m.skipIntro = true;
  let t = 0; const counts = {}; const states = {};
  while (m.phase !== 'result' && t < 1500) {
    m.update(STEP * m.timeScale, [null, null], [[0, 0], [0, 0]]);
    for (const e of m.events) counts[e.type] = (counts[e.type] || 0) + 1;
    m.events.length = 0;
    for (const f of m.fighters) { states[f.state] = (states[f.state] || 0) + 1;
      for (const v of [f.pos, f.pose.head, f.pose.glove[0], f.pose.knee[1]]) if (!Number.isFinite(v.x + v.y + v.z)) throw new Error('NaN ' + f.state + ' t=' + t);
      if (f.pos.y < -1.05 || f.pos.y > 3) throw new Error('bad y ' + f.pos.y + ' ' + f.state);
    }
    t += STEP;
  }
  const r = m.result;
  console.log(`   rounds ${m.round} wins ${m.wins} final ${m.fighters.map(f=>f.state+'/'+f.zone+'/'+f.hp.toFixed(0)+'/'+(m.tug?'tug':'')+'/'+f.pos.toArray().map(v=>v.toFixed(1))).join(' | ')}`);
  console.log(`#${k} ${ROSTER[a].nick} vs ${ROSTER[b].nick}: ${r ? r.winner.def.nick + ' KO ' + r.time.toFixed(0) + 's' : 'NO RESULT phase=' + m.phase + ' hp=' + m.fighters.map(f => f.hp.toFixed(0))} | ${JSON.stringify(counts)}`);
  console.log('   states', JSON.stringify(Object.fromEntries(Object.entries(states).map(([k, v]) => [k, (v / 120).toFixed(0)]))));
}
