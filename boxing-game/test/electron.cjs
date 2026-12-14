// Launch the packaged desktop app and confirm it reaches the splash screen without errors.
const { _electron: electron } = require('playwright');
(async () => {
  const app = await electron.launch({ executablePath: process.argv[2], args: ['--no-sandbox', '--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const win = await app.firstWindow();
  const errs = [];
  win.on('pageerror', (e) => errs.push('PAGEERR ' + e.message));
  win.on('console', (m) => { if (m.type() === 'error') errs.push('CONSOLE ' + m.text()); });
  await win.waitForFunction(() => window.__game && window.__game.app.screen === 'splash', null, { timeout: 240000 });
  console.log('title:', await win.title(), 'url:', win.url());
  await win.screenshot({ path: 'shots/electron_splash.png' });
  await win.keyboard.press('Enter'); await win.waitForTimeout(1500);
  await win.screenshot({ path: 'shots/electron_menu.png' });
  console.log('screen:', await win.evaluate(() => window.__game.app.screen));
  console.log(errs.join('\n') || 'no errors');
  await app.close();
})().catch((e) => { console.error('FAIL', e.message); process.exit(1); });
