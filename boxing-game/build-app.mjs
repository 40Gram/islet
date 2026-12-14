// Builds the desktop app: app/ (index.html, game.js, assets/*.glb, main.cjs) and packages it with Electron.
// usage: node build-app.mjs [win32|linux|all]
import * as esbuild from 'esbuild';
import fs from 'fs';
import path from 'path';
import { packager } from '@electron/packager';

const target = process.argv[2] || 'win32';
fs.rmSync('app', { recursive: true, force: true });
fs.mkdirSync('app/assets', { recursive: true });
await esbuild.build({ entryPoints: ['src/main.js'], bundle: true, format: 'iife', minify: true, target: 'es2022', legalComments: 'none', outfile: 'app/game.js' });
fs.writeFileSync('app/index.html', `<!DOCTYPE html>
<html lang="ru"><head><meta charset="utf-8"><title>TITLE SHOT</title>
<style>html,body{margin:0;background:#000;overflow:hidden;cursor:default}</style></head>
<body><script>window.__ASSET_BASE='assets/';</script><script src="game.js"></script></body></html>
`);
for (const f of fs.readdirSync('assets')) if (f.endsWith('.glb')) fs.copyFileSync(path.join('assets', f), path.join('app/assets', f));
fs.copyFileSync('electron/main.cjs', 'app/main.cjs');
const ev = JSON.parse(fs.readFileSync('node_modules/electron/package.json', 'utf8')).version;
fs.writeFileSync('app/package.json', JSON.stringify({ name: 'titleshot', productName: 'TITLE SHOT', version: '1.0.0', main: 'main.cjs' }, null, 2));
const platforms = target === 'all' ? ['win32', 'linux'] : [target];
for (const platform of platforms) {
  const out = await packager({ dir: 'app', out: 'release', name: 'TitleShot', platform, arch: 'x64', overwrite: true, asar: false, electronVersion: ev, prune: false, quiet: true });
  console.log('packaged', out.join(', '));
}
