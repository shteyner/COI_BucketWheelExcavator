"""Texture of the crawler band: four interlocking shoes per tile, U runs along the band (it scrolls when driving), V across.
V 0..EDGE and 1-EDGE..1 are the sides of the band, the rest is its face.

py -3 model/tex/tracks.py          -> model/tex/kit/track_{albedo,normal,smooth}.png
"""
import os

import numpy as np
from PIL import Image

N, OUT, SHOES, EDGE = 1024, 512, 4, 0.08
KIT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "kit")
rng = np.random.default_rng(35)
v, u = np.mgrid[0:N, 0:N] / N
t = (v - EDGE) / (1 - 2 * EDGE) * 2 - 1                                  # -1..1 across the face
a = np.abs(t)


def blur(x, s):
    """Gaussian that wraps around, s in pixels."""
    f = np.fft.fftfreq(N)
    g = np.exp(-2 * (np.pi * s * f) ** 2)
    return np.fft.ifft2(np.fft.fft2(x) * g[:, None] * g[None, :]).real


def noise(s):
    x = blur(rng.standard_normal((N, N)), s)
    return x / x.std()


def step(x, lo, hi):
    x = np.clip((x - lo) / (hi - lo), 0, 1)
    return x * x * (3 - 2 * x)


def off(cx):
    """Distance along the shoe from the place cx, in shoes."""
    return np.abs((c - cx + 0.5) % 1 - 0.5)


def box(cx, hx, ct, ht):
    return np.maximum(off(cx) / hx, np.abs(t - ct) / ht)


# joint between two shoes: straight at the ends, fingers in the middle
finger = np.select([a > 0.72, a > 0.54, a > 0.37, a > 0.19], [0.0, 0.2, -0.04, 0.2], -0.04)
shoe = np.floor(u * SHOES - 0.5 - finger) % SHOES
line = np.zeros((N, N))
for ax in (0, 1):
    d = shoe != np.roll(shoe, 1, ax)
    if ax == 0:
        d[0] = False
    line[d] = 1
gap = np.clip(blur(line, 3.0) * 11, 0, 1)
c = (u * SHOES) % 1                                                       # place on the shoe, joints at 0.5
wide = (a > 0.8) & (off(0.5) < 0.035)                                     # open slits at both ends of the joint
gap = np.maximum(gap, np.clip(blur(wide.astype(float), 1.5), 0, 1))
near = np.clip(blur(line, 12) * 16, 0, 1)

hole = 1 - step(box(0.56, 0.085, 0, 0.13), 0.88, 1.0)                     # opening for the drive teeth
pin = (1 - step(box(0.56, 0.085, 0, 0.045), 0.8, 1.0)) * hole              # hinge pin seen in it
pad = box(0.05, 0.13, 0, 0.17)                                            # raised pad
rim = step(pad, 0.76, 0.86) * (1 - step(pad, 0.94, 1.04))
bar = 1 - step(off(0.98), 0.035, 0.06)                                    # low grouser on both halves of the shoe
bar *= step(a, 0.26, 0.3) * (1 - step(a, 0.9, 0.94))
bolt, ring = np.zeros((N, N)), np.zeros((N, N))
for cx, ct in ((0.2, 0.6), (0.82, 0.6), (0.2, -0.6), (0.82, -0.6)):
    r = np.hypot(off(cx) / SHOES, (t - ct) * (1 - 2 * EDGE) / 2) * N
    bolt = np.maximum(bolt, 1 - step(r, 6, 9))
    ring = np.maximum(ring, step(r, 7, 10) * (1 - step(r, 13, 17)))
lip = np.exp(-(((a - 1.0) / 0.035) ** 2))                                 # worn corner of the band

height = 1.0 + 0.55 * bar + 0.4 * rim + 0.2 * ring - 1.6 * gap - 1.4 * hole + 0.9 * pin - 0.9 * bolt - 0.25 * lip
height += 0.035 * noise(2) + 0.05 * noise(14)
h = blur(height, 1.6)
k = 5.0
dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * k
dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * k
n = np.dstack([-dx, dy, np.ones_like(h)])                                 # rows run down, green points up
n /= np.linalg.norm(n, axis=2, keepdims=True)

wear = np.clip(0.75 * bar + 0.8 * rim + 0.4 * ring + 0.7 * lip + 0.5 * step(noise(26), 0.9, 2.2), 0, 1)
wear *= np.clip(0.75 + 0.3 * noise(5), 0, 1.2)
dirt = np.clip(0.75 * near + 0.45 * step(noise(40), 0.2, 1.8), 0, 1)
rgb = np.array([92, 91, 85.0]) * (1 + 0.05 * noise(1.5) + 0.05 * noise(9) + 0.05 * noise(45))[..., None]
rgb += wear[..., None] * np.array([38, 38, 37])
rgb = rgb * (1 - 0.35 * dirt[..., None]) + 0.35 * dirt[..., None] * np.array([70, 60, 45])
dark = np.clip(np.maximum(np.maximum(gap, 0.85 * hole * (1 - 0.7 * pin)), 0.8 * bolt), 0, 1)[..., None]
rgb = rgb * (1 - dark) + dark * np.array([14, 13, 12])
smooth = np.clip(0.30 + 0.22 * wear - 0.12 * dirt + 0.02 * noise(3), 0.08, 0.6) * (1 - 0.7 * dark[..., 0])


def save(x, name):
    Image.fromarray(np.clip(x, 0, 255).astype(np.uint8)).resize((OUT, OUT), Image.LANCZOS).save(os.path.join(KIT, name))


save(rgb, "track_albedo.png")
save((n * 0.5 + 0.5) * 255, "track_normal.png")
save(smooth * 255, "track_smooth.png")
print("mean colour", rgb.mean((0, 1)).round())
