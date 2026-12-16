"""离线回放录下来的图片和传感器数据。"""

import argparse
from pathlib import Path
import json
import cv2
import numpy as np

ap = argparse.ArgumentParser()
ap.add_argument(
    "folder",
    nargs="?",
    type=Path,
    default=Path(__file__).resolve().parents[1] / "Samples" / "Run01",
)
ap.add_argument("--check", action="store_true", help="validate without displaying a window")
args = ap.parse_args()
last_time, last_seq = -1.0, -1
count = 0
max_ir = []
for file in sorted(args.folder.glob("*.json")):
    img = None
    for ext in (".png", ".ppm"):
        candidate = file.with_suffix(ext)
        if candidate.is_file():
            img = candidate
            break
    if not img:
        raise FileNotFoundError(file.stem + ": missing image")
    m = json.loads(file.read_text(encoding="utf-8"))
    bgr = cv2.imdecode(np.frombuffer(img.read_bytes(), np.uint8), cv2.IMREAD_COLOR)
    assert bgr.shape == (m["height"], m["width"], 3)
    assert len(m["enc"]) == 4 and len(m["ir"]) == len(m["tof_m"]) == 8
    assert all(0 <= x <= 1 for x in m["ir"]) and all(0 <= x <= 1.5 for x in m["tof_m"])
    if m["time_s"] < last_time or m["frame"] <= last_seq:
        print("Time reset or rewind at", file.name)
    delay = min(500, max(1, int((m["time_s"] - last_time) * 1000))) if last_time >= 0 else 1
    last_time, last_seq = m["time_s"], m["frame"]
    max_ir.append(max(m["ir"]))
    count += 1
    if not args.check:
        cv2.putText(
            bgr,
            f"T {last_time:.2f}   IR {m['ir'][0]:.3f}   ToF {m['tof_m'][0]:.3f} m",
            (10, 24),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.53,
            (40, 255, 180),
            1,
            cv2.LINE_AA,
        )
        cv2.imshow("Replay", bgr)
        if cv2.waitKey(delay) & 255 == 27:
            break
if not count:
    raise SystemExit("No metadata files found")
print(
    f"{count} pairs, last frame {last_seq}, last time {last_time}, max IR first/peak/last {max_ir[0]}/{max(max_ir)}/{max_ir[-1]}"
)
