import * as esbuild from 'esbuild';
import fs from 'fs';
const res = await esbuild.build({
  entryPoints: ['src/main.js'], bundle: true, format: 'iife', minify: !process.env.DEBUG, write: false, target: 'es2020', legalComments: 'none',
});
const js = res.outputFiles[0].text.replace(/<\/script/gi, '<\\/script');
// embed the 3D models so the game is a single file that works offline from disk
const assets = {};
for (const f of fs.readdirSync('assets')) if (f.endsWith('.glb')) assets[f] = fs.readFileSync('assets/' + f).toString('base64');
const assetJs = 'window.__ASSET_DATA=' + JSON.stringify(assets) + ';';
const html = `<!DOCTYPE html>
<html lang="ru">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>TITLE SHOT — мясорубка без правил</title>
</head>
<body>
<script>${assetJs}</script>
<script>${js}</script>
</body>
</html>
`;
fs.mkdirSync('dist', { recursive: true });
fs.writeFileSync('dist/TitleShot.html', html);
console.log('built dist/TitleShot.html', (html.length / 1048576).toFixed(1) + ' MB');
