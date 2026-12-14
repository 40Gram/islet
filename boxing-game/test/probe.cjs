const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage();
  await p.route('http://game.local/**', (route) => {
    const u = new URL(route.request().url());
    const fp = path.join(process.cwd(), decodeURIComponent(u.pathname));
    console.log('REQ', u.pathname);
    if (!fs.existsSync(fp)) return route.fulfill({ status: 404, body: 'nf' });
    route.fulfill({ status: 200, body: fs.readFileSync(fp), headers: { 'content-type': fp.endsWith('.js') ? 'text/javascript' : fp.endsWith('.html') ? 'text/html' : 'application/octet-stream' } });
  });
  p.on('console', m => console.log('CONSOLE', m.text().slice(0, 200)));
  p.on('pageerror', e => console.log('ERR', e.message));
  await p.goto('http://game.local/test/viewer.html?f=/raw/boxer.glb&a=0');
  await p.waitForTimeout(20000);
  console.log(await p.evaluate(() => JSON.stringify([window.done, window.info])));
  await b.close();
})();
