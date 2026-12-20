"""Draw both BlueMitts companions. Python 3 + Pillow."""

import json
import math
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "Assets"
ASSETS.mkdir(parents=True, exist_ok=True)
SIZE, SCALE, FRAMES = 192, 4, 24
ACTIONS = ["idle", "busy", "read", "write", "shell", "mcp", "helper", "done", "cancel", "error"]
INK, BLUE, SHADE, LIGHT = "#263651", "#8499b9", "#60789d", "#a6b9cf"
WHITE, MILK, PINK = "#fffdf5", "#dee9f1", "#fa9e9a"
MINT, TEAL, GOLD = "#55e0c2", "#198982", "#ffbd47"


class Canvas:
    def __init__(self):
        self.image = Image.new("RGBA", (SIZE * SCALE, SIZE * SCALE))
        self.d = ImageDraw.Draw(self.image)

    def coords(self, points):
        return [(round(x * SCALE), round(y * SCALE)) for x, y in points]

    def oval(self, x, y, rx, ry, fill, edge=None, width=3):
        self.d.ellipse(
            self.coords([(x - rx, y - ry), (x + rx, y + ry)]), fill, edge, round(width * SCALE)
        )

    def rect(self, x, y, w, h, radius, fill, edge=INK, width=3):
        self.d.rounded_rectangle(
            self.coords([(x, y), (x + w, y + h)]), radius * SCALE, fill, edge, round(width * SCALE)
        )

    def line(self, pts, color=INK, w=3):
        self.d.line(self.coords(pts), color, round(w * SCALE), joint="curve")
        for x, y in (pts[0], pts[-1]):
            self.oval(x, y, w / 2, w / 2, color)

    def poly(self, pts, fill, edge=None, width=3):
        self.d.polygon(self.coords(pts), fill)
        if edge:
            self.line(pts + [pts[0]], edge, width)

    def curve(self, start, *segments):
        pts = [start]
        for cx, cy, x, y in segments:
            a, b = pts[-1]
            for i in range(1, 17):
                t = i / 16
                s = 1 - t
                pts.append(
                    (s * s * a + 2 * t * s * cx + t * t * x, s * s * b + 2 * t * s * cy + t * t * y)
                )
        return pts

    def star(self, x, y, r, color=GOLD):
        if r < 1:
            return
        self.poly(
            [
                (
                    x + math.cos(i * math.pi / 4) * (r if i % 2 == 0 else r * 0.32),
                    y + math.sin(i * math.pi / 4) * (r if i % 2 == 0 else r * 0.32),
                )
                for i in range(8)
            ],
            color,
            INK,
            1.6,
        )


