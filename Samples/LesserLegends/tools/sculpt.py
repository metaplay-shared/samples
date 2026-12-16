# /// script
# requires-python = ">=3.11,<3.14"
# dependencies = ["numpy", "scikit-image", "scipy", "fast-simplification"]
# ///
"""Sculpts every 3D model as a distance field, turns it into a mesh, and bakes soft corner
shading and edge highlights into vertex colors. Run: uv run tools/sculpt.py [model ...]
Writes board/models/<name>.bin (layout described in board/build/packs.ts, which packs them for the web client)."""
import os, sys, time
from concurrent.futures import ProcessPoolExecutor
import numpy as np
from skimage.measure import marching_cubes
from scipy.ndimage import map_coordinates
import fast_simplification

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'board', 'models')
def rgb(h):
    c = np.array([int(h[i:i + 2], 16) for i in (1, 3, 5)]) / 255.
    return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)
def V(*a): return np.array(a, float)
def sstep(a, b, x): t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)
def length(p): return np.sqrt((p * p).sum(-1))
def hash3(i):
    return np.mod(np.sin(i @ V(127.1, 311.7, 74.7)) * 43758.5453, 1)
def noise(p):
    i = np.floor(p); f = p - i; f = f * f * (3 - 2 * f); r = 0
    for a in (0, 1):
        for b in (0, 1):
            for c in (0, 1):
                w = (f[..., 0] if a else 1 - f[..., 0]) * (f[..., 1] if b else 1 - f[..., 1]) * (f[..., 2] if c else 1 - f[..., 2])
                r = r + w * hash3(i + V(a, b, c))
    return r
def rot(rx=0, ry=0, rz=0):
    cx, sx, cy, sy, cz, sz = np.cos(rx), np.sin(rx), np.cos(ry), np.sin(ry), np.cos(rz), np.sin(rz)
    return (np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]) @ np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]]) @ np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]]))

# ---- shapes. Each returns (distance function, bounding radius) around its own origin.
def sphere(r): return (lambda p: length(p) - r), r
def ellip(x, y, z):
    s = V(x, y, z); return (lambda p: (length(p / s) - 1) * min(x, y, z)), max(x, y, z)
def box(x, y, z, r=.04):
    h = V(x, y, z) - r
    def f(p): q = np.abs(p) - h; return length(np.maximum(q, 0)) + np.minimum(q.max(-1), 0) - r
    return f, float(np.hypot(np.hypot(x, y), z))
def cone(h, r0, r1, r=.04):              # base at y=0, top at y=h
    H = h / 2 - r; a, b = max(r0 - r, .001), max(r1 - r, .001)
    def f(p):
        q = np.stack([np.hypot(p[..., 0], p[..., 2]), p[..., 1] - h / 2], -1)
        k1 = V(b, H); k2 = V(b - a, 2 * H)
        ca = np.stack([q[..., 0] - np.minimum(q[..., 0], np.where(q[..., 1] < 0, a, b)), np.abs(q[..., 1]) - H], -1)
        cb = q - k1 + k2 * np.clip(((k1 - q) @ k2) / (k2 @ k2), 0, 1)[..., None]
        s = np.where((cb[..., 0] < 0) & (ca[..., 1] < 0), -1, 1)
        return s * np.sqrt(np.minimum((ca * ca).sum(-1), (cb * cb).sum(-1))) - r
    return f, float(np.hypot(h, max(r0, r1)))
def capsule(a, b, r0, r1=None):
    a, b = V(*a), V(*b); r1 = r0 if r1 is None else r1
    def f(p):
        pa, ba = p - a, b - a; h = np.clip((pa @ ba) / (ba @ ba), 0, 1)
        return length(pa - h[..., None] * ba) - (r0 + (r1 - r0) * h)
    return f, float(max(length(a), length(b)) + max(r0, r1))
def torus(R, r, squash=1): return (lambda p: np.hypot(np.hypot(p[..., 0], p[..., 1]) - R, p[..., 2] / squash) - r), R + r * 2
def rock(seed, x, y, z, k=.06, n=16):    # intersection of random planes: a chiseled stone with rounded edges
    g = np.random.default_rng(seed); D = g.normal(size=(n, 3)); D /= np.linalg.norm(D, axis=1)[:, None]
    O = g.uniform(.62, 1, n); s = V(x, y, z); m = min(x, y, z); K = k / m
    def f(p):
        q = p / s; d = length(q) - 1.02
        for a, o in zip(D, O):
            e = q @ a - o; h = np.clip(.5 + .5 * (d - e) / K, 0, 1); d = e + (d - e) * h + K * h * (1 - h)
        return d * m * .9
    return f, max(x, y, z) * 1.1

