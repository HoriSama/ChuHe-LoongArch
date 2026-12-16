"""把画面和小车记住的地图画出来，方便调试。"""

from pathlib import Path
import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from perception import axis, PAD, WHITE, KING, FLOOR

STAGE = {"Explore": "寻宝", "Collect": "夺宝", "Push": "擒将", "Exit": "驶离"}
ACTION = dict(
    palace="观察将位",
    locate="扫描发车位",
    visit="探访信标",
    scan="转向观察",
    recheck="复查灯位",
    check="等待红光",
    acquire="接近亮灯",
    align="对准黑将",
    push="推将出界",
    frontier="拓展视野",
    exit="驶离棋盘",
    sweep="环视找灯",
    lost="定位待确认",
    unresolved="复查图像",
    no_image="无图像，停车",
)
# 下面的颜色按 OpenCV 的蓝、绿、红顺序写。
BG = (27, 19, 12)
CARD = (43, 32, 21)
INK = (251, 246, 238)
DIM = (197, 170, 144)
GREEN = (182, 231, 75)
RED = (85, 84, 255)
GOLD = (83, 190, 255)
LINE = (75, 58, 38)


class Dashboard:
    def __init__(self):
        home = Path("C:/Windows/Fonts")
        self.font = {}
        for size in (13, 15, 17, 19, 23, 26):
            self.font[size] = ImageFont.truetype(
                str(home / ("msyhbd.ttc" if size >= 17 else "msyh.ttc")), size
            )

    def draw(self, p, m, rgb):
        img = np.full((750, 1176, 3), BG, np.uint8)
        texts = []

        def label(x, y, s, size=15, c=INK, anchor="lm"):
            texts.append(((x, y), str(s), self.font[size], c, anchor))

        def box(x, y, w, h, color=CARD):
            img[y : y + h, x : x + w] = color

        def line(a, b, c, w=1):
            cv2.line(img, a, b, c, w, cv2.LINE_AA)

        def dot(xy, r, c, w=-1):
            cv2.circle(img, xy, r, c, w, cv2.LINE_AA)

        label(22, 33, "楚河寻宝", 26)
        label(154, 35, "OPENCV  /  外部驾驶", 15, GREEN)
        label(680, 35, f"帧  {m['frame']}     仿真时间  {m['time_s']:.1f} s", 15, DIM, "rm")
        label(701, 34, STAGE[p.stage], 23, GREEN)
        label(774, 35, ACTION[p.nav.action], 17)
        label(1150, 35, "ESC  停车退出", 13, DIM, "rm")
        box(20, 66, 672, 542)
        label(36, 90, "车载图像", 17)
        label(
            672,
            90,
            f"{m['width']} × {m['height']}     镜头 {p.cam.yaw % 360:.0f}°",
            15,
            DIM,
            "rm",
        )
        img[112:592, 36:676] = cv2.resize(cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR), (640, 480))
        for x, y, k, pulse, num, j in p.cam.marks:
            pos = (36 + round(x * 640 / m["width"]), 112 + round(y * 480 / m["height"]))
            if k == FLOOR:
                dot(pos, 3, GREEN)
                continue
            color = GOLD
            if pulse:
                color = RED
            elif k == PAD:
                color = GREEN
            if k == PAD:
                tag = "亮灯" if pulse else "信标"
            elif k == KING:
                tag = "黑将"
            else:
                tag = "白棋"
            if k == PAD and num >= 0:
                tag = (
                    ("下一灯" if p.red == j and m.get("show_next", True) else "读数")
                    + " "
                    + str(num)
                )
            x = pos[0] + 31 if pos[0] < 570 else pos[0] - 94
            y = max(127, pos[1] - 36)
            line(
                (pos[0] + (12 if x > pos[0] else -12), pos[1] - 10),
                (x if x > pos[0] else x + 60, y),
                color,
                2,
            )
            box(x, y - 12, 60, 25, BG)
            label(x + 30, y, tag, 13, color, "mm")
        box(704, 66, 452, 542)
        label(722, 90, "已知地图", 17)
        label(1138, 90, f"{np.count_nonzero(p.kind)} / 90 个交叉点", 15, DIM, "rm")

        def xy(v):
            return 930 + round(v.real * 44 / p.cell), 350 - round(v.imag * 44 / p.cell)

        box(732, 130, 396, 440, (230, 225, 218))
        for j, k in enumerate(p.kind):
            if k:
                x, y = xy(p.cam.nodes[j])
                box(x - 22, y - 22, 44, 44, (81, 54, 26))
                dot((x, y), 2, (140, 109, 75))
        for points, color in ((p.trail, GREEN), ([p.pose] + p.nav.path, GOLD)):
            for a, b in zip(points, points[1:]):
                line(xy(a), xy(b), color, 2)
        for j, k in enumerate(p.kind):
            x, y = xy(p.cam.nodes[j])
            if k in (KING, WHITE):
                dot((x, y), 16, INK if k == WHITE else (14, 13, 12))
            if k == PAD:
                active = p.red == j
                dot((x, y), 14, RED if active else CARD)
                dot((x, y), 14, INK if active else GREEN, 2)
                label(x, y - 1, p.ids.get(j, "?"), 15, INK, "mm")
        if p.localized:
            x, y = xy(p.pose)
            for off in (-34, 34):
                line((x, y), xy(p.pose + 0.92j * p.cell * axis(p.cam.yaw + off)), GOLD, 1)
            dot((x, y), 10, BG)
            dot((x, y), 7, GREEN)
        label(752, 588, "已行驶", 13, GREEN)
        label(845, 588, "规划路径", 13, GOLD)
        label(949, 588, "亮灯记忆", 13, RED)
        label(1055, 588, "未知区域", 13, DIM)
        box(20, 620, 672, 110)
        label(36, 645, "八向红外", 17)
        for i, v in enumerate(m["ir"]):
            x = 36 + i * 81
            box(x, 681, 70, 5, LINE)
            box(x, 681, round(70 * v), 5, GREEN)
            label(x + 35, 667, f"{v:.2f}", 13, INK, "mm")
            label(
                x + 35,
                704,
                ("前", "右前", "右", "右后", "后", "左后", "左", "左前")[i],
                13,
                DIM,
                "mm",
            )
        box(704, 620, 452, 110)
        if p.next_digit == 0:
            nxt = "末灯"
        elif p.next_digit > 0:
            nxt = p.next_digit
        else:
            nxt = "—"
        for i, (name, value) in enumerate(
            (
                ("发现信标", len(p.pads)),
                ("估计压灯", p.accepted),
                ("下一灯", nxt),
                ("里程", f"{p.distance:.1f} m"),
            )
        ):
            label(760 + 112 * i, 651, name, 15, DIM, "mm")
            label(760 + 112 * i, 692, value, 23, GOLD if i == 2 else INK, "mm")
        surface = Image.fromarray(img)
        draw = ImageDraw.Draw(surface)
        for pt, text, font, color, anchor in texts:
            draw.text(pt, text, fill=color, font=font, anchor=anchor)
        return np.asarray(surface)
