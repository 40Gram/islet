// Drive specific features in the real game and capture screenshots.
const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 1280, height: 720 } });
  const errs = [];
  p.on('pageerror', (e) => errs.push('PAGEERR ' + e.message + ' ' + (e.stack || '').slice(0, 200)));
  const shot = async (n) => { await p.screenshot({ path: `shots/f_${n}.png` }); console.log('shot', n); };
  const ev = (fn, arg) => p.evaluate(fn, arg);
  const until = async (fn, ms = 60000) => p.waitForFunction(fn, null, { timeout: ms });
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  await until(() => window.__game && window.__game.app.screen === 'splash', 240000);
  const ONLY = process.argv[2] || 'all';
  // controls screen (pretend two secrets were found)
  await ev(() => { localStorage.setItem('titleshot.secrets', JSON.stringify(['backfist', 'weapon'])); window.__game.show('controls'); });
  await p.waitForTimeout(800);
  await shot('controls');
  // fight: keyboard P1 (Усач) vs CPU (Кобра)
  await ev(() => { const g = window.__game; g.app.mode = 'pvc'; g.app.slots = [{ type: 'human', device: { type: 'kb' } }, { type: 'cpu' }]; g.app.sel[0].idx = 0; g.app.sel[1].idx = 2; g.S.difficulty = 'easy'; g.startFight(); });
  await until(() => window.__game.app.screen === 'fight' && window.__game.app.match, 120000);
  await ev(() => { window.__game.app.match.skipIntro = true; window.__msgScale = 6; });
  await until(() => window.__game.app.match.phase === 'fight', 60000);
  // make the CPU passive for clean shots
  await ev(() => { const m = window.__game.app.match; m.controllers[1] = { type: 'human', device: null }; const [a, o] = m.fighters; a.pos.set(-0.5, 0, 0); o.pos.set(0.45, 0, 0); });
  await p.waitForTimeout(1500);
  if (ONLY === 'all') {
  // kick: high kick (Y)
  await p.keyboard.press('KeyY');
  await until(() => { const f = window.__game.app.match.fighters[0]; return f.kick && f.kick.phase === 'ext'; }, 20000).catch(() => {});
  await shot('kick_high');
  await p.waitForTimeout(1500);
  await p.keyboard.press('KeyH');
  await until(() => { const f = window.__game.app.match.fighters[0]; return f.kick && f.kick.phase === 'ext'; }, 20000).catch(() => {});
  await shot('kick_front');
  await p.waitForTimeout(2500);
  }
  // secret: spinning backfist ← → I
  await ev(() => { const m = window.__game.app.match; const [a, o] = m.fighters; a.pos.set(-0.5, 0, 0); o.pos.set(0.4, 0, 0); a.setState('idle'); o.setState('idle'); });
  for (const k of ['ArrowLeft', 'ArrowRight', 'KeyI']) { await p.keyboard.press(k); await p.waitForTimeout(150); }
  await until(() => document.getElementById('center') && /СЕКРЕТНЫЙ/.test(document.getElementById('center').innerText), 20000).catch(() => console.log('no secret popup'));
  await shot('secret_backfist');
  // secret: weapon from under the ring (outside, near the apron)
  await p.waitForTimeout(2000);
  await ev(() => { const m = window.__game.app.match; const [a, o] = m.fighters; a.setState('idle'); a.pos.set(0, -1, 3.75); a.yaw = Math.PI; o.setState('idle'); o.pos.set(1.5, 0, 0); });
  await p.waitForTimeout(800);
  await p.keyboard.down('Space'); await p.keyboard.down('KeyB'); await p.waitForTimeout(500); await p.keyboard.press('KeyJ'); await p.waitForTimeout(500); await p.keyboard.up('KeyB'); await p.keyboard.up('Space');
  await p.waitForTimeout(120); await p.keyboard.press('ArrowUp'); await p.waitForTimeout(120); await p.keyboard.press('ArrowDown');
  await until(() => window.__game.app.match.fighters[0].state === 'pull', 20000).catch(() => console.log('no pull'));
  await p.waitForTimeout(500);
  await shot('weapon_pull');
  await until(() => !!window.__game.app.match.fighters[0].weapon, 30000).catch(() => console.log('no weapon'));
  await shot('weapon_out');
  await p.waitForTimeout(2500);
  // signature: choke tug-of-war, mash J
  await ev(() => { const m = window.__game.app.match; const [a, o] = m.fighters; if (a.weapon) a.dropWeapon(m); for (const f of [a, o]) { if (f.state !== 'idle') { f.setState('idle'); f.fall = 0; } } a.pos.set(-0.4, 0, 0); o.pos.set(0.3, 0, 0); a.sig = 100; });
  await p.keyboard.press('KeyR');
  await until(() => !!window.__game.app.match.tug, 20000).catch(() => console.log('no tug via R'));
  for (let i = 0; i < 8; i++) { await p.keyboard.press('KeyJ'); await p.waitForTimeout(60); }
  await shot('choke_tug');
  for (let i = 0; i < 30; i++) { await p.keyboard.press('KeyJ'); await p.waitForTimeout(50); }
  await p.waitForTimeout(1500);
  await shot('choke_end');
  // round transition
  await ev(() => { const m = window.__game.app.match; const o = m.fighters[1]; o.applyHP(999, m, m.fighters[0]); });
  await until(() => window.__game.app.match.phase === 'intro', 120000).catch(() => console.log('no round 2'));
  await until(() => /РАУНД 2/.test(document.getElementById('center').innerText), 30000).catch(() => {});
  await shot('round2');
  console.log(errs.slice(0, 10).join('\n') || 'no errors');
  await b.close();
})();
