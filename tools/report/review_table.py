"""Builds docs/CATALOGUE_REVIEW.md: every catalogue clip with its final verdict (visual review on top of the CI measurements)."""
import json
base = "src/MacAerialScreenSaver/Library/"
cat = {c["id"]: c for c in json.load(open(base + "catalog.json", encoding="utf-8"))["items"]}
m = json.load(open(base + "catalog.quality.json", encoding="utf-8"))["items"]
cur = json.load(open(base + "catalog.curation.json", encoding="utf-8"))
order = ["Approved", "Review", "Rejected"]
rows = sorted(cur["items"].items(), key=lambda kv: (order.index(kv[1]["status"]), cat[kv[0]]["category"], cat[kv[0]]["title"]))
counts = {s: sum(1 for _, v in rows if v["status"] == s) for s in order}
out = ["# Catalogue review against the reference video", "",
       "Reference: Dubai sunrise, 4K, a slow continuous push-in, hazy pastel light (see `REFERENCE_VIDEO_REPORT.txt` supplied by the owner; the reference video itself was not available to this project).", "",
       "**How the verdicts were made.** Each clip's verdict combines (1) the CI measurements of camera speed, cuts, codec and frame rate (`catalog.quality.json`) and (2) a visual look at real frames from the file (contact sheets in `tools/review/out`, thumbnails in `Library/thumbs`). Movement numbers did not decide alone: they were used as evidence, and a clip was not rejected for slightly higher movement if it looked calm and beautiful.",
       "**Limits of the visual check.** On the contact sheets the first four frames of most clips were the same picture (the seek landed on one keyframe), so what was really seen is each clip's first frame and its end frame (where title cards and credits appear), and for a few clips five different frames. Nobody watched the clips end to end. Speed is not compared numerically with the reference: its report states that its 30-second sample interval is not comparable.", "",
       f"**Approved {counts['Approved']}, Review {counts['Review']}, Rejected {counts['Rejected']}** (total {len(rows)}). Rejected clips are hidden in the app unless you tick 'Show clips not recommended'. Nothing was slowed down or edited.", "",
       "| # | Verdict | Clip | Category | Camera speed %/s | Cuts | Codec | fps | Size | Length | Reason |", "|---|---|---|---|---|---|---|---|---|---|---|"]
for i, (k, v) in enumerate(rows, 1):
    q = m[k]
    fps = q["fps"] if 0 < q["fps"] < 241 else "?"
    out.append(f"| {i} | {v['status']} | {cat[k]['title']} | {cat[k]['category']} | {q['speedPctPerSec']} | {q['cuts']} | {q['codec'] or '?'} | {fps} | {q['width']}x{q['height']} | {q['durationSeconds']:.0f} s | {v['reason']} |")
open("docs/CATALOGUE_REVIEW.md", "w", encoding="utf-8").write("\n".join(out) + "\n")
print(counts)
