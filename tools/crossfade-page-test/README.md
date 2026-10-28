# Crossfade page test (developer tool, not part of the app or CI)

Loads the real player page (extracted from `PlayerHtml.cs`) in headless Chromium with a fake WebView2 message
channel, plays three solid-colour clips, samples the centre pixel every ~60 ms and prints the colour timeline,
so you can see the dissolve (red -> green -> blue) and that the screen never goes black.

    ffmpeg -f lavfi -i color=c=red:s=640x360:r=30:d=5 -c:v libvpx-vp9 red.webm   # also green, blue
    npm i playwright && CLIPS_DIR=. node tools/crossfade-page-test/test.js fade   # or: cut | error

Scenarios: `fade` (1.5 s dissolve), `cut` (fade 0), `error` (first video is missing and must be skipped).
This tests the page logic in Chromium. It does not test WebView2 on a real PC.