class Sculpt:
    def __init__(s, voxel=.035, tris=20000, ao=1., ground=True, edge=.5): s.ops = []; s.voxel = voxel; s.tris = tris; s.ao = ao; s.ground = ground; s.edge = edge; s.leaves = None
    def add(s, shape, color, pos=(0, 0, 0), k=.02, rx=0, ry=0, rz=0, glow=0, rough=.85, mode='u', disp=None, M=None):
        f, r = shape; R = rot(rx, ry, rz) if M is None else M; pos = V(*pos)
        def g(p):
            q = (p - pos) @ R; d = f(q)
            return d + disp(p) if disp else d
        c = color if callable(color) else (lambda p, _c=rgb(color): np.broadcast_to(_c, p.shape))
        s.ops.append((g, pos, r, c, max(k, 1e-4), glow, rough, mode)); return s
    def cut(s, shape, color, **kw): return s.add(shape, color, mode='s', **kw)
    def bounds(s):
        u = [o for o in s.ops if o[7] == 'u']
        lo = np.min([o[1] - o[2] for o in u], 0) - .15; hi = np.max([o[1] + o[2] for o in u], 0) + .15
        if s.ground: lo[1] = max(lo[1], -.45)
        return lo, hi
    def field(s, lo, hi):
        ax = [np.arange(lo[i], hi[i] + s.voxel, s.voxel) for i in range(3)]
        D = np.full([len(a) for a in ax], 1., np.float32); m = .4
        for g, pos, r, c, k, gl, ro, mode in s.ops:
            sl = []
            for i in range(3):
                a, b = np.searchsorted(ax[i], [pos[i] - r - m, pos[i] + r + m]); sl.append(slice(a, b))
            sub = D[tuple(sl)]
            if 0 in sub.shape: continue
            P = np.stack(np.meshgrid(*[ax[i][sl[i]] for i in range(3)], indexing='ij'), -1)
            d = g(P); D[tuple(sl)] = s.blend(sub, d, k, mode)[0]
        return D
    @staticmethod
    def blend(a, b, k, mode):
        if mode == 'u': h = np.clip(.5 + .5 * (a - b) / k, 0, 1); return a + (b - a) * h - k * h * (1 - h), h
        b = -b; h = np.clip(.5 + .5 * (b - a) / k, 0, 1); return a + (b - a) * h + k * h * (1 - h), h
    def mesh(s):
        lo, hi = s.bounds(); D = s.field(lo, hi)
        v, f, _, _ = marching_cubes(D, 0, allow_degenerate=False)
        v = v * s.voxel + lo; f = f[:, ::-1]
        for agg in (3, 5, 7, 9, 10):   # stronger settings only if the gentle ones stop early
            if len(f) > s.tris * 1.1: v, f = fast_simplification.simplify(v.astype(np.float32), f.astype(np.int32), target_count=s.tris, agg=agg)
        v = v.astype(float)
        samp = lambda p: map_coordinates(D, ((p - lo) / s.voxel).T, order=1, mode='nearest')
        e = s.voxel * .9
        n = np.stack([samp(v + V(*(e * (i == j) for j in range(3)))) - samp(v - V(*(e * (i == j) for j in range(3)))) for i in range(3)], -1)
        n /= np.maximum(length(n), 1e-6)[:, None]
        # make triangle winding agree with the normals
        fn = np.cross(v[f[:, 1]] - v[f[:, 0]], v[f[:, 2]] - v[f[:, 0]])
        if ((fn * n[f[:, 0]]).sum(-1) < 0).mean() > .5: f = f[:, ::-1]
        col = np.zeros_like(v); glow = np.zeros(len(v)); rough = np.full(len(v), .85); d = np.full(len(v), 1.)
        for g, pos, r, c, k, gl, ro, mode in s.ops:
            near = length(v - pos) < r + .5
            if not near.any(): continue
            p = v[near]; nd, h = s.blend(d[near], g(p), max(k * .6, .006), mode); d[near] = nd
            col[near] += (c(p) - col[near]) * h[:, None]; glow[near] += (gl - glow[near]) * h; rough[near] += (ro - rough[near]) * h
        ao = np.ones(len(v))
        for t, w in ((.06, .3), (.15, .35), (.35, .4), (.7, .35)):
            q = v + n * t; sd = samp(q)
            if s.ground: sd = np.minimum(sd, np.maximum(q[:, 1] + .02, 0) + .25 * t)
            ao -= w * np.clip(1 - sd / t, 0, 1)
        ao = np.clip(ao, 0, 1); ao = 1 - (1 - ao) * .8 * s.ao
        w = .07; convex = np.clip(1 + samp(v - n * w) / w, 0, 1) ** 1.3
        col = col * (1 + s.edge * convex[:, None]) + rgb('#ffe3b0') * (.10 * s.edge * convex * (glow < .1))[:, None]
        mot = noise(v * 3.1) * .6 + noise(v * 8.) * .4; col = col * (.88 + .24 * mot)[:, None]
        sway = np.zeros(len(v))
        if s.leaves: v, n, f, col, ao, glow, rough = s.leaves(v, n, f, col, ao, glow, rough)
        return v, n, f, col, ao, glow, rough

