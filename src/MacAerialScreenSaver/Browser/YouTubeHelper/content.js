// Runs on youtube.com pages. Every 700 ms it tells the background script whether an ad is playing, and when AeroScape asks
// (or "skip automatically" is on) it presses YouTube's own Skip button once that button is on screen.
(function () {
  'use strict';
  var lastOutcome = '';

  function tick() {
    var state = AeroAd.readAdState(document);
    state.outcome = lastOutcome;
    lastOutcome = '';
    try {
      chrome.runtime.sendMessage({ type: 'state', state: state }, function (reply) {
        if (chrome.runtime.lastError || !reply || !reply.ok) return;
        var wantsSkip = reply.skip || (reply.autoSkip && state.canSkip);
        if (wantsSkip && state.adPlaying) lastOutcome = AeroAd.pressSkip(document);
      });
    } catch (e) {
      // The extension was reloaded while this page was open; a page refresh reconnects it.
    }
  }

  setInterval(tick, 700);
})();
