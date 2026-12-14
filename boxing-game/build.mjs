import * as esbuild from 'esbuild';
import fs from 'fs';
const res = await esbuild.build({
  entryPoints: ['src/main.js'], bundle: true, format: 'iife', minify: true, write: false, target: 'es2020', legalComments: 'none',
});
const js = res.outputFiles[0].text.replace(/<\/script/gi, '<\\/script');
const html = `<!DOCTYPE html>
<html lang="ru">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>TITLE SHOT — бокс</title>
</head>
<body>
<script>${js}</script>
</body>
</html>
`;
fs.mkdirSync('dist', { recursive: true });
fs.writeFileSync('dist/TitleShot.html', html);
console.log('built dist/TitleShot.html', (html.length / 1024).toFixed(0) + ' KB');