# ---- Lesser Legends palette (docs/design/visual-identity.md)
CREAM, CLAY, SUN = '#fff0c9', '#e75b3a', '#ffc83d'
def vgrad(a, b, y0, y1):
    A, B = rgb(a), rgb(b); return lambda p: A + (B - A) * sstep(y0, y1, p[..., 1])[..., None]
def hexprism(inr, h, rd=.05):            # pointy corners on the z axis, top at y=0
    def f(p):
        d = np.full(p.shape[:-1], -9.)
        for i in range(3): a = i * np.pi / 3; d = np.maximum(d, np.abs(p[..., 0] * np.cos(a) + p[..., 2] * np.sin(a)))
        q = np.stack([d - (inr - rd), np.abs(p[..., 1] + h / 2) - (h / 2 - rd)], -1)
        return length(np.maximum(q, 0)) + np.minimum(q.max(-1), 0) - rd
    return f, float(np.hypot(inr * 1.2, h))
def column(h, r, flutes=12):             # fluted column drum, base at y=0
    def f(p):
        q = np.hypot(p[..., 0], p[..., 2]); a = np.arctan2(p[..., 2], p[..., 0])
        return np.maximum(q - r + .014 * np.cos(a * flutes), np.abs(p[..., 1] - h / 2) - h / 2) - .012
    return f, float(np.hypot(h, r))

def tile(seed):
    """One board hex: a column of island rock. The top surface is drawn by the tile shader in board/paint.ts."""
    s = Sculpt(.035, 700, ground=False, edge=.5, ao=.6)
    def color(p):
        y = p[..., 1]; return (rgb('#4f4470') + (rgb('#ecd6ac') - rgb('#4f4470')) * sstep(-1.25, -.15, y)[..., None]) * (.9 + .16 * (np.sin(y * 15 + seed * 2 + noise(p * 1.3) * 5) > 0))[..., None]
    s.add(hexprism(.845, 1.45), color); return s

LIME = lambda y0=0., y1=1.4: vgrad('#c9b596', CREAM, y0, y1)
def flowers(s, pts, seed):               # bougainvillea
    g = np.random.default_rng(seed)
    for x, y, z in pts:
        s.add(sphere(.16), vgrad('#3d7a35', '#8bc44a', y - .1, y + .2), (x, y, z), k=.06)
        for i in range(7): s.add(sphere(.05), '#f04fa6' if i % 3 else '#ff8fd0', (x + g.normal() * .11, y + abs(g.normal()) * .1 + .05, z + g.normal() * .11), k=.01)
def ruinA():
    """Broken fluted column with a fallen drum."""
    s = Sculpt(.022, 4500); s.add(box(.4, .07, .4, .03), LIME(), (0, .07, 0)).add(box(.34, .05, .34, .03), LIME(), (0, .17, 0))
    for i, (h, dx, ry) in enumerate(((.42, 0, 0), (.4, .02, .4), (.34, -.02, .9))): s.add(column(h, .27 - .01 * i), LIME(), (dx, .22 + sum((.42, .4, .34)[:i]) + .012 * i, 0), ry=ry, k=.004)
    s.cut(rock(5, .5, .3, .5), '#e4d2b0', pos=(.14, 1.62, .05), rz=.5)
    s.add(column(.36, .26), LIME(0, .6), (.52, .26, .5), rz=np.pi / 2, ry=.5, k=.01); s.add(rock(7, .16, .12, .14), LIME(0, .4), (-.5, .08, .45)); s.add(rock(8, .1, .08, .1), LIME(0, .4), (-.3, .06, .62))
    flowers(s, ((-.42, .14, -.3), (.36, .12, -.4)), 1); return s
