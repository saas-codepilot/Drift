// Tests of the REAL player page (extracted from src/MacAerialScreenSaver/Playback/PlayerHtml.cs) in headless Chromium,
// the same engine WebView2 uses. Synthetic clips are generated with ffmpeg, so every result below is measured from
// rendered pixels, not assumed:
//   fit    : 'Fill the screen' covers every pixel without distortion for 16:9, 21:9, 4:3 and portrait sources,
//            and 'Fit entire video' keeps the source aspect ratio with bars.
//   text   : nothing but video is ever drawn (no title, credit, date, control), even if the host still sends titles.
//   trim   : trimStart / trimEnd hide a title card / end card that belongs to the original footage.
// This tests the page logic in Chromium. It does not test WebView2 itself, GPU decoding, or a real monitor.
const { chromium } = require('playwright');
const { PNG } = require('pngjs');
const fs = require('fs'), path = require('path'), { execFileSync } = require('child_process');

const root = path.join(__dirname, '..', '..');
const cs = fs.readFileSync(path.join(root, 'src', 'MacAerialScreenSaver', 'Playback', 'PlayerHtml.cs'), 'utf8');
const template = cs.match(/Page = """\r?\n([\s\S]*?)\r?\n""";/)[1];
const out = process.env.OUT_DIR || path.join(__dirname, 'out');
fs.mkdirSync(out, { recursive: true });

let failures = 0;
const check = (ok, text) => { console.log((ok ? 'PASS ' : 'FAIL ') + text); if (!ok) failures++; };

function ff(args) { execFileSync('ffmpeg', ['-y', '-v', 'error', ...args], { stdio: 'inherit' }); }
// Red picture with a centred green square (side = height/2): bars, stretching and cropping are all visible in pixels.
function makeSquareClip(name, w, h) {
  const side = Math.floor(h / 2 / 2) * 2, x = Math.floor((w - side) / 2 / 2) * 2, y = Math.floor((h - side) / 2 / 2) * 2;
  const file = path.join(out, name + '.webm');
  ff(['-f', 'lavfi', '-i', `color=c=red:s=${w}x${h}:r=25:d=4,drawbox=x=${x}:y=${y}:w=${side}:h=${side}:color=green:t=fill`,
      '-c:v', 'libvpx', '-b:v', '600k', '-g', '10', file]);
  return file;
}
// Two colours over time: first `a` seconds colour A, then colour B.
function makeTwoPhase(name, colorA, secA, colorB, secB) {
  const file = path.join(out, name + '.webm');
  ff(['-f', 'lavfi', '-i', `color=c=${colorA}:s=320x180:r=25:d=${secA}`, '-f', 'lavfi', '-i', `color=c=${colorB}:s=320x180:r=25:d=${secB}`,
      '-filter_complex', '[0][1]concat=n=2:v=1[v]', '-map', '[v]', '-c:v', 'libvpx', '-b:v', '400k', '-g', '10', file]);
  return file;
}

async function open(browser, viewport, cfg, items) {
  const page = await browser.newPage({ viewport });
  const errors = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.addInitScript((items) => {
    window.__msgs = []; let n = 0; let listener = null;
    window.chrome = window.chrome || {};
    window.chrome.webview = {
      addEventListener: (t, fn) => { listener = fn; },
      postMessage: (s) => {
        const o = JSON.parse(s); window.__msgs.push(Object.assign({ t: performance.now() }, o));
        if (o.type === 'need') { const it = items[n++ % items.length]; setTimeout(() => listener({ data: Object.assign({ cmd: 'item', purpose: o.purpose }, it) }), 5); }
      }
    };
  }, items);
  const html = template.replace('__CONFIG__', JSON.stringify(Object.assign({ fade: 0, fill: true, muted: true, volume: 0.5, threshold: 8 }, cfg)));
  const htmlFile = path.join(out, 'page-' + Math.random().toString(36).slice(2) + '.html');
  fs.writeFileSync(htmlFile, html);
  await page.goto('file://' + htmlFile);
  return { page, errors };
}
async function waitPlaying(page, id, ms = 8000) {
  await page.waitForFunction((id) => window.__msgs.some((m) => m.type === 'playing' && m.id === id), id, { timeout: ms });
  await page.waitForTimeout(300);
}
async function shot(page) { return PNG.sync.read(await page.screenshot({ type: 'png' })); }
const px = (png, x, y) => { const i = (png.width * y + x) * 4; return [png.data[i], png.data[i + 1], png.data[i + 2]]; };
const isRed = ([r, g, b]) => r > 180 && g < 90 && b < 90;
const isGreen = ([r, g, b]) => g > 120 && r < 90 && b < 90;
const isBlack = ([r, g, b]) => r < 25 && g < 25 && b < 25;

