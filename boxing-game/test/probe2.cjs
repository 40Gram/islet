const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 1280, height: 720 } });
  p.on('pageerror', (e) => console.log('PAGEERR', e.message, e.stack && e.stack.slice(0, 300)));
  p.on('console', (m) => console.log('CONSOLE', m.type(), m.text().slice(0, 300)));
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  for (let i = 0; i < 9; i++) {
    await p.waitForTimeout(10000);
    const s = await p.evaluate(() => ({ scr: window.__game && window.__game.app.screen, txt: document.getElementById('loadtxt') && document.getElementById('loadtxt').textContent, ui: document.getElementById('ui').innerText.slice(0, 200) }));
    console.log(i, JSON.stringify(s));
    if (s.scr === 'splash') break;
  }
  await p.screenshot({ path: 'shots/probe2.png' });
  await b.close();
})();
