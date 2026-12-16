"""F4 批测用。每收到一帧图就算一次控制量，发回 Unity。"""

import os
import sys
import cv2
import numpy as np
from chuhe import Car
from pilot import Pilot


def main(port):
    cv2.setNumThreads(1)
    with Car(port, timeout=10) as car:
        car.sock.settimeout(None)
        pilot = None
        while True:
            m, raw = car.recv()
            frame = m["frame"]
            # 每局都从第 1 帧开始，上一局记住的地图要清空。
            if frame == 1:
                pilot = Pilot(m["cell_m"])
                pilot.wheel_scale=float(os.getenv("CHUHE_WHEEL_SCALE","1"))
            image = np.frombuffer(raw, np.uint8).reshape(m["height"], m["width"], 3)
            cmd = pilot.step(m, image)
            if len(cmd) != 4 or not np.isfinite(cmd).all():
                raise ValueError("invalid pilot command")
            parts = [str(frame)]
            for value in cmd:
                parts.append(format(float(value), ".10g"))
            reply = " ".join(parts) + "\n"
            car.sock.sendall(reply.encode("ascii"))


if __name__ == "__main__":
    try:
        main(int(sys.argv[1]))
    except (EOFError, BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
        pass
