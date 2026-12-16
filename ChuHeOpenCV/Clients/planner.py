"""根据小车自己看到的地图找路。

plan 选目标，search 算到各个点的距离，route 把路径拐角处理一下。
最后由 move 根据当前位置给出速度和转向。
"""

import heapq
import os
from collections import deque
from math import atan2, degrees, sqrt
from functools import lru_cache
import numpy as np
from perception import UNKNOWN, FLOOR, WHITE, KING, PAD, index


def wrap(angle):
    return (angle + 180) % 360 - 180


def angle(v):
    return degrees(atan2(v.real, v.imag))


def unit(v):
    return v / max(abs(v), 1e-8)


@lru_cache(maxsize=180)
def adjacent(j, diagonal=False):
    return tuple(_neighbours(j, diagonal))


def _neighbours(j, diagonal):
    directions = [(0, 1), (1, 0), (0, -1), (-1, 0)]
    if diagonal:
        directions.extend([(1, 1), (1, -1), (-1, -1), (-1, 1)])
    for dx, dz in directions:
        x, z = j % 9 + dx, j // 9 + dz
        if 0 <= x < 9 and 0 <= z < 10:
            yield z * 9 + x


# 单位是米。小车斜着走时车身朝向不变，云台单独转动。
HALF_WIDTH, HALF_LENGTH, RADIUS = 0.084, 0.099, 0.100
CORNERS = tuple(
    complex(x, z) for x in (-HALF_WIDTH, HALF_WIDTH) for z in (-HALF_LENGTH, HALF_LENGTH)
)


def fits_slot(centres, half_width=HALF_WIDTH, half_length=HALF_LENGTH, margin=0.0):
    """两颗棋子之间净空不超过 5 厘米时禁止通过。"""
    gap = abs(centres) - 2 * RADIUS
    n = unit(centres)
    return gap > 0.050000001 and gap >= 2 * (
        abs(n.real) * half_width + abs(n.imag) * half_length + margin
    )


def sweep_gap(a, b, point):
    """算车从 a 走到 b 的过程中，车身离棋子中心最近有多远。"""
    v, w = b - a, point - a
    x, z = abs(v.real), abs(v.imag)
    if (
        abs(2 * w.real - v.real) <= 2 * HALF_WIDTH + x
        and abs(2 * w.imag - v.imag) <= 2 * HALF_LENGTH + z
        and abs(w.real * v.imag - w.imag * v.real) <= HALF_WIDTH * z + HALF_LENGTH * x
    ):
        return 0.0

    def end_gap(q):
        return abs(
            complex(max(0.0, abs(q.real) - HALF_WIDTH), max(0.0, abs(q.imag) - HALF_LENGTH))
        )

    best = min(end_gap(w), end_gap(w - v))
    if abs(v) < 1e-9:
        return best
    for corner in CORNERS:
        q = w + corner
        t = (q / v).real
        if 0 < t < 1:
            best = min(best, abs(q - v * t))
    return best


