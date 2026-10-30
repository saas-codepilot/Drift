"""Measures how fast the camera really moves in every catalogue clip and classifies it Approved / Review / Rejected.
Reads the real files over HTTP (ffmpeg range seeks), computes dense optical flow (Farneback) between frames 0.25 s apart in
several windows spread over each clip, and takes the median flow (the camera's dominant movement) as % of the frame width per second.
It also counts hard cuts, and records codec, frame rate and size from ffprobe. It cannot see text/watermarks: that stays a visual review
(tools/review contact sheets). Output: Library/catalog.quality.json and docs/QUALITY_REPORT.md."""
import json, subprocess, sys, time, datetime, statistics
import numpy as np, cv2

UA = "MacAerialScreenSaver-motion/0.6 (https://github.com/saas-codepilot/MacAerialScreenSaver)"
CAT = "src/MacAerialScreenSaver/Library/catalog.json"
RES = "src/MacAerialScreenSaver/Library/catalog.resolved.json"
OUT = "src/MacAerialScreenSaver/Library/catalog.quality.json"
W, H, FPS, WIN_S, WINDOWS = 320, 180, 4, 3.0, 6
# Thresholds, % of frame width per second of median camera movement.
APPROVE_MAX, REJECT_MIN = float(sys.argv[1]) if len(sys.argv) > 1 else 3.0, float(sys.argv[2]) if len(sys.argv) > 2 else 7.0

def probe(url):
    r = subprocess.run(["ffprobe", "-v", "error", "-user_agent", UA, "-select_streams", "v:0", "-show_entries",
                        "stream=codec_name,avg_frame_rate,r_frame_rate,width,height", "-of", "json", url], capture_output=True, text=True, timeout=120)
    try:
        s = json.loads(r.stdout)["streams"][0]
        n, d = (s.get("avg_frame_rate") or s.get("r_frame_rate") or "0/1").split("/")
        fps = float(n) / float(d) if float(d) else 0
        return s.get("codec_name", ""), round(fps, 2)
    except Exception:
        return "", 0.0

def frames(url, t):
    for attempt in range(4):
        p = subprocess.run(["ffmpeg", "-v", "error", "-user_agent", UA, "-ss", f"{t:.2f}", "-t", f"{WIN_S}", "-i", url,
                            "-vf", f"fps={FPS},scale={W}:{H},format=gray", "-f", "rawvideo", "-"], capture_output=True, timeout=240)
        n = len(p.stdout) // (W * H)
        if n >= 4:
            return [np.frombuffer(p.stdout[i * W * H:(i + 1) * W * H], np.uint8).reshape(H, W) for i in range(n)]
        if b"429" in p.stderr:
            time.sleep(20 * (attempt + 1))
        else:
            break
    return []

def measure(url, start, end):
    speeds, cuts, used = [], 0, 0
    span = end - start
    for k in range(WINDOWS):
        t = start + span * (k + 0.5) / WINDOWS - WIN_S / 2
        fs = frames(url, max(0, t))
        time.sleep(1.2)
        if len(fs) < 4:
            continue
        used += 1
        mags = []
        for a, b in zip(fs, fs[1:]):
            if float(np.mean(cv2.absdiff(a, b))) > 45:
                cuts += 1
                continue
            f = cv2.calcOpticalFlowFarneback(a, b, None, 0.5, 3, 15, 3, 5, 1.2, 0)
            mags.append(float(np.median(np.hypot(f[..., 0], f[..., 1]))) * FPS / W * 100)
        if mags:
            speeds.append(statistics.median(mags))
    return speeds, cuts, used

