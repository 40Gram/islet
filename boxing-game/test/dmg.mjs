import { Match } from '../src/match.js';
import { ROSTER, STEP } from '../src/config.js';
const m = new Match([ROSTER[+process.argv[2]||1], ROSTER[+process.argv[3]||4]], [{ type: 'cpu' }, { type: 'cpu' }], { rounds: 3, roundLength: 120, difficulty: 'normal' });
m.skipIntro = true; let t = 0;
while (m.phase !== 'result' && t < 600) {
  m.update(STEP*m.timeScale, [null, null], [[0,0],[0,0]]);
  if (m.phase === 'break') m.skipBreak = true;
  for (const e of m.events) {
    if (e.type === 'hit') console.log(t.toFixed(1), e.attacker.def.id, e.punch.def.id + (e.punch.body?'B':'') + (e.punch.power?'P':''), 'dmg', e.dmg.toFixed(1), e.counter?'CTR':'', 'stun', e.defender.stun.toFixed(0), '/', e.defender.stunThreshold.toFixed(0), 'hp', e.defender.headHP.toFixed(0), e.defender.bodyHP.toFixed(0), 'st', e.defender.stamina.toFixed(0), e.knockdown||'');
    if (['knockdown','ko','getup','roundEnd'].includes(e.type)) console.log('   >>', e.type, e.fighter?.def.id||'');
  }
  m.events.length = 0; t += STEP;
}
console.log(m.result.method, m.result.winner?.def.id);