class Planner:
    def __init__(self, pilot):
        self.p = pilot
        self.nodes = pilot.cam.nodes
        self.path = []
        self.action = "locate"
        self.goal = self.inspect = self.after = None
        self.checked = set()
        self.corner_tried = set()
        self.policy = os.environ.get("CHUHE_NAV", "v36")
        self.pushing = self.exhausted = False
        self.peek = None
        self.stamp = None
        self.allow_return = False
        self.retry, self.elapsed = {}, 0.0
        self.wait = self.dwell = 0.0

    def avoid_pad(self, j):
        p = self.p
        return p.kind[j] == PAD and (
            p.stage == "Collect" or (p.stage == "Explore" and not self.allow_return and j in p.visited)
        )

    def clear(self, a, b, start, end, margin=0.239, via=None):
        # 先按距离筛一遍，只对附近的棋子仔细算车身会不会碰到。
        # 还没看清的格点也可能有棋子。
        k = self.p.kind
        v = b - a
        offsets = self.nodes - a
        t = np.clip((offsets * v.conjugate()).real / max(1e-12, abs(v) ** 2), 0, 1)
        gaps = abs(offsets - t * v)
        if self.p.stage in ("Explore", "Collect"):
            hits = (k == PAD) & (gaps < 0.155)
            if any(j != start and j != end and j != via and self.avoid_pad(j) for j in np.flatnonzero(hits)):
                return False
        solid = (k != FLOOR) & (k != PAD)
        buffer = min(
            0.012 if margin >= 0.235 else 0.007,
            max(0.0, self.p.cell - HALF_LENGTH - RADIUS - 0.0005),
        )
        limit = RADIUS + buffer
        near = solid & (gaps < limit + 0.130)
        if not near.any():
            return True
        if not getattr(self.p, "pan_control", True):
            # 旧版相机跟着车身一起转，按车身外接圆留空间。
            return not np.any(solid & (gaps < min(margin, self.p.cell - 0.0001)))
        if np.any(near & (gaps < limit + HALF_WIDTH)):
            return False
        return all(sweep_gap(a, b, self.nodes[j]) >= limit for j in np.flatnonzero(near))

    def search(self, start):
        # Dijkstra 最短路。cost 记路程，prev 记这个点是从哪里来的。
        cost, prev = {start: 0.0}, {start: None}
        heap = [(0.0, start)]
        while heap:
            d, j = heapq.heappop(heap)
            if d > cost[j] or (j != start and self.avoid_pad(j)):
                continue
            for k in adjacent(j, True):
                if self.p.kind[k] not in (FLOOR, PAD):
                    continue
                length = abs(self.nodes[k] - self.nodes[j])
                if d + length >= cost.get(k, 1e6):
                    continue
                if length > self.p.cell * 1.1:
                    left, right = j // 9 * 9 + k % 9, k // 9 * 9 + j % 9
                    solid = [m for m in (left, right) if self.p.kind[m] not in (FLOOR, PAD)]
                    if solid and not fits_slot(self.nodes[left] - self.nodes[right]):
                        # 斜走时左右两边都要给车身留够位置。
                        continue
                    if self.p.cell / sqrt(2) < 0.155 and (
                        self.avoid_pad(left) or self.avoid_pad(right)
                    ):
                        continue
                cost[k], prev[k] = d + length, j
                heapq.heappush(heap, (cost[k], k))
        self.prev = prev
        return cost

    def route(self, start, end, action, after=None):
        self.action, self.goal, self.after = action, end, after
        self.peek = None
        chain, j = [], end
        while j != start:
            chain.append(j)
            j = self.prev[j]
        # 从最远的点试起，能安全直达就跳过中间的点。
        bends = [self.p.pose]
        source = start
        while chain:
            for idx, j in enumerate(chain):
                if idx == len(chain) - 1 or self.clear(
                    bends[-1], self.nodes[j], source, j, 0.239
                ):
                    break
            bends.append(self.nodes[j])
            source, chain = j, chain[:idx]
        for left, mid, right in zip(bends, bends[1:], bends[2:]):
            a = mid + unit(left - mid) * 0.072
            b = mid + unit(right - mid) * 0.072
            # 用二次贝塞尔曲线把直角变成圆滑的弯，再逐段检查。
            curve = [
                (1 - t) ** 2 * a + 2 * t * (1 - t) * mid + t * t * b
                for t in (0, 0.25, 0.5, 0.75, 1)
            ]
            safe = all(self.clear(x, y, start, end, 0.235) for x, y in zip(curve, curve[1:]))
            if safe:
                self.path.extend(curve)
            else:
                self.path.append(mid)
        self.path.append(self.nodes[end])

    def look(self, j, inspect=False):
        self.goal = j
        self.inspect = inspect
        self.dwell = self.wait = 0.0
        self.action = "check" if inspect else "scan"

    def predicted(self):
        p = self.p
        if p.red is not None:
            return p.red
        if p.expected <= 0:
            return None
        for j, digit in p.ids.items():
            if digit == p.expected:
                return j
        unknown = p.pads - self.checked - p.ids.keys()
        return next(iter(unknown)) if len(unknown) == 1 else None

    def open_approach(self, start, cost):
        """从预计灯位反向估算探路距离。搜索路线仍只走确认的空地。"""
        p, lamp = self.p, self.predicted()
        if lamp is None or lamp in self.checked or lamp not in p.pads:
            return False
        if any(k in cost and p.kind[k] == FLOOR for k in adjacent(lamp)):
            return False
        remaining = {lamp: 0}
        queue = deque([lamp])
        while queue:
            j = queue.popleft()
            for k in adjacent(j):
                if k not in remaining and p.kind[k] in (UNKNOWN, FLOOR):
                    remaining[k] = remaining[j] + 1
                    queue.append(k)
        options = []
        for j, dist in cost.items():
            if j != start and p.kind[j] != FLOOR:
                continue
            for k in adjacent(j):
                if k not in remaining or p.kind[k] != UNKNOWN or self.retry.get((j, k), 0) > self.elapsed:
                    continue
                angle_left = abs(wrap(angle(self.nodes[k] - self.nodes[j]) - p.cam.yaw))
                rank = dist + p.cell * remaining[k] + .14 * max(0, angle_left / 220 - dist / .85)
                options.append((rank, j, k))
        if not options:
            return False
        _, j, k = min(options)
        if j == start:
            self.look(k)
        else:
            self.route(start, j, "frontier")
            self.peek = k
        return True

    def transit(self, start, cost):
        # Only this one segment can contain an intermediate plate.
        p, nodes = self.p, self.nodes
        if (self.policy in ("classic", "rolling", "no_transit") or p.stage != "Collect" or not getattr(p, "pan_control", False)
                or p.dark_used or not p.accepted or p.cell < .225 or abs(nodes[start]-p.pose) > .012):
            return False
        lit = p.red is not None
        target = p.red if lit else next((j for j, v in p.ids.items() if p.expected > 0 and v == p.expected), None)
        if target not in p.pads or target == start or target in self.checked:
            return False
        ends = [target] if lit else [k for k in adjacent(target) if p.kind[k] == FLOOR]
        best = min((cost.get(k, 1e5) for k in ends), default=1e5) - .12
        dest = None
        for k in ends:
            leg = nodes[k] - p.pose
            if abs(leg) >= best or abs(leg) < .01:
                continue
            for j in sorted(p.pads - {start, target}):
                t = ((nodes[j]-p.pose)/leg).real
                if not 0 < t < 1 or abs(nodes[j]-p.pose-leg*t) > .05:
                    continue
                if self.clear(p.pose, nodes[k], start, k, via=j):
                    best, dest = abs(leg), k
                    break
        if dest is None:
            return False
        self.path[:] = [nodes[dest]]
        self.peek, self.goal, self.after = None, dest, None if lit else target
        self.action = "acquire" if lit else "recheck"
        return True

    def observe_corner(self, start):
        """从已压过的信标补看孤立角点。每个角最多额外观察一次。"""
        p, nodes = self.p, self.nodes
        if (self.policy != "junction" or not getattr(p, "pan_control", False)
                or p.cell < .225 or p.stage != "Explore" or p.red is not None
                or p.kind[start] != PAD or start not in p.visited):
            return False
        for j in (0, 8, 81, 89):
            ray = nodes[j] - p.pose
            if (j in self.corner_tried or p.kind[j] != UNKNOWN or not .30 <= abs(ray) <= .59
                    or abs(wrap(angle(ray) - p.cam.yaw)) > 115):
                continue
            dx, dz = (1 if j % 9 == 0 else -1), (9 if j < 9 else -9)
            if (p.kind[j+dx] != FLOOR or p.kind[j+dz] != FLOOR
                    or p.kind[j+dx+dz] not in (FLOOR, PAD)):
                continue
            self.corner_tried.add(j)
            self.look(j)
            return True
        return False

    def plan(self, start):
        p, nodes = self.p, self.nodes
        self.exhausted = False
        # A known unvisited plate is evidence the sweep is not finished.
        # Never treat that as permission when IR or a pulse indicates collection.
        self.allow_return = (p.stage == "Explore" and bool(p.pads-p.visited)
                             and p.peak < .025 and p.red is None)
        if self.observe_corner(start):
            return
        cost = self.search(start)
        if self.transit(start, cost):
            return
        if p.stage == "Collect" and p.red in cost and p.red != start:
            return self.route(start, p.red, "acquire")
        if p.stage == "Push" and p.king is not None:
            approach = p.king + (-9 if nodes[p.king].imag > 0 else 9)
            if approach == start:
                self.pushing, self.goal, self.action = True, p.king, "push"
                return
            if approach in cost:
                return self.route(start, approach, "align")
        if p.stage == "Push" and p.king is None:
            # 还没找到将，先找能观察两边将位的地方。
            views = []
            for k in (4, 85):
                if p.kind[k] != UNKNOWN:
                    continue
                for j in adjacent(k):
                    if j in cost:
                        views.append((cost[j], j, k))
            if views:
                _, j, k = min(views)
                if j == start:
                    return self.look(k)
                return self.route(start, j, "palace")
        if p.stage == "Explore":
            # 寻宝时先去没压过的信标。距离接近时，优先选能多看几个格子的。
            options = []
            for j, c in cost.items():
                if j == start or p.kind[j] != PAD or j in p.visited:
                    continue
                turn = abs(wrap(angle(nodes[j] - p.pose) - p.cam.yaw))
                unknown = 0
                for k in adjacent(j, True):
                    if p.kind[k] == UNKNOWN:
                        unknown += 1
                score = c + 0.0008 * turn - 0.026 * unknown
                options.append((score, j))
            if options:
                return self.route(start, min(options)[1], "visit")
        if p.stage == "Collect":
            if self.policy not in ("classic", "rolling") and self.open_approach(start, cost):
                return
            options = []
            for j in sorted(p.pads - self.checked):
                if p.red is not None and p.red != j:
                    continue
                for k in adjacent(j):
                    if k not in cost or p.kind[k] != FLOOR:
                        continue
                    score = (
                        cost[k] - 0.65 * (p.bearing.conjugate() * unit(nodes[j] - p.pose)).real
                    )
                    # Prefer a straight continuation after the observation stop.
                    if k != start:
                        incoming = unit(nodes[k] - nodes[self.prev[k]])
                        outgoing = unit(nodes[j] - nodes[k])
                        score += .095 * (1-(incoming.conjugate()*outgoing).real)
                    score += 0.00065 * abs(wrap(angle(nodes[j] - nodes[k]) - p.cam.yaw))
                    if p.expected > 0 and j in p.ids:
                        # 上一个灯给了编号提示，优先去对应的位置复查。
                        if p.ids[j] == p.expected:
                            score -= 30
                        else:
                            score += 3
                    options.append((score, k, j))
            if options:
                _, k, j = min(options)
                if k == start:
                    return self.look(j, True)
                return self.route(start, k, "recheck", j)
        options = []
        for j, c in cost.items():
            if j != start and self.avoid_pad(j):
                continue
            unseen = [k for k in adjacent(j) if p.kind[k] == UNKNOWN]
            if not unseen:
                continue
            # 周围未知的点越多，这个位置越值得去。
            gain = sum(p.kind[k] == UNKNOWN for k in adjacent(j, True))
            score = c - p.cell * (0.15 * len(unseen) + 0.11 * gain)
            for k in unseen:
                if self.retry.get((j, k), 0) > self.elapsed:
                    continue
                err = abs(wrap(angle(nodes[k] - nodes[j]) - p.cam.yaw))
                bias = (
                    0.25 * (p.bearing.conjugate() * unit(nodes[k] - p.pose)).real
                    if p.stage == "Collect"
                    else 0.0
                )
                # Charge only pan time not covered by translation.
                concurrent = max(0, err / 220 - c / .85)
                options.append((score - bias + .12 * concurrent, err, j, k))
        if options:
            _, _, j, k = min(options)
            if j == start:
                return self.look(k)
            self.route(start, j, "frontier")
            self.peek = k
            return
        # Cooling down a viewpoint does not mean exploration has finished.
        if any(until > self.elapsed and p.kind[k] == UNKNOWN
               for (j, k), until in self.retry.items()):
            retreats = [(c, j) for j, c in cost.items() if j != start and p.kind[j] == FLOOR]
            if retreats:
                return self.route(start, min(retreats)[1], "frontier")
            self.action, self.goal = "sweep", None
            return
        self.exhausted = p.stage == "Explore"
        self.checked.clear()
        self.action, self.goal = "sweep", None

    def face(self, point):
        error = wrap(angle(point - self.p.pose) - self.p.cam.yaw)
        if self.p.pan_control:
            max_rate = 220
            brake = 1700
            gain = 11
        else:
            max_rate = 110
            brake = 570
            gain = 4.2
        # 越接近目标方向，转速越低。
        if abs(error) < .65:
            return 0.0
        limit = min(max_rate, sqrt(abs(error) * brake))
        return max(-limit, min(limit, error * gain))

    def depart(self):
        # A press has already been observed. Leave along a clear corridor
        # towards a floor cell, never route onto the next plate on ID alone.
        p = self.p
        if (p.stage != "Collect" or not p.pan_control or p.cell < .225
                or p.expected <= 0 or p.red is not None or p.under != self.goal
                or len(self.path) != 1 or self.action != "acquire"
                or abs(self.path[0] - p.pose) > .068):
            return
        target = next((j for j, digit in p.ids.items() if digit == p.expected), None)
        if target is None or target == self.goal or target in self.checked:
            return
        options = []
        for k in adjacent(target):
            if p.kind[k] != FLOOR:
                continue
            leg = self.nodes[k] - p.pose
            if (unit(leg).conjugate() * unit(self.path[0] - p.pose)).real < .25:
                continue
            if not self.clear(p.pose, self.nodes[k], self.goal, k):
                continue
            # Allow for the base rolling as far as the pad centre before it turns.
            if self.policy not in ("classic", "rolling") and not self.clear(
                    self.nodes[self.goal], self.nodes[k], self.goal, k):
                continue
            align = (unit(leg).conjugate() * unit(self.nodes[target]-self.nodes[k])).real
            options.append((abs(leg) + .095 * (1-align), k))
        if options:
            _, self.goal = min(options)
            self.path[:] = [self.nodes[self.goal]]
            self.action, self.after = "recheck", target

    def extend_view(self):
        """在原观察点前接上已看清的同向路线，禁止把未知格当成落脚点。"""
        p, nodes = self.p, self.nodes
        if (self.policy in ("classic", "directed") or p.cell < .225 or not p.pan_control
                or self.peek is None or self.goal is None or len(self.path) != 1
                or p.stage != "Explore" or p.red is not None
                or p.kind[self.peek] == UNKNOWN or p.kind[self.goal] != FLOOR):
            return
        leg = nodes[self.goal] - p.pose
        start = index(p.pose, p.cell)
        if start < 0 or not .02 <= abs(leg) <= .24:
            return
        best, target = .88, None
        pending = p.pads - p.visited
        for j in sorted(pending):
            to = nodes[j] - p.pose
            alignment = (unit(leg).conjugate() * unit(to)).real
            if (alignment > best and abs(leg) + .12 <= abs(to) <= .70
                    and self.clear(p.pose, nodes[j], start, j)):
                best, target = alignment, j
        if target is not None:
            self.goal, self.peek, self.action = target, None, "visit"
            self.path[:] = [nodes[target]]
            return
        k = self.peek
        further = k + (k - self.goal)
        if (pending or p.kind[k] != FLOOR or further not in adjacent(k)
                or p.kind[further] != UNKNOWN or self.retry.get((k, further), 0) > self.elapsed
                or (unit(leg).conjugate() * unit(nodes[k] - nodes[self.goal])).real < .96
                or not self.clear(p.pose, nodes[k], start, k)):
            return
        if self.policy == "junction":
            side = (nodes[k] - nodes[self.goal]) * 1j
            exits = [index(nodes[self.goal] + sign * side, p.cell) for sign in (-1, 1)]
            if all(n >= 0 and p.kind[n] == UNKNOWN for n in exits):
                return
        self.goal, self.peek = k, further
        self.path[:] = [nodes[k]]

    def move(self, dt):
        p = self.p
        self.elapsed += dt
        if (p.stage, p.accepted) != self.stamp:
            self.stamp = p.stage, p.accepted
            self.checked.clear()
            self.retry.clear()
            self.inspect = self.after = self.peek = None
        self.depart()
        if self.pushing:
            sign = 1 if self.nodes[self.goal].imag > 0 else -1
            if p.pose.imag * sign > 4.5 * p.cell + 0.04:
                p.stage, self.action = "Exit", "exit"
            turn = self.face(2j * sign)
            if not p.pan_control and abs(wrap(p.heading - (0 if sign > 0 else 180))) > 2:
                # 没有云台时，先让车头对准将。
                return 0j, turn
            return complex(np.clip(-p.pose.real * 6, -0.18, 0.18), sign * 0.41), turn
        if (
            self.path
            and p.stage == "Collect"
            and p.red is not None
            and self.goal != p.red
            and (unit(self.path[0] - p.pose).conjugate() * unit(self.nodes[p.red] - p.pose)).real
            > (.985 if p.cell < .225 else .65)
            and self.clear(p.pose, self.nodes[p.red], index(p.pose, p.cell), p.red)
        ):
            self.goal, self.action, self.after = p.red, "acquire", None
            self.path[:] = [self.nodes[p.red]]
        if self.path:
            while len(self.path) > 1 and abs(self.path[0] - p.pose) < 0.015:
                self.path.pop(0)
            self.extend_view()
            delta = self.path[0] - p.pose
            dist = abs(delta)
            if len(self.path) > 1 or dist > 0.005:
                target = (
                    self.after
                    if self.after is not None and p.red in (None, self.after)
                    else self.goal
                )
                if (
                    self.peek is not None
                    and p.kind[self.peek] == UNKNOWN
                    and abs(self.nodes[self.goal] - p.pose) < 0.49
                ):
                    target = self.peek
                if (p.stage == "Collect" and self.after is None and p.red is None and p.expected > 0
                        and (self.peek is None or self.policy in ("classic", "rolling"))):
                    target = next((k for k,v in p.ids.items() if v == p.expected),target)
                aim = self.nodes[target]
                r = abs(aim - p.pose)
                turn = self.face(aim) if r > 0.17 else 0.0
                if (self.policy not in ("classic", "rolling") and p.pan_control
                        and r <= .17 and p.stage == "Collect" and p.red == target and p.next_digit > 0):
                    future = next((j for j, digit in p.ids.items() if digit == p.next_digit), None)
                    if future is not None and future != target:
                        turn = self.face(self.nodes[future])
                stop = len(self.path) == 1
                if p.pan_control:
                    # dt 是两帧之间的秒数，画面来得慢就把速度降下来。
                    gain = min(14.0, 0.56 / max(0.04, dt))
                    cap = min(0.97, 0.045 / max(0.04, dt))
                    narrow = p.cell < 0.225
                    if narrow:
                        cap = min(cap, 0.65)
                        gain = min(gain, 10.0)
                    end = 0.0
                    if not stop:
                        nxt = self.path[1] - self.path[0]
                        smooth = (unit(delta).conjugate() * unit(nxt)).real > 0.65
                        if smooth and abs(nxt) < 0.06:
                            end = 0.18 if narrow else 0.255
                        else:
                            end = 0.075
                    # 给下一帧指令留一点刹车距离。
                    lag = 2.6 * max(0.025, dt)
                    speed = min(cap, sqrt(5.2 * dist + (end + lag) ** 2) - lag, gain * dist + end)
                else:
                    speed = (
                        min(0.48, sqrt(3.4 * dist), 5.8 * dist)
                        if stop
                        else min(0.44, 0.115 + 3.5 * dist)
                    )
                if p.kind[target] == PAD and 0.18 < r < 0.55:
                    # 数字还没确认，要减速再看一帧。
                    unread = (p.stage == "Explore" and target not in p.ids) or (
                        p.red == target and p.next_digit < 0
                    )
                    if unread:
                        error = abs(wrap(angle(aim - p.pose) - p.cam.yaw))
                        read_speed = 0.075 if error > 15 else min(0.40, 0.018 / max(dt, 0.04))
                        speed = min(speed, sqrt(read_speed**2 + 4.6 * max(0.0, r - 0.335)))
                return unit(delta) * speed, turn
            self.path.clear()
            self.goal = None
            if self.after is not None and p.red is None:
                self.look(self.after, True)
            self.after = None
        here = index(p.pose, p.cell)
        if here < 0:
            self.action = "lost"
            return 0j, 0.0
        if self.inspect is not None:
            j = self.goal
            rate = self.face(self.nodes[j])
            self.wait += dt
            if self.inspect and p.red is None:
                self.dwell = self.dwell + dt if abs(rate) < 18 and j in p.visible else 0.0
                if self.dwell < 0.5 * p.period + max(0.085, 2 * dt) and self.wait < p.period + 2:
                    return 0j, rate
                self.checked.add(j)
            elif not self.inspect and p.kind[j] == UNKNOWN:
                aligned = abs(wrap(angle(self.nodes[j] - p.pose) - p.cam.yaw)) < 7
                self.dwell = self.dwell + dt if aligned else 0.0
                if self.dwell < .24 and self.wait < 1.45:
                    return 0j, rate
                self.retry[here, j] = self.elapsed + 4
                p.events.append(f"{j}=change_view")
            self.inspect = None
        self.plan(here)
        if self.inspect is not None:
            return 0j, self.face(self.nodes[self.goal])
        if self.path:
            # Start acceleration and pan in this frame, without skipping a waypoint.
            aim = self.after if self.after is not None else self.goal
            delta = self.path[0]-p.pose
            return unit(delta)*min(.125,abs(delta)*5), self.face(self.nodes[aim])
        return 0j, 95.0 if self.action == "sweep" else 0.0
