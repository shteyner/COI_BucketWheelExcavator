"""Canvas of the tarpaulin over the parts on a truck: 2 x 2 m per tile, folds run along V.

py -3 model/tex/tarp.py          -> model/tex/kit/tarp_{albedo,normal,smooth}.png
"""
import os

import numpy as np
from PIL import Image

N = 512
KIT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "kit")
rng = np.random.default_rng(21)
v, u = np.mgrid[0:N, 0:N] / N


def noise(sx, sy=None):
    f = np.fft.fftfreq(N)
    gx, gy = np.exp(-2 * (np.pi * sx * f) ** 2), np.exp(-2 * (np.pi * (sx if sy is None else sy) * f) ** 2)
    x = np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * gy[:, None] * gx[None, :]).real
    return x / x.std()


folds = 0.55 * noise(14, 60) + 0.35 * noise(30, 22) + 0.2 * noise(7, 9)
weave = np.sin(2 * np.pi * u * 128) * np.sin(2 * np.pi * v * 128)
seam = np.exp(-((np.abs(u - 0.5) / 0.006) ** 2))                          # two widths of cloth are sewn together
h = 5.0 * folds + 0.18 * weave + 1.4 * seam
dx, dy = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.9, (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.9
n = np.dstack([-dx, dy, np.ones_like(h)])
n /= np.linalg.norm(n, axis=2, keepdims=True)
dust = np.clip(0.5 + 0.35 * noise(40) + 0.15 * noise(6), 0, 1)[..., None]
rgb = np.array([88, 98, 76.0]) * (1 + 0.05 * folds + 0.035 * weave - 0.1 * seam + 0.02 * noise(1))[..., None]
rgb = rgb * (1 - 0.35 * dust) + 0.35 * dust * np.array([128, 118, 96.0])
smooth = np.clip(0.2 - 0.08 * dust[..., 0] + 0.02 * noise(3), 0.05, 0.4)
for x, m in ((rgb, "albedo"), ((n * 0.5 + 0.5) * 255, "normal"), (smooth * 255, "smooth")):
    Image.fromarray(np.clip(x, 0, 255).astype(np.uint8)).save(os.path.join(KIT, f"tarp_{m}.png"))
print("tarp drawn")
