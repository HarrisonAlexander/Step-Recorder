// Runs the real Studio page (src/StepRecorder/studio) in headless Chrome with the demo recording,
// standing in for StudioForm's message bridge. Nothing is written back to the recording.
import puppeteer from 'puppeteer-core';
import fs from 'node:fs'; import path from 'node:path';
export const REC = `${process.env.USERPROFILE}/Documents/Step Recorder Excel Demo/Recordings/2026-12-25 1521 chart-sales-data-from-the-web`;
const UI = path.resolve('../../src/StepRecorder/studio');
const mime = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.jpeg': 'image/jpeg', '.png': 'image/png' };
export async function open({ empty = false, w = 1920, h = 1080, dsf = 2 } = {}) {
  const b = await puppeteer.launch({ executablePath: 'C:/Program Files/Google/Chrome/Application/chrome.exe', headless: true });
  const p = await b.newPage();
  await p.setViewport({ width: w, height: h, deviceScaleFactor: dsf });
  await p.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: 'dark' }]);
  await p.setRequestInterception(true);
  p.on('request', r => {
    const u = new URL(r.url());
    const root = u.host === 'studio.steprec' ? UI : u.host === 'rec.steprec' ? REC : null;
    if (!root) return r.url().startsWith('data:') ? r.continue() : r.abort();
    const f = path.join(root, decodeURIComponent(u.pathname));
    if (!f.startsWith(path.normalize(root)) || !fs.existsSync(f)) return r.respond({ status: 404, body: '' });
    r.respond({ status: 200, contentType: mime[path.extname(f)] || 'application/octet-stream', headers: { 'Access-Control-Allow-Origin': '*' }, body: fs.readFileSync(f) });
  });
  p.on('pageerror', e => console.log('PAGEERR', e.message));
  const rec = JSON.parse(fs.readFileSync(`${REC}/steps.json`, 'utf8').replace(/^\uFEFF/, ''));
  await p.evaluateOnNewDocument((rec, empty) => {
    const ls = [];
    const D = 'C:\\Recordings\\chart-sales-data';
    const lib = empty ? [] : [{ path: D, title: rec.title, started: rec.started, steps: rec.stepCount, stepCount: rec.stepCount, app: 'Excel', durationSeconds: 101, exists: true, tags: [] }];
    const ans = { library: () => ({ recordings: lib, folder: 'C:\\Recordings' }), status: () => ({ recording: false, paused: false }),
      'settings.get': () => ({ path: '', exists: true, error: null, values: { recordText: true, capture: 'window' } }),
      open: () => ({ path: D, dir: D, base: 'https://rec.steprec/', recording: rec, files: { guide: D + '\\Guide.html', training: null, storyboard: null, videos: [], skill: null } }) };
    window.__calls = [];
    window.chrome = window.chrome || {};
    window.chrome.webview = { addEventListener: (_, f) => ls.push(f), postMessage: m => { window.__calls.push(m.cmd);
      const r = ans[m.cmd]; setTimeout(() => ls.forEach(f => f({ data: { id: m.id, ok: true, result: r ? r(m.args) : null } })), 5); } };
  }, rec, empty);
  await p.goto('https://studio.steprec/index.html');
  await new Promise(r => setTimeout(r, 900));
  return { b, p };
}
