namespace MacAerialScreenSaver.Playback;

/// <summary>
/// The page shown inside WebView2 while the screen saver runs. Two stacked video elements: the one on screen plays,
/// the other preloads the next video. Shortly before the playing one ends, the next one starts and fades in on top of it
/// (a dissolve), then the old one is released.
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
</style>
</head>
<body>
<video id="v0" playsinline></video>
<video id="v1" playsinline></video>
<script>
'use strict';
const cfg = __CONFIG__;   // { fade, fill, muted, volume, threshold }

const hostPost = (o) => { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) { /* not inside the app */ } };
const log = (text) => hostPost({ type: 'log', text: String(text) });

const slots = [0, 1].map((i) => ({ i, v: document.getElementById('v' + i), item: null, ready: false, wanted: false }));
let front = 0;            // index of the slot that is on screen
let fading = false;       // a dissolve is running
let zCounter = 1;
let crossfades = 0;
let swapWhenReady = false; // front ended before the standby was ready
let lastTime = -1, lastProgress = performance.now();

for (const s of slots) {
  s.v.preload = 'auto';
  s.v.muted = true;
  s.v.style.objectFit = cfg.fill ? 'cover' : 'contain';
  s.v.addEventListener('loadedmetadata', () => {
    // Skip a title card that belongs to the original footage (never alters the file).
    if (s.item && s.item.trimStart > 0 && isFinite(s.v.duration) && s.v.duration > s.item.trimStart + 2) s.v.currentTime = s.item.trimStart;
  });
  s.v.addEventListener('canplay', () => onReady(s));
  s.v.addEventListener('error', () => onError(s));
  s.v.addEventListener('ended', () => onEnded(s));
}

function need(purpose) { hostPost({ type: 'need', purpose }); }

function loadInto(s, item) {
  s.item = item; s.ready = false; s.wanted = false; s.started = false;
  s.v.style.transition = 'none';
  s.v.style.opacity = 0;
  s.v.muted = true;
  s.v.src = item.src;
  s.v.load();
}

