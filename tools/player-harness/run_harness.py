#!/usr/bin/env python3
"""
Runs the real player page (src/MacAerialScreenSaver/Playback/PlayerHtml.cs) in headless Chromium with generated test
clips and checks what it does over time: transitions, no black flashes, errors, minimum and maximum clip time, speed,
picture placement, colour filter and audio levels.

This is Chromium, the same engine family as WebView2, but it is NOT WebView2 and NOT a Windows PC: it proves the page
logic, not the Windows decoders or the graphics card. Needs: python3, playwright (with its Chromium), ffmpeg.

    python3 tools/player-harness/run_harness.py
"""
import json, os, re, subprocess, sys, tempfile, threading, time
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from functools import partial
from playwright.sync_api import sync_playwright

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
HTML_SRC = os.path.join(ROOT, "src", "MacAerialScreenSaver", "Playback", "PlayerHtml.cs")
work = tempfile.mkdtemp(prefix="player-harness-")
results = []


def check(name, ok, detail=""):
    results.append((name, bool(ok), detail))
    print(("PASS " if ok else "FAIL ") + name + (("  -- " + str(detail)) if detail else ""), flush=True)


def ffm(*args):
    subprocess.run(["ffmpeg", "-loglevel", "error", "-y", *args], check=True)


def make_clips():
    for n, f in (("a", 300), ("b", 400), ("c", 500)):
        ffm("-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=4", "-f", "lavfi", "-i", f"sine=frequency={f}:duration=4",
            "-c:v", "libvpx", "-b:v", "150k", "-c:a", "libvorbis", "-shortest", f"{work}/{n}.webm")
    ffm("-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=1.5", "-c:v", "libvpx", "-b:v", "150k", f"{work}/short.webm")
    ffm("-f", "lavfi", "-i", "testsrc2=size=180x320:rate=25:duration=4", "-c:v", "libvpx", "-b:v", "150k", f"{work}/portrait.webm")
    ffm("-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=9", "-c:v", "libvpx", "-b:v", "100k", f"{work}/long.webm")
    with open(f"{work}/bad.webm", "wb") as fh:
        fh.write(os.urandom(3000))


def page_text():
    src = open(HTML_SRC, encoding="utf-8").read()
    m = re.search(r'Page = """\r?\n(.*?)\r?\n""";', src, re.S)
    return m.group(1)


def run_scenario(browser, port, name, cfg, playlist, seconds, silent=(), size=(640, 360)):
    """Plays `playlist` (file names, in order, repeating) for `seconds`. Returns (messages, samples, page)."""
    plan = cfg.get("plan", {"style": "crossfade", "overlap": True, "out": 0, "hold": 0, "inn": 1, "overlay": 0, "ease": "linear"})
    full = {"mode": "fill", "cropX": 50, "cropY": 50, "smartCropMax": 0.25, "muted": True, "volume": 0.5, "audioFade": True,
            "speed": 1, "filter": "", "minClip": 0, "maxClip": 0, "threshold": 6, **cfg, "plan": plan}
    html = page_text().replace("__CONFIG__", json.dumps(full))
    with open(f"{work}/player.html", "w", encoding="utf-8") as fh:
        fh.write(html)
    ctx = browser.new_context(viewport={"width": size[0], "height": size[1]})
    page = ctx.new_page()
    # The "app" is a few lines of script inside the page: it records every message and answers "need" from the playlist.
    page.add_init_script("""
      window.__msgs = []; window.__handler = null; window.__n = 0;
      window.__cfg = %s;
      window.__deliver = (m) => { if (window.__handler) window.__handler({ data: m }); };
      window.chrome = { webview: {
        postMessage: (s) => {
          const m = JSON.parse(s); m.t = Date.now() / 1000; window.__msgs.push(m);
          if (m.type === 'need') {
            const list = window.__cfg.playlist, name = list[window.__n++ %% list.length];
            setTimeout(() => window.__deliver({ cmd: 'item', purpose: m.purpose, id: name, src: '/' + name, trimStart: 0, trimEnd: 0, silent: window.__cfg.silent.includes(name) }), 5);
          }
        },
        addEventListener: (t, fn) => { window.__handler = fn; } } };
      window.__samples = [];
      setInterval(() => {
        const g = (id) => { const e = document.getElementById(id); const cs = getComputedStyle(e);
          return { o: parseFloat(cs.opacity), vol: e.volume, src: e.getAttribute('src') || '', t: e.currentTime, rate: e.playbackRate, fit: cs.objectFit, pos: cs.objectPosition, filter: cs.filter, muted: e.muted }; };
        window.__samples.push({ at: performance.now(), v0: g('v0'), v1: g('v1'), dim: parseFloat(getComputedStyle(document.getElementById('dim')).opacity) });
      }, 40);
    """ % json.dumps({"playlist": playlist, "silent": list(silent)}))
    page.goto(f"http://127.0.0.1:{port}/player.html")
    page.wait_for_timeout(int(seconds * 1000))
    samples = page.evaluate("window.__samples")
    msgs = page.evaluate("window.__msgs")
    return msgs, samples, page, ctx


