namespace MacAerialScreenSaver.Trial;

/// <summary>
/// The small web page the WebView2 half of the trial shows. It plays the video with a plain HTML5 video element,
/// reports every presented frame back to the app (requestVideoFrameCallback), and shows the numbers on screen.
/// "__CONFIG__" is replaced by the app with a JSON object: { src, scale, loop, bytes, hud }.
/// </summary>
internal static class TrialHtml
{
    public const string Page = """
        <!doctype html>
        <html>
        <head>
        <meta charset="utf-8">
        <style>
          html, body { margin: 0; height: 100%; background: #000; overflow: hidden; }
          #stage { position: absolute; inset: 0; display: flex; align-items: center; justify-content: center; }
          video { display: block; background: #000; }
          video.fit { width: 100%; height: 100%; object-fit: contain; }
          #hud { position: absolute; left: 12px; top: 12px; display: none; color: #fff;
                 font: 14px Consolas, monospace; background: rgba(0,0,0,0.6); padding: 8px 12px;
                 white-space: pre; max-width: 90%; }
        </style>
        </head>
        <body>
        <div id="stage"><video id="v" class="fit"></video></div>
        <div id="hud"></div>
        <script>
        (function () {
          'use strict';
          const cfg = __CONFIG__;
          const v = document.getElementById('v');
          const hud = document.getElementById('hud');
          const post = function (o) { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) { } };

          let batch = [];
          let userSeek = false;
          const t0 = performance.now();
          let gotFirst = false;

          v.muted = true;            // the trial is silent; muted video may always autoplay
          v.loop = !!cfg.loop;       // the plain HTML5 loop attribute: the simplest possible looping
          v.playsInline = true;
          v.preload = 'auto';
          v.className = cfg.scale === 'native' ? '' : 'fit';

          function sizeNative() {
            if (cfg.scale !== 'native' || !v.videoWidth) { return; }
            // One video pixel per physical screen pixel: undo the browser's own scaling.
            v.style.width = (v.videoWidth / window.devicePixelRatio) + 'px';
            v.style.height = (v.videoHeight / window.devicePixelRatio) + 'px';
          }
          window.addEventListener('resize', sizeNative);

          function setHud(text, show) {
            hud.textContent = text || '';
            hud.style.display = show ? 'block' : 'none';
          }
          setHud('', !!cfg.hud);

          if (window.chrome && window.chrome.webview) {
            window.chrome.webview.addEventListener('message', function (e) {
              const m = e.data;
              if (!m) { return; }
              if (m.cmd === 'hud') { setHud(m.text, m.show); }
              if (m.cmd === 'seekEnd' && isFinite(v.duration)) {
                userSeek = true;
                batch.push([null, null]);   // tells the app not to count this jump as skipped frames
                v.currentTime = Math.max(0, v.duration - 3);
              }
            });
          }

          document.addEventListener('keydown', function (e) { post({ type: 'key', key: e.key }); });

          v.addEventListener('error', function () {
            post({ type: 'error', code: v.error ? v.error.code : 0, detail: v.error ? v.error.message : '' });
          });

          v.addEventListener('seeked', function () { userSeek = false; });

          v.addEventListener('loadedmetadata', function () { sizeNative(); sendCaps(); });

          function onFrame(now, md) {
            const presented = md.presentationTime || now;
            if (!gotFirst) {
              gotFirst = true;
              post({ type: 'first', ms: presented - t0 });
            }
            batch.push([md.mediaTime, presented]);
            v.requestVideoFrameCallback(onFrame);
          }

          if ('requestVideoFrameCallback' in v) {
            v.requestVideoFrameCallback(onFrame);
          } else {
            post({ type: 'caps', items: [], note: 'This WebView2 runtime cannot report frame timing (requestVideoFrameCallback is missing), so stutter and loop gap cannot be measured.' });
          }

          setInterval(function () {
            if (batch.length === 0 && !v.videoWidth) { return; }
            const q = v.getVideoPlaybackQuality ? v.getVideoPlaybackQuality() : null;
            post({
              type: 'frames',
              samples: batch,
              w: v.videoWidth,
              h: v.videoHeight,
              dur: isFinite(v.duration) ? v.duration : null,
              total: q ? q.totalVideoFrames : null,
              dropped: q ? q.droppedVideoFrames : null
            });
            batch = [];
          }, 500);

          async function sendCaps() {
            if (!navigator.mediaCapabilities || !navigator.mediaCapabilities.decodingInfo) {
              post({ type: 'caps', items: [], note: 'This WebView2 runtime cannot report decoder capabilities.' });
              return;
            }
            const duration = isFinite(v.duration) && v.duration > 0 ? v.duration : 1;
            const bitrate = Math.max(1, Math.round((cfg.bytes || 1) * 8 / duration));
            const tests = [
              ['H.264', 'video/mp4; codecs="avc1.640033"'],
              ['HEVC',  'video/mp4; codecs="hvc1.1.6.L153.B0"'],
              ['VP9',   'video/webm; codecs="vp09.00.51.08"'],
              ['AV1',   'video/mp4; codecs="av01.0.12M.08"']
            ];
            const items = [];
            for (const t of tests) {
              try {
                const r = await navigator.mediaCapabilities.decodingInfo({
                  type: 'file',
                  video: { contentType: t[1], width: v.videoWidth, height: v.videoHeight, bitrate: bitrate, framerate: 30 }
                });
                items.push({ name: t[0], supported: !!r.supported, smooth: !!r.smooth, efficient: !!r.powerEfficient });
              } catch (e) {
                items.push({ name: t[0], error: String(e) });
              }
            }
            post({ type: 'caps', items: items });
          }

          v.src = cfg.src;
          const p = v.play();
          if (p && p.catch) {
            p.catch(function (err) { post({ type: 'error', code: 0, detail: String(err) }); });
          }
        })();
        </script>
        </body>
        </html>
        """;
}
