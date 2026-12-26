import puppeteer from 'puppeteer-core';
import { pathToFileURL } from 'node:url';
const R = `${process.env.USERPROFILE}/Documents/Step Recorder Excel Demo/Recordings/2026-12-25 1521 chart-sales-data-from-the-web`;
const b = await puppeteer.launch({ executablePath: 'C:/Program Files/Google/Chrome/Application/chrome.exe', headless: true });
const p = await b.newPage();
await p.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: 'light' }]);
for (const n of ['Guide', 'Training']) {
  await p.setViewport({ width: 1920, height: 1080, deviceScaleFactor: 1 });
  await p.goto(pathToFileURL(`${R}/${n}.html`).href);
  await new Promise(r => setTimeout(r, 900));
  await p.screenshot({ path: `capture/probe-${n}.png` });
  console.log(n, await p.evaluate(() => ({ h: document.documentElement.scrollHeight, text: document.body.innerText.slice(0, 1500), btns: [...document.querySelectorAll('button')].slice(0, 30).map(b => b.id + '|' + b.className + '|' + b.innerText) })));
}
await b.close();
