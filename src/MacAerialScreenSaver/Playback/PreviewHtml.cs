using System.Net;

namespace MacAerialScreenSaver;

/// <summary>The page of the preview window: one video element with the browser's own play/pause and scrub controls. No overlay text.</summary>
internal static class PreviewHtml
{
    public static string Page(string src) => """
<!doctype html><html><head><meta charset="utf-8"><style>
html,body{margin:0;height:100%;background:#000;overflow:hidden}
video{width:100%;height:100%;object-fit:contain;background:#000}
</style></head><body>
<video id="v" controls autoplay playsinline preload="auto" src="__SRC__"></video>
<script>
const v=document.getElementById('v');
const post=o=>window.chrome.webview.postMessage(JSON.stringify(o));
v.addEventListener('loadedmetadata',()=>post({t:'meta',w:v.videoWidth,h:v.videoHeight,d:v.duration||0}));
v.addEventListener('error',()=>{const e=v.error;post({t:'error',text:e?(e.message||('media error '+e.code)):'unknown'})});
</script></body></html>
""".Replace("__SRC__", WebUtility.HtmlEncode(src));
}
