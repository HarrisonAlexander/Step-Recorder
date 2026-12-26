import { open, REC } from './studio.mjs';
import { pathToFileURL } from 'node:url'; import fs from 'node:fs';
const T = 'public/tex/', L = {}, zz = ms => new Promise(r => setTimeout(r, ms));
const box = (p, sel, i = 0) => p.evaluate((s, i) => { const r = document.querySelectorAll(s)[i].getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height }; }, sel, i);
const shot = (p, n, clip) => p.screenshot({ path: `${T}${n}.png`, ...(clip ? { clip: { x: clip.x, y: clip.y, width: clip.w, height: clip.h } } : {}) });
// 1. New recording dialog
let { b, p } = await open({ empty: true });
await shot(p, 'st-empty'); L.newBtn = await box(p, '.sidebar .btn-record');
await p.click('.sidebar .btn-record'); await zz(500);
await p.addStyleTag({ content: '*{caret-color:transparent!important}' });
await shot(p, 'st-new0'); L.title = await box(p, '.modal input:not([type=checkbox]):not([type=radio])'); L.start = await box(p, '.modal-foot .btn', 1); L.modal = await box(p, '.modal');
await p.keyboard.type('How to chart sales data from the web'); await zz(300); await shot(p, 'st-new1');
await b.close();
// 2. Editing in the Studio
({ b, p } = await open());
await p.click('.lib-item'); await zz(1800);
await p.addStyleTag({ content: '*{caret-color:transparent!important;transition:none!important}' });
await p.mouse.move(700, 100); await zz(200);
await shot(p, 'ed0');
L.step1 = await box(p, '.step', 0); L.step2 = await box(p, '.step', 1); L.instr = await box(p, '.instr-view', 0); L.grip2 = await box(p, '.step .grip', 1);
L.shot1 = await box(p, '.step .shot img, .step .shot canvas', 0); L.redactTool = await box(p, '[data-tool=redact]', 0);
await shot(p, 'step1', L.step1); 
await p.click('.instr-view'); await zz(300); await shot(p, 'ed1');
L.instrEdit = await box(p, '.instr-wrap textarea', 0);
await p.keyboard.down('Control'); await p.keyboard.press('a'); await p.keyboard.up('Control');
await p.keyboard.type('Open the **Data** tab. Your imports live here.'); await zz(300); await shot(p, 'ed2');
await p.mouse.click(700, 100); await zz(500); await shot(p, 'ed3');
// real redaction tool over the file name in the title bar
await p.click('[data-tool=redact]'); await zz(300);
const s = L.shot1, x0 = s.x + s.w * .152, y0 = s.y + s.h * .012, x1 = s.x + s.w * .275, y1 = s.y + s.h * .038;
L.redact = { x: x0, y: y0, w: x1 - x0, h: y1 - y0 };
await p.mouse.move(x0, y0); await p.mouse.down(); await p.mouse.move(x1, y1, { steps: 8 }); await p.mouse.up(); await zz(500);
await p.mouse.move(700, 100); await zz(200); await shot(p, 'ed4');
await p.click('[data-menu=publish]'); await zz(500); await p.mouse.move(700, 100); await zz(200); await shot(p, 'pub');
L.pubBtn = await box(p, '[data-menu=publish]');
L.pubItems = await p.evaluate(() => [...document.querySelectorAll('[role=menuitem]')].map(e => { const r = e.getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height, t: e.innerText }; }));
// 3. Guide, tiled at 2x (light)
await p.setRequestInterception(false);
await p.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: 'light' }]);
const g = await b.newPage(); await g.setViewport({ width: 1240, height: 2048, deviceScaleFactor: 2 });
await g.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: 'light' }]);
await g.goto(pathToFileURL(`${REC}/Guide.html`).href); await zz(1500);
L.guide = await g.evaluate(() => ({ h: document.documentElement.scrollHeight, imgs: [...document.querySelectorAll('img')].map(i => { const r = i.getBoundingClientRect(); return { x: r.x, y: r.y + scrollY, w: r.width, h: r.height }; }), whys: [...document.querySelectorAll('*')].filter(e => e.children.length < 3 && /^\s*WHY\s*A thousand/i.test(e.textContent)).map(e => { const r = e.getBoundingClientRect(); return { x: r.x, y: r.y + scrollY, w: r.width, h: r.height, c: e.className, t: e.tagName }; }) }));
L.guide.tiles = [];
for (let y = 0, i = 0; y < L.guide.h; y += 2000, i++) { const h = Math.min(2000, L.guide.h - y); await g.screenshot({ path: `${T}guide${i}.png`, clip: { x: 0, y, width: 1240, height: h }, captureBeyondViewport: true }); L.guide.tiles.push({ y, h }); }
// 4. Training quiz
const q = await b.newPage(); await q.setViewport({ width: 1600, height: 1000, deviceScaleFactor: 2 });
await q.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: 'light' }]);
await q.evaluateOnNewDocument(() => { let s = 7; Math.random = () => (s = (s * 16807) % 2147483647) / 2147483647; });
await q.goto(pathToFileURL(`${REC}/Training.html`).href); await zz(800);
await q.evaluate(() => [...document.querySelectorAll('button')].find(b => b.innerText === 'Take the quiz').click()); await zz(1000);
await shot(q, 'quiz0');
console.log('QUIZ', await q.evaluate(() => document.body.innerText.slice(0, 500)));
fs.writeFileSync('capture/quiz.html', await q.evaluate(() => document.body.innerHTML.replace(/data:image[^"')]+/g, 'DATA')));
await b.close();
fs.writeFileSync('src/layout.json', JSON.stringify(L, null, 1)); console.log(JSON.stringify({ ...L, guide: { h: L.guide.h, n: L.guide.imgs.length, whys: L.guide.whys, tiles: L.guide.tiles } }));
