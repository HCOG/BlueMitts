"""Render the ten BlueMitts actions in Blender background mode. See art/README.md."""

import bpy as b, sys, math, argparse
from math import sin, cos, pi, sqrt, exp, radians
from mathutils import Vector as V, Matrix as M
from pathlib import Path

p = argparse.ArgumentParser()
p.add_argument("--all", action="store_true")
p.add_argument("--rows", default="0123456789")
p.add_argument("--test", default="0")
p.add_argument("--res", type=int, default=512)
p.add_argument("--samples", type=int, default=40)
p.add_argument("--name", default="proof")
p.add_argument("--out", type=Path, default=Path("build/renders"))
p.add_argument("--cpu", action="store_true")
args = p.parse_args(sys.argv[sys.argv.index("--") + 1 :])
root = args.out.resolve()
root.mkdir(parents=True, exist_ok=True)
b.ops.wm.read_factory_settings(use_empty=True)
scene = b.context.scene
scene.render.engine = "CYCLES"
prefs = b.context.preferences.addons["cycles"].preferences
scene.cycles.device = "CPU"
if not args.cpu:
    try:
        prefs.compute_device_type = "OPTIX"
        prefs.refresh_devices()
        if any(d.type == "OPTIX" for d in prefs.devices):
            for d in prefs.devices:
                d.use = d.type == "OPTIX"
            scene.cycles.device = "GPU"
    except TypeError:
        pass
scene.cycles.samples = args.samples
scene.cycles.use_denoising = True
scene.cycles.max_bounces = 4
scene.cycles.diffuse_bounces = 3
scene.cycles.use_adaptive_sampling = False
scene.cycles.denoiser = "OPENIMAGEDENOISE"
scene.render.film_transparent = True
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"
scene.render.image_settings.color_depth = "8"
scene.render.resolution_percentage = 100
scene.view_settings.view_transform = "Standard"
scene.view_settings.exposure = -0.29
scene.render.use_persistent_data = True
scene.world = b.data.worlds.new("Sky")
scene.world.use_nodes = True
bg = scene.world.node_tree.nodes.get("Background")
bg.inputs[0].default_value = (0.94, 0.97, 1, 1)
bg.inputs[1].default_value = 0.54


def obj(name, data):
    o = b.data.objects.new(name, data)
    scene.collection.objects.link(o)
    return o


def sun(loc, energy, angle, tint):
    d = b.data.lights.new("softbox", "SUN")
    d.energy = energy
    d.angle = radians(angle)
    d.color = tint
    o = obj("softbox", d)
    o.rotation_euler = V(loc).to_track_quat("Z", "Y").to_euler()


sun((-4, -5, 8), 2.15, 67, (1, 0.963, 0.91))
sun((5, -2, 4), 1.28, 64, (0.85, 0.91, 1))
sun((2, 4, 4), 3.05, 53, (1, 0.95, 0.85))
cam = obj("camera", b.data.cameras.new("orthographic"))
scene.camera = cam
cam.data.type = "ORTHO"
cam.data.clip_end = 5000
up = V((0, 0.115, sqrt(1 - 0.115**2)))
back = V((0, -up.z, up.y))
cam.location = back * 2200
cam.rotation_euler = back.to_track_quat("Z", "Y").to_euler()
m = b.data.materials.new("Satin")
m.use_nodes = True
nodes = m.node_tree.nodes
sh = nodes.get("Principled BSDF")
sh.inputs["Roughness"].default_value = 0.42
sh.inputs["Specular IOR Level"].default_value = 0.25
attr = nodes.new("ShaderNodeVertexColor")
attr.layer_name = "tint"
m.node_tree.links.new(attr.outputs["Color"], sh.inputs["Base Color"])


def col(hex):
    return tuple((int(hex[i : i + 2], 16) / 255) ** 2.2 for i in (0, 2, 4)) + (1.0,)


def blend(a, d, k):
    k = max(0, min(k, 1))
    return tuple(x + (y - x) * k for x, y in zip(a, d))


Y = col("ffc03c")
C = col("f6ce99")
D = col("88613c")
F = col("765830")
iris = col("72aa53")
pupil = col("100c09")
ink = col("351812")
white = col("fff9e9")
navy = col("263752")
mint = col("67e5bd")
hot = col("ff4224")


def RZ(a):
    return M.Rotation(a, 3, "Z")


def RX(a):
    return M.Rotation(a, 3, "X")


def RY(a):
    return M.Rotation(a, 3, "Y")


I = M.Identity(3)
vx = []
colors = []
faces = []


def mesh(vs, fs, c):
    n = len(vx)
    vx.extend((offset + rot @ v)[:] for v in vs)
    faces.extend(tuple(k + n for k in face) for face in fs)
    colors.extend(c if isinstance(c, list) else [c] * len(vs))


