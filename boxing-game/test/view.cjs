const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
const ROOT = process.cwd();
const types = { '.html': 'text/html', '.js': 'text/javascript', '.glb': 'model/gltf-binary', '.png': 'image/png', '.jpg': 'image/jpeg' };
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 1600, height: 900 } });
  await p.route('http://game.local/**', (route) => {
    const u = new URL(route.request().url());
    const fp = path.join(ROOT, decodeURIComponent(u.pathname));
    if (!fs.existsSync(fp)) return route.fulfill({ status: 404, body: 'nf' });
    route.fulfill({ status: 200, body: fs.readFileSync(fp), headers: { 'content-type': types[path.extname(fp)] || 'application/octet-stream' } });
  });
  p.on('pageerror', e => console.log('ERR', e.message)); p.on('console', m => console.log('CONSOLE', m.text().slice(0,200))); p.on('requestfailed', r => console.log('FAIL', r.url().slice(0,100)));
  for (const f of process.argv.slice(2)) {
    for (const a of [0, 1.57]) {
      await p.goto(`http://game.local/test/viewer.html?f=/raw/${f}.glb&a=${a}`);
      await p.waitForFunction(() => window.done, null, { timeout: 180000 });
      console.log(f, JSON.stringify(await p.evaluate(() => window.info)));
      await p.screenshot({ path: `shots/m_${f}_${a}.png` });
    }
  }
  await b.close();
})();
