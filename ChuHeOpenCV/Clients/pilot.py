"""小车的主程序。每收到一张图，调用一次 Pilot.step()。"""

from math import pi
import numpy as np
from perception import Camera, UNKNOWN, FLOOR, KING, PAD, LABELS, axis, index
from planner import Planner

STOP = (0.0, 0.0, 0.0, 0.0)
IR_AXES = 1j * np.exp(-1j * np.deg2rad(45 * np.arange(8)))


class Pilot:
    def __init__(self, cell=0.25):
        self.cell, self.cam = cell, Camera(cell)
        self.pose = 0j
        self.heading = self.sweep = self.distance = 0.0
        self.opening = {}
        self.wheel_scale = 1.0
        self.previous = self.last_time = None
        self.localized = False
        self.kind = np.zeros(90, np.uint8)
        self.stage = "Explore"
        self.red = self.king = self.under = None
        self.ids, self.votes = {}, {}
        self.confirmed, self.recent = {}, {}
        self.visible, self.visited, self.pads = set(), set(), set()
        self.accepted = 0
        self.dark_used = False
        self.next_digit = self.expected = -1
        self.bearing = 0j
        self.trail, self.events = [], []
        self.nav = Planner(self)
        self.last_angle = None
        self.zeros = {}
        self.peak = 0.0
        self.command = STOP

    def advance(self):
        # 压到灯后，把刚读到的数字当成下一个要找的编号。
        self.expected = self.next_digit
        self.next_digit = -1
        self.red = None
        self.votes.clear()
        self.recent.clear()
        self.zeros.clear()

    def motion(self, m):
        ticks = np.asarray(m["enc"], dtype=float)
        if self.previous is None:
            change = np.zeros(4)
        else:
            change = ticks - self.previous
        self.previous = ticks

        # 四个轮子依次是左前、右前、左后、右后。
        a, b, c, d = change
        right = -a + b + c - d
        forward = a + b + c + d
        # 轮子半径 3 cm，每转 1024 个脉冲，四个轮子的结果取平均。
        scale = self.wheel_scale * 2 * pi * 0.03 / 4096
        # Pan is independent of chassis heading. Use differential wheel travel.
        yaw = self.heading + (a-b+c-d) * scale / .143 * 180 / pi
        if not self.pan_control:
            yaw = float(m["yaw_deg"])
        middle_angle = (self.heading + yaw) * 0.5
        delta = complex(right, forward) * axis(middle_angle) * scale
        self.heading = yaw
        if not self.localized:
            return
        self.pose += delta
        self.distance += abs(delta)
        if abs(self.pose - self.trail[-1]) > 0.02:
            self.trail.append(self.pose)
        j = index(self.pose, self.cell)
        last, self.under = self.under, None
        if j not in self.pads:
            return
        offset = (self.cam.nodes[j] - self.pose) / axis(yaw)
        if abs(offset) < 0.052 and j not in self.visited:
            self.visited.add(j)
            self.events.append(f"{j}=crossed")
        if abs(offset.real) < 0.093 and abs(offset.imag) < 0.110:
            self.under = j
            if j != last and self.stage == "Collect":
                self.dark_used = self.red != j
                if self.dark_used:
                    self.events.append(f"{j}=dark")
                    return
                end = self.next_digit == 0
                self.accepted += 1
                self.events.append(f"{j}=press")
                self.advance()
                if end:
                    self.stage = "Push"

    def vote(self, j, digit, own):
        key = (j, own)
        old, count = self.votes.get(key, (-1, 0))
        if old == digit:
            count += 1
        else:
            count = 1
        self.votes[key] = digit, count
        if count < 2:
            return
        if own and digit > 0 and self.ids.get(j) != digit:
            for k in list(self.ids):
                if self.ids[k] == digit:
                    if self.votes.get((k, True), (-1, 0))[1] >= count:
                        return
                    del self.ids[k]
            self.ids[j] = digit
            self.events.append(f"{j}=id{digit}")
        elif not own and self.next_digit != digit:
            self.next_digit = digit
            self.events.append(f"{j}=next{digit}")

    def recognize(self, m):
        ir = np.asarray(m["ir"])
        self.peak = float(ir.max())
        # 红外只给出大概方向，压灯前还要在图像里确认红光。
        direction = (ir @ IR_AXES) * axis(self.heading)
        self.bearing = direction / max(0.04, abs(direction))
        if self.stage == "Explore" and self.peak > 0.065:
            self.stage = "Collect"
        self.visible.clear()
        self.confirmed.clear()
        for j, kind, lit, digit in self.cam.observe(self.kind):
            self.visible.add(j)
            if self.kind[j] == UNKNOWN:
                self.events.append(f"{j}={LABELS[kind]}")
                self.kind[j] = kind
            if kind == KING:
                self.king = j
            if kind != PAD:
                continue
            self.pads.add(j)
            if lit and self.red != j and self.stage in ("Explore", "Collect"):
                if self.red is not None:
                    self.advance()
                self.red, self.stage = j, "Collect"
                # 看见闪光后再把上次的提示编号记到这个位置。
                if (
                    self.expected > 0
                    and j not in self.ids
                    and self.expected not in self.ids.values()
                ):
                    self.ids[j] = self.expected
                    self.events.append(f"{j}=inferred{self.expected}")
                self.votes.pop((j, True), None)
                self.events.append(f"{j}=red")
            if digit < 0:
                continue
            old, when = self.recent.get(j, (-1, -1))
            now = self.last_time or 0.0
            if old == digit and 0 < now - when <= .18:
                self.confirmed[j] = digit
            else:
                self.votes.pop((j, True), None)
                self.votes.pop((j, False), None)
            self.recent[j] = digit, now
            if self.stage == "Explore" or self.red == j:
                self.vote(j, digit, self.stage == "Explore" or not m.get("show_next", True))
            if (
                self.stage == "Collect"
                and self.red is None
                and self.peak < 0.055
                and self.accepted
            ):
                self.zeros[j] = self.zeros.get(j, 0) + 1 if digit == 0 else 0
                if self.zeros[j] >= 3:
                    self.stage = "Push"
                    self.events.append(f"{j}=end")
        if (
            self.stage == "Explore"
            and (self.kind.all() or self.nav.exhausted)
            and self.pads
            and self.pads <= self.visited
        ):
            self.stage = "Collect"

    def step(self, m, rgb):
        self.events = []
        self.command = STOP
        self.pan_control = m.get("pan_control", False)
        self.period = 1 / max(0.25, m.get("flash_hz", 2.5))
        t = m["time_s"]
        dt = t - self.last_time if self.last_time is not None else 0.0
        self.last_time = t
        self.motion(m)
        # 图片丢失时停车，并清掉还没确认的读数。
        if (
            rgb is None
            or rgb.ndim != 3
            or rgb.shape[2] != 3
            or not rgb.size
            or not self.cam.begin(m, rgb, self.pose, self.heading)
        ):
            self.votes.clear()
            self.recent.clear()
            self.confirmed.clear()
            self.zeros.clear()
            self.visible.clear()
            self.cam.marks.clear()
            self.nav.action = "no_image"
            return STOP
        if not self.localized:
            # 发车时先扫一圈，确认位置再走。
            if self.last_angle is not None:
                self.sweep += self.cam.yaw - self.last_angle
            self.last_angle = self.cam.yaw
            sector = round(self.cam.yaw / 45)
            if abs(self.cam.yaw - 45*sector) < 6 and sector%8 not in self.opening:
                self.opening[sector%8] = m.copy(),rgb.copy(),self.heading
            start = self.cam.localize()
            if self.sweep >= 357 and start is not None:
                self.localized = True
                self.pose = self.cam.nodes[start]
                self.trail.append(self.pose)
                self.kind[start] = FLOOR
                self.events.append(f"{start}=start")
                # Only static geometry is valid after the full launch sweep.
                for packet, image, heading in self.opening.values():
                    self.cam.begin(packet, image, self.pose, heading)
                    for j, kind, _, _ in self.cam.observe(self.kind):
                        if self.kind[j] == UNKNOWN:
                            self.kind[j] = kind
                            if kind == PAD:
                                self.pads.add(j)
                            if kind == KING:
                                self.king = j
                self.opening.clear()
                self.cam.begin(m, rgb, self.pose, self.heading)
                return STOP
            if self.sweep > 740:
                self.nav.action = "lost"
                return STOP
            velocity, turn = 0j, 214.0 if self.pan_control else 90.0
        else:
            self.recognize(m)
            velocity, turn = self.nav.move(min(0.1, max(0.0, dt)))
        # 棋盘上的速度转成车身的横移和前进速度。
        body = velocity / axis(self.heading)
        if self.pan_control:
            # 返回顺序是横移、前进、车身转速、云台转速。
            self.command = (body.real, body.imag, 0.0, turn)
        else:
            self.command = (body.real, body.imag, turn, 0.0)
        return self.command
