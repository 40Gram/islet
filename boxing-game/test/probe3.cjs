const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 640, height: 360 } });
  p.on('pageerror', (e) => console.log('PAGEERR', e.message));
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  await p.waitForFunction(() => window.__game && window.__game.app.screen === 'splash', null, { timeout: 240000 });
  await p.evaluate(() => { const g = window.__game; g.app.mode = 'pvc'; g.app.slots = [{ type: 'human', device: { type: 'kb' } }, { type: 'cpu' }]; g.startFight(); });
  await p.waitForFunction(() => window.__game.app.screen === 'fight' && window.__game.app.match, null, { timeout: 120000 });
  await p.evaluate(() => { window.__game.app.match.skipIntro = true; });
  await p.waitForFunction(() => window.__game.app.match.phase === 'fight', null, { timeout: 60000 });
  await p.evaluate(() => { const m = window.__game.app.match; m.controllers[1] = { type: 'human', device: null }; });
  for (const k of ['ArrowLeft', 'ArrowRight', 'KeyI']) { await p.keyboard.press(k); await p.waitForTimeout(150); }
  await p.waitForTimeout(500);
  console.log(await p.evaluate(() => { const f = window.__game.app.match.fighters[0]; return JSON.stringify({ st: f.state, buf: (f.tokBuf || []).map((x) => x.t + '@' + x.at.toFixed(2)), time: f.time }); }));
  await b.close();
})();