function release(s) {
  s.item = null; s.ready = false; s.wanted = false;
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

// Called by the app with {cmd:'item', purpose, id, src, trimStart, trimEnd} (seconds of the file that are never shown). (Titles and credits are never drawn on the picture.)
function onHost(msg) {
  if (!msg || msg.cmd !== 'item') return;
  const item = { id: msg.id, src: msg.src, trimStart: Math.max(0, +msg.trimStart || 0), trimEnd: Math.max(0, +msg.trimEnd || 0) };
  if (msg.purpose === 'front') {
    const s = slots[front];
    loadInto(s, item);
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
    crossfade(0);
  }
}

function whenFirstFrame(v, fn) {
  let done = false;
  const go = () => { if (!done) { done = true; fn(); } };
  if (v.requestVideoFrameCallback) v.requestVideoFrameCallback(() => go());
  else v.addEventListener('playing', go, { once: true });
  setTimeout(go, 3000);   // never wait forever
}

function targetVolume() { return cfg.muted ? 0 : cfg.volume; }

function startFront(s) {
  s.started = true;
  s.v.muted = cfg.muted;
  s.v.volume = targetVolume();
  const p = s.v.play();
  if (p && p.catch) p.catch((e) => { s.started = false; onError(s, 'play() was refused: ' + (e && e.message)); });
  whenFirstFrame(s.v, () => {
    const fadeIn = Math.min(cfg.fade, 2);
    s.v.style.zIndex = ++zCounter;
    s.v.style.transition = fadeIn > 0 ? 'opacity ' + fadeIn + 's linear' : 'none';
    s.v.style.opacity = 1;
    hostPost({ type: 'playing', id: s.item.id, w: s.v.videoWidth || 0, h: s.v.videoHeight || 0 });
    requestStandby();
  });
}

function rampVolume(from, to, seconds) {
  if (cfg.muted || seconds <= 0) { from.v.volume = 0; to.v.muted = cfg.muted; to.v.volume = targetVolume(); return; }
  const start = performance.now();
  const timer = setInterval(() => {
    const k = Math.min(1, (performance.now() - start) / (seconds * 1000));
    const t = targetVolume();
    from.v.volume = Math.max(0, Math.min(1, t * (1 - k)));
    to.v.volume = Math.max(0, Math.min(1, t * k));
    if (k >= 1) clearInterval(timer);
  }, 50);
}

// Start the standby video and dissolve it in over the one that is ending.
function crossfade(fadeSeconds) {
  if (fading) return;
  const out = slots[front], inc = slots[1 - front];
  if (!inc.item || !inc.ready) return;
  fading = true;
  inc.v.muted = cfg.muted;
  inc.v.volume = cfg.muted ? 0 : 0;
  const p = inc.v.play();
  if (p && p.catch) p.catch((e) => { fading = false; onError(inc, 'play() was refused: ' + (e && e.message)); });
  const began = performance.now();
  whenFirstFrame(inc.v, () => {
    if (!inc.item) { fading = false; return; }  // it failed while starting
    const fs = fadeSeconds;
    inc.v.style.zIndex = ++zCounter;
    void inc.v.offsetWidth;                      // make sure opacity 0 was rendered, so the transition runs
    inc.v.style.transition = fs > 0 ? 'opacity ' + fs + 's linear' : 'none';
    inc.v.style.opacity = 1;
    rampVolume(out, inc, fs);
    setTimeout(() => finishSwap(out, inc, fs, performance.now() - began), fs * 1000 + 80);
  });
}

function finishSwap(out, inc, fs, startupMs) {
  if (!inc.item) { fading = false; return; }
  front = inc.i;
  release(out);
  out.started = false;
  inc.started = true;
  fading = false;
  crossfades++;
  if (crossfades <= 2) log('crossfade #' + crossfades + ' done: fade ' + fs.toFixed(2) + 's, next video started ' + Math.round(startupMs) + ' ms after the request');
  hostPost({ type: 'playing', id: inc.item.id, w: inc.v.videoWidth || 0, h: inc.v.videoHeight || 0 });
  requestStandby();
}

function onEnded(s) {
  if (s.i !== front || fading) return;
  // The video ended without a dissolve having started (no time for one, or the next video was not ready).
  const inc = slots[1 - front];
  if (inc.item && inc.ready) crossfade(0);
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
  if (fading && !wasFront) fading = false;
  if (wasFront) {
    // Cut straight to the standby video if it is ready, otherwise ask for another one.
    const inc = slots[1 - front];
    if (inc.item && inc.ready) crossfade(0.3);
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
  const shown = Math.max(0.5, d - trim - (s.item.trimStart || 0));
  const fade = Math.min(cfg.fade, shown / 3);
  const lead = fade > 0 ? fade : 0.1;
  const remaining = d - trim - v.currentTime;
  const inc = slots[1 - front];
  if (remaining <= lead && inc.item && inc.ready) crossfade(fade);
  else if (trim > 0 && remaining <= 0 && !fading) { v.pause(); swapWhenReady = true; requestStandby(); }   // hold the last real frame until the next video is ready
}, 40);

// ---- exit on input: the app decides about the grace period ----
let base = null;
const input = (kind) => hostPost({ type: 'input', kind });
addEventListener('mousemove', (e) => {
  if (!base) { base = [e.clientX, e.clientY]; return; }
  if (Math.abs(e.clientX - base[0]) > cfg.threshold || Math.abs(e.clientY - base[1]) > cfg.threshold) input('mouse-move');
});
for (const t of ['mousedown', 'pointerdown', 'wheel', 'keydown', 'touchstart']) {
  addEventListener(t, (e) => { if (t === 'keydown') e.preventDefault(); input(t); }, { passive: true, capture: true });
}
addEventListener('contextmenu', (e) => e.preventDefault());
addEventListener('error', (e) => hostPost({ type: 'fatal', text: String(e.message || e) }));
addEventListener('unhandledrejection', (e) => log('unhandled promise rejection: ' + (e.reason && e.reason.message || e.reason)));

need('front');
</script>
</body>
</html>
""";
}
