// Run with: node tests/extension/adlogic.test.js  (no packages needed)
const assert = require('assert');
const { readAdState, pressSkip } = require('../../src/MacAerialScreenSaver/Browser/YouTubeHelper/adlogic.js');

function el(opts) {
  opts = opts || {};
  return {
    hidden: !!opts.hidden, style: opts.style || {}, offsetWidth: opts.w === undefined ? 80 : opts.w, offsetHeight: opts.h === undefined ? 30 : opts.h,
    classList: { contains: (c) => (opts.classes || []).includes(c) },
    clicks: 0, click() { this.clicks++; }
  };
}
function doc(map) { return { querySelector: (sel) => map[sel] || null }; }

// no player at all (another page)
assert.deepStrictEqual(readAdState(doc({})), { adPlaying: false, canSkip: false, note: '' });

// normal video
assert.strictEqual(readAdState(doc({ '#movie_player': el({ classes: ['playing-mode'] }) })).adPlaying, false);

// ad playing, no skip button yet
let s = readAdState(doc({ '#movie_player': el({ classes: ['ad-showing'] }) }));
assert.strictEqual(s.adPlaying, true); assert.strictEqual(s.canSkip, false);

// ad playing with a visible skip button (any of YouTube's class names)
for (const sel of ['.ytp-skip-ad-button', '.ytp-ad-skip-button', '.ytp-ad-skip-button-modern', '.ytp-ad-skip-button-container button']) {
  const b = el();
  s = readAdState(doc({ '#movie_player': el({ classes: ['ad-showing'] }), [sel]: b }));
  assert.strictEqual(s.canSkip, true, sel);
  assert.strictEqual(pressSkip(doc({ [sel]: b })), 'clicked');
  assert.strictEqual(b.clicks, 1);
}

// a skip button that is hidden or has no size does not count, and is never clicked
for (const hiddenButton of [el({ hidden: true }), el({ style: { display: 'none' } }), el({ w: 0 }), el({ h: 0 }), el({ style: { visibility: 'hidden' } })]) {
  const d = doc({ '#movie_player': el({ classes: ['ad-showing'] }), '.ytp-skip-ad-button': hiddenButton });
  assert.strictEqual(readAdState(d).canSkip, false);
  assert.strictEqual(pressSkip(d), 'not-available');
  assert.strictEqual(hiddenButton.clicks, 0);
}

// falls back to the generic player element
s = readAdState(doc({ '.html5-video-player': el({ classes: ['ad-showing'] }) }));
assert.strictEqual(s.adPlaying, true);

console.log('adlogic tests passed');