// Extent (in px) of the green square along the middle row and middle column.
function greenExtent(png) {
  let x0 = -1, x1 = -1, y0 = -1, y1 = -1;
  const my = Math.floor(png.height / 2), mx = Math.floor(png.width / 2);
  for (let x = 0; x < png.width; x++) if (isGreen(px(png, x, my))) { if (x0 < 0) x0 = x; x1 = x; }
  for (let y = 0; y < png.height; y++) if (isGreen(px(png, mx, y))) { if (y0 < 0) y0 = y; y1 = y; }
  return { w: x1 - x0 + 1, h: y1 - y0 + 1 };
}

async function fitTests(browser) {
  const sources = { '16:9': [640, 360], '21:9': [840, 360], '4:3': [480, 360], 'portrait 9:16': [202, 360] };
  const viewports = { '16:9 screen': { width: 1280, height: 720 }, '21:9 screen': { width: 1260, height: 540 }, '4:3 screen': { width: 960, height: 720 } };
  for (const [sname, [sw, sh]] of Object.entries(sources)) {
    const file = makeSquareClip('sq-' + sw + 'x' + sh, sw, sh);
    for (const [vname, vp] of Object.entries(viewports)) {
      // ---- Fill the screen ----
      let { page, errors } = await open(browser, vp, { fill: true }, [{ id: 'c', src: 'file://' + file }]);
      await waitPlaying(page, 'c');
      let png = await shot(page);
      let black = 0, total = 0;
      for (let y = 0; y < png.height; y += 6) for (let x = 0; x < png.width; x += 6) { total++; if (isBlack(px(png, x, y))) black++; }
      const g = greenExtent(png);
      check(black === 0, `Fill ${sname} source on ${vname}: no black bar or margin anywhere (${black}/${total} dark samples)`);
      // 'cover' scale = the larger of the two ratios. The green square (side = source height / 2) must come out exactly that size
      // (clipped by the screen edges where the crop hides part of it), so the picture is neither stretched nor mis-scaled.
      const cover = Math.max(vp.width / sw, vp.height / sh), expSide = Math.floor(sh / 2 / 2) * 2 * cover;
      const expW = Math.min(vp.width, expSide), expH = Math.min(vp.height, expSide);
      check(Math.abs(g.w - expW) <= Math.max(4, expW * 0.012) && Math.abs(g.h - expH) <= Math.max(4, expH * 0.012), `Fill ${sname} source on ${vname}: scaled by exactly the cover factor, not stretched (square ${g.w}x${g.h}px, expected ${Math.round(expW)}x${Math.round(expH)})`);
      check(errors.length === 0, `Fill ${sname} on ${vname}: no page errors`);
      await page.close();
      // ---- Fit entire video ----
      ({ page, errors } = await open(browser, vp, { fill: false }, [{ id: 'c', src: 'file://' + file }]));
      await waitPlaying(page, 'c');
      png = await shot(page);
      const g2 = greenExtent(png);
      check(Math.abs(g2.w - g2.h) <= 4, `Fit ${sname} source on ${vname}: not stretched (green square ${g2.w}x${g2.h}px)`);
      // Expected picture rectangle = the source scaled to fit inside the screen. Just inside it is red, just outside is black.
      const scale = Math.min(vp.width / sw, vp.height / sh), rw = sw * scale, rh = sh * scale;
      const left = (vp.width - rw) / 2, top = (vp.height - rh) / 2;
      const inside = [[left + 6, top + 6], [left + rw - 7, top + rh - 7], [left + 6, top + rh - 7], [left + rw - 7, top + 6]].map(([x, y]) => isRed(px(png, Math.round(x), Math.round(y))));
      check(inside.every(Boolean), `Fit ${sname} source on ${vname}: whole frame is visible (corners of the picture are inside the screen)`);
      if (left > 8) check(isBlack(px(png, Math.round(left - 5), Math.floor(vp.height / 2))), `Fit ${sname} on ${vname}: bar at the sides, picture ${Math.round(rw)}x${Math.round(rh)}`);
      if (top > 8) check(isBlack(px(png, Math.floor(vp.width / 2), Math.round(top - 5))), `Fit ${sname} on ${vname}: bar above and below, picture ${Math.round(rw)}x${Math.round(rh)}`);
      await page.close();
    }
  }
}