def ruinB():
    """Remains of a limestone wall."""
    s = Sculpt(.022, 4500); g = np.random.default_rng(3)
    for x, y, z, w, h in ((-.36, .19, 0, .3, .18), (.3, .19, .05, .34, .18), (-.05, .55, .02, .36, .17), (.5, .5, -.02, .16, .12), (-.3, .88, 0, .22, .15), (.12, .85, .04, .15, .11)):
        s.add(box(w, h, .24, .045), LIME(0, 1.1), (x, y, z), ry=g.uniform(-.12, .12), rz=g.uniform(-.04, .04))
    s.add(box(.2, .12, .16, .04), LIME(0, .5), (.25, .1, .52), ry=.6, rz=.25); s.add(rock(11, .13, .1, .12), LIME(0, .4), (-.48, .08, .45))
    for i in range(5): s.cut(box(.035, .035, .05, .01), '#3f68de', pos=(-.2 + i * .1, .56, .26), rz=.78)          # worn cobalt meander
    flowers(s, ((.55, .7, .1), (-.55, .42, -.1), (.0, 1.05, -.05)), 2); return s
def urn():
    """Monumental painted amphora, half sunk and leaning."""
    s = Sculpt(.02, 9000); M = rot(rz=.2, rx=-.1); c = V(0, .1, 0); at = lambda *o: tuple(c + M @ V(*o)); ink = rgb('#2a1d2e'); clay = rgb('#e2683e'); cream = rgb(CREAM)
    def paint(p):
        q = (p - c) @ M; y = q[..., 1]; a = np.arctan2(q[..., 2], q[..., 0]); band = (y > .5) & (y < .8); key = y > 0
        col = np.where(band[..., None], np.where(key[..., None], ink, clay * 1.08), clay * (.82 + .3 * sstep(0, 1.2, y))[..., None]); return col
    s.add(ellip(.52, .68, .52), paint, at(0, .55, 0), M=M, rough=.45); s.add(cone(.3, .26, .17, .04), paint, at(0, 1.08, 0), M=M, k=.08, rough=.45); s.add(torus(.24, .06), '#2a1d2e', at(0, 1.4, 0), M=M @ rot(rx=np.pi / 2), rough=.4)
    for x in (-1, 1): s.add(torus(.17, .045, 1), '#2a1d2e', at(x * .36, 1.14, 0), M=M, rough=.4)
    for y, R in ((.47, .5), (.83, .46)): s.add(torus(R, .04), CREAM, at(0, y, 0), M=M @ rot(rx=np.pi / 2), k=.004, rough=.5)
    s.add(rock(21, .2, .08, .17), '#e2683e', (.62, .07, .42), ry=.5); s.add(rock(22, .12, .06, .1), '#d4502f', (.42, .05, .62)); flowers(s, ((-.55, .12, .3),), 3); return s
def olive():
    s = Sculpt(.03, 4000, edge=.25); lo, hi, lt = rgb('#3c7a3a'), rgb('#9fd05a'), rgb('#d8ee86')
    def leafy(p): c = lo + (hi - lo) * sstep(.95, 1.9, p[..., 1])[..., None]; return c + (lt - c) * (sstep(.56, .6, noise(p * 6.5)) * sstep(1.2, 1.6, p[..., 1]))[..., None]
    bark = vgrad('#5f4d47', '#b09a7c', 0, 1.1); gn = lambda p: .05 * (noise(p * 6) - .5)
    s.add(capsule((0, 0, 0), (.08, .55, .03), .2, .13), bark, disp=gn, k=.05); s.add(capsule((.08, .55, .03), (-.22, 1.0, 0), .11, .07), bark, disp=gn, k=.05); s.add(capsule((.08, .55, .03), (.34, .98, .12), .1, .06), bark, disp=gn, k=.05)
    for x, z in ((.22, .1), (-.2, .12), (.02, -.22)): s.add(capsule((x * .4, .12, z * .4), (x, -.02, z), .09, .05), bark, k=.06)
    for x, y, z, r in ((-.3, 1.3, 0, .46), (.42, 1.28, .12, .42), (.05, 1.62, -.05, .48), (.1, 1.2, .42, .34), (-.05, 1.25, -.42, .36), (-.5, 1.62, .1, .3), (.5, 1.66, -.08, .3)):
        s.add(sphere(r), leafy, (x, y, z), k=.1, disp=lambda p: -.11 * noise(p * 5.))
    return s
