"""用车前面的摄像头认棋盘、棋子和信标。

图像用 RGB 顺序。棋盘上用复数存一个点，实部是向右的距离，虚部是
向前的距离，单位都是米。这样两个点相减再取 abs 就能算出距离。
"""

from math import radians, tan
import numpy as np
import cv2

UNKNOWN, FLOOR, WHITE, KING, PAD = range(5)
LABELS = ("unknown", "floor", "white", "king", "pad")
NONE, BLUE, PALE, DARK, GREY, RED, OTHER = range(7)
STARTS = (10, 13, 16)
DIGITS = (63, 6, 91, 79, 102, 109, 125, 7, 127, 111)


def axis(degrees):
    return np.exp(-1j * radians(degrees))


def grid(cell):
    points = []
    for j in range(90):
        col = j % 9
        row = j // 9
        # 棋盘中心是原点，横向 9 个点，纵向 10 个点。
        points.append(complex(col - 4, row - 4.5) * cell)
    return np.array(points)


def index(p, cell):
    col = round(p.real / cell + 4)
    row = round(p.imag / cell + 4.5)
    if 0 <= col < 9 and 0 <= row < 10:
        return row * 9 + col
    return -1


def segment_offsets():
    # 数码管的七段，从最上面开始顺时针数，最后一段是中间的横线。
    centers = [(0, 63), (37, 31.5), (37, -31.5), (0, -63), (-37, -31.5), (-37, 31.5), (0, 0)]
    coords = []
    for k, (x, z) in enumerate(centers):
        if k in (0, 3, 6):
            shift = 9
        else:
            shift = 8j
        points = []
        for n in range(-2, 3):
            points.append(0.0001 * (complex(x, z) + shift * n))
        coords.append(points)
    return np.asarray(coords)


