const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 1280, height: 720 }, deviceScaleFactor: 1 });
  const errs = [];
  p.on('pageerror', e => errs.push('PAGEERR ' + e.message));
  p.on('console', m => { if (m.type() === 'error') errs.push(m.text()); });
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  await p.waitForTimeout(1500);
  await p.screenshot({ path: 'shots/1_title.png' });
  await p.keyboard.press('Enter'); await p.waitForTimeout(800);
  await p.screenshot({ path: 'shots/2_menu.png' });
  // CPU vs CPU -> select
  await p.keyboard.press('ArrowDown'); await p.keyboard.press('ArrowDown'); await p.keyboard.press('Enter');
  await p.waitForTimeout(4000);
  await p.screenshot({ path: 'shots/3_select.png' });
  await p.keyboard.press('Enter'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(400);
  await p.keyboard.press('Enter'); await p.waitForTimeout(1500);
  await p.keyboard.press('Enter'); await p.waitForTimeout(3000);
  await p.screenshot({ path: 'shots/4_intro.png' });
  await p.keyboard.press('Enter'); await p.waitForTimeout(9000);
  await p.screenshot({ path: 'shots/5_fight.png' });
  await p.waitForTimeout(4000);
  await p.screenshot({ path: 'shots/6_fight.png' });
  console.log(errs.slice(0, 10).join('\n') || 'no errors');
  await b.close();
})();