def grid(n, h, wrap=True):
    return [
        (n * j + i, n * j + (i + 1) % n, n * (j + 1) + (i + 1) % n, n * (j + 1) + i)
        for j in range(h - 1)
        for i in range(n if wrap else n - 1)
    ]


def ball(o, r, c, ori=I, n=20):
    o = V(o)
    if type(r) in (float, int):
        r = (r,) * 3
    vs = []
    for j in range(n // 2 + 1):
        a = (j / (n // 2) - 0.5) * pi
        z = sin(a)
        q = max(0.0001, cos(a))
        for k in range(n):
            t = 2 * pi * k / n
            vs.append(o + ori @ V((cos(t) * r[0] * q, sin(t) * r[1] * q, r[2] * z)))
    mesh(vs, grid(n, n // 2 + 1), c)


def spline(points, t):
    i = min(len(points) - 2, int(t))
    f = t - i
    a, x, y, d = points[max(0, i - 1)], points[i], points[i + 1], points[min(i + 2, len(points) - 1)]
    return x + 0.5 * f * ((y - a) + f * ((2 * a - 5 * x + 4 * y - d) + f * (3 * (x - y) + d - a)))


def tube(path, c, n=14, steps=4):
    ps = [V(v) for v in path]
    rings = [spline(ps, i / steps) for i in range((len(ps) - 1) * steps + 1)]
    vs = []
    tint = []
    u = None
    for i, q in enumerate(rings):
        tangent = (rings[min(i + 1, len(rings) - 1)] - rings[max(0, i - 1)]).xyz.normalized()
        if u is None:
            u = tangent.orthogonal().normalized()
        v = tangent.cross(u).normalized()
        u = v.cross(tangent).normalized()
        color = c(i / (len(rings) - 1)) if callable(c) else c
        for k in range(n):
            t = 2 * pi * k / n
            vs.append(q.xyz + max(q.w, 0.01) * (cos(t) * u + sin(t) * v))
            tint.append(color)
    fs = grid(n, len(rings))
    fs.append(tuple(range(n - 1, -1, -1)))
    fs.append(tuple(range(len(vs) - n, len(vs))))
    mesh(vs, fs, tint)


def stroke(points, r, c, n=10):
    tube([(*x, r) for x in points], c, n, 3)
    for x in [points[0], points[-1]]:
        ball(x, r, c, n=n)


def box(o, size, c, bevel=2, ori=I):
    # Rounded cuboid made from a bevelled bmesh cube, all sizes are full extents.
    import bmesh

    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1)
    for v in bm.verts:
        v.co = V(tuple(v.co[i] * size[i] for i in range(3)))
    if bevel:
        bmesh.ops.bevel(
            bm, geom=list(bm.edges), offset=min(bevel, 0.48 * min(size)), segments=4, affect="EDGES"
        )
    bm.verts.index_update()
    vs = []
    fs = []
    for f in bm.faces:
        # keep large planar surfaces perfectly flat
        if f.calc_area() > bevel * bevel * 5:
            fs.append(tuple(range(len(vs), len(vs) + len(f.verts))))
            for v in f.verts:
                vs.append(V(o) + ori @ v.co)
    mesh(
        [V(o) + ori @ v.co for v in bm.verts],
        [tuple(v.index for v in f.verts) for f in bm.faces if f.calc_area() <= bevel * bevel * 5],
        c,
    )
    mesh(vs, fs, c)
    bm.free()


def sm(t):
    t = min(1, max(0, t))
    return t * t * (3 - 2 * t)


def bell(t, mu, s):
    return exp(-(((t - mu) / s) ** 2))


def finger(a, b, r=4, c=D):
    a, b = V(a), V(b)
    stroke([a, (a + b) / 2 + V((0, -1.2, 1)), b], r, c, 12)


def palm(x, s):
    ball(x, (14, 10, 14), D)
    for i in range(4):
        a = V(x) + V((-s * 4, -3, 9 - 6 * i))
        finger(a, a + V((-s * (15 - abs(i - 1) * 2), -5, -5 + i)), 3.6)
    finger(V(x) + V((0, 0, 7)), V(x) + V((-s * 8, -2, 18)), 4.4)


def arm(s, el, hand, base=None):
    sh = V(base or (s * 45, 0, 232 + dz))
    e = V(el)
    w = V(hand)
    v = (w - e).normalized()
    tube(
        [
            (*(sh + V((-s * 13, 0, 4))), 12),
            (*sh, 18.5),
            (*(sh.lerp(e, 0.53) + V((s * 4, -2, 2))), 20),
            (*e, 19.2),
            (*(e.lerp(w, 0.43) + V((s * 2, -3, -2))), 17.6),
            (*(w - v * 14), 12.4),
            (*w, 9),
        ],
        lambda a: blend(Y, D, sm((a - 0.68) * 3.2)),
        30,
        7,
    )


def eye(pt, ori, scale=1, blink=1, glance=0, down=0):
    pt = V(pt)
    if blink < 0.15:
        stroke(
            [pt + ori @ V((i * 9 * scale, -3, (1 - i * i) * 1.6 * scale)) for i in (-1, 0, 1)],
            1.12 * scale,
            ink,
        )
        return
    ball(pt, (11.3 * scale, 5.85 * scale * blink, 11.65 * scale * blink), col("9ec066"), ori, 32)
    ball(
        pt + ori @ V((0, -1.35 * scale * blink, 0)),
        (10.55 * scale, 5.48 * scale * blink, 10.84 * scale * blink),
        iris,
        ori,
        32,
    )
    q = pt + ori @ V((glance * scale, -5.3 * scale * blink, down * scale * blink))
    ball(q, (6.9 * scale, 3.3 * scale * blink, 7.2 * scale * blink), pupil, ori, 26)
    ball(
        q + ori @ V((-2.55 * scale, -2.8 * scale * blink, 3.2 * scale * blink)),
        1.53 * scale * blink,
        white,
        n=16,
    )


def feet(s, ankle, knee, hip):
    an = V(ankle)
    kn = V(knee)
    hip = V(hip)
    tube(
        [
            (*an, 8.5),
            (*(an.lerp(kn, 0.32)), 11.9),
            (*(an.lerp(kn, 0.67)), 16.6),
            (*kn, 20.6),
            (*kn.lerp(hip, 0.39), 25.0),
            (*kn.lerp(hip, 0.74), 28),
            (*hip, 28.5),
        ],
        lambda t: blend(F, Y, sm(t * 2.5)),
        32,
        8,
    )
    orient = RZ(0.28 * s)

    def P(x, y, z):
        return an + orient @ V((x, y, z))

    ball(P(0, -15, -3), (16, 31, 10), F, orient, 26)
    ball(P(0, 0, 0), (12.5, 14, 12), F, orient)
    for k in (-1, 0, 1):
        ball(P(k * 10.2, -39 + abs(k) * 3, -5), (6.6, 14.5 - abs(k), 7.6), F, orient, 18)


def body(bend, tilt, twist, puff, bob=0):
    # smooth cross sections from the underside of the belly to the crown
    profile = [
        (96, 0.1, 0.1, -4),
        (99, 26, 27, -4),
        (111, 52, 54, -3),
        (132, 72, 75, -3),
        (163, 84, 88, -3),
        (192, 83, 85, -2),
        (217, 76, 75, 2),
        (242, 64, 59, 5),
        (267, 52, 47, 5),
        (286, 45, 41, -1),
        (302, 43, 43, -10),
        (318, 40, 41, -14),
        (335, 29.5, 31.5, -14),
        (346, 12, 14, -14),
        (348, 0.1, 0.1, -14),
    ]
    profile = [V(r) for r in profile]
    vs = []
    cs = []
    n = 144
    h = 113

    def flex(v):
        f = sm((v.z - 170) / 109)
        pivot = V((0, -5, 280))
        return (
            pivot
            + RX(bend * f) @ RY(tilt * f) @ RZ(twist * f) @ (v - pivot)
            + V((tilt * 34 * f, -(bend * 53 + reach) * f, dz + (bob - drop) * f))
        )

    for j in range(h):
        z, rx, ry, cy = spline(profile, j * (len(profile) - 1) / (h - 1))
        for i in range(n):
            a = (i / n - 0.5) * pi * 2
            belly = bell(z, 180, 57)
            v = V(((rx + puff * belly) * sin(a), cy - (ry + puff * belly) * cos(a), z))
            vs.append(flex(v))
    mesh(vs, grid(n, h), Y)
    patch = []
    for row in range(55):
        t = (row / 54 - 0.5) * pi
        height = 177 + 64 * sin(t)
        k = next(i for i in range(14) if profile[i + 1].x >= height)
        z, rx, ry, cy = spline(profile, k + (height - profile[k].x) / (profile[k + 1].x - profile[k].x))
        for j in range(49):
            a = (j / 24 - 1) * 0.9 * max(0.0001, cos(t))
            q = puff * bell(z, 180, 57) + 0.34
            patch.append(flex(V(((rx + q) * sin(a), cy - (ry + q) * cos(a), z))))
    mesh(patch, grid(49, 55, False), C)
    ori = RX(bend) @ RY(tilt) @ RZ(twist)
    return lambda x, y, z: flex(V((x, y, z))), ori


def face(P, O, blink=1, glance=0, down=0, laugh=0, panic=0, scowl=False, smile=0):
    def surface(x, z, d=0):
        rings = [
            (267, 52, 47, 5),
            (286, 45, 41, -1),
            (302, 43, 43, -10),
            (318, 40, 41, -14),
            (335, 29.5, 31.5, -14),
            (346, 12, 14, -14),
        ]
        for j, (h, rx, ry, cy) in enumerate(rings[:-1]):
            if z <= rings[j + 1][0]:
                q = spline([V(row) for row in rings], j + (z - h) / (rings[j + 1][0] - h))
                return P(x, q.w - q.z * sqrt(max(0, 1 - (x / q.y) ** 2)) - d, z)

    for s in (-1, 1):
        p = surface(21 * s, 324, -0.15)
        a = O @ RZ(0.51 * s) @ RX(-0.23)
        if laugh:
            stroke(
                [
                    surface(s * (21 + k * 11), 320 + 3.8 * (1 - k * k) + 2 * k, 2)
                    for k in (-1, -0.5, 0, 0.5, 1)
                ],
                1.95,
                ink,
            )
        else:
            eye(p, a, 1 + panic * 0.15, blink, glance, down)
            if scowl and s > 0:
                ball(p + a @ V((0, -3, 7)), (11, 5.7, 7.8), Y, a @ RY(-0.18 * s))
                stroke([p + a @ V((u * 10, -8.5, 1 + 2 * u * s)) for u in (-1, 1)], 0.92, ink)
    if laugh:

        def stripe(u, v):
            x = 26 * u
            top = 306 + 5 * u * u
            bot = top - (1 - u * u) ** 0.65 * (17 + 14 * laugh)
            return surface(x, top + (bot - top) * v, 1.9)

        for top, bot, tint, fx in [
            (0, 1, col("240c10"), 1),
            (0.025, 0.185, white, 0.91),
            (0.72, 0.994, col("ea7276"), 0.76),
        ]:
            a = []
            for j in range(7):
                for k in range(33):
                    u = (k / 16 - 1) * fx
                    v = bot + (top - bot) * j / 6
                    if tint == col("d96567"):
                        v += (1 - v) * (u / fx) ** 2
                    a.append(stripe(u, v) + O @ V((0, 0 if fx == 1 else -0.6, 0)))
            mesh(a, grid(33, 7, False), tint)
        for v in (0, 1):
            stroke([stripe(i / 12, v) for i in range(-12, 13)], 1.55, ink)
    elif panic:
        ball(surface(0, 303, 1.8), (5.1, 2.25, 7 + 4 * panic), ink, O, 24)
    else:
        pts = [
            surface(13 * k, 305 + smile * (k * k - 0.5), 1.3)
            for k in [-1, -0.66, -0.33, 0, 0.33, 0.66, 1]
        ]
        stroke(pts, 1.15, ink)
        stroke([q + O @ V((0, 0.1, -1.7)) for q in pts], 0.9, col("ec9826"))


def egg(c, jump, lean, blink):
    ori = rot.inverted() @ RY(lean)
    p = V(c) + V((0, 0, jump))
    k = 1 - 0.07 * bell(jump, 0, 7)

    def E(x, y, z):
        return p + ori @ V((x / k**0.5, y, k * z))

    vs = []
    for j in range(33):
        a = pi * (j / 32 - 0.5)
        t = sin(a)
        r = 44 * max(0.0001, cos(a)) * (1 - 0.23 * t)
        for i in range(48):
            q = 2 * pi * i / 48
            vs.append(E(r * cos(q), r * sin(q), 55 + 55 * t))
    mesh(vs, grid(48, 33), Y)
    for s in (-1, 1):
        eye(E(s * 15, -26, 87), ori @ RZ(0.4 * s) @ RX(-0.45), 0.59, blink)
    stroke([E(i * 10, -37 + 1.6 * i * i, 78 + 1.4 * i * i) for i in [-1, 0, 1]], 1.2, ink)


def mag(h, gaze, tilt):
    O = RZ(0.38) @ RX(tilt)
    P = lambda x, y, z: V(h) + O @ V((x, y, z))
    c = P(0, 0, 82)
    tube([(*P(0, 0, -14), 6), (*P(0, 0, 48), 6)], navy, 20)
    ring = [P(44 * cos(i * pi / 24), 0, 82 + 44 * sin(i * pi / 24)) for i in range(49)]
    stroke(ring, 5.3, navy, 14)
    ball(c, (42, 3, 42), col("d6eac9"), O, 48)
    ball(P(gaze, -3.5, 82), (34, 4, 34), iris, O, 44)
    ball(P(gaze, -7, 81), (20, 2, 20), pupil, O, 32)
    ball(P(13 + gaze, -10, 103), (5, 1, 10), white, O @ RY(-0.6))
    ball(P(21 + gaze, -10, 92), 2.8, white)
    stroke(
        [P(43 * cos(a), -5, 82 + 43 * sin(a)) for a in (1.4, 1.64, 1.88, 2.12, 2.36)],
        1.6,
        col("98adca"),
    )


def laptop(z):
    center = V((0, -111, z))
    box(center, (126, 78, 7), navy, 3)
    for i in range(10):
        for j in range(4):
            box(center + V(((i - 4.5) * 11, (j - 1.5) * 10 + 6, 4)), (9, 8, 2), col("65738b"), 0.6)
    O = RX(0.28)

    def P(x, y, h):
        return center + V((0, -37, 2)) + O @ V((x, y, h))

    box(P(0, 0, 40), (126, 6.5, 82), navy, 3, O)
    ball(P(48, -3.5, 11), (2, 1, 2), mint, O)
    for s in [-1, 1]:
        stroke([P(x * s, -4.5, h + 40) for x, h in [(9, 8), (18, 0), (9, -8)]], 2.6, mint)
    stroke([P(-3, -4.5, 30), P(3, -4.5, 50)], 2.35, mint)


def launch(t, base):
    """The shell is a spring-loaded return key. Squash, flip, then land rump first."""
    global offset, rot, dz
    flight = min(1, max(0, (t - 0.125) / 0.75))
    height = 4 * flight * (1 - flight)
    spin = 2 * pi * sm(flight)
    squash = bell(t, 0.035, 0.062) + bell(t, 1.035, 0.062)
    reach = sin(pi * flight) ** 0.7
    # keyboard switch with a raised keycap and a sculpted return symbol
    offset = base
    rot = RZ(-0.15)
    box((0, 0, 9), (210, 106, 23), navy, 11)
    box((0, 0, 21), (135, 65, 24), col("294951"), 6)
    keyZ = 44 - 18 * squash + 4 * bell(t, 0.18, 0.07)
    box((0, 0, keyZ), (186, 93, 37), col("129578"), 10)
    box((0, -1, keyZ + 8), (178, 92, 32), mint, 8)

    def key(x, z):
        return (x, -50, keyZ + z + 4)

    stroke([key(26, 10), key(26, -2), key(-23, -2)], 3.3, white)
    for s in (-1, 1):
        stroke([key(-23, -2), key(-12, -2 + s * 8)], 3.2, white)
        for k in range(3):
            ball(key(s * (51 + k * 10), 0), 2.8, col("007660"))
    rot = I
    for s in (-1, 1):
        if 0.875 <= t or t < 0.122:
            u = ((t + 0.125) % 1) / 0.25
            for k in range(3):
                a = 0.16 + 0.5 * k
                vec = V((s * cos(a), 0, sin(a)))
                p = V((s * 82, -30, 51)) + vec * (11 + 48 * u)
                stroke([p, p + vec * (31 - 17 * u)], 4 * (1 - u) + 1, hot if k == 1 else col("ffae12"))
        if 0.21 < t < 0.795:
            # flying console prompts, `>_`
            u = (t - 0.21) / 0.585
            a = (0.4 + u * 0.7) * pi + (0.25 if s == 1 else -0.35)
            c = V((s * (136 + 23 * sin(a)), -30, 91 + 188 * u + 23 * s))
            q = RY(s * (u - 0.42))
            k = sm(u * 4) * sm((1 - u) * 4)

            def mark(x, y):
                return c + q @ V((x * k, 0, y * k))

            stroke([mark(-13, 11), mark(-2, 0), mark(-13, -11)], max(0.1, 3.5 * k), navy)
            stroke([mark(4, -11), mark(20, -11)], max(0.1, 3.6 * k), col("179f8b"))
    scale = 0.74
    rot = (
        RY(spin)
        @ RZ(-0.38 + 0.32 * reach)
        @ M.Diagonal(V((scale * (1 + 0.2 * squash), scale, scale * (1 - 0.24 * squash))))
    )
    center = V((0, 0, 181))
    offset = (
        base
        + V(
            (
                10 * sin(2 * pi * t) * height,
                0,
                keyZ + 20 + 85 * scale * (1 - 0.24 * squash) + 116 * height,
            )
        )
        - rot @ center
    )
    dz = 0
    P, O = body(0.10 * squash - 0.095 * reach, 0.10 * sin(spin), 0.10 * reach, 5 * squash, 0)
    face(P, O, blink=(0.04 if squash > 0.62 else 1), panic=0.45 + 1.05 * reach, down=-1.8)
    for s in (-1, 1):
        # feet flung up and out, toes pointed to camera
        ankle = V((s * (80 + 22 * reach), -93, 114 + 32 * squash - 50 * reach + 12 * s * sin(spin)))
        knee = V((s * 75, -44, 119 - 15 * reach))
        tube(
            [(*ankle, 11), (*ankle.lerp(knee, 0.55), 17), (*knee, 22), (s * 44, -9, 132, 28)], Y, 26, 6
        )
        q = RY(0.34 * s) @ RX(-0.12)
        ball(ankle, (16, 14, 30), F, q, 28)
        for u in (-1, 0, 1):
            ball(ankle + q @ V((u * 9, -5, 26 - abs(u) * 4)), (6.7, 8, 10), F, q)
        h = V((s * (118 + 13 * reach), -20, 197 + 104 * reach + 41 * squash + 14 * s * sin(spin)))
        arm(s, (s * 95, -1, 184 + 57 * reach), h)
        q = RY(s * (1.1 - 0.54 * reach))
        ball(h, (16, 10, 16), D, q)
        for j in range(4):
            x = (j - 1.5) * 8
            finger(h + q @ V((x, 0, 6)), h + q @ V((x * 1.6, 0, 28 - abs(j - 1) * 3)), 4.2)
        finger(h + q @ V((-11 * s, 0, 1)), h + q @ V((-23 * s, -3, 10)), 5)


def signal_sparks(c, t, shade=hot):
    for d in (-1, 0, 1):
        a = pi / 2 + 0.83 * d
        ray = V((cos(a), 0, sin(a)))
        stroke([V(c) + ray * (15 + 19 * t), V(c) + ray * (31 + 16 * t)], 2.5 * (1 - 0.8 * t), shade)


def plug(s, gap, z):
    x = s * gap * 0.5
    c = col("ff8616") if s == 1 else col("338bee")

    def P(dx, y, h):
        return V((x + dx * s, -118 + y, z + h))

    box(P(16, 0, 0), (32, 31, 34), c, 5)
    tube([(*P(30, 0, 0), 12), (*P(42, 0, -1), 7)], c)
    for j in [-1, 1]:
        if s < 0:
            box(P(-6, 0, j * 8), (13, 7, 4), col("9bb5be"), 1.5)
        else:
            box(P(0, 0, j * 8), (2, 8, 6), ink, 0.7)
    tube(
        [
            (*P(40, 0, 0), 4.3),
            (*P(64, 12, -22), 4.5),
            (*P(102 - gap / 2, 19, -76), 4.4),
            (*P(147 - gap / 2, 8, -94), 4),
            (*P(158 - gap / 2, 3, -88), 0.2),
        ],
        c,
    )
    return P(44, 3, 0)


def fist(pos, s):
    pos = V(pos)
    ball(pos, (19, 14, 16), D)
    for i in range(4):
        p = pos + V(((i - 1.5) * 7, -10, 4))
        finger(p + V((0, 0, -5)), p + V((0, 2, 5)), 4.6)
    finger(pos + V((13 * s, -6, -6)), pos + V((2 * s, -16, 0)), 5.3)


def pose(r, i, base):
    global offset, rot, dz, reach, drop
    reach = drop = 0
    t = i / 32
    i = i / 2
    w = t * 2 * pi
    sw = sin(w)
    cw = cos(w)
    az = [0.83, 0.54, 0.57, 0.59, 0.52, 0, 0.74, 0.55, 0.88, 0][r]
    rot = RZ(-az)
    if r == 9:
        rot = rot @ M.Scale(0.963, 3)
    ox = [5, 3, 32, 20, 8, 0, 44, 18, 4, 0][r]
    offset = base + V((ox, 0, 0))
    dz = 0
    tilt = 0
    twist = 0
    bend = 0
    puff = 2 * sw
    bob = 2 * sw
    blink = 1 - 0.96 * bell(i, 11, 0.78)
    gaze = 0
    down = 0
    smile = 0
    panic = 0
    laugh = 0
    if r == 0:
        twist = 0.205 * sw
        gaze = 2.3 * math.tanh(3 * sw)
        bob = 4 * sw
        puff = 3.5 * sw
        tilt = 0.048 * cw
    if r == 1:
        tilt = -0.135 - 0.2 * sw
        bend = 0.13 - 0.135 * cw
        twist = 0.11 * sw
        gaze = 2 * math.tanh(3 * sw)
        down = 1.9 * cw
    if r == 2:
        bend = 0.21 + 0.08 * sw
        twist = 0.14 * cw
        tilt = 0.08 * sw
        down = -2
        gaze = 2 * cw
        reach = 11
    if r == 3:
        dz = -91
        bend = 0.17 + 0.05 * sin(2 * w)
        down = -2
        twist = 0.1 * cw
        smile = 2
        bob = 3 * sin(2 * w)
        offset += V((0, 0, 9))
        reach = 13
        drop = 6 + 4 * sin(2 * w)
    if r == 4:
        launch(t, base)
        return
    if r == 5:
        insert = sm((i - 3) / 3) - sm((i - 11) / 4)
        gap = 60 - 59 * insert
        bend = 0.21 + 0.18 * (1 - insert)
        twist = 0.11 * sw
        smile = 4
        down = -2
    if r == 6:
        twist = -0.24 * sw
        bend = 0.13 + 0.16 * sw
        tilt = -0.09 * sw
    if r == 7:
        f = sm(i / 3.7)
        laugh = 0.12 + 0.88 * (0.5 - 0.5 * cos(2 * pi * (i - 1.35) / 4.1)) * f
        bend = 0.01 + f * (0.18 + 0.16 * laugh)
        tilt = -0.26 * f - 0.105 * laugh
        twist = 0.18 * f + 0.09 * sw
        reach = f * (62 + 19 * laugh)
        drop = f * (14 + 17 * laugh)
        dz = -f * (12 + 11 * laugh)
        puff = 5 * laugh
        bob = 0
        offset += V((0, 0, 2))
    if r == 8:
        twist = 0.07 + 0.23 * sm(i / 6)
        tilt = -0.08
        down = -1
        smile = -3
        blink = 1
    if r == 9:
        shock = sm(i / 2) * exp(-0.12 * max(0, i - 4))
        dz = -21 + shock * 10
        tilt = 0.105 * sin(3 * w) * shock
        panic = 0.65 + 0.35 * sw
        blink = 1
        gaze = 1.6 * sin(3 * w)
        down = 0.9 * cw
    P, O = body(bend, tilt, twist, puff, bob)
    face(P, O, blink, gaze, down, laugh, panic, r == 8, smile)
    for s in (-1, 1):
        if r == 3:
            a = V((s * 73, -124, 28))
            k = V((s * 65, -67, 38))
            j = V((s * 39, -12, 43))
            tube([(*a, 12), (*k, 23), (*j, 30)], Y, 24)
            ball(a, (15, 13, 31), F, RX(0.24), 26)
            for u in (-1, 0, 1):
                ball(a + V((u * 9, -6, 25 - abs(u) * 4)), (5.9, 8, 9), F)
        else:
            knee = -7
            wide = 0
            if r == 7:
                knee = -8 + dz * 1.55
                wide = 15
            if r in (4, 9):
                knee += dz * 0.95
                wide = 6
            feet(
                s,
                (s * (44 + wide), 0, 13),
                (s * (39 + wide), knee, 65 + dz * 0.33),
                (s * 37, 2, 136 + dz),
            )
    if r in (0, 7):
        for s in (-1, 1):
            h = V(
                (
                    s * (44 if r == 0 else 23),
                    (-83 if r == 0 else -95) - puff,
                    170 + dz + 7 * sw if r == 0 else 166 + dz - 7 * laugh,
                )
            )
            arm(s, (s * 81, -42, 176 + dz + 4 * sw), h, P(s * 47, -17, 230) if r == 7 else None)
            palm(h, s)
    if r == 1:
        h = P(-6, -55, 294)
        e = V((-57, -76, 197 + 4 * sw))
        arm(-1, e, h)
        ball(h, (13, 11, 12), D)
        for j in range(3):
            finger(h + V((-5, -7, j * 5 - 6)), h + V((12, -5, j * 5 - 4)), 3.1)
        finger(h + V((-6, -2, 0)), P(-14, -53, 306), 4)
        h2 = e + V((12, -8, -16))
        tube(
            [
                (36, 0, 235, 13),
                (53, -3, 230, 20),
                (72, -31, 202, 20),
                (65, -67, 190, 19),
                (25, -96, 182, 18),
                (-16, -100, 178, 14),
                (*h2, 10),
            ],
            lambda a: blend(Y, D, sm((a - 0.84) * 6.2)),
            20,
        )
        palm(h2, 1)
    if r == 2:
        h = V((-22 + 19 * cw, -120, 218 + 13 * sw))
        arm(-1, (-86, -59, 188), h)
        mag(h, 6 * cw, 0.18 + 0.14 * sw)
        fist(h, -1)
        h = V((58, -73, 177 + sw * 6))
        arm(1, (83, -37, 185), h)
        palm(h, 1)
    if r == 3:
        laptop(84)
        for s in (-1, 1):
            press = sin(3 * w) * s
            h = V((s * (43 + 6 * cw), -108 + 6 * sw * s, 109 + 11 * press))
            arm(s, (s * 86, -40, 106), h)
            ball(h, (18, 14, 9), D)
            for j in range(4):
                a = h + V(((j - 1.5) * 7, -9, 1))
                finger(a, a + V((0, -10, -7 + 3 * sin(3 * w + j))), 3.8)
    if r == 5:
        for s in (-1, 1):
            h = plug(s, gap, 194 + 5 * sw * (1 - insert) * s + 3 * insert)
            arm(s, (s * (91 - 7 * insert), -45, 163), h)
            fist(h, s)
        if 6 <= i <= 10:
            signal_sparks((0, -122, 214), (i - 6) / 5, col("37caba"))
    if r == 6:
        h = V((-96, -73, 244 + 18 * sw))
        arm(-1, (-81, -29, 232 + 12 * sw), h)
        fist(h, -1)
        finger(h + V((-5, -7, 9)), h + V((-33, -35, 13 + 9 * sw)), 5.2)
        h = V((59, -71, 177 + 3 * sw))
        arm(1, (83, -34, 184), h)
        palm(h, 1)
        egg(
            rot.inverted() @ V((-129, -53, 9)),
            48 * max(0, 1 - ((t - 0.37) / 0.28) ** 2),
            0.175 * sin(w + 0.1),
            1 - 0.96 * bell(i, 14, 0.66),
        )
    if r == 8:
        h = V((-61, -48, 127 + sw * 4))
        arm(-1, (-77, -16, 187), h)
        palm(h, -1)
        lift = sm(i / 5)
        swing = sin(w * 1.8) * sm(i / 4) * (1 - sm((i - 10) / 5))
        h = V((115 + 13 * swing, -50, 148 + 86 * lift))
        arm(1, (85, -13, 166), h)
        A = RZ(az + 0.1) @ RY(0.4 * swing + 0.29)
        ball(h, (23, 11, 22), D, A)
        for k in range(4):
            x = (k - 1.5) * 11
            finger(h + A @ V((x, 0, 10)), h + A @ V((x * 1.4, 0, 43 - abs(k - 1) * 5)), 5.6)
        finger(h + A @ V((-15, 0, -3)), h + A @ V((-35, -1, 14)), 6.4)
    if r == 9:
        for s in (-1, 1):
            hand = P(s * 39, -19, 318) + V((s * 35 * (1 - sm(i / 3)), 0, -62 * (1 - sm(i / 3))))
            arm(s, (s * (89 + 4 * sw), -33, 207 + 10 * shock), hand)
            ball(hand, (12, 15, 16), D)
            for j in range(4):
                a = hand + V((0, (j - 1.5) * 7, 6))
                finger(a, a + V((-s * 12, -4, 14 - abs(j - 1) * 2)), 4.1)
        fz = 354 + 6 * sin(3 * w) * shock
        ball((0, -13, fz), 4.7, hot)
        tube([(0, -12, fz + 10, 3), (0, -12, fz + 27, 6), (0, -12, fz + 31, 4)], hot)


def render(pattern, width, height, name):
    vx.clear()
    colors.clear()
    faces.clear()
    span = 424
    for index, (r, i) in enumerate(pattern):
        x = index % width
        y = index // width
        base = V(((x - (width - 1) / 2) * span, 0, 0)) + up * ((height / 2 - 0.5 - y) * span - 175)
        pose(r, i, base)
    print(name, len(vx), len(faces), flush=True)
    me = b.data.meshes.new("frog")
    me.from_pydata(vx, [], faces)
    me.update()
    ob = obj("poses", me)
    me.materials.append(m)
    me.polygons.foreach_set("use_smooth", [True] * len(faces))
    color = me.color_attributes.new(name="tint", type="FLOAT_COLOR", domain="POINT")
    import numpy as np

    color.data.foreach_set("color", np.array(colors, dtype=np.float32).ravel())
    cam.data.ortho_scale = span * max(width, height)
    scene.render.resolution_x = args.res * width
    scene.render.resolution_y = args.res * height
    scene.render.filepath = str(root / (name + ".png"))
    b.ops.render.render(write_still=True)
    b.data.objects.remove(ob, do_unlink=True)
    b.data.meshes.remove(me)
    print("done", name, flush=True)


if args.all:
    for r in args.rows:
        for part in range(2):
            render([(int(r), part * 16 + i) for i in range(16)], 4, 4, "row" + r + "-" + str(part))
else:
    ls = [(int(r), int(k)) for k in args.test.split(",") for r in args.rows]
    columns = min(5, len(ls))
    render(ls, columns, math.ceil(len(ls) / columns), args.name)
