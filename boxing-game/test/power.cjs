const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 1280, height: 720 } });
  const errs = [];
  p.on('pageerror', (e) => errs.push('PAGEERR ' + e.message));
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  await p.waitForFunction(() => window.__game && window.__game.app.screen === 'splash', null, { timeout: 240000 });
  await p.keyboard.press('Enter'); await p.waitForTimeout(500);
  await p.evaluate(() => { const g = window.__game; g.app.mode = 'pvc'; g.app.slots = [{ type: 'human', device: { type: 'kb' } }, { type: 'cpu' }]; g.app.sel[0].p = 6; g.startSelect(); });
  await p.waitForTimeout(6000);
  await p.keyboard.press('KeyE'); await p.waitForTimeout(400); // cycle superpower -> storm? (6 -> 0) back
  await p.keyboard.press('KeyQ'); await p.waitForTimeout(600);
  await p.screenshot({ path: 'shots/pw_select.png' });
  await p.evaluate(([p1, pw]) => { const g = window.__game; g.S.difficulty = 'easy'; g.app.sel[1].p = 1; g.startFight({ defs: [g.ROSTER[p1], g.ROSTER[2]], weapons: ['chair', 'bat'], powers: [pw, 'chin'] }); }, [+(process.env.P1 || 1), process.env.PW || 'quake']);
  await p.waitForFunction(() => window.__game.app.screen === 'fight', null, { timeout: 120000 });
  await p.evaluate(() => { window.__game.app.match.skipIntro = true; });
  await p.waitForFunction(() => window.__game.app.match.phase === 'fight', null, { timeout: 60000 });
  // bring fighters close & ready the power
  await p.evaluate(() => { const m = window.__game.app.match; m.fighters[0].powerCD = 0; m.fighters[0].pos.set(-0.45, 0, 0); m.fighters[1].pos.set(0.45, 0, 0); m.controllers[1].ai.d = { ...m.controllers[1].ai.d, aggr: 0 }; });
  await p.waitForTimeout(1500);
  await p.keyboard.down('KeyZ'); await p.waitForTimeout(150); await p.keyboard.up('KeyZ');
  for (let i = 0; i < 6; i++) {
    await p.waitForTimeout(700);
    const st = await p.evaluate(() => { const m = window.__game.app.match; return m.fighters.map((f) => f.state + ' hp' + f.hp.toFixed(0) + ' cd' + (f.powerCD || 0).toFixed(1)); });
    console.log(i, JSON.stringify(st));
    await p.screenshot({ path: `shots/pw_fire_${i}.png` });
  }
  console.log(errs.join('\n') || 'no errors');
  await b.close();
})();