async function textTests(browser) {
  const file = makeSquareClip('sq-text', 640, 360);
  // The host used to send title and credit. They must never be drawn, even if an older host still sends them.
  const { page } = await open(browser, { width: 1280, height: 720 }, { fill: true }, [{ id: 'c', src: 'file://' + file, title: 'SHOULD NOT SHOW', credit: 'SHOULD NOT SHOW EITHER' }]);
  await waitPlaying(page, 'c');
  await page.waitForTimeout(1500);
  const info = await page.evaluate(() => ({
    text: document.body.innerText.trim(),
    elements: [...document.body.querySelectorAll('*')].filter((e) => !['SCRIPT'].includes(e.tagName)).map((e) => e.tagName),
    divs: [...document.body.querySelectorAll('div')].map((d) => ({ children: d.children.length, text: d.textContent.trim() })),
    controls: [...document.querySelectorAll('video')].some((v) => v.controls),
  }));
  check(info.text === '', `No text is drawn on the page (innerText is empty, got "${info.text}")`);
  // Two video elements, plus one empty black veil (used by the dark-veil and dip-to-black transitions). Nothing else, and no text.
  const videos = info.elements.filter((t) => t === 'VIDEO').length;
  check(videos === 2 && info.elements.length === 3 && info.divs.length === 1 && info.divs[0].children === 0 && info.divs[0].text === '',
    `The page contains only the two video elements and one empty veil (${info.elements.join(',')})`);
  check(!info.controls, 'No playback controls are shown');
  check(!/credit|title/i.test(template.replace(/title>Aerial player<\/title/, '').replace(/\/\*[\s\S]*?\*\//g, '').replace(/\/\/.*$/gm, '').replace(/<title>[\s\S]*?<\/title>/, '')), 'The page code has no title/credit drawing code left');
  await page.close();
}

async function trimTests(browser) {
  // 3 s blue "title card", 5 s red footage, 4 s blue "end card".
  const file = path.join(out, 'cards.webm');
  ff(['-f', 'lavfi', '-i', 'color=c=blue:s=320x180:r=25:d=3', '-f', 'lavfi', '-i', 'color=c=red:s=320x180:r=25:d=5', '-f', 'lavfi', '-i', 'color=c=blue:s=320x180:r=25:d=4',
      '-filter_complex', '[0][1][2]concat=n=3:v=1[v]', '-map', '[v]', '-c:v', 'libvpx', '-b:v', '300k', '-g', '10', file]);
  const green = makeTwoPhase('green', 'lime', 6, 'lime', 1);
  const { page, errors } = await open(browser, { width: 640, height: 360 }, { fill: true, fade: 0.5 },
    [{ id: 'cards', src: 'file://' + file, trimStart: 3, trimEnd: 4 }, { id: 'next', src: 'file://' + green }]);
  await page.waitForFunction(() => window.__msgs.some((m) => m.type === 'playing' && m.id === 'cards'), null, { timeout: 8000 });
  const samples = [];
  const t0 = Date.now();
  while (Date.now() - t0 < 9500) {
    const png = PNG.sync.read(await page.screenshot({ type: 'png', clip: { x: 300, y: 170, width: 2, height: 2 } }));
    samples.push([Date.now() - t0, ...px(png, 0, 0)]);
    await page.waitForTimeout(100);
  }
  const wasBlue = (s) => s[3] > 170 && s[1] < 80 && s[2] < 80;
  const sawRed = samples.some((s) => s[1] > 170 && s[2] < 80 && s[3] < 80);
  const sawGreen = samples.some((s) => s[2] > 170 && s[1] < 90 && s[3] < 90);
  const blue = samples.filter(wasBlue);
  check(sawRed, 'Trimmed clip plays its real footage (red)');
  check(blue.length === 0, `The title card (first 3 s) and the end card (last 4 s) are never shown (${blue.length} blue samples of ${samples.length})`);
  check(sawGreen, 'The next video follows without the end card in between');
  check(errors.length === 0, 'No page errors while trimming');
  await page.close();
}

(async () => {
  const browser = await chromium.launch({ args: ['--autoplay-policy=no-user-gesture-required'] });
  const only = process.argv[2];
  if (!only || only === 'fit') await fitTests(browser);
  if (!only || only === 'text') await textTests(browser);
  if (!only || only === 'trim') await trimTests(browser);
  await browser.close();
  console.log(failures === 0 ? '\nALL PAGE TESTS PASSED' : `\n${failures} PAGE TEST(S) FAILED`);
  process.exit(failures === 0 ? 0 : 1);
})().catch((e) => { console.error(e); process.exit(2); });
