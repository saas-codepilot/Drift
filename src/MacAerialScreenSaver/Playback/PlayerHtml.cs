namespace MacAerialScreenSaver.Playback;

/// <summary>
/// The page shown inside WebView2 while the screen saver runs. Two stacked video elements: the one on screen plays,
/// the other preloads the next video. Shortly before the playing one ends the chosen transition runs (a crossfade, a dissolve
/// with a dark veil, a fade through black, or a cut), then the old one is released.
///
/// The page does not decide the order of videos. It asks the app ("need") and the app answers ("item"), so shuffle and
/// playlist rules live in C#. It also relays user input, because WebView2 swallows mouse and key events before WPF sees them.
/// </summary>
internal static class PlayerHtml
{
    public const string ConfigToken = "__CONFIG__";

    public const string Page = """
<!doctype html>
<html>
<head>
<meta charset="utf-8">
<title>Aerial player</title>
<style>
  /* Nothing but video is ever drawn here: no title, date, credit or control. The two <video> elements fill the whole
     viewport (100vw x 100vh, no margin or padding) and object-fit decides how the picture sits inside them:
     'cover' fills the screen and crops the overflow proportionally (never stretches), 'contain' shows the whole frame. */
  html, body { margin: 0; padding: 0; width: 100vw; height: 100vh; background: #000; overflow: hidden; cursor: none; user-select: none; }
  video { position: fixed; left: 0; top: 0; right: 0; bottom: 0; width: 100vw; height: 100vh; margin: 0; padding: 0; border: 0;
          background: transparent; object-position: 50% 50%; opacity: 0; pointer-events: none; }
  #dim { position: fixed; left: 0; top: 0; right: 0; bottom: 0; background: #000; opacity: 0; z-index: 2147483000; pointer-events: none; }
</style>
</head>
<body>
<video id="v0" playsinline></video>
<video id="v1" playsinline></video>
<div id="dim"></div>
<script>
'use strict';
const cfg = __CONFIG__;   // { mode, cropX, cropY, smartCropMax, muted, volume, audioFade, speed, filter, minClip, maxClip, threshold, plan }

const hostPost = (o) => { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) { /* not inside the app */ } };
const log = (text) => hostPost({ type: 'log', text: String(text) });

// How one video changes to the next. "overlap" fades the new picture in over the old one; otherwise the old one fades out first.
const CUT = { style: 'cut', overlap: true, out: 0, hold: 0, inn: 0, overlay: 0, ease: 'linear' };
const plan = Object.assign({}, { style: 'crossfade', overlap: true, out: 0, hold: 0, inn: +cfg.fade || 0, overlay: 0, ease: 'linear' }, cfg.plan || {});
const speed = cfg.speed > 0 ? cfg.speed : 1;
const mode = cfg.mode || (cfg.fill === false ? 'fit' : 'fill');
const dim = document.getElementById('dim');

const slots = [0, 1].map((i) => ({ i, v: document.getElementById('v' + i), item: null, ready: false, wanted: false, started: false,
                                   shownAt: 0, fps: 0, token: 0, holding: false, rampTimer: null, lastLoop: 0 }));
let front = 0;            // index of the slot that is on screen
let fading = false;       // a transition is running
let zCounter = 1;
let crossfades = 0;
let swapWhenReady = false; // front ended before the standby was ready
let tokenCounter = 0;
let lastTime = -1, lastProgress = performance.now();

// Picture placement and colour. These are plain CSS properties, so the browser does the work on the GPU.
function applyLook(v) {
  const fit = mode === 'fit' ? 'contain' : mode === 'original' ? 'scale-down' : 'cover';
  v.style.objectFit = fit;
  v.style.objectPosition = fit === 'cover' ? (cfg.cropX ?? 50) + '% ' + (cfg.cropY ?? 50) + '%' : '50% 50%';
  if (cfg.filter) v.style.filter = cfg.filter;
}

// Smart crop: fill the screen, unless that would cut away more than smartCropMax of the picture.
function smartCrop(v) {
  if (mode !== 'smartcrop' || !v.videoWidth || !v.videoHeight) return;
  const sc = Math.max(innerWidth / v.videoWidth, innerHeight / v.videoHeight);
  const crop = 1 - (innerWidth * innerHeight) / (v.videoWidth * sc * v.videoHeight * sc);
  v.style.objectFit = crop > (cfg.smartCropMax ?? 0.25) ? 'contain' : 'cover';
  v.style.objectPosition = v.style.objectFit === 'cover' ? (cfg.cropX ?? 50) + '% ' + (cfg.cropY ?? 50) + '%' : '50% 50%';
}

for (const s of slots) {
  s.v.preload = 'auto';
  s.v.muted = true;
  applyLook(s.v);
  s.v.addEventListener('loadedmetadata', () => {
    smartCrop(s.v);
    // Skip a title card that belongs to the original footage (never alters the file).
    if (s.item && s.item.trimStart > 0 && isFinite(s.v.duration) && s.v.duration > s.item.trimStart + 2) s.v.currentTime = s.item.trimStart;
  });
  s.v.addEventListener('canplay', () => onReady(s));
  s.v.addEventListener('error', () => onError(s));
  s.v.addEventListener('ended', () => onEnded(s));
  // The browser can pause a video by itself (for example when the window was hidden). Carry on, unless we paused it on purpose.
  s.v.addEventListener('pause', () => {
    if (!s.item || s.i !== front || !s.started || s.holding || s.v.ended) return;
    setTimeout(() => { if (s.item && s.i === front && s.started && !s.holding && s.v.paused && !s.v.ended) s.v.play().catch(() => {}); }, 400);
  });
}

function need(purpose) { hostPost({ type: 'need', purpose }); }

// ---- audio: one place decides each clip's volume; fades are short timers that are always cleared ----
function volFor(s) { return cfg.muted || (s.item && s.item.silent) ? 0 : Math.max(0, Math.min(1, +cfg.volume || 0)); }
function setVol(s, v) { try { s.v.volume = Math.max(0, Math.min(1, v)); } catch (e) { /* ignore */ } }
function stopRamp(s) { if (s.rampTimer) { clearInterval(s.rampTimer); s.rampTimer = null; } }
function ramp(s, from, to, seconds) {
  stopRamp(s);
  if (cfg.muted || !cfg.audioFade || seconds <= 0 || from === to) { setVol(s, to); return; }
  const t0 = performance.now();
  s.rampTimer = setInterval(() => {
    const k = Math.min(1, (performance.now() - t0) / (seconds * 1000));
    setVol(s, from + (to - from) * k);
    if (k >= 1) stopRamp(s);
  }, 50);
}

function loadInto(s, item) {
  s.item = item; s.ready = false; s.wanted = false; s.started = false; s.holding = false; s.shownAt = 0; s.fps = 0; s.token = ++tokenCounter;
  stopRamp(s);
  s.v.style.transition = 'none';
  s.v.style.opacity = 0;
  s.v.muted = true;
  applyLook(s.v);
  s.v.defaultPlaybackRate = speed;
  s.v.src = item.src;
  s.v.playbackRate = speed;
  s.v.load();
}

function release(s) {
  stopRamp(s);
  s.item = null; s.ready = false; s.wanted = false; s.holding = false;
  s.v.pause();
  s.v.style.transition = 'none';
  s.v.style.opacity = 0;
  s.v.removeAttribute('src');
  s.v.load();   // frees the decoder and the file handle
}

function requestStandby() {
  const s = slots[1 - front];
  if (s.item || s.wanted) return;
  s.wanted = true;
  need('standby');
}

// Called by the app with {cmd:'item', purpose, id, src, trimStart, trimEnd, silent} or {cmd:'resume'}.
function onHost(msg) {
  if (!msg) return;
  if (msg.cmd === 'resume') {
    const s = slots[front];
    if (s.item && s.started && s.v.paused && !s.v.ended && !s.holding) s.v.play().catch(() => {});
    return;
  }
  if (msg.cmd !== 'item') return;
  const item = { id: msg.id, src: msg.src, trimStart: Math.max(0, +msg.trimStart || 0), trimEnd: Math.max(0, +msg.trimEnd || 0), silent: !!msg.silent };
  if (msg.purpose === 'front') {
    loadInto(slots[front], item);
  } else {
    const s = slots[1 - front];
    if (s.item) return;
    loadInto(s, item);
  }
}
if (window.chrome && window.chrome.webview) window.chrome.webview.addEventListener('message', (e) => onHost(e.data));

function onReady(s) {
  if (!s.item || s.ready) return;
  s.ready = true;
  if (s.i === front && !fading && !s.started) {
    startFront(s);
  } else if (s.i !== front && swapWhenReady) {
    swapWhenReady = false;
    startTransition(CUT);
  }
}

function whenFirstFrame(v, fn) {
  let done = false;
  const go = () => { if (!done) { done = true; fn(); } };
  if (v.requestVideoFrameCallback) v.requestVideoFrameCallback(() => go());
  else v.addEventListener('playing', go, { once: true });
  setTimeout(go, 3000);   // never wait forever
}

// Measures the real frame rate of the clip that is playing (frames the browser really presented per second of video).
function measureFps(s) {
  const v = s.v, token = s.token;
  if (!v.requestVideoFrameCallback) return;
  let first = null;
  const step = (now, md) => {
    if (!s.item || s.token !== token) return;
    if (!first) first = md;
    else if (md.mediaTime - first.mediaTime >= 1.5 && md.presentedFrames > first.presentedFrames) {
      s.fps = (md.presentedFrames - first.presentedFrames) / (md.mediaTime - first.mediaTime);
      postStats(s);
      return;
    }
    v.requestVideoFrameCallback(step);
  };
  v.requestVideoFrameCallback(step);
}

function postStats(s) {
  if (!s.item) return;
  let dropped = -1, total = -1;
  try { const q = s.v.getVideoPlaybackQuality(); dropped = q.droppedVideoFrames; total = q.totalVideoFrames; } catch (e) { /* not available */ }
  hostPost({ type: 'stats', id: s.item.id, fps: s.fps || 0, dropped, total });
}

function startFront(s) {
  s.started = true;
  s.v.muted = cfg.muted || !!(s.item && s.item.silent);
  setVol(s, volFor(s));
  const p = s.v.play();
  if (p && p.catch) p.catch((e) => { s.started = false; onError(s, 'play() was refused: ' + (e && e.message)); });
  whenFirstFrame(s.v, () => {
    if (!s.item) return;
    const fadeIn = plan.style === 'cut' ? 0 : Math.min(plan.inn, 2);
    s.shownAt = performance.now();
    s.v.style.zIndex = ++zCounter;
    s.v.style.transition = fadeIn > 0 ? 'opacity ' + fadeIn + 's ' + plan.ease : 'none';
    s.v.style.opacity = 1;
    hostPost({ type: 'playing', id: s.item.id, w: s.v.videoWidth || 0, h: s.v.videoHeight || 0 });
    measureFps(s);
    requestStandby();
  });
}

// A plan that is too long for a short clip is shortened so that the transition never takes more than a third of it.
function fitPlan(p, shown) {
  const total = p.overlap ? p.inn : p.out + p.hold + p.inn;
  const k = total > 0 ? Math.min(1, (shown / 3) / total) : 1;
  return k >= 1 ? p : Object.assign({}, p, { out: p.out * k, hold: p.hold * k, inn: p.inn * k });
}
function leadOf(p) { return p.overlap ? (p.inn > 0 ? p.inn : 0.1) : p.out + p.hold; }

function startTransition(p) {
  if (fading) return;
  const out = slots[front], inc = slots[1 - front];
  if (!inc.item || !inc.ready) return;
  fading = true;
  if (p.overlap) overlapTransition(out, inc, p); else dipTransition(out, inc, p);
}

// The new picture fades in on top of the old one. Nothing ever goes dark; an optional veil dims the picture halfway through.
function overlapTransition(out, inc, p) {
  inc.v.muted = cfg.muted || !!inc.item.silent;
  setVol(inc, 0);
  const pl = inc.v.play();
  if (pl && pl.catch) pl.catch((e) => { fading = false; onError(inc, 'play() was refused: ' + (e && e.message)); });
  const began = performance.now();
  whenFirstFrame(inc.v, () => {
    if (!inc.item) { fading = false; return; }  // it failed while starting
    const fs = p.inn;
    inc.shownAt = performance.now();
    inc.v.style.zIndex = ++zCounter;
    void inc.v.offsetWidth;                      // make sure opacity 0 was rendered, so the transition runs
    inc.v.style.transition = fs > 0 ? 'opacity ' + fs + 's ' + p.ease : 'none';
    inc.v.style.opacity = 1;
    if (p.overlay > 0 && fs > 0 && dim.animate) dim.animate([{ opacity: 0 }, { opacity: p.overlay, offset: 0.5 }, { opacity: 0 }], { duration: fs * 1000, easing: 'ease-in-out' });
    ramp(out, volFor(out), 0, fs);
    ramp(inc, 0, volFor(inc), fs);
    measureFps(inc);
    setTimeout(() => finishSwap(out, inc, fs, performance.now() - began), fs * 1000 + 80);
  });
}

// The old picture fades out, (optionally) rests on black, then the new one fades up from black. Never two pictures at once.
function dipTransition(out, inc, p) {
  out.v.style.transition = 'opacity ' + p.out + 's ' + p.ease;
  out.v.style.opacity = 0;
  ramp(out, volFor(out), 0, p.out);
  const began = performance.now();
  setTimeout(() => {
    if (!inc.item) { fading = false; return; }
    inc.v.muted = cfg.muted || !!inc.item.silent;
    setVol(inc, 0);
    const pl = inc.v.play();
    if (pl && pl.catch) pl.catch((e) => { fading = false; onError(inc, 'play() was refused: ' + (e && e.message)); });
    whenFirstFrame(inc.v, () => {
      if (!inc.item) { fading = false; return; }
      inc.shownAt = performance.now();
      inc.v.style.zIndex = ++zCounter;
      void inc.v.offsetWidth;
      inc.v.style.transition = 'opacity ' + p.inn + 's ' + p.ease;
      inc.v.style.opacity = 1;
      ramp(inc, 0, volFor(inc), p.inn);
      measureFps(inc);
      setTimeout(() => finishSwap(out, inc, p.out + p.hold + p.inn, performance.now() - began), p.inn * 1000 + 80);
    });
  }, (p.out + p.hold) * 1000);
}

function finishSwap(out, inc, fs, startupMs) {
  if (!inc.item) { fading = false; return; }
  postStats(out);
  front = inc.i;
  release(out);
  out.started = false;
  inc.started = true;
  setVol(inc, volFor(inc));
  fading = false;
  crossfades++;
  if (crossfades <= 2) log('crossfade #' + crossfades + ' done: ' + plan.style + ' ' + fs.toFixed(2) + 's, next video started ' + Math.round(startupMs) + ' ms after the request');
  hostPost({ type: 'playing', id: inc.item.id, w: inc.v.videoWidth || 0, h: inc.v.videoHeight || 0 });
  requestStandby();
}

// A clip shorter than the minimum time repeats from its start.
function loopClip(s) {
  const now = performance.now();
  if (now - s.lastLoop < 700) return;
  s.lastLoop = now;
  s.v.currentTime = s.item.trimStart || 0;
  s.v.play().catch(() => {});
}

function onEnded(s) {
  if (s.i !== front || fading) return;
  const elapsed = (performance.now() - (s.shownAt || performance.now())) / 1000;
  if (cfg.minClip > 0 && elapsed < cfg.minClip) { loopClip(s); return; }
  // The video ended without a transition having started (no time for one, or the next video was not ready).
  const inc = slots[1 - front];
  if (inc.item && inc.ready) startTransition(CUT);
  else { swapWhenReady = true; requestStandby(); }
}

function onError(s, why) {
  if (!s.item) return;   // an element we just released fires a harmless "empty src" error
  const v = s.v;
  const code = v.error ? v.error.code : 0;
  const text = why || (v.error && v.error.message) || 'the video could not be played';
  const id = s.item.id;
  hostPost({ type: 'itemError', id, code, text });
  const wasFront = s.i === front;
  release(s); s.started = false;
  if (fading && !wasFront) {
    // The incoming video failed while the old one was changing out. Bring the old one back if it is still playing.
    fading = false;
    const f = slots[front];
    if (f.item && f.v.ended) { swapWhenReady = true; }
    else if (f.item) { f.v.style.transition = 'opacity 0.3s linear'; f.v.style.opacity = 1; ramp(f, 0, volFor(f), 0.3); }
  }
  if (wasFront) {
    // Cut straight to the standby video if it is ready, otherwise ask for another one.
    const inc = slots[1 - front];
    if (inc.item && inc.ready) startTransition({ overlap: true, out: 0, hold: 0, inn: 0.3, overlay: 0, ease: 'linear', style: 'crossfade' });
    else { swapWhenReady = false; need('front'); }
  } else {
    requestStandby();
  }
}

// Decide every 40 ms: is it time to start the next video?
setInterval(() => {
  const s = slots[front];
  if (!s.item || !s.started || fading) return;
  const v = s.v;
  // stall watchdog: playing but the clock does not move
  const now = performance.now();
  if (v.currentTime !== lastTime) { lastTime = v.currentTime; lastProgress = now; }
  else if (!v.paused && !v.ended && now - lastProgress > 20000) { lastProgress = now; onError(s, 'playback stalled'); return; }

  const d = v.duration;
  if (!isFinite(d) || d <= 0) return;
  // The visible part ends trimEnd seconds before the file does (end cards, credits), but only if enough footage is left.
  const trim = s.item.trimEnd > 0 && d - s.item.trimEnd > (s.item.trimStart || 0) + 2 ? s.item.trimEnd : 0;
  const shown = Math.max(0.5, (d - trim - (s.item.trimStart || 0)) / speed);
  const p = fitPlan(plan, shown);
  const lead = leadOf(p);
  const remaining = (d - trim - v.currentTime) / speed;
  const elapsed = (now - (s.shownAt || now)) / 1000;
  const inc = slots[1 - front];
  const minOk = !(cfg.minClip > 0) || elapsed >= cfg.minClip - lead;
  const maxHit = cfg.maxClip > 0 && elapsed >= cfg.maxClip - lead;
  if ((remaining <= lead && minOk) || maxHit) { if (inc.item && inc.ready) startTransition(p); }
  else if (remaining <= lead && !minOk) loopClip(s);
  else if (trim > 0 && remaining <= 0 && !fading) { s.holding = true; v.pause(); swapWhenReady = true; requestStandby(); }   // hold the last real frame until the next video is ready
}, 40);

// ---- exit on input: the app decides about the grace period ----
const input = (kind) => hostPost({ type: 'input', kind });
// Mouse movement is deliberately NOT relayed: it never ends the saver. Clicks, wheel, touch and keys do, except media keys
// and anything inside an element marked data-keep-alive (interactive controls).
for (const t of ['mousedown', 'pointerdown', 'wheel', 'keydown', 'touchstart']) {
  addEventListener(t, (e) => {
    if (e.target && e.target.closest && e.target.closest('[data-keep-alive]')) return;
    if (t === 'keydown') {
      if (/^(Media|AudioVolume)/.test(e.key || '')) return;   // media keys stay available to Windows and the player
      e.preventDefault();
      input('keydown:' + (e.key || ''));
      return;
    }
    input(t);
  }, { passive: false, capture: true });
}
// ---- cursor: hidden while idle, shown while the mouse moves (this never ends the saver and posts nothing to the app) ----
let cursorTimer = 0, cursorShown = false;
const setCursor = (v) => { cursorShown = v; document.documentElement.style.cursor = v ? 'default' : 'none'; if (document.body) document.body.style.cursor = v ? 'default' : 'none'; };
const wakeCursor = () => {
  if (!cursorShown) setCursor(true);
  clearTimeout(cursorTimer);
  cursorTimer = setTimeout(() => setCursor(false), 2500);
};
addEventListener('mousemove', wakeCursor, { passive: true });
// The app also calls this when it sees the pointer move, in case the page is not given the mouse events.
window.__aeroCursor = wakeCursor;
// ---- end cursor ----
addEventListener('contextmenu', (e) => e.preventDefault());
addEventListener('error', (e) => hostPost({ type: 'fatal', text: String(e.message || e) }));
addEventListener('unhandledrejection', (e) => log('unhandled promise rejection: ' + (e.reason && e.reason.message || e.reason)));

need('front');
</script>
</body>
</html>
""";
}
