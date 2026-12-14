import { BrawlMatch } from '../src/brawlmatch.js';
import { ROSTER, STEP } from '../src/config.js';
const m = new BrawlMatch([ROSTER[1], ROSTER[2]], ['hammer', 'pipe'], [{ type: 'cpu', difficulty: 'normal' }, { type: 'cpu', difficulty: 'hard' }], { difficulty: 'normal', rounds: 3 });
m.skipIntro = true;
let t = 0, lastHp = '', still = 0;
while (t < 900 && m.phase !== 'result') {
  m.update(STEP * m.timeScale, [null, null], [[0, 0], [0, 0]]);
  m.events.length = 0; t += STEP;
  if (Math.round(t * 120) % (120 * 20) === 0) console.log(t.toFixed(0), m.phase, m.round, m.fighters.map(f => `${f.state}/${f.zone}/${f.hp.toFixed(0)}/${f.pos.toArray().map(v=>v.toFixed(1))}/${f.weapon?f.weapon.def.id:'-'}`).join(' | '), m.tug ? 'TUG' : '');
}
