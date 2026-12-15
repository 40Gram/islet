const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 1280, height: 720 } });
  const errs = [];
  p.on('pageerror', (e) => errs.push('PAGEERR ' + e.message));
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  await p.waitForFunction(() => window.__game && window.__game.app.screen === 'splash', null, { timeout: 240000 });
  await p.keyboard.press('Enter');
  await p.evaluate(() => { const g = window.__game; g.app.mode = 'cvc'; g.app.slots = [{ type: 'cpu' }, { type: 'cpu' }]; g.startSelect(); });
  await p.waitForTimeout(3000);
  await p.evaluate(() => window.__game.startFight());
  await p.waitForFunction(() => window.__game.app.screen === 'fight', null, { timeout: 120000 });
  await p.waitForTimeout(1500);
  // freeze the AI and make fighter 0 leave the ring
  await p.evaluate(() => {
    const m = window.__game.app.match; m.skipIntro = true;
    for (const c of m.controllers) if (c.ai) c.ai.think = () => ({ moveX: 0, moveY: 0, headX: 0, headY: 0, pressed: {}, tokens: [], held: {} });
  });
  await p.waitForTimeout(1500);
  await p.evaluate(() => { const m = window.__game.app.match; const f = m.fighters[0]; f.pos.set(0, 0, -2.3); f.yaw = Math.PI; f.setState('idle'); f.startTraverse('out'); window.__game.director.update = function () { const c = this.cam; c.position.set(2.6, 1.3, -4.2); c.lookAt(0, 0.6, -2.9); }; });
  for (let i = 0; i < 6; i++) { await p.waitForTimeout(1400); await p.screenshot({ path: `shots/trav_${i}.png` }); console.log(await p.evaluate(() => { const f = window.__game.app.match.fighters[0]; return f.state + ' ' + (f.trav ? f.trav.kind : '') + ' y=' + f.pos.y.toFixed(2); })); }
  console.log(errs.join('\n') || 'no errors');
  await b.close();
})();
