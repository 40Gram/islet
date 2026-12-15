const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const ctx = await b.newContext({ viewport: { width: 960, height: 540 }, recordVideo: { dir: process.argv[2], size: { width: 960, height: 540 } } });
  const p = await ctx.newPage();
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  await p.waitForFunction(() => window.__game && window.__game.app.screen === 'splash', null, { timeout: 240000 });
  const k = async (key, w = 700) => { await p.keyboard.press(key); await p.waitForTimeout(w); };
  await p.waitForTimeout(1500);
  await k('Enter', 1500);                  // splash -> menu
  await k('ArrowDown'); await k('ArrowDown'); await k('ArrowDown'); await k('ArrowDown', 900); // settings
  await k('Enter', 1500); await k('ArrowDown'); await k('ArrowDown'); await k('Escape', 1200);
  await k('ArrowUp', 900); await k('Enter', 2500); await k('Escape', 1200); // controls
  await k('ArrowUp'); await k('ArrowUp'); await k('ArrowUp'); await k('ArrowUp', 900);
  await k('Enter', 1500);                  // PvC -> join
  await k('Enter', 1200); await k('Enter', 4000); // join keyboard, go to select
  await k('ArrowRight', 3000); await k('ArrowDown', 1200); await k('ArrowDown', 1200);
  await k('Enter', 2500);                  // ready
  await k('ArrowRight', 2500); await k('Enter', 1500); // CPU pick
  await p.waitForFunction(() => window.__game.app.screen === 'prefight', null, { timeout: 30000 }).catch(() => {});
  await p.waitForTimeout(1500);
  await k('Enter', 4000);                  // fight
  await p.waitForFunction(() => window.__game.app.screen === 'fight', null, { timeout: 120000 });
  await p.waitForTimeout(4000);
  await k('Enter', 1000);
  // play a bit with the keyboard: walk in, jab, cross, hooks, kicks, dodge
  const seq = ['KeyW', 'KeyW', 'KeyJ', 'KeyI', 'KeyK', 'KeyJ', 'KeyH', 'KeyF', 'KeyY', 'KeyJ', 'KeyI', 'KeyL', 'KeyN', 'KeyJ', 'KeyI'];
  for (let r = 0; r < 3; r++) for (const s of seq) { await p.keyboard.down(s); await p.waitForTimeout(250); await p.keyboard.up(s); await p.waitForTimeout(350); }
  await p.waitForTimeout(5000);
  await ctx.close(); await b.close();
})();
