"""Run after pressing R then 3 in ChuHe. ESC or Ctrl+C to brake."""

import argparse
import os
import json
import csv
from datetime import datetime
from pathlib import Path
import time
import socket
import subprocess

import cv2
import numpy as np
from chuhe import Car
from pilot import Pilot


def connect(port, wait):
    until = time.monotonic() + wait
    while True:
        try:
            return Car(port, timeout=8)
        except ConnectionRefusedError:
            if time.monotonic() >= until:
                raise
            time.sleep(0.35)


def integrated_packet(p, frame, command, confirmed_only=False):
    # 传给 Unity 的编号要是整数。还没看到的目标用 -1。
    def node(j):
        if j is None:
            return -1
        return int(j)

    read_node = -1
    digit = -1
    pulse = False
    for x, y, kind, on, num, j in p.cam.marks:
        if num >= 0 and (p.red is None or p.red == j):
            if not confirmed_only or p.confirmed.get(j) == num:
                read_node = j
                digit = num
        if on and j == p.red:
            pulse = True

    # Unity 接收的路线是按 x1, z1, x2, z2 这个顺序排的。
    route = []
    for point in p.nav.path:
        route.append(point.real)
        route.append(point.imag)
    msg = dict(
        frame=frame,
        drive=list(command),
        localized=p.localized,
        x=p.pose.real,
        z=p.pose.imag,
        yaw=p.heading,
        camera=p.cam.yaw,
        stage=p.stage,
        action=p.nav.action,
        goal=node(p.nav.goal),
        distance=p.distance,
        accepted=p.accepted,
        red=node(p.red),
        nextDigit=p.next_digit,
        expected=p.expected,
        readNode=read_node,
        digit=digit,
        pulse=pulse,
        cells=p.kind.tolist(),
        ids=[p.ids.get(j, 0) for j in range(90)],
        visited=sorted(p.visited),
        route=route,
    )
    return (json.dumps(msg, separators=(",", ":"), allow_nan=False, default=int) + "\n").encode(
        "ascii"
    )


def run(args):
    cv2.setNumThreads(1)
    view = None
    if not args.headless or args.snapshots:
        from dashboard import Dashboard

        view = Dashboard()
    with connect(args.port, args.wait) as car:
        folder = Path(args.logs) / datetime.now().strftime("%Y%m%d_%H%M%S_%f")
        folder.mkdir(parents=True, exist_ok=True)
        print("Logs", folder.resolve(), flush=True)
        with (folder / "navigation.csv").open("w", encoding="utf-8-sig", newline="") as f:
            return drive(args, car, f, folder, view)