def face(c, act, i, phase):
    # A separate layer keeps the cheeks, blaze, ears and whiskers aligned.
    for side in (-1, 1):

        def mirror(points):
            return [(96 + side * (x - 96), y) for x, y in points]

        twitch = (3 if i in (3, 4) and side == 1 else 0) + (8 if act == "error" else 0)
        ear = c.curve((38, 74), (30, 49, 38, 29 + twitch), (45, 18 + twitch, 75, 46), (66, 68, 38, 74))
        c.poly(mirror(ear), BLUE, INK, 3.4)
        c.poly(
            mirror(c.curve((43, 61), (39, 34 + twitch, 46, 36 + twitch), (53, 37, 64, 50))),
            "#ec9caa",
            SHADE,
            2,
        )
    c.oval(96, 85, 67, 49, SHADE, INK, 3.5)
    c.oval(96, 82, 63, 43, BLUE)
    c.line(c.curve((53, 58), (63, 47, 78, 46)), LIGHT, 3)
    for x in (83, 96, 109):
        c.oval(x, 44 + abs(x - 96) * 0.18, 3, 5 if x != 96 else 7, SHADE)
    c.oval(96, 108, 43, 23, MILK)
    c.oval(70, 103, 32, 21, WHITE)
    c.oval(122, 103, 32, 21, WHITE)
    c.poly(
        c.curve(
            (55, 101), (81, 90, 90, 65), (96, 51, 102, 65), (111, 90, 137, 101), (97, 149, 55, 101)
        ),
        WHITE,
    )
    for side in (-1, 1):
        x = 96 + side * 28
        c.oval(x + side * 10, 100, 7, 3.6, "#ffbbb4")
        for j in (0, 1):
            c.line([(96 + side * 48, 102 + j * 4), (96 + side * 67, 99 + j * 10)], INK, 1.6)
        if act == "done" or (act == "cancel" and i > 6):
            c.line(c.curve((x - 8, 87), (x, 74, x + 8, 87)), INK, 3.8)
        elif (
            (act == "idle" and i in (6, 7)) or (act == "busy" and i == 9) or (act == "cancel" and i < 3)
        ):
            c.line(c.curve((x - 8, 83), (x, 90, x + 8, 83)), INK, 3.4)
        else:
            gaze = 2 * math.sin(phase) if act == "read" else 0
            y = 86 if act in ("write", "read", "shell") else 82
            c.oval(x, y, 10.6, 12.5, "#ffb041", INK, 2.5)
            c.oval(x + gaze, y - 1.5, 7.2, 9.2, "#1f2b46")
            c.oval(x + gaze - 3, y - 6, 3.2, 3.2, "white")
            c.oval(x + 3, y + 5, 1.4, 1.4, "#fff6bb")
            if act == "error":
                c.line([(x - 6 * side, 63), (x + 5 * side, 67)], INK, 3)
        if act == "read":
            c.oval(x, 86, 18, 17, None, "#423954", 2.6)
    if act == "read":
        c.line(c.curve((86, 85), (96, 80, 106, 85)), "#423954", 2.5)
    if act in ("done", "error"):
        c.oval(96, 110, 6, 7, INK)
        c.oval(96, 113, 4, 3, PINK)
    else:
        c.line(c.curve((86, 104), (91, 110, 96, 103), (101, 110, 106, 104)), INK, 2)
    c.poly(c.curve((91, 97), (96, 94, 101, 97), (101, 100, 96, 102), (91, 100, 91, 97)), PINK, INK, 1.7)


def puppy_face(c, act, i, phase):
    honey, caramel = "#ffcc7b", "#dc8b48"
    c.oval(96, 81, 60, 51, "#f0ac58", INK, 3.5)
    c.oval(96, 77, 56, 44, honey)
    for side in (-1, 1):
        swing = math.sin(phase * 2 + side) * 4
        ear = c.curve(
            (63, 43),
            (41, 23, 25, 58),
            (4, 102 + swing, 36, 101 + swing),
            (51, 101 + swing, 54, 72),
            (57, 52, 63, 43),
        )
        c.poly([(96 + side * (x - 96), y) for x, y in ear], caramel, INK, 3.5)
        c.line([(96 + side * 60, 65), (96 + side * 64, 77 + swing)], "#f5af61", 4)
    c.oval(96, 107, 42, 22, "#fff2d9")
    c.oval(96, 94, 22, 12, "#fff2d9")
    for side in (-1, 1):
        x = 96 + side * 26
        c.oval(x, 61, 6, 3.4, "#fff1c8")
        c.oval(x + side * 9, 96, 6, 3.5, "#fa8b74")
        if act == "done" or (act == "idle" and i in (5, 6)) or (act == "cancel" and i > 5):
            c.line(c.curve((x - 8, 82), (x, 72, x + 8, 82)), INK, 3.5)
        else:
            gaze = 2 * math.sin(phase) if act == "read" else 0
            c.oval(x + gaze, 81, 9, 11, "#3b2e3b", INK, 2)
            c.oval(x - 3 + gaze, 77, 3, 3, WHITE)
            c.oval(x + 3 + gaze, 86, 2, 1.7, "#dc9c6b")
        if act == "read":
            c.rect(x - 17, 68, 34, 28, 10, None, INK, 2.6)
        if act == "error":
            c.line([(x - side * 6, 62), (x + side * 5, 68)], INK, 3)
    if act == "read":
        c.line([(87, 80), (105, 80)], INK, 2.6)
    if act in ("done", "idle", "busy", "helper"):
        c.rect(88, 102, 16, 17 + 2 * math.sin(phase * 2), 8, "#fa7c86", INK, 2.2)
        c.line([(96, 105), (96, 112)], "#c75967", 1.6)
    if act == "error":
        c.line(c.curve((86, 110), (96, 102, 106, 110)), INK, 2.6)
    else:
        c.line(c.curve((83, 101), (87, 110, 96, 102), (105, 110, 109, 101)), INK, 2.6)
    c.poly(c.curve((86, 93), (96, 88, 106, 93), (105, 101, 96, 102), (88, 101, 86, 93)), INK, INK, 1)
    c.oval(93, 94, 3, 1.5, "#8994ab")


