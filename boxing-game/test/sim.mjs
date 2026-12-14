import { Match } from '../src/match.js';
import { ROSTER, STEP } from '../src/config.js';

function runFight(ai, bi, diffA = 'normal', diffB = 'normal', rounds = 6, len = 120, verbose = false) {
  const m = new Match([ROSTER[ai], ROSTER[bi]], [{ type: 'cpu', difficulty: diffA }, { type: 'cpu', difficulty: diffB }], { rounds, roundLength: len, difficulty: 'normal' });
  m.skipIntro = true;
  let t = 0, counts = {};
  const maxT = rounds * (len + 60) + 200;
  while (m.phase !== 'result' && t < maxT) {
    m.update(STEP * m.timeScale, [null, null], [[0, 0], [0, 0]]);
    if (m.phase === 'break') m.skipBreak = true;
    for (const e of m.events) {
      counts[e.type] = (counts[e.type] || 0) + 1;
      if (verbose && ['knockdown', 'ko', 'tko', 'getup', 'roundEnd', 'decision'].includes(e.type)) console.log(t.toFixed(1), e.type, e.fighter ? e.fighter.name : '', e.round || '');
    }
    m.events.length = 0;
    t += STEP;
    // sanity
    for (const f of [...m.fighters, m.ref]) {
      const P = f.pose;
      for (const v of [P.head, P.glove[0], P.glove[1], P.knee[0], P.ankle[1], f.pos]) {
        if (!Number.isFinite(v.x + v.y + v.z)) throw new Error('NaN pose for ' + f.name + ' phase ' + m.phase + ' state ' + f.state);
      }
    }
  }
  const r = m.result;
  return { winner: r && r.winner ? r.winner.name : 'draw', method: r ? r.method : 'TIMEOUT phase=' + m.phase, round: r ? r.round : -1, t: t.toFixed(0), counts, totals: m.stats.map(s => s.reduce((a, x) => ({ thrown: a.thrown + x.thrown, landed: a.landed + x.landed }), { thrown: 0, landed: 0 })), cards: r && r.totals };
}

const n = +(process.argv[2] || 6);
const wins = {};
for (let k = 0; k < n; k++) {
  const a = k % ROSTER.length, b = (k * 3 + 1) % ROSTER.length;
  if (a === b) continue;
  const r = runFight(a, b, 'normal', 'normal', 6, 120, k === 0);
  console.log(`${ROSTER[a].name} vs ${ROSTER[b].name}: ${r.winner} by ${r.method} R${r.round} | punches ${JSON.stringify(r.totals)} | hits ${r.counts.hit||0} blocks ${r.counts.block||0} miss ${r.counts.miss||0} kd ${r.counts.knockdown||0} clinch ${r.counts.clinch||0} slip ${r.counts.slip||0} | ${JSON.stringify(r.cards)}`);
}