def tuft():
    """Low grass and two flowers for tile corners. Low enough to never hide a figure."""
    s = Sculpt(.016, 260, ao=.4, edge=.2); g = np.random.default_rng(6)
    for i in range(7): a = i * .9; d = g.uniform(.05, .16); s.add(capsule((np.cos(a) * .04, 0, np.sin(a) * .04), (np.cos(a) * d, g.uniform(.14, .26), np.sin(a) * d), .034, .014), vgrad('#4f9a3c', '#c6e86a', 0, .24), k=.01)
    for x, z, c in ((.1, .05, '#ff7ac8'), (-.08, -.06, '#fff6e0')): s.add(capsule((x * .5, 0, z * .5), (x, .26, z), .016), '#6fae45'); s.add(sphere(.045), c, (x, .29, z)); s.add(sphere(.02), SUN, (x, .325, z))
    return s
def boat():
    s = Sculpt(.024, 3500, ground=False)
    s.add(ellip(.8, .5, .36), vgrad('#6b3a22', '#c07a42', -.1, .35), (0, .3, 0)).cut(box(1, .3, 1, .01), '#8a5530', pos=(0, .66, 0)).cut(ellip(.66, .34, .27), '#a0683c', pos=(0, .42, 0))
    s.add(capsule((0, .05, 0), (0, 1.6, 0), .045, .03), '#7a4a2c')
    def sail(p):
        x, y = p[..., 0], p[..., 1]; z = p[..., 2] - .16 * np.sin(np.clip((x + .05) / .75, 0, 1) * np.pi) * np.clip(1.3 - y, 0, 1)
        return np.maximum(np.maximum(np.abs(z) - .03, np.maximum(.06 - x, -y)), (x * 1.5 + y - 1.12) * .55)
    A, B = rgb(CREAM), rgb('#3156c8')
    s.add((sail, 1.2), lambda p: np.where((np.mod(p[..., 1], .42) < .21)[..., None], A, B), (0, .42, 0), k=.005); s.add(box(.14, .06, .02, .01), CLAY, (.14, 1.6, 0)); return s
# ---- the sea chart (board/chart.ts): the home port, the islands' landmarks and King Braggas's flagship
WHITE = lambda y0=0., y1=.9: vgrad('#d9cbb8', '#fffaf0', y0, y1)
def gable(w, d, h, r=.025):               # a pitched roof: ridge along x at height h, eaves at y=0, half-depth d
    k = np.hypot(h, d)
    def f(p): return np.maximum(np.maximum(np.abs(p[..., 0]) - w, -p[..., 1]), (np.abs(p[..., 2]) * h + p[..., 1] * d - h * d) / k) - r
    return f, float(np.hypot(np.hypot(w, d), h))
def villa(seed, roof, tile='#d9613b'):
    """A town house of the home port on a stone footing that reaches down a slope: whitewashed walls, cobalt door and
    shutters, and a terracotta roof with tile courses (roof='gable'), or a flat roof with a parapet (roof='flat')."""
    g = np.random.default_rng(seed + 40); w, d, h = g.uniform(.34, .46), g.uniform(.28, .36), g.uniform(.34, .46)
    s = Sculpt(.02, 700)
    s.add(box(w + .05, .25, d + .05, .03), LIME(-.4, .1), (0, -.2, 0))
    s.add(box(w, h, d, .025), WHITE(0, h * 2), (0, h, 0), k=.01)
    if roof == 'gable':
        tiles = lambda p: rgb(tile) * (.84 + .16 * (np.mod(np.abs(p[..., 2]) * 13, 1) > .45) + .1 * noise(p * 9))[..., None]
        s.add(gable(w + .09, d + .1, .2), tiles, (0, h * 2 - .01, 0), k=.004, rough=.9)
        s.add(box(w + .09, .022, .03, .01), '#8f3f2c', (0, h * 2 + .19, 0), k=.003)
        if seed % 2: s.add(box(.05, .1, .05, .012), WHITE(h * 2, h * 2 + .3), (w * .5, h * 2 + .22, -d * .3))
    else:
        s.add(box(w + .025, .035, d + .025, .015), '#f4ecdf', (0, h * 2 + .02, 0))
        s.cut(box(w - .05, .05, d - .05, .01), '#efe4d0', pos=(0, h * 2 + .08, 0))
        if seed % 3 == 0: s.add(sphere(.15), vgrad('#2346b0', '#4f7ef0', h * 2, h * 2 + .2), (w * .35, h * 2, 0), k=.02, rough=.4)
        else: flowers(s, ((-w * .6, h * 2 + .06, d * .5),), seed)
    s.cut(box(.065, .11, .04, .012), '#2a3f9e', pos=(-w * .35, .11, d))
    for x in (w * .3,) if w < .4 else (w * .1, w * .55):
        s.add(box(.05, .055, .012, .008), '#3156c8', (x, h * 1.25, d + .01), k=.003)
    if seed % 4 == 1: s.add(box(.07, .03, .16, .01), LIME(0, .5), (w + .07, h * .9, d * .3)); s.add(box(.07, .03, .1, .01), LIME(0, .5), (w + .07, h * .45, -d * .2))
    if seed % 3 == 1: flowers(s, ((w * .85, .1, d + .05),), seed + 7)
    return s
