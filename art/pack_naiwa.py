"""Pack Blender contact sheets into a built-in skin, portable ZIP and preview."""

from PIL import Image, ImageDraw, ImageFont
import json, zipfile, hashlib, io, argparse
from pathlib import Path
import numpy as np

parser = argparse.ArgumentParser()
parser.add_argument("--renders", type=Path, default=Path("build/renders"))
parser.add_argument("--out", type=Path, default=Path("build"))
parser.add_argument("--font", default="C:/Windows/Fonts/msyhbd.ttc")
args = parser.parse_args()
w = args.renders
out = args.out
out.mkdir(parents=True, exist_ok=True)
assets = Path(__file__).resolve().parents[1] / "src" / "Assets"
assets.mkdir(parents=True, exist_ok=True)
N = 256
cfg = dict(
    version=1,
    id="my-naiwa",
    name="长腿奶蛙 · 翻滚版",
    size=N,
    frames=32,
    actions="idle busy read write shell mcp helper done cancel error".split(),
    fps=[12, 16, 16, 20, 20, 16, 16, 20, 20, 20],
)
sheet = Image.new("RGBA", (N * 32, N * 10))
poses = []
for r in range(10):
    frames = []
    boxes = []
    for j in range(32):
        if j % 16 == 0:
            raw = Image.open(w / ("row%d-%d.png" % (r, j // 16))).convert("RGBA")
            S = raw.width // 4
        x, y = j % 4 * S, j % 16 // 4 * S
        im = raw.crop((x, y, x + S, y + S)).resize((N, N), Image.Resampling.LANCZOS)
        arr = np.array(im)
        arr[arr[:, :, 3] < 4] = 0
        im = Image.fromarray(arr)
        bb = im.getbbox()
        boxes.append(bb)
        assert bb[0] > 0 and bb[1] > 0 and bb[2] < N and bb[3] < N, (r, j, bb)
        frames.append(im)
        sheet.paste(im, (j * N, r * N))
    assert len({hashlib.sha256(f.tobytes()).hexdigest() for f in frames}) == 32
    print(cfg["actions"][r], np.min(boxes, axis=0)[:2], np.max(boxes, axis=0)[2:])
    poses.append(frames)
stream = io.BytesIO()
sheet.save(stream, "PNG", compress_level=7)
data = stream.getvalue()
assert len(data) < 16 * 1024 * 1024, len(data)
print("Sheet", sheet.size, len(data))
zipname = out / "naiwa-flip.zip"
metadata = {k: v for k, v in cfg.items() if k not in ("id", "name", "version")}
(assets / "naiwa.json").write_text(json.dumps(metadata, indent=2), encoding="utf-8")
(assets / "naiwa.png").write_bytes(data)
poses[0][0].save(assets / "naiwa.ico", sizes=[(k, k) for k in (16, 24, 32, 48, 64, 128, 256)])
with zipfile.ZipFile(zipname, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("manifest.json", json.dumps(cfg, ensure_ascii=False, indent=2).encode())
    z.writestr("sprites.png", data)
with zipfile.ZipFile(zipname) as z:
    assert z.testzip() == None
labels = [
    "空闲",
    "工作中",
    "查资料",
    "写代码",
    "运行命令",
    "调用 MCP",
    "子代理",
    "完成啦",
    "已取消",
    "出错了",
]
font = ImageFont.truetype(args.font, 18)
T = 208
H = 248
G = 9
back = Image.new("RGB", (5 * T + 6 * G, 2 * H + 3 * G), "#e9edf4")
draw = ImageDraw.Draw(back)
points = []
for r in range(10):
    x, y = G + (T + G) * (r % 5), G + (H + G) * (r // 5)
    draw.rounded_rectangle((x, y, x + T - 1, y + H - 1), radius=16, fill="#fbfcff")
    draw.text((x + T / 2, y + H - 27), labels[r], anchor="mm", font=font, fill="#253047")
    points.append((x, y))
for j in range(10):
    poses[j] = [f.resize((T, T), Image.Resampling.LANCZOS) for f in poses[j]]


def make(frame):
    pic = back.copy()
    for r in range(10):
        if type(frame) == int:
            fps = cfg["fps"][r]
            j = frame * fps // 20
            if r >= 7:
                j = min(31, j % (32 + fps))
            else:
                j = j % 32
        else:
            j = frame[r]
        img = poses[r][j]
        pic.paste(img, points[r], img)
    return pic


key = make([0, 10, 14, 2, 16, 14, 10, 30, 14, 8])
key.save(w / "preview-naiwa.png")
src = Image.new("RGB", (key.width, key.height * 3))
for i, pic in enumerate([key, make(0), make(12)]):
    src.paste(pic, (0, i * key.height))
px = np.asarray(src).reshape(-1, 3)
fg = px[(px[:, 2] < 227) & (px[:, 0] > px[:, 2])]
accents = px[(px[:, 2] < 224) & (px[:, 0] <= px[:, 2])]


def colors(a, k):
    return (
        Image.fromarray(a.reshape(-1, 1, 3))
        .quantize(k, method=Image.Quantize.MEDIANCUT, kmeans=2)
        .getpalette()[: 3 * k]
    )


pal = Image.new("P", (16, 16))
pal.putpalette(colors(fg[::2], 195) + colors(accents, 59) + [233, 237, 244, 251, 252, 255])
gif = [make(i).quantize(palette=pal, dither=Image.Dither.NONE) for i in range(96)]
gifpath = out / "naiwa-preview.gif"
gif[0].save(
    gifpath, save_all=True, append_images=gif[1:], duration=50, loop=0, disposal=1, optimize=False
)
shell = [p.crop((4 * T + 5 * G, G, 5 * T + 5 * G, G + H)) for p in gif[:32]]
shell[0].save(
    out / "shell.gif",
    save_all=True,
    append_images=shell[1:],
    duration=50,
    loop=0,
    disposal=1,
    optimize=False,
)
print(gifpath, gifpath.stat().st_size, Image.open(gifpath).n_frames)
