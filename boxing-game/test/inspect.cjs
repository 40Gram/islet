const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
(async () => {
  const b = await chromium.launch();
  const p = await b.newPage();
  await p.route('http://game.local/**', (route) => {
    const fp = path.join(process.cwd(), decodeURIComponent(new URL(route.request().url()).pathname));
    if (!fs.existsSync(fp)) return route.fulfill({ status: 404, body: 'nf' });
    route.fulfill({ status: 200, body: fs.readFileSync(fp), headers: { 'content-type': fp.endsWith('.js') ? 'text/javascript' : fp.endsWith('.html') ? 'text/html' : 'application/octet-stream' } });
  });
  await p.goto(`http://game.local/test/inspect.html?f=/assets/${process.argv[2]}.glb&re=${encodeURIComponent(process.argv[3] || '.')}`);
  await p.waitForFunction(() => window.done, null, { timeout: 100000 });
  console.log(JSON.stringify(await p.evaluate(() => window.info)));
  await b.close();
})();