def skiff():
    """A player's ship on the sea chart: a chunky little galley with a curled stern, an eye on the bow, and a square
    sail. Its cobalt (the band under the rail and the sail) is repainted in the hero's colour. The model is simplified
    hard, so each part has one colour: a pattern on the sail would smear across its few big triangles."""
    s = Sculpt(.02, 900, ground=False, edge=.2); W = vgrad('#5e321e', '#b97440', -.05, .45); C = rgb('#3156c8')
    wood = lambda p: np.where(((p[..., 1] > .19) & (p[..., 1] < .29))[..., None], C, W(p))
    s.add(ellip(.8, .34, .29), wood, (0, .3, 0)).cut(box(1, .3, 1, .01), '#8a5530', pos=(0, .6, 0)).cut(ellip(.68, .26, .22), '#c99860', pos=(0, .45, 0))
    s.add(capsule((.66, .4, 0), (.9, .76, 0), .07, .045), W, k=.04); s.add(torus(.1, .04), '#9a5c32', (.86, .86, 0), k=.02)
    s.add(capsule((-.68, .38, 0), (-.92, .58, 0), .06, .035), W, k=.04)
    for z in (-1, 1): s.add(sphere(.065), CREAM, (-.58, .36, z * .22), k=.004); s.add(sphere(.032), '#17162f', (-.61, .36, z * .27), k=.002)
    s.add(capsule((.12, .1, 0), (.12, 1.72, 0), .04, .03), '#6b4a30')
    s.add(capsule((.1, 1.62, 0), (.78, 1.5, 0), .025), '#6b4a30')
    def sail(p):
        x, y = p[..., 0], p[..., 1]; z = p[..., 2] - .13 * np.sin(np.clip((x - .14) / .6, 0, 1) * np.pi) * np.clip(1.6 - y, 0, 1)
        return np.maximum(np.maximum(np.abs(z) - .025, np.maximum(.16 - x, x - .76 + (1.6 - y) * .08)), np.maximum(.68 - y, y - 1.58))
    s.add((sail, 1.3), '#3156c8', (0, 0, 0), k=.004, rough=.85)
    return s
def windmill():
    """A whitewashed windmill on the hill above the port, its sails turned to the sea."""
    s = Sculpt(.022, 2200); s.add(cone(1.0, .34, .28, .03), WHITE(0, 1.), (0, 0, 0))
    s.add(cone(.34, .31, .02, .03), vgrad('#a8743f', '#d9a45a', 1., 1.3), (0, .98, 0), rough=.7)
    s.cut(box(.07, .12, .05, .012), '#2a3f9e', pos=(0, .12, .3)); s.add(sphere(.06), '#5a3420', (0, 1.0, .33))
    for i in range(6):
        a = i * np.pi / 3; M = rot(rz=a)
        s.add(capsule((0, 0, 0), (0, .62, 0), .016), '#6b4a30', (0, 1.0, .36), M=M, k=.003)
        c = np.array([0., 1.0, .37]) + M @ V(.07, .4, 0); s.add(box(.07, .2, .008, .006), '#fbf1dc', tuple(c), M=M, k=.002)
    return s
def cypress():
    """A tall dark cypress, the island's exclamation mark."""
    s = Sculpt(.025, 420, edge=.2); lo, hi = rgb('#24492f'), rgb('#5c8a3c')
    leafy = lambda p: lo + (hi - lo) * (sstep(.1, 1.6, p[..., 1]) * .6 + .4 * sstep(.45, .65, noise(p * 7)))[..., None]
    s.add(capsule((0, 0, 0), (0, .2, 0), .05), '#5f4d47')
    s.add(ellip(.2, .78, .2), leafy, (0, .9, 0), k=.05, disp=lambda p: -.05 * noise(p * 8.))
    s.add(ellip(.13, .3, .13), leafy, (0, 1.6, 0), k=.12, disp=lambda p: -.04 * noise(p * 8.))
    return s