def frame(act, i, dog=False):
    c = Canvas()
    phase = math.tau * i / FRAMES
    wave = math.sin(phase)
    bounce = math.sin(phase * 2)
    jump = max(0, 17 * math.sin(math.pi * i / (FRAMES - 1))) if act == "done" else 0
    i = i * 12 // FRAMES  # preserve the original twelve beats for blinks and props
    c.oval(98, 171, 59 - jump, 8, "#20304b35")
    body = Canvas()
    if dog:
        tail = body.curve((128, 163), (156, 172, 166 + 8 * bounce, 129 + 11 * wave))
    else:
        tail = body.curve((128, 163), (164, 179, 172, 149), (181, 122 + wave * 9, 165, 134 + wave * 9))
    for color, width in ((INK, 21), ("#dc8b48" if dog else SHADE, 15)):
        body.line(tail, color, width)
    body.line(tail[-7:], WHITE, 14)
    body.oval(96, 134, 45, 41, "#ffbd66" if dog else BLUE, INK, 3.5)
    body.oval(96, 146, 30, 27, WHITE)
    for x in (70, 122):
        body.oval(x, 163, 16, 11, WHITE, INK, 3)
        body.line([(x, 167), (x, 171)], SHADE, 1.5)
    body.rect(60, 117, 72, 20, 10, "#fa7466" if dog else MINT, INK)
    body.oval(96, 137, 8, 8, GOLD, INK, 2)
    body.oval(94, 134, 2, 2, WHITE)
    body.line([(96, 140), (96, 144)], INK, 2)
    head = Canvas()
    if dog:
        puppy_face(head, act, i, phase)
    else:
        face(head, act, i, phase)
    tilt = {"busy": 5, "helper": 6, "error": -6, "cancel": -4}.get(act, 0)
    bob = 1.7 * wave if act not in ("write", "shell") else 2 * bounce
    head_image = head.image.rotate(tilt + 1.4 * wave, Image.Resampling.BICUBIC)
    body.image.alpha_composite(head_image, (0, round(bob * SCALE)))

    def paw(x, y, raised=False):
        body.oval(x, y, 12, 12, WHITE, INK, 2.8)
        if raised:
            body.oval(x, y + 2, 4.8, 3.5, PINK)
            for dx in (-5, 0, 5):
                body.oval(x + dx, y - 4 + abs(dx) * 0.4, 1.9, 2, PINK)

    if act == "read":
        for s in (-1, 1):
            body.poly([(96, 140), (96 + s * 39, 131), (96 + s * 37, 164), (96, 172)], TEAL, INK)
            body.poly([(96, 140), (96 + s * 34, 129), (96 + s * 33, 159), (96, 168)], "#fff2cb", INK, 2)
            for y in (145, 151, 157):
                body.line([(96 + s * 7, y), (96 + s * 27, y - 6)], "#ba9470", 1.7)
            paw(96 + s * 39, 149 + wave * s)
        body.line([(96, 166), (96 + 28 * wave, 158), (96 + 28 * wave, 135)], "#ce9b66", 2)
    elif act == "write":
        body.rect(45, 144, 102, 28, 7, "#526586")
        body.rect(45, 139, 102, 26, 6, "#c0d6e8")
        for row in range(2):
            for k in range(9):
                body.rect(
                    51 + k * 10.4,
                    144 + row * 9,
                    7.2,
                    6,
                    1.5,
                    MINT if k == (i + 2 * row) % 9 else WHITE,
                    INK,
                    1,
                )
        paw(72, 135 + bounce * 5)
        paw(120, 135 - bounce * 5)
    elif act in ("shell", "mcp"):
        body.rect(53, 122, 86, 47, 6, "#34405c")
        body.rect(45, 165, 102, 7, 3, LIGHT)
        if act == "shell":
            body.line([(66, 135), (74, 142), (66, 149)], MINT, 3)
            for k in range(1 + i % 4):
                body.line([(82 + k * 9, 149), (87 + k * 9, 149)], WHITE, 2.4)
        else:
            body.line([(76, 148), (85, 141), (99, 149), (114, 138)], MINT, 2)
            for k, (x, y) in enumerate([(76, 148), (85, 141), (99, 149), (114, 138)]):
                body.oval(x, y, 5, 5, GOLD if k == i // 3 else MINT, INK, 1.5)
    elif act == "done":
        paw(43, 123 + wave * 4, True)
        paw(149, 123 - wave * 4, True)
        body.star(22, 70, 8 + wave * 3)
        body.star(168, 42, 10 - wave * 3)
        body.star(157, 99, 5 + bounce * 3, WHITE)
    elif act == "helper":
        paw(66, 145)
        body.oval(135, 157, 20, 14, TEAL, INK)
        body.poly([(111, 142), (110, 118), (127, 126), (144, 125), (159, 117), (157, 144)], MINT, INK)
        body.oval(135, 141, 25, 18, MINT, INK, 2.6)
        for x in (125, 145):
            body.oval(x, 141 + 2 * wave, 3, 4, INK)
        body.line([(132, 147), (135, 149), (138, 147)], INK, 1.7)
    else:
        paw(70, 144 + wave)
        if act == "cancel":
            paw(149 + 6 * math.sin(phase * 2), 122 + 3 * wave, True)
        else:
            paw(122, 144 - wave)
        if act == "error":
            body.oval(150, 41 + 3 * wave, 15, 16, "#fc7168", INK)
            body.line([(150, 32 + 3 * wave), (150, 42 + 3 * wave)], WHITE, 4)
            body.oval(150, 49 + 3 * wave, 2.1, 2.1, WHITE)
        if act == "busy":
            body.rect(111, 6, 52, 25, 12, WHITE, INK)
            for k in range(3):
                body.oval(125 + 12 * k, 19 - 3 * math.sin(phase - k * 1.5), 3, 3, TEAL)
    c.image.alpha_composite(body.image, (0, -round(jump * SCALE)))
    return c.image.resize((SIZE, SIZE), Image.Resampling.LANCZOS)


def export(name):
    dog = name == "dog"
    sheet = Image.new("RGBA", (SIZE * FRAMES, SIZE * len(ACTIONS)))
    for row, action in enumerate(ACTIONS):
        for i in range(FRAMES):
            sheet.paste(frame(action, i, dog), (i * SIZE, row * SIZE))
    sheet.save(ASSETS / f"{name}.png")
    frame("idle", 0, dog).save(
        ASSETS / f"{name}.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128)]
    )
    manifest = dict(
        size=SIZE, frames=FRAMES, actions=ACTIONS, fps=[12, 16, 16, 20, 18, 18, 16, 20, 20, 18]
    )
    (ASSETS / f"{name}.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")


if __name__ == "__main__":
    export("cat")
    export("dog")
