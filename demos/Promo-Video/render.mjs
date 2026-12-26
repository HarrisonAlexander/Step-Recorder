// node render.mjs [shot ...]   Renders each shot in its own browser (low memory), then joins them and adds both sound mixes.
// The intro is made in HyperFrames (intro/) and played as a clip by the first shot.
// With shot names, only those are rendered again; the rest come from out/seg.
import { bundle } from '@remotion/bundler'; import { renderMedia, selectComposition } from '@remotion/renderer';
import fs from 'node:fs'; import path from 'node:path'; import { execFileSync } from 'node:child_process';
const only = process.argv.slice(2), OUT = path.resolve('out'), SEG = path.join(OUT, 'seg'); fs.mkdirSync(SEG, { recursive: true });
const PLAN = [...fs.readFileSync('src/timeline.ts', 'utf8').matchAll(/\['(\w+)', (\d+), [\d.]+\]/g)].map((m) => [m[1], +m[2]]);
const INTRO = +fs.readFileSync('src/timeline.ts', 'utf8').match(/INTRO = (\d+)/)[1];
PLAN.unshift(['intro', -1]);
const END = +fs.readFileSync('src/timeline.ts', 'utf8').match(/END_BEAT = (\d+)/)[1], beat = (n) => (n < 0 ? 0 : INTRO + (n ? Math.round((0.0691 + n * 0.4918) * 30) : 0));
if (only.includes('intro') || !fs.existsSync('public/clips/intro.mp4')) execFileSync('npx', ['hyperframes', 'render', '--output', '../public/clips/intro.mp4', '--fps', '30', '--quality', 'high'], { cwd: 'intro', stdio: 'inherit', shell: true });
const serveUrl = await bundle({ entryPoint: path.resolve('src/index.ts'), outDir: path.resolve('build') });
const chromiumOptions = { gl: 'angle' }, names = [];
for (let i = 0; i < PLAN.length; i++) {
  const [id, b] = PLAN[i], from = beat(b), to = beat(PLAN[i + 1]?.[1] ?? END) - 1, file = path.join(SEG, `${id}.ts`); names.push(file);
  if (only.length ? !only.includes(id) : fs.existsSync(file)) continue;
  for (let t = 1; ; t++) try {
    const inputProps = { bgm: true }, composition = await selectComposition({ serveUrl, id: 'Promo', inputProps, chromiumOptions });
    await renderMedia({ composition, serveUrl, inputProps, codec: 'h264-ts', muted: true, frameRange: [from, to], outputLocation: file + '.tmp.ts', concurrency: t === 1 ? 2 : 1, imageFormat: 'jpeg', jpegQuality: 95, crf: 16, chromiumOptions, offthreadVideoCacheSizeInBytes: 256 * 1024 * 1024 });
    fs.renameSync(file + '.tmp.ts', file); console.log(id, from, to, 'ok'); break;
  } catch (e) { console.log(id, 'try', t, String(e.message).split('\n')[0].slice(0, 160)); if (t === 8) throw e; await new Promise((r) => setTimeout(r, 8000)); }
}
const ff = (...a) => execFileSync('ffmpeg', ['-v', 'error', '-y', ...a]);
fs.writeFileSync(path.join(SEG, 'list.txt'), names.map((n) => `file '${n.replaceAll('\\', '/')}'`).join('\n'));
ff('-f', 'concat', '-safe', '0', '-i', path.join(SEG, 'list.txt'), '-c', 'copy', path.join(OUT, 'video.mp4'));
for (const [bgm, name] of [[true, 'promo'], [false, 'promo-no-music']]) {
  const inputProps = { bgm, visual: false }, composition = await selectComposition({ serveUrl, id: 'Promo', inputProps, chromiumOptions });
  await renderMedia({ composition, serveUrl, inputProps, codec: 'wav', outputLocation: path.join(OUT, `${name}.wav`), concurrency: 1, chromiumOptions });
  ff('-i', path.join(OUT, 'video.mp4'), '-i', path.join(OUT, `${name}.wav`), '-map', '0:v', '-map', '1:a', '-c:v', 'copy', '-af', 'volume=4dB,alimiter=limit=0.79:attack=2:release=60:level=false', '-c:a', 'aac', '-b:a', '256k', '-movflags', '+faststart', path.join(OUT, `${name}.mp4`));
  console.log(name, 'done');
}