def chapel():
    """White chapel with a blue dome."""
    s = Sculpt(.024, 1100); s.add(box(.4, .4, .4, .03), WHITE(0, .8), (0, .4, 0)); s.add(cone(.12, .3, .3, .02), WHITE(.7, 1.), (0, .8, 0))
    s.add(sphere(.3), vgrad('#2346b0', '#4f7ef0', .9, 1.2), (0, .92, 0), k=.03, rough=.4); s.add(capsule((0, 1.2, 0), (0, 1.36, 0), .025), SUN, glow=.2)
    s.cut(box(.09, .16, .05, .02), '#2a3f9e', pos=(0, .16, .4)); return s
def lighthouse():
    """Lighthouse at the end of the breakwater, its lamp lit."""
    s = Sculpt(.024, 1400); band = lambda p: np.where((np.mod(p[..., 1], .5) < .17)[..., None], rgb(CLAY), rgb('#fffaf0'))
    s.add(box(.5, .12, .5, .05), LIME(0, .3), (0, .12, 0)); s.add(cone(1.7, .36, .24, .03), band, (0, .2, 0))
    s.add(torus(.32, .05), '#2a2650', (0, 1.92, 0), rx=np.pi / 2); s.add(cone(.3, .2, .2, .02), '#ffe08a', (0, 1.92, 0), glow=1, rough=.3)
    s.add(cone(.26, .27, .02, .02), CLAY, (0, 2.22, 0)); return s
def well():
    """The ruined well at the heart of King Braggas's court."""
    s = Sculpt(.024, 1500); g = np.random.default_rng(9)
    s.add(torus(.5, .17, 1.4), LIME(0, .5), (0, .2, 0), rx=np.pi / 2, k=.03); s.cut(cone(.5, .36, .36, .02), '#17306e', pos=(0, -.1, 0))
    for i in range(9): a = i * .7 + g.uniform(-.2, .2); s.add(rock(30 + i, .12, .08, .1), LIME(0, .5), (np.cos(a) * .52, .4, np.sin(a) * .52), k=.02)
    for x in (-.55, .55): s.add(box(.06, .42, .06, .02), '#7a4a2c', (x, .62, 0))
    s.add(box(.66, .05, .06, .02), '#7a4a2c', (0, 1.04, 0)); s.add(box(.1, .12, .1, .02), CLAY, (.12, .8, 0), rz=.3); return s
def throne():
    """King Braggas's throne, with the stolen sun-disc behind it."""
    s = Sculpt(.024, 1800)
    s.add(box(.7, .08, .55, .03), LIME(0, .4), (0, .08, 0)).add(box(.55, .08, .42, .03), LIME(0, .4), (0, .22, .05))
    s.add(box(.36, .2, .3, .04), WHITE(.2, .7), (0, .5, 0)).add(box(.38, .55, .09, .04), WHITE(.3, 1.4), (0, .98, -.24))
    s.add(box(.3, .05, .24, .03), '#7b3fe4', (0, .72, .02), rough=.5)
    for x in (-.4, .4): s.add(box(.06, .2, .26, .03), '#7b3fe4', (x, .8, 0), rough=.5)
    s.add(cone(.06, .5, .5, .02), SUN, (0, 1.55, -.36), rx=np.pi / 2, glow=.45, rough=.3)
    for i in range(12): a = i * np.pi / 6; s.add(cone(.04, .08, .01, .01), SUN, (np.cos(a) * .58, 1.55 + np.sin(a) * .58, -.38), M=rot(rx=np.pi / 2) @ rot(rz=a - np.pi / 2) , glow=.45)
    return s
def flagship():
    """King Braggas's flagship: a long dark galley with a violet and gold sail and a bronze ram."""
    s = Sculpt(.03, 2600, ground=False)
    s.add(ellip(1.25, .5, .44), vgrad('#2a1d2e', '#5a2f6a', -.1, .4), (0, .3, 0)).cut(box(1.5, .3, 1, .01), '#3a2440', pos=(0, .66, 0)).cut(ellip(1.08, .34, .34), '#6b3a22', pos=(0, .42, 0))
    s.add(capsule((1.05, .25, 0), (1.5, .2, 0), .09, .04), '#d9a44a', rough=.3); s.add(sphere(.12), SUN, (-1.1, .68, 0), glow=.2)
    for x in (-.45, .45): s.add(capsule((x, .05, 0), (x, 1.9, 0), .05, .035), '#5a3420')
    def sail(p):
        x, y = p[..., 0], p[..., 1]; z = p[..., 2] - .14 * np.cos(np.clip(x / .5, -1, 1) * np.pi / 2) * np.clip(1.4 - y, 0, 1)
        return np.maximum(np.maximum(np.abs(z) - .03, np.abs(x) - .5), np.abs(y - .62) - .5)
    A, B = rgb(SUN), rgb('#7b3fe4')
    for x in (-.45, .45): s.add((sail, 1.2), lambda p: np.where((np.mod(p[..., 0] + 2, .3) < .15)[..., None], A, B), (x + .02, .7, 0), k=.005)
    for x in (-.45, .45): s.add(box(.16, .07, .02, .01), '#7b3fe4', (x + .16, 1.88, 0))
    return s
