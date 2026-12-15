// Exhaustive CPU-vs-CPU matrix: every fighter pair, every weapon, every power, every difficulty.
import { BrawlMatch } from '../src/brawlmatch.js';
import { ROSTER, STEP, DIFFICULTY } from '../src/config.js';
import { WEAPON_LIST } from '../src/weapons.js';
import { POWER_LIST } from '../src/powers.js';
const DIFFS = Object.keys(DIFFICULTY);
const roundsOpts = [1, 3, 5];
let n = 0, fails = 0;
const total = {};
const t0 = Date.now();
for (let a = 0; a < ROSTER.length; a++) for (let b = 0; b < ROSTER.length; b++) {
  for (let k = 0; k < 4; k++) {
    const wa = WEAPON_LIST[(k + a) % 4], wb = WEAPON_LIST[(k + b + 1) % 4];
    const pa = POWER_LIST[(n * 3 + a) % POWER_LIST.length], pb = POWER_LIST[(n * 5 + b + 1) % POWER_LIST.length];
    const da = DIFFS[(n + a) % DIFFS.length], db = DIFFS[(n + 2) % DIFFS.length];
    const rounds = roundsOpts[n % 3];
    const m = new BrawlMatch([ROSTER[a], ROSTER[b]], [wa, wb], [{ type: 'cpu', difficulty: da }, { type: 'cpu', difficulty: db }], { difficulty: 'normal', rounds }, [pa, pb]);
    m.skipIntro = true;
    let t = 0, err = null, lastRound = 1, roundStarts = 1, idleStuck = 0;
    const counts = {};
    try {
      while (m.phase !== 'result' && t < 2400) {
        m.update(STEP * m.timeScale, [null, null], [[0, 0], [0, 0]]);
        for (const e of m.events) counts[e.type] = (counts[e.type] || 0) + 1;
        m.events.length = 0;
        if (m.round !== lastRound) { if (m.round !== lastRound + 1) throw new Error('round jumped ' + lastRound + '->' + m.round); lastRound = m.round; roundStarts++; }
        for (const f of m.fighters) {
          for (const v of [f.pos, f.pose.head, f.pose.glove[0], f.pose.glove[1], f.pose.knee[0], f.pose.ankle[1], f.pose.pelvis]) if (!Number.isFinite(v.x + v.y + v.z)) throw new Error('NaN state=' + f.state);
          if (!Number.isFinite(f.hp) || !Number.isFinite(f.stamina)) throw new Error('NaN hp/stamina');
          if (f.pos.y < -1.05 || f.pos.y > 3.2) throw new Error('bad y ' + f.pos.y.toFixed(2) + ' ' + f.state);
          if (Math.abs(f.pos.x) > 8 || Math.abs(f.pos.z) > 8) throw new Error('out of arena ' + f.state);
        }
        // a state that never ends = stuck
        for (const f of m.fighters) if (!['idle', 'punch', 'hit', 'scripted', 'out'].includes(f.state) && f.stateT > 25) throw new Error('stuck in ' + f.state + ' ' + f.stateT.toFixed(0) + 's');
        t += STEP;
      }
      if (m.phase !== 'result') throw new Error('no result after ' + t.toFixed(0) + 's, round ' + m.round + ' wins ' + m.wins + ' states ' + m.fighters.map((f) => f.state + '/' + f.zone + '/' + f.hp.toFixed(0)));
      if (Math.max(...m.wins) !== m.toWin) throw new Error('wins ' + m.wins + ' toWin ' + m.toWin);
    } catch (e) { err = e; }
    for (const [k2, v] of Object.entries(counts)) total[k2] = (total[k2] || 0) + v;
    const tag = `${ROSTER[a].nick}(${wa},${pa},${da}) vs ${ROSTER[b].nick}(${wb},${pb},${db}) R${rounds}`;
    if (err) { fails++; console.log('FAIL', tag, '-', err.message); }
    else if (process.argv[2] === '-v') console.log('ok', tag, `${t.toFixed(0)}s rounds=${m.round} wins=${m.wins}`);
    n++;
  }
}
console.log(`fights ${n}, fails ${fails}, ${((Date.now() - t0) / 1000).toFixed(0)}s wall`);
console.log('event totals', JSON.stringify(total));