def classify(it):
    reasons, status = [], "Approved"
    def worse(s):
        nonlocal status
        order = {"Approved": 0, "Review": 1, "Rejected": 2}
        if order[s] > order[status]:
            status = s
    if it["sampledWindows"] < 3:
        worse("Review"); reasons.append("could not sample enough of the file")
    else:
        sp = it["speedPctPerSec"]
        if sp >= REJECT_MIN: worse("Rejected"); reasons.append(f"camera/scene moves too fast ({sp:.1f}% of the frame width per second)")
        elif sp > APPROVE_MAX: worse("Review"); reasons.append(f"moderately fast movement ({sp:.1f}%/s)")
        if it["maxWindowSpeed"] >= REJECT_MIN * 1.6: worse("Review"); reasons.append(f"a section moves fast ({it['maxWindowSpeed']:.1f}%/s)")
        if it["cuts"] >= 2: worse("Rejected"); reasons.append(f"{it['cuts']} hard cuts in the sampled parts (not one continuous shot)")
        elif it["cuts"] == 1: worse("Review"); reasons.append("a cut was found in the sampled parts")
    d = it["playableSeconds"]
    if d < 12: worse("Rejected"); reasons.append(f"only {d:.0f} s long")
    elif d < 25: worse("Review"); reasons.append(f"short ({d:.0f} s)")
    ls = max(it["width"], it["height"])
    if ls < 1200: worse("Rejected"); reasons.append(f"low resolution ({it['width']}x{it['height']})")
    elif ls < 1900: worse("Review"); reasons.append(f"below 1080p ({it['width']}x{it['height']})")
    if 0 < it["fps"] < 23: worse("Review"); reasons.append(f"low frame rate ({it['fps']} fps)")
    return status, "; ".join(reasons) if reasons else "slow, steady, long enough, 1080p or better"

cat = json.load(open(CAT, encoding="utf-8"))["items"]
res = json.load(open(RES, encoding="utf-8"))["items"]
out = {}
for c in cat:
    r = res.get(c["id"])
    if not r:
        continue
    ts, te = float(c.get("startTrimSeconds") or 0), float(c.get("endTrimSeconds") or 0)
    dur = float(r["durationSeconds"])
    start, end = ts + 2, max(ts + 4, dur - te - 2)
    codec, fps = probe(r["downloadUrl"])
    speeds, cuts, used = measure(r["downloadUrl"], start, end)
    it = {"title": c["title"], "category": c["category"], "codec": codec, "fps": fps, "width": r["width"], "height": r["height"],
          "durationSeconds": dur, "playableSeconds": max(0.0, dur - ts - te), "sampledWindows": used, "cuts": cuts,
          "speedPctPerSec": round(statistics.median(speeds), 2) if speeds else -1,
          "maxWindowSpeed": round(max(speeds), 2) if speeds else -1}
    it["status"], it["reason"] = classify(it)
    out[c["id"]] = it
    print(f"::notice title=MOTION {c['id'][:40]}::{it['status']} speed={it['speedPctPerSec']} max={it['maxWindowSpeed']} cuts={cuts} {codec} {fps}fps | {it['reason']}", flush=True)

result = {"generatedUtc": datetime.datetime.utcnow().strftime("%Y-%m-%dT%H:%M:%SZ"),
          "method": f"Farneback optical flow, {WINDOWS} windows x {WIN_S}s at {FPS} fps, {W}x{H} grey; Approved <= {APPROVE_MAX}%/s, Rejected >= {REJECT_MIN}%/s of frame width per second",
          "items": out}
json.dump(result, open(OUT, "w", encoding="utf-8"), indent=1)
counts = {s: sum(1 for v in out.values() if v["status"] == s) for s in ("Approved", "Review", "Rejected")}
lines = ["# Catalogue quality report", "", "Generated by `tools/motion/motion.py` in CI from the real files. " + result["method"] + ".",
         "It measures camera/scene movement, cuts, length, resolution and frame rate. It cannot detect text or watermarks; those are checked by eye on the contact sheets (`tools/review`).", "",
         f"**Approved {counts['Approved']}, Review {counts['Review']}, Rejected {counts['Rejected']}**", "",
         "| Status | Clip | Category | Speed %/s | Cuts | Codec | fps | Size | Length | Why |", "|---|---|---|---|---|---|---|---|---|---|"]
for k, v in sorted(out.items(), key=lambda kv: (["Approved", "Review", "Rejected"].index(kv[1]["status"]), kv[1]["category"], kv[1]["title"])):
    lines.append(f"| {v['status']} | {v['title']} | {v['category']} | {v['speedPctPerSec']} | {v['cuts']} | {v['codec']} | {v['fps']} | {v['width']}x{v['height']} | {v['durationSeconds']:.0f} s | {v['reason']} |")
open("docs/QUALITY_REPORT.md", "w", encoding="utf-8").write("\n".join(lines) + "\n")
print(f"::notice title=MOTION SUMMARY::{counts}")
