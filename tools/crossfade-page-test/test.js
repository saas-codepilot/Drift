const { chromium } = require('playwright');
const fs = require('fs'), path = require('path'), zlib = require('zlib');
const dir = process.env.CLIPS_DIR || __dirname; // folder with red.webm, green.webm, blue.webm
const cs = fs.readFileSync(path.join(__dirname, '..', '..', 'src', 'MacAerialScreenSaver', 'Playback', 'PlayerHtml.cs'), 'utf8');
const m = cs.match(/Page = """\r?\n([\s\S]*?)\r?\n""";/);
const template = m[1];
const scenario = process.argv[2] || 'fade';

function pixel(png) {
  let off = 8, idat = [], w, h, ct;
  while (off < png.length) { const len = png.readUInt32BE(off), type = png.toString('ascii', off + 4, off + 8);
    if (type === 'IHDR') { w = png.readUInt32BE(off + 8); h = png.readUInt32BE(off + 12); ct = png[off + 17]; }
    if (type === 'IDAT') idat.push(png.slice(off + 8, off + 8 + len)); off += 12 + len; }
  const raw = zlib.inflateSync(Buffer.concat(idat)); return [raw[1], raw[2], raw[3]];
}

(async () => {
  const cfg = { fade: scenario === 'cut' ? 0 : 1.5, fill: true, muted: true, volume: 0.5, threshold: 8, creditSeconds: 3 };
  const html = template.replace('__CONFIG__', JSON.stringify(cfg));
  fs.writeFileSync(path.join(dir, 'page.html'), html);
  const browser = await chromium.launch({ args: ['--autoplay-policy=no-user-gesture-required'] });
  const page = await browser.newPage({ viewport: { width: 640, height: 360 } });
  const errors = [];
  page.on('pageerror', e => errors.push('pageerror: ' + e.message));
  const names = scenario === 'error' ? ['bad', 'red', 'green'] : ['red', 'green', 'blue'];
  const urls = names.map(n => n === 'bad' ? 'file://' + dir + '/missing.webm' : 'file://' + dir + '/' + n + '.webm');
  await page.addInitScript((urls) => {
    window.__msgs = []; let n = 0; let listener = null;
    window.chrome = window.chrome || {};
    window.chrome.webview = {
      addEventListener: (t, fn) => { listener = fn; },
      postMessage: (s) => {
        const o = JSON.parse(s); window.__msgs.push(Object.assign({ t: performance.now() }, o));
        if (o.type === 'need') { const i = n++ % urls.length; setTimeout(() => listener({ data: { cmd: 'item', purpose: o.purpose, id: 'id' + i, src: urls[i], title: 'T' + i, credit: 'Credit ' + i } }), 5); }
      }
    };
  }, urls);
  await page.goto('file://' + path.join(dir, 'page.html'));
  const samples = [];
  const t0 = Date.now();
  while (Date.now() - t0 < 17000) {
    const png = await page.screenshot({ clip: { x: 300, y: 150, width: 1, height: 1 }, type: 'png' });
    samples.push([Date.now() - t0, ...pixel(png)]);
    await page.waitForTimeout(60);
  }
  const msgs = await page.evaluate(() => window.__msgs);
  console.log('messages:', msgs.map(x => x.type + (x.id ? ':' + x.id : '') + (x.purpose ? '/' + x.purpose : '') + (x.text ? '(' + x.text + ')' : '')).join(' '));
  let last = ''; 
  for (const s of samples) { const key = s.slice(1).map(v => Math.round(v / 40)).join(','); if (key !== last) { console.log(String(s[0]).padStart(6), s.slice(1).join(',')); last = key; } }
  // brightness after startup: should never fall to black
  const dark = samples.filter(s => s[0] > 2500 && s[1] + s[2] + s[3] < 90);
  console.log('samples:', samples.length, 'dark samples after 2.5s:', dark.length);
  // input relay
  await page.mouse.move(100, 100); await page.mouse.move(103, 102);
  const before = (await page.evaluate(() => window.__msgs)).filter(x => x.type === 'input').length;
  await page.mouse.move(200, 200);
  await page.keyboard.press('a');
  await page.mouse.click(50, 50);
  const inputs = (await page.evaluate(() => window.__msgs)).filter(x => x.type === 'input');
  console.log('input msgs: before big move', before, 'after', inputs.map(x => x.kind).join(' '));
  console.log('page errors:', errors.length ? errors : 'none');
  await browser.close();
})();
