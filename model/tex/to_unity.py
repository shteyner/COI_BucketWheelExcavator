#!/usr/bin/env python3
"""Textures of the kit -> unity/Assets/BucketWheelExcavator/Textures as BWE_<name>_albedo, _normal, _ms.

ms: R metal, G glow, A smoothness, as the vehicle materials of the game have it. The belt is turned by 90 degrees: the
game moves textures along U only. Normal maps are re-centred, and their tilt is limited: the shader breaks at the rim.
"""
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__)).replace("\\", "/") + "/"
DST = HERE + "../../unity/Assets/BucketWheelExcavator/Textures/"
KIT = {"yellow": 0.1, "dark": 0.1, "steel": 0.6, "belt": 0.0, "track": 0.3, "concrete": 0.0, "wall": 0.2, "roof": 0.2,
       "gravel": 0.0, "ceramic": 0.0, "tarp": 0.0}          # metal, as MAPS in blender/texture.py
# colour, metal, glow, smoothness
FLAT = {"black": ((32, 32, 32), 0.0, 0, 0.3), "wood": ((111, 89, 65), 0.0, 0, 0.1),
        "glass": ((22, 30, 36), 0.0, 0, 0.9), "void": ((6, 6, 6), 0.0, 0, 0.1), "lamp": ((225, 215, 185), 0.0, 16, 0.6)}      # the game multiplies the glow by 20, at night by 40
MAX_TILT = 0.7


def turned(a):
    """Swaps U and V (V grows upwards in the picture)."""
    return np.flipud(np.swapaxes(np.flipud(a), 0, 1))


def save(name, albedo, normal, ms):
    for kind, a in (("albedo", albedo), ("normal", normal), ("ms", ms)):
        Image.fromarray(np.ascontiguousarray(a)).save(f"{DST}BWE_{name}_{kind}.png")


def main():
    os.makedirs(DST, exist_ok=True)
    for name, metal in KIT.items():
        a = np.asarray(Image.open(f"{HERE}kit/{name}_albedo.png").convert("RGB"))
        n = np.asarray(Image.open(f"{HERE}kit/{name}_normal.png").convert("RGB")).astype(np.float32)
        s = np.asarray(Image.open(f"{HERE}kit/{name}_smooth.png").convert("L"))
        if name == "belt":
            a, n, s = turned(a), turned(n)[..., [1, 0, 2]], turned(s)
        xy = (n[..., :2] - n[..., :2].mean(axis=(0, 1))) / 127.5
        xy *= np.minimum(1.0, MAX_TILT / np.maximum(np.linalg.norm(xy, axis=2, keepdims=True), 1e-6))
        z = np.sqrt(1.0 - (xy ** 2).sum(axis=2, keepdims=True))
        n = np.clip((np.concatenate([xy, z], axis=2) + 1.0) * 127.5, 0, 255).astype(np.uint8)
        ms = np.dstack([np.full_like(s, round(metal * 255)), np.zeros_like(s), np.zeros_like(s), s])
        save(name, a, n, ms)
        print(name, a.shape[:2])
    for name, (rgb, metal, glow, smooth) in FLAT.items():
        full = np.ones((8, 8, 1), np.float32)
        save(name, (full * rgb).astype(np.uint8), (full * (128, 128, 255)).astype(np.uint8),
             (full * (metal * 255, glow, 0, smooth * 255)).astype(np.uint8))


main()
