"""Cuts 5 real frames per catalogue clip (ffmpeg range seeks into the ORIGINAL file, inside the clip's playable span) and lays them out
5 clips per sheet, so a person can judge composition, light, text/watermarks and cuts by eye. Output: tools/review/catalogue-frames/sheet-XX.jpg"""
import json, os, subprocess, time, io
from PIL import Image, ImageDraw, ImageFont

UA = "MacAerialScreenSaver-frames/0.7 (https://github.com/saas-codepilot/MacAerialScreenSaver)"
CAT = "src/MacAerialScreenSaver/Library/catalog.json"
RES = "src/MacAerialScreenSaver/Library/catalog.resolved.json"
QUA = "src/MacAerialScreenSaver/Library/catalog.quality.json"
OUT = "tools/review/catalogue-frames"
os.makedirs(OUT, exist_ok=True)
FW, FH, N, ROWS = 384, 216, 5, 5

cat = json.load(open(CAT, encoding="utf-8"))["items"]
res = json.load(open(RES, encoding="utf-8"))["items"]
qua = json.load(open(QUA, encoding="utf-8"))["items"] if os.path.exists(QUA) else {}
try:
    font = ImageFont.truetype("arial.ttf", 14)
except Exception:
    font = ImageFont.load_default()

def frame(url, t):
    for attempt in range(4):
        p = subprocess.run(["ffmpeg", "-v", "error", "-user_agent", UA, "-ss", f"{t:.2f}", "-i", url, "-frames:v", "1",
                            "-vf", f"scale={FW}:{FH}", "-f", "image2pipe", "-vcodec", "mjpeg", "-q:v", "4", "-"], capture_output=True, timeout=240)
        if len(p.stdout) > 1000:
            return Image.open(io.BytesIO(p.stdout)).convert("RGB")
        if b"429" in p.stderr:
            time.sleep(20 * (attempt + 1))
        else:
            break
    return None

sheet, sheetno, row, failed = None, 0, 0, 0
def new_sheet():
    global sheet, row
    sheet = Image.new("RGB", (FW * N + 6 * (N + 1), ROWS * (FH + 26) + 6), (20, 20, 20)); row = 0
def save_sheet():
    global sheet, sheetno
    if sheet is not None:
        sheetno += 1
        sheet.save(f"{OUT}/sheet-{sheetno:02d}.jpg", quality=80)
        sheet = None

for n, c in enumerate(cat, 1):
    r = res.get(c["id"])
    if not r:
        continue
    if sheet is None:
        new_sheet()
    ts, te = float(c.get("startTrimSeconds") or 0), float(c.get("endTrimSeconds") or 0)
    dur = float(r["durationSeconds"])
    end = max(ts + 2, dur - te - 0.5)
    span = end - ts
    q = qua.get(c["id"], {})
    label = f"{n:02d} | {c['id'][:34]} | {r['width']}x{r['height']} | {dur:.0f}s | {q.get('status','?')} {q.get('speedPctPerSec','?')}%/s cuts {q.get('cuts','?')} | trim {ts:g}/{te:g}"
    y = 6 + row * (FH + 26)
    ImageDraw.Draw(sheet).text((6, y), label, fill=(255, 255, 255), font=font)
    for f in range(N):
        t = ts + 0.5 + (span - 1) * f / (N - 1)
        im = frame(r["downloadUrl"], t)
        time.sleep(0.8)
        x = 6 + f * (FW + 6)
        if im is None:
            failed += 1
            ImageDraw.Draw(sheet).rectangle([x, y + 20, x + FW, y + 20 + FH], fill=(70, 70, 70))
            ImageDraw.Draw(sheet).text((x + 8, y + 30), "no frame", fill=(255, 255, 255), font=font)
        else:
            sheet.paste(im, (x, y + 20))
    row += 1
    if row >= ROWS:
        save_sheet()
save_sheet()
print(f"::notice title=FRAMES::{sheetno} sheets, {failed} frames failed")