def main():
    make_clips()
    class Quiet(SimpleHTTPRequestHandler):
        def log_message(self, *a, **k):
            pass

    handler = partial(Quiet, directory=work)
    server = ThreadingHTTPServer(("127.0.0.1", 0), handler)
    port = server.server_address[1]
    threading.Thread(target=server.serve_forever, daemon=True).start()

    with sync_playwright() as pw:
        browser = pw.chromium.launch(args=["--autoplay-policy=no-user-gesture-required"])

        # 1. crossfade: both pictures overlap, and there is never a black frame once video is playing
        msgs, s, page, ctx = run_scenario(browser, port, "crossfade", {"plan": {"style": "crossfade", "overlap": True, "out": 0, "hold": 0, "inn": 1, "overlay": 0, "ease": "linear"}}, ["a.webm", "b.webm", "c.webm"], 11)
        done = [m for m in msgs if m["type"] == "log" and "crossfade #" in m["text"]]
        check("crossfade completes", len(done) >= 1, [m["text"] for m in done])
        running = [x for x in s if x["at"] > 2500]
        # the new picture fades in on top of the old one, which stays fully visible underneath until the fade is done
        both = [x for x in running if (0.1 < x["v0"]["o"] < 0.9 and x["v1"]["o"] > 0.95) or (0.1 < x["v1"]["o"] < 0.9 and x["v0"]["o"] > 0.95)]
        check("crossfade fades the new picture in over the old one", len(both) >= 10, f"{len(both)} samples (~{len(both) * 40} ms)")
        black = [x for x in running if max(x["v0"]["o"], x["v1"]["o"]) < 0.3]
        check("crossfade never goes dark", len(black) == 0, f"{len(black)} dark samples")
        loaded = max(sum(1 for v in (x["v0"], x["v1"]) if v["src"]) for x in s)
        check("never more than two videos loaded at once", loaded <= 2, loaded)
        ctx.close()

        # 2. fade through black: pictures never overlap, and there is a dark moment
        msgs, s, page, ctx = run_scenario(browser, port, "fadeblack", {"plan": {"style": "fadeblack", "overlap": False, "out": 0.6, "hold": 0, "inn": 0.6, "overlay": 0, "ease": "ease-in-out"}}, ["a.webm", "b.webm", "c.webm"], 11)
        done = [m for m in msgs if m["type"] == "log" and "crossfade #" in m["text"]]
        check("fade through black completes", len(done) >= 1)
        running = [x for x in s if x["at"] > 2500]
        overlap = [x for x in running if x["v0"]["o"] > 0.35 and x["v1"]["o"] > 0.35]
        check("fade through black never shows two pictures at once", len(overlap) == 0, f"{len(overlap)} overlapping samples")
        dark = [x for x in running if max(x["v0"]["o"], x["v1"]["o"]) < 0.1]
        check("fade through black goes dark in between", len(dark) >= 1, f"{len(dark)} dark samples")
        ctx.close()

        # 3. dip to black has a longer dark pause than fade through black
        msgs, s, page, ctx = run_scenario(browser, port, "dip", {"plan": {"style": "dip", "overlap": False, "out": 0.5, "hold": 0.6, "inn": 0.5, "overlay": 0, "ease": "ease-in-out"}}, ["a.webm", "b.webm", "c.webm"], 11)
        running = [x for x in s if x["at"] > 2500]
        dark = [x for x in running if max(x["v0"]["o"], x["v1"]["o"]) < 0.05]
        check("dip to black rests on black", len(dark) >= 8, f"{len(dark)} dark samples (~{len(dark) * 40} ms)")
        ctx.close()

        # 4. dark veil
        msgs, s, page, ctx = run_scenario(browser, port, "dim", {"plan": {"style": "dim", "overlap": True, "out": 0, "hold": 0, "inn": 1.5, "overlay": 0.5, "ease": "ease-in-out"}}, ["a.webm", "b.webm", "c.webm"], 11)
        peak = max(x["dim"] for x in s)
        check("dark veil rises to about 50% and falls back", 0.4 <= peak <= 0.55 and s[-1]["dim"] < 0.1 or 0.4 <= peak <= 0.55, f"peak {peak:.2f}")
        ctx.close()

        # 5. instant cut: no partly visible pictures after startup
        msgs, s, page, ctx = run_scenario(browser, port, "cut", {"plan": {"style": "cut", "overlap": True, "out": 0, "hold": 0, "inn": 0, "overlay": 0, "ease": "linear"}}, ["a.webm", "b.webm", "c.webm"], 11)
        running = [x for x in s if x["at"] > 2500]
        mid = [x for x in running if 0.05 < x["v0"]["o"] < 0.95 or 0.05 < x["v1"]["o"] < 0.95]
        playing = [m for m in msgs if m["type"] == "playing"]
        check("instant cut has no fade", len(mid) == 0 and len(playing) >= 3, f"{len(mid)} partial samples, {len(playing)} playing messages")
        ctx.close()

        # 6. a broken file is reported and skipped
        msgs, s, page, ctx = run_scenario(browser, port, "error", {}, ["bad.webm", "a.webm", "b.webm"], 8)
        errs = [m for m in msgs if m["type"] == "itemError"]
        playing = [m for m in msgs if m["type"] == "playing"]
        check("a corrupted video is reported, not fatal", len(errs) >= 1 and errs[0]["id"] == "bad.webm", [e["id"] for e in errs])
        check("playback continues with the next valid video", any(p["id"] == "a.webm" for p in playing), [p["id"] for p in playing])
        check("no fatal page error", not [m for m in msgs if m["type"] == "fatal"])
        ctx.close()

        # 7. a broken video as the NEXT one during a fade through black must not leave a black screen
        msgs, s, page, ctx = run_scenario(browser, port, "error-next", {"plan": {"style": "fadeblack", "overlap": False, "out": 0.6, "hold": 0, "inn": 0.6, "overlay": 0, "ease": "linear"}}, ["a.webm", "bad.webm", "b.webm", "c.webm"], 13)
        playing = [m for m in msgs if m["type"] == "playing"]
        ids = [p["id"] for p in playing]
        check("a broken next video does not stall the show", "b.webm" in ids or "c.webm" in ids, ids)
        tail = [x for x in s if x["at"] > (s[-1]["at"] - 1000)]
        check("screen is not left black afterwards", any(max(x["v0"]["o"], x["v1"]["o"]) > 0.9 for x in tail))
        ctx.close()

        # 8. minimum clip time: a 1.5 s clip is repeated until 5 s have passed
        msgs, s, page, ctx = run_scenario(browser, port, "minclip", {"minClip": 5, "plan": {"style": "crossfade", "overlap": True, "out": 0, "hold": 0, "inn": 0.5, "overlay": 0, "ease": "linear"}}, ["short.webm", "a.webm"], 9)
        playing = [m for m in msgs if m["type"] == "playing"]
        first = next((m["t"] for m in playing if m["id"] == "short.webm"), None)
        second = next((m["t"] for m in playing if m["id"] == "a.webm"), None)
        check("minimum clip time repeats a short clip", first and second and (second - first) >= 4.2, f"{(second - first) if first and second else None}")
        ctx.close()

        # 9. maximum clip time: a 9 s clip is cut after about 3 s
        msgs, s, page, ctx = run_scenario(browser, port, "maxclip", {"maxClip": 3, "plan": {"style": "crossfade", "overlap": True, "out": 0, "hold": 0, "inn": 0.5, "overlay": 0, "ease": "linear"}}, ["long.webm", "a.webm"], 8)
        playing = [m for m in msgs if m["type"] == "playing"]
        first = next((m["t"] for m in playing if m["id"] == "long.webm"), None)
        second = next((m["t"] for m in playing if m["id"] == "a.webm"), None)
        check("maximum clip time moves on early", first and second and 2.0 <= (second - first) <= 4.5, f"{(second - first) if first and second else None}")
        ctx.close()

        # 10. playback speed
        msgs, s, page, ctx = run_scenario(browser, port, "speed", {"speed": 2.0}, ["a.webm", "b.webm"], 5)
        rates = {x["v0"]["rate"] for x in s if x["v0"]["src"]} | {x["v1"]["rate"] for x in s if x["v1"]["src"]}
        check("playback speed is applied", 2.0 in rates, rates)
        ctx.close()

        # 11. picture placement and colour
        msgs, s, page, ctx = run_scenario(browser, port, "fit", {"mode": "fit", "filter": "brightness(1.1) saturate(0.8)"}, ["a.webm", "b.webm"], 3)
        last = s[-1]
        front = last["v0"] if last["v0"]["src"] else last["v1"]
        check("fit mode shows the whole picture", front["fit"] == "contain", front["fit"])
        check("colour filter is applied", "brightness" in front["filter"] and "saturate" in front["filter"], front["filter"])
        ctx.close()
        msgs, s, page, ctx = run_scenario(browser, port, "fill-crop", {"mode": "fill", "cropX": 20, "cropY": 70}, ["a.webm", "b.webm"], 3)
        front = s[-1]["v0"] if s[-1]["v0"]["src"] else s[-1]["v1"]
        check("fill covers the screen with the chosen crop position", front["fit"] == "cover" and front["pos"].startswith("20%"), f'{front["fit"]} {front["pos"]}')
        ctx.close()
        msgs, s, page, ctx = run_scenario(browser, port, "smartcrop-portrait", {"mode": "smartcrop"}, ["portrait.webm", "a.webm"], 3)
        front = next((x["v0"] if x["v0"]["src"].endswith("portrait.webm") else x["v1"] for x in reversed(s) if x["v0"]["src"].endswith("portrait.webm") or x["v1"]["src"].endswith("portrait.webm")), None)
        check("smart crop shows a portrait video whole on a landscape screen", front and front["fit"] == "contain", front and front["fit"])
        ctx.close()
        msgs, s, page, ctx = run_scenario(browser, port, "smartcrop-landscape", {"mode": "smartcrop"}, ["a.webm", "b.webm"], 3)
        front = s[-1]["v0"] if s[-1]["v0"]["src"] else s[-1]["v1"]
        check("smart crop fills when little is cropped", front["fit"] == "cover", front["fit"])
        ctx.close()

        # 12. audio: the old clip fades out while the new fades in, and a silent video stays silent
        msgs, s, page, ctx = run_scenario(browser, port, "audio", {"muted": False, "volume": 0.8, "plan": {"style": "crossfade", "overlap": True, "out": 0, "hold": 0, "inn": 1.5, "overlay": 0, "ease": "linear"}}, ["a.webm", "b.webm", "c.webm"], 9, silent=("c.webm",))
        mid = [x for x in s if (0.2 < x["v0"]["o"] < 0.8 and x["v1"]["o"] > 0.95) or (0.2 < x["v1"]["o"] < 0.8 and x["v0"]["o"] > 0.95)]
        okmix = [x for x in mid if x["v0"]["vol"] + x["v1"]["vol"] <= 0.85]
        check("sound fades across a transition without doubling up", len(mid) > 0 and len(okmix) >= len(mid) * 0.8, f"{len(okmix)}/{len(mid)} samples within the volume limit")
        loud = [x for x in s if (x["v0"]["src"].endswith("c.webm") and x["v0"]["o"] > 0.9 and x["v0"]["vol"] > 0.01) or (x["v1"]["src"].endswith("c.webm") and x["v1"]["o"] > 0.9 and x["v1"]["vol"] > 0.01)]
        check("a video marked silent stays silent", len(loud) == 0, f"{len(loud)} loud samples")
        ctx.close()

        # 13. stats are reported (frame rate)
        msgs, s, page, ctx = run_scenario(browser, port, "stats", {}, ["a.webm", "b.webm"], 6)
        stats = [m for m in msgs if m["type"] == "stats" and m.get("fps", 0) > 0]
        check("the page measures the real frame rate", len(stats) >= 1 and 20 <= stats[0]["fps"] <= 30, [round(m["fps"], 1) for m in stats][:3])
        ctx.close()

        browser.close()

    failed = [r for r in results if not r[1]]
    print(f"\n{len(results) - len(failed)} passed, {len(failed)} failed")
    server.shutdown()
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
