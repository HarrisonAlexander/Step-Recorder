// The Microsoft Support page that announces the change, captured at 2x for the intro.
import puppeteer from 'puppeteer-core'; import fs from 'node:fs';
const exe = ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find((p) => fs.existsSync(p));
const b = await puppeteer.launch({ executablePath: exe, headless: true }), p = await b.newPage();
await p.setViewport({ width: 1440, height: 1100, deviceScaleFactor: 2 });
const r = await p.goto('https://support.microsoft.com/en-us/windows/apps/steps-recorder-deprecation', { waitUntil: 'networkidle2', timeout: 60000 });
await new Promise((f) => setTimeout(f, 2500));
// close the sign-in bubble the way a visitor would
await p.mouse.click(1386, 73);
await new Promise((f) => setTimeout(f, 600));
fs.mkdirSync('intro/assets', { recursive: true });
const info = await p.evaluate(() => {
  const R = (e) => { const r = e.getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height }; };
  const img = [...document.querySelectorAll('main img, article img, img')].filter((i) => { const r = i.getBoundingClientRect(); return r.width > 300 && r.width < 700 && r.height > 60; })[0];
  const h1 = document.querySelector('h1'), rg = document.createRange(); rg.selectNodeContents(h1);
  const w = document.createTreeWalker(document.body, 4); let n; while ((n = w.nextNode())) if (/^Deprecation of PSR/.test(n.textContent.trim())) break; const rb = document.createRange(); rb.selectNodeContents(n);
  return { h1: R(rg), dep: R(rb), img: { ...R(img), src: img.currentSrc, nw: img.naturalWidth, nh: img.naturalHeight } };
});
console.log(JSON.stringify(info, null, 1));
fs.writeFileSync('intro/assets/psr-window.png', Buffer.from(await p.evaluate(async (u) => { const a = new Uint8Array(await (await fetch(u)).arrayBuffer()); let s = ''; for (const c of a) s += String.fromCharCode(c); return btoa(s); }, info.img.src), 'base64'));
await p.screenshot({ path: 'intro/assets/ms-page.png' });
await b.close();
