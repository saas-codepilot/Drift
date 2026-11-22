// Passes the page's ad state to AeroScape, which listens only on this computer (127.0.0.1) and answers with what to do.
var ENDPOINT = 'http://127.0.0.1:47631/v1/state';

chrome.runtime.onMessage.addListener(function (message, sender, sendResponse) {
  if (!message || message.type !== 'state') return false;
  fetch(ENDPOINT, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-AeroScape': '1' },
    body: JSON.stringify(message.state)
  })
    .then(function (r) { return r.json(); })
    .then(function (json) { sendResponse({ ok: true, skip: !!json.skip, autoSkip: !!json.autoSkip }); })
    .catch(function () { sendResponse({ ok: false }); });
  return true; // the answer is sent later
});
