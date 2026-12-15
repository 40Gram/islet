const { chromium } = require('playwright');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const p = await b.newPage({ viewport: { width: 1280, height: 720 } });
  const errs = [];
  p.on('pageerror', (e) => errs.push('PAGEERR ' + e.message));
  await p.goto('file://' + process.cwd() + '/dist/TitleShot.html');
  await p.waitForFunction(() => window.__game && window.__game.app.screen === 'splash', null, { timeout: 240000 });
  await p.keyboard.press('Enter');
  await p.evaluate(() => { const g = window.__game; g.app.mode = 'cvc'; g.app.slots = [{ type: 'cpu' }, { type: 'cpu' }]; g.app.sel[0].w = 1; g.startSelect(); });
  await p.waitForTimeout(2500);
  await p.evaluate(() => window.__game.startFight());
  await p.waitForFunction(() => window.__game.app.screen === 'fight', null, { timeout: 120000 });
  await p.evaluate(() => {
    const m = window.__game.app.match; m.skipIntro = true;
    for (const c of m.controllers) if (c.ai) c.ai.think = () => ({ moveX: 0, moveY: 0, headX: 0, headY: 0, pressed: {}, tokens: [], held: {} });
    window.cam = (px, py, pz, lx, ly, lz) => { window.__game.director.update = function () { const c = this.cam; c.position.set(px, py, pz); c.lookAt(lx, ly, lz); }; };
  });
  await p.waitForTimeout(1500);
  // 1) ring close-up
  await p.evaluate(() => { const m = window.__game.app.match; m.fighters[0].pos.set(-1.5, 0, 1.4); m.fighters[1].pos.set(-0.6, 0, 1.4); window.cam(2.2, 1.1, 2.6, 2.9, 0.6, 2.9); });
  await p.waitForTimeout(1200); await p.screenshot({ path: 'shots/pol_ring.png' });
  await p.evaluate(() => window.cam(0.5, 2.2, 4.6, 0, 0.2, 0)); await p.waitForTimeout(800); await p.screenshot({ path: 'shots/pol_ring2.png' });
  // 2) weapon pull: fighter 0 on the floor by the apron (south side), weapon = hammer
  await p.evaluate(() => { const m = window.__game.app.match; const f = m.fighters[0]; const o = m.fighters[1]; o.pos.set(-1.5, 0, -1.5); f.pos.set(0, -1, 3.75); f.yaw = Math.PI; f.setState('idle'); f.tryMove ? 0 : 0; f.yaw = Math.PI; f.setState('pull'); f.pullItem = null; f.pullT = 1.45; f.pullN = new f.pos.constructor(0, 0, 1); window.cam(2.4, 0.4, 5.4, 0, -0.4, 3.6); });
  for (let i = 0; i < 4; i++) { await p.waitForTimeout(700); await p.screenshot({ path: `shots/pol_pull_${i}.png` }); }
  await p.waitForTimeout(1500);
  console.log('weapon', await p.evaluate(() => { const f = window.__game.app.match.fighters[0]; return f.state + ' ' + (f.weapon ? f.weapon.def.id : '-'); }));
  // 3) heavy swing: put both on the floor facing each other
  await p.evaluate(() => { const m = window.__game.app.match; const f = m.fighters[0], o = m.fighters[1]; o.pos.set(1.2, -1, 4.6); f.pos.set(0, -1, 4.6); f.yaw = Math.PI / 2; o.yaw = -Math.PI / 2; window.cam(0.6, 0.4, 6.8, 0.6, -0.1, 4.6); });
  await p.waitForTimeout(600);
  await p.evaluate(() => { const f = window.__game.app.match.fighters[0]; if (f.weapon) f.startSwing(true, window.__game.app.match); });
  for (let i = 0; i < 4; i++) { await p.waitForTimeout(250); await p.screenshot({ path: `shots/pol_swing_${i}.png` }); }
  // 4) punch exchange: release the AI
  await p.evaluate(() => { const m = window.__game.app.match; for (const c of m.controllers) if (c.ai) delete c.ai.think; m.fighters[0].dropWeapon(m); m.fighters[0].pos.set(-0.5, 0, 0); m.fighters[1].pos.set(0.5, 0, 0); window.cam(0.2, 1.5, 3.2, 0, 1.15, 0); });
  for (let i = 0; i < 4; i++) { await p.waitForTimeout(1500); await p.screenshot({ path: `shots/pol_fight_${i}.png` }); }
  console.log(errs.join('\n') || 'no errors');
  await b.close();
})();
