const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 1600, height: 900 } });
  await p.route('http://game.local/**', (route) => {
    const fp = path.join(process.cwd(), decodeURIComponent(new URL(route.request().url()).pathname));
    if (!fs.existsSync(fp)) return route.fulfill({ status: 404, body: 'nf' });
    route.fulfill({ status: 200, body: fs.readFileSync(fp), headers: { 'content-type': fp.endsWith('.js') ? 'text/javascript' : fp.endsWith('.html') ? 'text/html' : 'application/octet-stream' } });
  });
  p.on('pageerror', e => console.log('ERR', e.message));
  const q = process.argv[2] || '';
  await p.goto('http://game.local/test/rigtest.html?' + q);
  await p.waitForFunction(() => window.done, null, { timeout: 200000 });
  console.log(JSON.stringify(await p.evaluate(() => window.info)));
  await p.screenshot({ path: 'shots/rig_' + (process.argv[3] || 'a') + '.png' });
  const steps = process.argv.slice(4);
  for (let i = 0; i < steps.length; i++) {
    await p.evaluate(s => eval(s), steps[i]);
    await p.screenshot({ path: `shots/rig_${process.argv[3] || 'a'}_${i}.png` });
  }
  await b.close();
})();
