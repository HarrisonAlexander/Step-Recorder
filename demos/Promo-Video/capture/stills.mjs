// node capture/stills.mjs <outdir> shot:frame ...   (frames relative to the shot; one browser, reused)
import { bundle } from '@remotion/bundler'; import { openBrowser, renderStill, selectComposition } from '@remotion/renderer'; import path from 'node:path'; import fs from 'node:fs';
const [out, ...list] = process.argv.slice(2); fs.mkdirSync(out, { recursive: true });
const serveUrl = await bundle({ entryPoint: path.resolve('src/index.ts'), outDir: path.resolve('build') });
const b = await openBrowser('chrome', { chromeMode: 'headless-shell', chromiumOptions: { gl: 'angle' } });
const composition = await selectComposition({ serveUrl, id: 'Promo', inputProps: { bgm: true }, puppeteerInstance: b });
for (const a of list) { await renderStill({ composition, serveUrl, frame: +a, output: `${out}/${String(a).padStart(4, '0')}.jpeg`, imageFormat: 'jpeg', jpegQuality: 88, puppeteerInstance: b, inputProps: { bgm: true } }); }
await b.close({ silent: true }); console.log('done', composition.durationInFrames);