class Camera:
    # 这些采样位置是固定的，提前算好，后面每帧直接用。
    ring = np.exp(1j * np.arange(12) * np.pi / 6)
    bezel = np.array([complex(0.004 * x, 0.0065 * z) for x in range(-1, 2) for z in range(-1, 2)])
    strokes = 0.001 * np.array([complex(x, z) for x in range(-5, 6) for z in range(-9, 10)])
    segments = segment_offsets()
    heights = np.repeat([0.00930, 0.00945, 0.0, 0.008, 0.0], [9, 12, 12, 12, 1])
    face_offsets = 0.026 * np.arange(-3, 4)[:, None]
    face_slopes = np.array([0.04, 0.15, 0.26])
    segment_bits = 1 << np.arange(7)
    test_floor = np.array(
        [complex(0.041 * x, 0.05 * z) for x in range(-16, 17) for z in range(4, 28)]
    )

    def __init__(self, cell):
        self.cell = cell
        self.nodes = grid(cell)
        self.scores = np.zeros(3)
        self.samples = 0
        self.diagonal = np.array(
            [
                complex(x, z) * a
                for x in (-1, 1)
                for z in (-1, 1)
                for a in np.arange(0.13, cell - 0.025, 0.012)
            ]
        )
        self.marks = []
        self.diameter = None

    def begin(self, m, rgb, pose, heading):
        self.marks.clear()
        self.rgb = rgb
        self.h, self.w = rgb.shape[:2]
        self.gain = max(0.1, m.get("exposure", 1))
        diameter = m.get("disc_m", 0.20)
        if diameter != self.diameter:
            self.diameter = diameter
            offsets = np.r_[
                self.bezel,
                self.ring * 0.0175,
                self.ring * 0.060,
                self.ring * min(0.061, diameter * 0.4),
                0j,
            ]
            self.probes = self.nodes[:, None] + offsets
        self.yaw = heading + m.get("camera_pan_deg", 0)
        self.right = axis(self.yaw)
        self.pose = pose
        x, self.height, z = m["camera_m"]
        self.eye = pose + complex(x, z) * axis(heading)
        self.focal = 0.5 * self.h / tan(radians(m["vfov_deg"]) * 0.5)
        self.warp = m.get("inverse_k1", 0) if m.get("optics") else 0
        self.cp, self.sp = np.cos(radians(m["pitch_deg"])), np.sin(radians(m["pitch_deg"]))
        return rgb[::6, ::6].max() >= 4

    def project(self, p, y=0):
        # 先变到相机坐标系，再根据焦距算在图片里的位置。
        q = (np.asarray(p) - self.eye) / self.right
        dy = self.height - y
        depth = self.cp * q.imag + self.sp * dy
        safe = np.maximum(0.012, depth)
        a, b = q.real / safe, (self.cp * dy - self.sp * q.imag) / safe
        scale = self.focal
        # 开启镜头畸变时，用牛顿法反推缩放量。
        if self.warp:
            k = self.warp * (a * a + b * b)
            u = 1.0
            for _ in range(6):
                u -= (u + k * u**3 - 1) / np.maximum(0.25, 1 + 3 * k * u * u)
            scale *= u
        x, v = np.floor(self.w * 0.5 + scale * a), np.floor(self.h * 0.5 + scale * b)
        valid = (depth >= 0.012) & (x >= 1) & (x < self.w - 1) & (v >= 1) & (v < self.h - 1)
        return x, v, valid

    def pixels(self, p, y=0):
        # 一次取出要看的像素，避免在 Python 里逐个点去读。
        x, v, valid = self.project(p, y)
        a = cv2.remap(
            self.rgb,
            x.astype("f").reshape(1, -1),
            v.astype("f").reshape(1, -1),
            cv2.INTER_NEAREST,
            borderMode=cv2.BORDER_CONSTANT,
        )
        return a.reshape((*x.shape, 3)), valid

    def ink(self, p, y=0):
        rgb, valid = self.pixels(p, y)
        r, g, b = np.moveaxis(rgb.astype("f") / self.gain, -1, 0)
        # 有些颜色可能同时满足两个条件，排在前面的优先。
        red = (r > 100) & (r - np.maximum(g, b) > 45)
        blue = (b > 1.65 * r) & (b > 39) & (g > 1.25 * r)
        dark = np.maximum.reduce([r, g, b]) < 75
        white = (np.minimum.reduce([r, g, b]) > min(152, 235 / self.gain)) & (abs(r - b) < 40)
        grey = (r >= 83) & (r < 128) & (abs(b - r) < 26)
        conditions = [~valid, red, blue, dark, white, grey]
        colors = [NONE, RED, BLUE, DARK, PALE, GREY]
        return np.select(conditions, colors, OTHER)

    def localize(self):
        # 比较三个发车点，看看哪个位置的棋盘边界和斜线最符合照片。
        q = self.test_floor * self.right
        colors = self.ink(q)
        ok = (colors == BLUE) | (colors == GREY)
        points = self.nodes[list(STARTS), None] + q[ok]
        inside = (abs(points.real) < max(1, 4 * self.cell + 0.14)) & (
            abs(points.imag) < 4.5 * self.cell + 0.14
        )
        self.scores += np.where(inside == (colors[ok] == BLUE), 1, -1).sum(1)
        self.samples += int(ok.sum())
        diag = self.ink(self.diagonal)
        self.scores[1] += 0.45 * (diag == PALE).sum() - 0.65 * (diag == BLUE).sum()
        order = np.argsort(self.scores)
        if self.samples > 100 and self.scores[order[-1]] - self.scores[order[-2]] >= 5:
            return STARTS[order[-1]]
        return None

    # Search small projection errors in the board plane. The black window
    # anchors the fit so a shifted 7 cannot easily masquerade as a 1.
    shifts = (np.arange(-5, 6)[:,None] + 1j*np.arange(-5,6)).ravel() * .0006
    patterns = ((np.asarray(DIGITS)[:,None] >> np.arange(7)) & 1).astype(float)
    border = np.array([complex(x,z) for x in (-.0053,.0053)
                       for z in (-.008,0,.008)] + [complex(x,z)
                       for z in (-.0087,.0087) for x in (-.003,0,.003)])

    def digit(self, p):
        if abs(p-self.eye) > min(.32,.216*np.sqrt(self.w/320)):
            return -1
        centers = p + self.shifts
        points = np.r_[self.segments.ravel(), self.border]
        rgb, valid = self.pixels(centers[:,None]+points, .00930)
        if not valid.all(axis=1).any():
            return -1
        r,g,b = np.moveaxis(rgb.astype(np.float32),-1,0)
        red = (r > min(160,105*self.gain)) & (r-np.maximum(g,b)>min(90,60*self.gain))
        on = red[:,:35].reshape(-1,7,5).mean(2)
        dark = (rgb[:,35:].max(2) < min(140,85*self.gain)).mean(1)
        loss = ((on[:,None,:]-self.patterns)**2).sum(2)
        loss += (1.5*(1-dark)+.06*abs(self.shifts)/.003)[:,None]
        loss[~valid.all(1)] = 99
        best = loss.min(0)
        digit,second = np.argsort(best)[:2]
        if best[digit] > .82 or best[second]-best[digit] < .19:
            return -1
        return int(digit)

    def observe(self, kinds):
        rel = (self.nodes - self.eye) / self.right
        d = abs(rel)
        js = np.flatnonzero(
            (d >= 0.10)
            & (d <= 0.62)
            & (rel.imag >= 0.78 * d)
            & ((kinds == UNKNOWN) | (kinds == PAD))
        )
        if not len(js):
            return
        # 已经确认是信标的点，只检查中间的数码管区域和外圈。
        size = len(self.heights)
        if (kinds[js] == PAD).all():
            size = 21
        colors = self.ink(self.probes[js, :size], self.heights[:size])
        here = index(self.pose, self.cell)
        for j, row in zip(js.tolist(), colors):
            q = self.nodes[j]
            dark = np.count_nonzero((row[:9] == DARK) | (row[:9] == RED))
            ring = row[9:21]
            lit, white = np.count_nonzero(ring == RED), np.count_nonzero(ring == PALE)
            is_pad = kinds[j] == PAD
            if not is_pad and dark >= 5 and lit + white >= 7:
                is_pad = np.count_nonzero(self.ink(q + self.strokes, 0.00930) == RED) >= 3
            if is_pad:
                if lit + white < 3 or dark < 2:
                    continue
                kind, pulse, digit = PAD, lit >= 2, self.digit(q)
            elif (
                row[-1] == PALE
                and np.count_nonzero(row[21:33] == BLUE) >= 3
                and dark <= 1
                and np.count_nonzero(row[33:45] == PALE) < 10
            ):
                kind, pulse, digit = FLOOR, False, -1
            else:
                # 只在靠近相邻格点、镜头基本对准时判断黑白棋子。
                if (
                    here < 0
                    or abs(self.pose - self.nodes[here]) > 0.025
                    or abs(q - self.pose) > self.cell + 0.028
                    or rel[j].imag < 0.952 * d[j]
                ):
                    continue
                lateral = -1j * (q - self.eye) / d[j]
                face = self.ink(
                    q + lateral * self.face_offsets, self.height - d[j] * self.face_slopes
                )
                n = np.count_nonzero(face)
                pale, black = np.count_nonzero(face == PALE), np.count_nonzero(face == DARK)
                if n < 10 or max(pale, black) < 0.90 * n:
                    continue
                kind, pulse, digit = KING if black > pale else WHITE, False, -1
            mark_height = 0
            if kind == PAD:
                mark_height = 0.00930
            elif kind in (WHITE, KING):
                mark_height = 0.08
            x, y, ok = self.project(q, mark_height)
            if ok:
                self.marks.append((int(x), int(y), kind, pulse, digit, j))
            yield j, kind, pulse, digit
