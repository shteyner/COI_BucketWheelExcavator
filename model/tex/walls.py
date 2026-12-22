"""Profiled sheet of the garage: 4 x 4 m per tile, ribs run along V. Light for the walls, dark for the roof.

py -3 model/tex/walls.py          -> model/tex/kit/{wall,roof}_{albedo,normal,smooth}.png
"""
import os

import numpy as np
from PIL import Image

N, RIBS, SHEETS = 1024, 16, 2
KIT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "kit")
v, u = np.mgrid[0:N, 0:N] / N


def blur(x, sx, sy):
    f = np.fft.fftfreq(N)
    gx, gy = np.exp(-2 * (np.pi * sx * f) ** 2), np.exp(-2 * (np.pi * sy * f) ** 2)
    return np.fft.ifft2(np.fft.fft2(x) * gy[:, None] * gx[None, :]).real


def step(x, lo, hi):
    x = np.clip((x - lo) / (hi - lo), 0, 1)
    return x * x * (3 - 2 * x)


def make(name, colour, seed, dirt_k):
    rng = np.random.default_rng(seed)

    def noise(sx, sy=None):
        x = blur(rng.standard_normal((N, N)), sx, sx if sy is None else sy)
        return x / x.std()

    c = np.abs((u * RIBS) % 1 - 0.5) * 2                                  # 0 on the crest of a rib, 1 in the middle of the pan
    rib = 1 - step(c, 0.38, 0.62)
    s = (v * SHEETS) % 1
    lap = np.exp(-((np.minimum(s, 1 - s) / 0.006) ** 2))                  # overlap of two sheets
    r = np.hypot((((u * RIBS) % 2) - 1.5) / RIBS, (np.abs(s - 0.5) - 0.455) / SHEETS) * N
    screw = 1 - step(r, 3, 5)
    h = blur(1.0 * rib - 0.35 * lap + 0.3 * screw + 0.02 * noise(20), 1.5, 1.5)
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 7
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 7
    n = np.dstack([-dx, dy, np.ones_like(h)])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    streak = step(noise(3, 90), 0.5, 2.4) * (0.8 + 0.2 * step(noise(60), -0.5, 1.0))
    dirt = np.clip(0.55 * streak + 0.3 * lap + 0.06 * step(noise(50), 0.3, 2.0), 0, 1) * dirt_k
    rust = np.clip(step(noise(4, 14), 2.3, 3.2) + 0.4 * screw * step(noise(70), 0.2, 1.2), 0, 1)
    rgb = np.array(colour, float) * (1 + 0.02 * noise(1) + 0.008 * noise(40))[..., None]
    rgb *= (0.86 + 0.14 * rib - 0.1 * lap)[..., None]                     # the pans are a little darker
    rgb = rgb * (1 - dirt[..., None]) + dirt[..., None] * np.array([88, 80, 68.0])
    rgb = rgb * (1 - 0.7 * rust[..., None]) + 0.7 * rust[..., None] * np.array([104, 66, 40.0])
    smooth = np.clip(0.36 - 0.2 * dirt - 0.2 * rust + 0.01 * noise(3), 0.08, 0.5)
    for x, m in ((rgb, "albedo"), ((n * 0.5 + 0.5) * 255, "normal"), (smooth * 255, "smooth")):
        Image.fromarray(np.clip(x, 0, 255).astype(np.uint8)).save(os.path.join(KIT, f"{name}_{m}.png"))


make("wall", (158, 156, 148), 7, 0.6)
make("roof", (84, 88, 92), 8, 0.5)
print("walls drawn")
