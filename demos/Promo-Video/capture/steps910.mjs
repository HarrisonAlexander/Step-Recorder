// Steps 9 and 10 (Product line, Total): two steps that really can change places.
import { open } from './studio.mjs';
import fs from 'node:fs';
const { b, p } = await open();
const zz = (ms) => new Promise((r) => setTimeout(r, ms));
await p.click('.lib-item'); await zz(1800);
await p.addStyleTag({ content: '*{caret-color:transparent!important;transition:none!important}' });
const L = JSON.parse(fs.readFileSync('src/layout.json', 'utf8'));
const h = await p.$$('.step');
for (const [i, n] of [[8, 'step9'], [9, 'step10']]) {
  await h[i].scrollIntoView(); await zz(1200);
  const r = await h[i].boundingBox(); L[n] = { w: r.width, h: r.height };
  await h[i].screenshot({ path: `public/tex/${n}.png` });
}
fs.writeFileSync('src/layout.json', JSON.stringify(L, null, 1));
console.log(L.step9, L.step10);
await b.close();
