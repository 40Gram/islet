// Automated play-through in a headless browser: menus, select, a CPU fight, screenshots.
const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--autoplay-policy=no-user-gesture-required'] });
  const p = await b.newPage({ viewport: { width: 1280, height: 720 } });
  const errs = [];
  p.on('pageerror', (e) => errs.push('PAGEERR ' + e.message));
  p.on('console', (m) => { if (m.type() === 'error') errs.push('CONSOLE ' + m.text()); });
  const shot = async (n) => { await p.screenshot({ path: `shots/p_${n}.png` }); };
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  await p.waitForFunction(() => window.__game && window.__game.app.screen === 'splash', null, { timeout: 240000 });
  await shot('01_splash');
  await p.keyboard.press('Enter'); await p.waitForTimeout(600);
  await shot('02_menu');
  const mode = process.argv[2] || 'cvc';
  if (mode === 'cvc') {
    await p.evaluate(() => { const g = window.__game; g.app.mode = 'cvc'; g.app.slots = [{ type: 'cpu' }, { type: 'cpu' }]; g.startSelect(); });
  } else {
    await p.keyboard.press('Enter'); await p.waitForTimeout(400); // PvC
    await p.keyboard.press('Enter'); await p.waitForTimeout(400); // join with keyboard
    await shot('03_join');
    await p.keyboard.press('Enter'); await p.waitForTimeout(400);
  }
  await p.waitForTimeout(5000);
  await shot('04_select');
  await p.keyboard.press('ArrowDown'); await p.waitForTimeout(300);
  await p.keyboard.press('Enter'); await p.waitForTimeout(500);
  await p.keyboard.press('Enter'); await p.waitForTimeout(500);
  await shot('05_select_ready');
  await p.waitForFunction(() => window.__game.app.screen === 'prefight', null, { timeout: 30000 });
  await shot('05b_prefight');
  await p.keyboard.press('Enter');
  await p.waitForFunction(() => window.__game.app.screen === 'fight', null, { timeout: 60000 });
  await p.waitForTimeout(2500);
  await shot('06_intro');
  await p.keyboard.press('Enter');
  const plan = (process.argv[3] || '').split(',').filter(Boolean);
  for (let i = 0; i < 14; i++) {
    await p.waitForTimeout(4000);
    if (plan.length && mode !== 'cvc') {
      for (const k of plan) { await p.keyboard.down(k); await p.waitForTimeout(80); await p.keyboard.up(k); }
    }
    const info = await p.evaluate(() => { const m = window.__game.app.match; return m ? { phase: m.phase, t: m.fightTime.toFixed(1), f: m.fighters.map((f) => [f.state, f.zone, f.hp.toFixed(0), f.weapon ? f.weapon.def.id : '-']) } : window.__game.app.screen; });
    console.log(JSON.stringify(info));
    await shot('07_fight_' + String(i).padStart(2, '0'));
    if (info && info.phase === 'result') break;
  }
  await p.waitForTimeout(3000);
  await shot('08_end');
  console.log(errs.slice(0, 15).join('\n') || 'no errors');
  await b.close();
})();
