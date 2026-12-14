const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 1280, height: 720 }, deviceScaleFactor: 2 });
  const errs = [];
  p.on('pageerror', e => errs.push('PAGEERR ' + e.message));
  p.on('console', m => { if (m.type() === 'error') errs.push(m.text()); });
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  await p.waitForTimeout(1000);
  await p.screenshot({ path: 'shots/a_title.png' });
  const pairs = process.argv.slice(2).map(Number);
  // fighter closeups, pairs of roster indices
  for (let k = 0; k < pairs.length; k += 2) {
    await p.evaluate(([i, j]) => {
      const g = window.__game;
      g.app.mode = 'cvc'; g.app.slots = [{ type: 'cpu' }, { type: 'cpu' }];
      g.app.sel[0].idx = i; g.app.sel[1].idx = j;
      g.startSelect();
      document.getElementById('ui').style.display = 'none';
      const cam = g.director.cam;
      g.director.update = function () { cam.position.set(0, 1.55, 3.1); cam.lookAt(0, 1.15, 0); };
    }, [pairs[k], pairs[k + 1]]);
    await p.waitForTimeout(2500);
    await p.screenshot({ path: `shots/b_pair${k / 2}.png` });
    // face closeup of left fighter
    await p.evaluate(() => {
      const g = window.__game; const f = g.app.previewFighters[0]; const cam = g.director.cam;
      g.director.update = function () { const h = f.pose.head; cam.position.set(h.x + 0.55, h.y + 0.05, h.z + 0.55); cam.lookAt(h.x, h.y - 0.02, h.z); };
    });
    await p.waitForTimeout(800);
    await p.screenshot({ path: `shots/c_face${k / 2}.png` });
  }
  console.log(errs.slice(0, 10).join('\n') || 'no errors');
  await b.close();
})();
