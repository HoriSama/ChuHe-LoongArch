"""Run with --drive only in the single-beacon calibration scene (F1, 单灯标定场景, 3)."""

import argparse
import json
from pathlib import Path
import cv2
import numpy as np
from chuhe import Car


class Pilot:
    """单灯标定的小例子。完整比赛用的是 pilot.py。"""

    def __init__(self):
        self.seen = False
        self.peak = 0.0
        self.done = False
        self.last_error = 0.0

    def update(self, m, rgb):
        r, g, b = cv2.split(rgb)
        mask = ((r > 160) & (cv2.subtract(r, g) > 80) & (cv2.subtract(r, b) > 75)).astype(
            "uint8"
        ) * 255
        count, _, sizes, centers = cv2.connectedComponentsWithStats(mask)
        w = m["width"]
        # 第 0 个区域是背景，从第 1 个开始找面积最大的红色区域。
        idx = 0
        if count > 1:
            idx = 1 + sizes[1:, -1].argmax()
        found = idx and sizes[idx, -1] > 0.0015 * mask.size
        # 忽略小的红点，灯熄灭时先记着上一次的方向。
        if found:
            self.last_error = float((centers[idx, 0] - (w - 1) / 2) * 2 / w)
            self.seen = True
        ir = m["ir"]
        self.peak = max(self.peak, ir[0])
        if self.peak > 0.25 and max(ir) < 0.07:
            self.done = True
        if self.done or min(m["tof_m"][0], m["tof_m"][1], m["tof_m"][7]) < 0.055:
            return mask, (0.0, 0.0, 0.0)
        if not self.seen or max(ir[0], ir[1], ir[7]) < 0.04:
            return mask, (0.0, 0.0, 0.0)
        # 灯在画面右边时向右修正。
        side = np.clip(0.19 * self.last_error + 0.035 * (ir[1] - ir[7]), -0.095, 0.095)
        return mask, (side, 0.13 if abs(self.last_error) < 0.3 else 0.03, 0.0)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=9321)
    ap.add_argument("--drive", action="store_true")
    ap.add_argument("--headless", action="store_true")
    ap.add_argument("--frames", type=int, default=0, help="0 means until ESC or Ctrl+C")
    ap.add_argument("--save", type=Path, help="save numbered RGB PNG and JSON pairs")
    args = ap.parse_args()
    if args.save:
        args.save.mkdir(exist_ok=True, parents=True)
    pilot = Pilot()
    with Car(args.port) as car:
        n = 0
        while not args.frames or n < args.frames:
            m, raw = car.recv()
            rgb = np.frombuffer(raw, np.uint8).reshape(m["height"], m["width"], 3)
            mask, cmd = pilot.update(m, rgb)
            if args.drive:
                car.drive(*cmd)
            if args.save:
                name = args.save / f"{m['frame']:07d}"
                data = cv2.imencode(".png", cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR))[1]
                name.with_suffix(".png").write_bytes(data.tobytes())
                name.with_suffix(".json").write_text(
                    json.dumps(m, ensure_ascii=False, indent=2), encoding="utf-8"
                )
            if n % 10 == 0:
                print(
                    f"frame={m['frame']}  t={m['time_s']:.2f}  IR={max(m['ir']):.3f}  front={m['tof_m'][0]:.3f}  enc={m['enc']}",
                    flush=True,
                )
            n += 1
            if not args.headless:
                cv2.imshow("ChuHe RGB", cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR))
                cv2.imshow("Red", mask)
                if cv2.waitKey(1) & 255 == 27:
                    break
            if args.drive and pilot.done:
                print("Beacon no longer detected. Stopped.")
                break
    if not args.headless:
        cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