def fewer(s, tris):
    """The same model with fewer triangles, for the sea chart, which shows it small and many times."""
    s.tris = tris; return s
def searock():
    s = Sculpt(.035, 700, ground=False)
    for i, (x, z, w, h) in enumerate(((0, 0, .42, .5), (.42, .08, .3, .4), (-.38, .05, .32, .42))): s.add(rock(160 + i, w, h, w), vgrad('#4a416e', '#cdb693', -.3, .5), (x, 0, z), k=.04)
    return s
def cloud(seed):
    s = Sculpt(.07, 1600, ground=False, edge=0, ao=.8); g = np.random.default_rng(seed); n = 7
    for i in range(n): t = i / (n - 1) - .5; r = (1.1 - 1.6 * t * t) * g.uniform(.75, 1.1); s.add(sphere(r), vgrad('#b9b4ee', '#ffffff', -.2, .9), (t * 5.2, r * .55 + g.uniform(0, .3), g.normal() * .25), k=.35)
    s.cut(box(5, 1, 3, .01), '#b9b4ee', pos=(0, -1.05, 0), k=.15); return s

MODELS = {'tileA': lambda: tile(1), 'tileB': lambda: tile(2),
  'ruinA': ruinA, 'ruinB': ruinB, 'urn': urn, 'olive': olive, 'tuft': tuft, 'boat': boat, 'searock': searock, 'cloudA': lambda: cloud(1), 'cloudB': lambda: cloud(2),
  'chapel': chapel,
  'lighthouse': lighthouse, 'well': well, 'throne': throne, 'flagship': flagship,
  'villaA': lambda: fewer(villa(1, 'gable', '#d2633f'), 420), 'villaB': lambda: fewer(villa(2, 'flat'), 420), 'villaC': lambda: fewer(villa(3, 'gable', '#b9573f'), 420),
  'villaD': lambda: fewer(villa(4, 'flat'), 420), 'villaE': lambda: fewer(villa(5, 'gable', '#df8250'), 420), 'villaF': lambda: fewer(villa(6, 'flat'), 420),
  'windmill': lambda: fewer(windmill(), 1100), 'cypress': lambda: fewer(cypress(), 220), 'skiff': lambda: fewer(skiff(), 420), 'tuftS': lambda: fewer(tuft(), 120), 'searockS': lambda: fewer(searock(), 160),
  'oliveS': lambda: fewer(olive(), 300), 'urnS': lambda: fewer(urn(), 500), 'ruinAS': lambda: fewer(ruinA(), 500), 'ruinBS': lambda: fewer(ruinB(), 500)}

def build(name):
    t = time.time(); v, n, f, col, ao, glow, rough = MODELS[name]().mesh()
    srgb = np.clip(np.where(col <= .0031308, col * 12.92, 1.055 * np.maximum(col, 1e-9) ** (1 / 2.4) - .055), 0, 1)
    nb = (np.clip(np.c_[n, np.zeros(len(n))], -1, 1) * 127).astype(np.int8); cb = (np.c_[srgb, ao] * 255).astype(np.uint8); fb = (np.c_[glow, rough, np.zeros((len(v), 2))] * 255).clip(0, 255).astype(np.uint8)
    with open(os.path.join(OUT, name + '.bin'), 'wb') as o:
        o.write(np.array([len(v), len(f) * 3], np.uint32).tobytes() + v.astype(np.float32).tobytes() + nb.tobytes() + cb.tobytes() + fb.tobytes() + f.astype(np.uint32).tobytes())
    return f'{name}: {len(f)} triangles, height {v[:,1].max():.2f}, {time.time()-t:.0f}s'
if __name__ == '__main__':
    os.makedirs(OUT, exist_ok=True)
    with ProcessPoolExecutor(8) as ex:
        for r in ex.map(build, sys.argv[1:] or MODELS): print(r, flush=True)
