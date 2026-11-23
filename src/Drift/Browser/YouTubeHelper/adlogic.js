// Pure helpers: they only read the page, never change it. Used by content.js and tested with node (tests/extension).
(function (root) {
  'use strict';

  // YouTube's own markup. These class names are YouTube's and can change; when they do, the helper simply reports "no ad".
  var SKIP_SELECTORS = [
    '.ytp-skip-ad-button',
    '.ytp-ad-skip-button',
    '.ytp-ad-skip-button-modern',
    '.ytp-ad-skip-button-container button'
  ];

  function isVisible(el) {
    if (!el) return false;
    if (el.hidden) return false;
    var style = el.style || {};
    if (style.display === 'none' || style.visibility === 'hidden') return false;
    var w = typeof el.offsetWidth === 'number' ? el.offsetWidth : 1;
    var h = typeof el.offsetHeight === 'number' ? el.offsetHeight : 1;
    return w > 0 && h > 0;
  }

  function findSkipButton(doc) {
    for (var i = 0; i < SKIP_SELECTORS.length; i++) {
      var el = doc.querySelector(SKIP_SELECTORS[i]);
      if (el && isVisible(el)) return el;
    }
    return null;
  }

  // { adPlaying, canSkip, note }
  function readAdState(doc) {
    var player = doc.querySelector('#movie_player') || doc.querySelector('.html5-video-player');
    var adPlaying = !!(player && player.classList && player.classList.contains('ad-showing'));
    if (!adPlaying) return { adPlaying: false, canSkip: false, note: '' };
    var button = findSkipButton(doc);
    return { adPlaying: true, canSkip: !!button, note: button ? 'skippable' : 'not skippable yet' };
  }

  // Presses YouTube's own Skip button (the same click the user would make). Returns 'clicked' or 'not-available'.
  function pressSkip(doc) {
    var button = findSkipButton(doc);
    if (!button) return 'not-available';
    button.click();
    return 'clicked';
  }

  var api = { readAdState: readAdState, pressSkip: pressSkip, findSkipButton: findSkipButton };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.AeroAd = api;
})(typeof self !== 'undefined' ? self : this);