def drive(args, car, f, folder, view):
    if args.integrated:
        # Unity 暂停时可能很久没有新画面，这里一直等它恢复。
        car.sock.settimeout(None)
    log = csv.writer(f)
    log.writerow(
        "time_s,frame,stage,action,x_m,z_m,camera_deg,known,pads,visited,presses,red_node,next_id,goal,distance_m,right,forward,yaw,pan,ir,events,path_xz".split(
            ","
        )
    )
    pilot = None
    time0 = change = last_view = None
    states = set()
    state = None
    anchor = 0j
    while True:
        m, raw = car.recv()
        t = m["time_s"]
        rgb = np.frombuffer(raw, np.uint8).reshape(m["height"], m["width"], 3)
        if pilot is None:
            if not args.observe and not m.get("remote_active", True):
                print("Select external control first. Press R, then 3.")
                return 2
            if any(abs(v) > 5 for v in m["enc"]):
                print("Start from rest at a launch mark. Press R, then 3.")
                return 2
            pilot = Pilot(m.get("cell_m", args.cell))
            if args.integrated:
                pilot.wheel_scale = float(os.getenv("CHUHE_WHEEL_SCALE", "1"))
            first_frame = m["frame"]
            time0 = change = t
            if not m.get("pan_control"):
                print("Legacy mode uses chassis yaw. Prefer the pan-enabled build.", flush=True)
        elif (not args.observe and not m.get("remote_active", True)) or t < pilot.last_time:
            print(
                "External control ended.",
                pilot.stage,
                "Estimated presses",
                pilot.accepted,
                flush=True,
            )
            return 0 if pilot.stage == "Exit" else 2
        # m 是传感器数据，rgb 是对应这一帧的车载画面。
        cmd = pilot.step(m, rgb)
        if not args.observe:
            if args.integrated:
                car.sock.sendall(integrated_packet(pilot, m["frame"], cmd, confirmed_only=True))
            elif pilot.pan_control:
                car.drive_pan(cmd[0], cmd[1], cmd[3], cmd[2])
            else:
                car.drive(*cmd[:3])
        n = pilot.nav
        pose = pilot.pose
        fields = [
            t,
            m["frame"],
            pilot.stage,
            n.action,
            round(pose.real, 5),
            round(pose.imag, 5),
            round(pilot.cam.yaw, 2),
            np.count_nonzero(pilot.kind),
            len(pilot.pads),
            len(pilot.visited),
            pilot.accepted,
            pilot.red,
            pilot.next_digit,
            n.goal,
            round(pilot.distance, 4),
        ]
        log.writerow(
            fields
            + [round(float(v), 4) for v in cmd]
            + [
                " ".join(map(str, m["ir"])),
                " ".join(pilot.events),
                " ".join(f"{p.real:.3f}/{p.imag:.3f}" for p in n.path),
            ]
        )
        current = (pilot.stage, n.action, n.goal, pilot.accepted)
        if abs(pose - anchor) > 0.08:
            anchor, change = pose, t
        if current != state or pilot.events:
            if current != state:
                change = t
            state = current
            print(*fields[:14], *pilot.events, flush=True)
            f.flush()
        key = (
            "red"
            if pilot.red is not None and pilot.next_digit > 0
            else "last"
            if pilot.next_digit == 0
            else pilot.stage
        )
        save = args.snapshots and pilot.localized and key not in states and t - time0 > 6
        now = time.monotonic()
        if save or (not args.headless and (last_view is None or now - last_view > 0.065)):
            img = view.draw(pilot, m, rgb)
            if save:
                states.add(key)
                cv2.imencode(".png", img)[1].tofile(str(folder / (key + ".png")))
                cv2.imencode(".png", cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR))[1].tofile(
                    str(folder / (key + "_rgb.png"))
                )
                packet = dict(
                    sensors=m,
                    estimate=[pose.real, pose.imag, pilot.heading],
                    stage=pilot.stage,
                    observations=pilot.cam.marks,
                )
                (folder / (key + ".json")).write_text(
                    json.dumps(packet, indent=2, default=int), encoding="utf-8"
                )
            if not args.headless:
                cv2.imshow("ChuHe | OpenCV", img)
                last_view = now
        if not args.headless:
            if (
                cv2.waitKey(1) & 255 in (27, ord("q"))
                or cv2.getWindowProperty("ChuHe | OpenCV", cv2.WND_PROP_VISIBLE) < 1
            ):
                return 0
        if args.frames and m["frame"] - first_frame + 1 >= args.frames:
            return 0
        if (
            not pilot.pan_control
            and pilot.stage == "Exit"
            and abs(pose.imag) >= 4.5 * pilot.cell + 0.317
        ):
            print("Estimated exit on legacy build. Check simulator result.")
            return 0
        if not args.observe and (
            t - change > 20
            or n.action == "lost"
            or (n.pushing and abs(pose.imag) > 4.5 * pilot.cell + 0.42)
        ):
            print("Stopped. Check camera, grid spacing and launch pose.", flush=True)
            return 3


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--launch", action="store_true", help="start the bundled Unity player in mode 3"
    )
    parser.add_argument("--port", default=9321, type=int)
    parser.add_argument(
        "--cell", default=0.25, type=float, help="legacy board grid spacing in metres"
    )
    parser.add_argument("--wait", default=0, type=float, help="connection retry window, seconds")
    parser.add_argument("--logs", default=str(Path(__file__).resolve().parent / "Runs"))
    parser.add_argument("--headless", action="store_true")
    parser.add_argument(
        "--integrated",
        action="store_true",
        help="return estimates to the Unity competition panel",
    )
    parser.add_argument("--snapshots", action="store_true")
    parser.add_argument("--observe", action="store_true", help="receive without driving")
    parser.add_argument("--frames", type=int, default=0)
    args = parser.parse_args()
    if args.integrated:
        if args.observe or args.launch:
            parser.error("integrated mode is launched by the simulator")
        args.headless = True
    try:
        if args.launch:
            # 单独找一个空闲端口，避免和已经打开的仿真程序冲突。
            app = Path(__file__).resolve().parents[1] / "Build" / "ChuHe.exe"
            with socket.socket() as port:
                port.bind(("127.0.0.1", 0))
                args.port = port.getsockname()[1]
            print("Unity port", args.port, flush=True)
            subprocess.Popen(
                [str(app), "-externalPilot", "-pilotPort", str(args.port)], cwd=app.parent
            )
            args.wait = max(args.wait, 30)
        return run(args)
    except KeyboardInterrupt:
        return 0
    except (EOFError, socket.timeout, OSError, ValueError) as error:
        if args.integrated:
            if isinstance(
                error, (EOFError, ConnectionResetError, ConnectionAbortedError, BrokenPipeError)
            ):
                return 0
            raise
        print("Connection or data error:", error, "Check Unity, port, and R then 3.")
        return 1
    finally:
        if not args.headless:
            cv2.destroyAllWindows()


if __name__ == "__main__":
    raise SystemExit(main())
