import { BrawlMatch } from '../src/brawlmatch.js';
import { ROSTER, STEP } from '../src/config.js';
const W = ['chair', 'hammer', 'bat', 'pipe'];
for (let k = 0; k < 30; k++) {
  const a = k % 3, b = (k + 1) % 3;
  const m = new BrawlMatch([ROSTER[a], ROSTER[b]], [W[k % 4], W[(k + 2) % 4]], [{ type: 'cpu', difficulty: 'normal' }, { type: 'cpu', difficulty: 'hard' }], { difficulty: 'normal', rounds: 3 });
  m.skipIntro = true;
  let t = 0, lastChange = 0, lastHp = '';
  while (m.phase !== 'result' && t < 1500) {
    m.update(STEP * m.timeScale, [null, null], [[0, 0], [0, 0]]);
    m.events.length = 0; t += STEP;
    const hp = m.fighters.map(f => f.hp.toFixed(0)).join(',') + m.round;
    if (hp !== lastHp) { lastHp = hp; lastChange = t; }
    if (t - lastChange > 60) {
      console.log('STUCK fight', k, 't', t.toFixed(0));
      for (let i = 0; i < 2; i++) {
        const f = m.fighters[i], ai = m.controllers[i].ai, o = m.fighters[1 - i];
        const inp = ai.think(STEP, o);
        console.log(' ', f.def.nick, f.state, f.zone, f.pos.toArray().map(v => v.toFixed(2)), 'goal', ai.goal, 'apart', (ai.apartT || 0).toFixed(1), 'wout', f.weaponOut, f.weaponCD.toFixed(1), 'wpn', !!f.weapon, 'inp', JSON.stringify({ mx: inp.moveX.toFixed(2), my: inp.moveY.toFixed(2), p: inp.pressed, s: inp.secret }));
      }
      for (let j = 0; j < 4; j++) {
        for (let q = 0; q < 30; q++) m.update(STEP, [null, null], [[0, 0], [0, 0]]);
        console.log('   +', m.fighters.map(f => f.state + ' ' + f.pos.toArray().map(v => v.toFixed(3)) + ' walk ' + f.walk.toArray().map(v => v.toFixed(2)) + ' yaw ' + f.yaw.toFixed(2)).join(' || '));
      }
      break;
    }
  }

}
