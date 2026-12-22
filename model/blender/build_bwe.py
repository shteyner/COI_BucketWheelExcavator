"""Bucket wheel excavator. Runs inside Blender after parts.py (see model/make.py).

Axes: X = heading (the wheel is at +X), Y across, Z up, metres; 2 m = 1 tile. Moving parts and their pivots:
  BWE_TrackL, BWE_TrackR bands of the crawlers, children of the chassis; their texture runs
  BWE_Chassis            crawler frames, frame, slew ring, cable reel arm            (origin on the ground)
    BWE_Reel             cable reel                                         turns about Y
    BWE_Upper            platform, neck, house, cabin, counterweight         turns about Z
      BWE_Boom           digging boom with its belt                          pitches about Y at BOOM_P
        BWE_Wheel        bucket wheel                                        turns about Y
      BWE_Rear           loading boom with its belt                          turns about Z at REAR_P
"""
import math

import bmesh
import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

TRACK_Y, TRACK_L, TRACK_H, TRACK_W = 3.55, 10.6, 2.15, 1.75     # middle of a track, outer length, height, shoe width
RING_Z = 2.45                                                   # slew ring, bottom of the platform
DECK_Z = 3.45                                                   # walking level of the platform
BOOM_P = Vector((2.3, 0, 6.7))                                  # pitch axis of the digging boom
BOOM_LEN = 12.5                                                 # pivot -> wheel shaft
BOOM_PITCH = -8.0                                               # rest pose, degrees, down is negative
RAM_X = 5.6                                                     # rams: where they hold the boom, from the pivot
BELT_Y = -0.62                                                  # belt of the digging boom, beside the wheel
WHEEL_Y, WHEEL_R, DRUM_R, WHEEL_W = 0.88, 2.75, 1.75, 1.15       # wheel: middle plane, over the teeth, drum, width
BUCKETS = 8
REAR_P = Vector((-1.7, 0, 5.0))                                 # slew axis of the loading boom, right below the head of the first belt
REAR_LEN, REAR_PITCH = 12.4, 12.5                               # axis -> discharge, climb
REAR_SLEW = 45                                                  # the loading boom turns to a truck by this much to each side, degrees
REEL_P, REEL_R = Vector((-6.1, 0, 1.5)), 1.0                    # cable reel: must stay below the platform, which turns above it
SCALE = 1.2                                                     # all numbers of this file are multiplied by it at the end
WIDER = 0.5                                                     # the outer parts of the platform move out by this much to each side
LIFT = 0.3                                                      # the platform with all booms stands this much higher than drawn below

YE, DK, ST, RU, GL, VO, LA, TR = range(8)
PIECES = ("Chassis", "FrameL", "FrameR", "Platform", "Weight", "House", "Neck", "Cabin")     # of BWE_Chassis and BWE_Upper


def mats():
    return [material("BK_Yellow", (0.6, 0.38, 0.06), 0.5), material("BW_Dark", (0.06, 0.065, 0.07), 0.55),
            material("BK_Railing", (0.35, 0.36, 0.38), 0.45, 0.6), belt_mat(), glass_mat(), void_mat(),
            material("BW_Lamp", (0.95, 0.93, 0.85), 0.3), material("BW_Track", (0.1, 0.1, 0.09), 0.7, 0.3)]


def done(bm, name, col, pivot=(0, 0, 0), parent=None):
    """Object with its origin on the pivot (world position); the parent keeps the world position too."""
    pivot = Vector(pivot)
    bmesh.ops.translate(bm, verts=bm.verts, vec=-pivot)
    o = obj_from_bm(bm, name, col, mats())
    o.location = pivot
    if parent:
        bpy.context.view_layer.update()
        o.parent = parent
        o.matrix_parent_inverse = parent.matrix_world.inverted()
    return o


def add_plate(bm, prof, y0, y1, mat, m=None):
    """Plate with the outline prof (x, z), from y0 to y1."""
    a = [bm.verts.new(m @ Vector((x, y0, z)) if m else (x, y0, z)) for x, z in prof]
    b = [bm.verts.new(m @ Vector((x, y1, z)) if m else (x, y1, z)) for x, z in prof]
    for i in range(len(prof)):
        j = (i + 1) % len(prof)
        bm.faces.new((a[i], a[j], b[j], b[i])).material_index = mat
    bm.faces.new(a).material_index = mat
    bm.faces.new(b).material_index = mat


def mark(bm, piece):
    """What has been built since the last call belongs to this piece: a truck brings it to the assembly pad on its own, see build_station.py."""
    layer = bm.faces.layers.int.get("piece") or bm.faces.layers.int.new("piece")
    for f in bm.faces:
        if not f[layer]:
            f[layer] = 1 + PIECES.index(piece)


# ---- chassis -------------------------------------------------------------------------------------------------------
def add_track(bm, y):
    r = TRACK_H / 2 - 0.1
    half = TRACK_L / 2 - 0.1 - r
    for x in (-half, half):                                                        # sprocket and idler
        add_cyl(bm, (x, y - 0.32, r + 0.1), (x, y + 0.32, r + 0.1), r - 0.12, DK, 20)
        add_cyl(bm, (x, y - 0.62, r + 0.1), (x, y + 0.62, r + 0.1), 0.42, ST, 14)
    k = 7
    for i in range(k):
        x = -half + 0.75 + (2 * half - 1.5) * i / (k - 1)
        add_cyl(bm, (x, y - 0.5, 0.45), (x, y + 0.5, 0.45), 0.29, ST, 12)
    for x in (-1.7, 1.7):
        add_cyl(bm, (x, y - 0.4, TRACK_H - 0.36), (x, y + 0.4, TRACK_H - 0.36), 0.17, ST, 10)
    prof = [(-half + 0.35, 0.55), (half - 0.35, 0.55), (half - 0.1, 0.8), (half - 0.55, 1.62), (-half + 0.55, 1.62), (-half + 0.1, 0.8)]
    add_plate(bm, prof, y - 0.6, y + 0.6, YE)
    out = 1 if y > 0 else -1
    for i in range(6):                                                             # ribs on the outer side of the frame
        x = -half + 1.1 + (2 * half - 2.2) * i / 5
        lo, hi = sorted((y + out * 0.6, y + out * 0.68))
        add_box(bm, (x - 0.06, lo, 0.66), (x + 0.06, hi, 1.56), YE)
    m = T(-half, y - out * 0.62, r + 0.1) @ R("Z", -90 * out)                      # drive, inside the track
    add_cyl(bm, m @ Vector((0, 0, 0)), m @ Vector((0.55, 0, 0)), 0.5, DK, 14)


TRACK_TILES = 8                                                 # repeats of the band texture, four shoes each
TRACK_EDGE = 0.08                                               # part of the texture for each side of the band, see tex/tracks.py


def build_band(col, parent, name, y):
    """Band of a crawler: smooth, the shoes are in the texture. Moving U by 1 moves it by one tile = length / TRACK_TILES."""
    r, thick, w = TRACK_H / 2, 0.16, TRACK_W / 2
    half = TRACK_L / 2 - r
    path = [(-half + 2 * half * i / 6, 0.0) for i in range(7)]                     # (centre x, angle): top, front, bottom, rear
    path += [(half, math.pi * i / 14) for i in range(1, 15)]
    path += [(half - 2 * half * i / 6, math.pi) for i in range(1, 7)]
    path += [(-half, math.pi + math.pi * i / 14) for i in range(1, 15)]
    dist = [0.0]
    for (x0, a0), (x1, a1) in zip(path, path[1:]):
        dist.append(dist[-1] + abs(x1 - x0) + abs(a1 - a0) * (r - thick / 2))
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    rows = []
    for x, a in path[:-1]:                                                         # the last point is the first one again
        o, q = [(x + k * math.sin(a), r + k * math.cos(a)) for k in (r, r - thick)]
        rows.append([bm.verts.new((px, y + s * w, pz)) for (px, pz), s in ((o, -1), (o, 1), (q, 1), (q, -1))])
    e = TRACK_EDGE
    strips = ((e, 1 - e), (1 - e, 1.0), (1 - e, e), (0.0, e))                      # outer face, side, inner face, side
    for i in range(len(rows)):
        lo, hi = rows[i], rows[(i + 1) % len(rows)]
        u0, u1 = (d / dist[-1] * TRACK_TILES for d in dist[i:i + 2])
        for k, (v0, v1) in enumerate(strips):
            f = bm.faces.new((lo[k], hi[k], hi[(k + 1) % 4], lo[(k + 1) % 4]))
            f.material_index = TR
            for l, c in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                l[uv].uv = c
    return done(bm, name, col, parent=parent)


def build_chassis(col):
    bm = bmesh.new()
    for s in (-1, 1):
        add_track(bm, s * TRACK_Y)
        mark(bm, "FrameL" if s > 0 else "FrameR")
    add_prism(bm, (-2.6, -1.6, 2.6, 1.6), 0.95, (-2.1, -1.9, 2.1, 1.9), 2.1, DK)
    for x in (-2.4, 2.4):                                                          # cross beams on the track frames
        add_box(bm, (x - 0.5, -TRACK_Y - 0.35, 1.2), (x + 0.5, TRACK_Y + 0.35, 1.72), DK)
        for s in (-1, 1):
            add_box(bm, (x - 0.62, s * TRACK_Y - 0.5, 1.62), (x + 0.62, s * TRACK_Y + 0.5, 1.76), DK)
    add_cyl(bm, (0, 0, 2.05), (0, 0, 2.25), 2.15, DK, 40)
    add_cyl(bm, (0, 0, 2.25), (0, 0, RING_Z + LIFT), 1.95, ST, 40)
    for i in range(32):                                                            # bolts of the ring
        a = 2 * math.pi * i / 32
        p = Vector((2.06 * math.cos(a), 2.06 * math.sin(a), 2.25))
        add_cyl(bm, p, p + Vector((0, 0, 0.07)), 0.045, ST, 6)
    for s in (-1, 1):                                                              # arm of the cable reel
        add_beam(bm, (-2.3, s * 0.85, 1.5), (REEL_P.x - 0.25, s * 0.85, REEL_P.z), 0.22, 0.42, YE, h1=0.3)
        add_box(bm, (REEL_P.x - 0.3, s * 0.85 - 0.14, REEL_P.z - 0.22), (REEL_P.x + 0.3, s * 0.85 + 0.14, REEL_P.z + 0.22), DK)
    add_box(bm, (-4.1, -0.85, 1.42), (-3.85, 0.85, 1.72), YE)
    add_motor(bm, frame((REEL_P.x, 1.02, REEL_P.z), yaw=90) @ Matrix.Scale(0.42, 4), DK, ST, 0.9)
    # guide of the cable behind the reel
    for s in (-1, 1):
        add_beam(bm, (REEL_P.x - 0.2, s * 0.85, REEL_P.z), (REEL_P.x - 1.4, s * 0.34, 0.75), 0.1, 0.16, YE)
    for z in (0.62, 0.86):
        add_cyl(bm, (REEL_P.x - 1.4, -0.4, z), (REEL_P.x - 1.4, 0.4, z), 0.07, ST, 10)
    mark(bm, "Chassis")
    chassis = done(bm, "BWE_Chassis", col)
    build_band(col, chassis, "BWE_TrackR", -TRACK_Y)
    build_band(col, chassis, "BWE_TrackL", TRACK_Y)
    return chassis


def build_reel(col, parent):
    bm = bmesh.new()
    c = REEL_P
    for s in (-1, 1):                                                              # spoked flanges
        y = s * 0.55
        for i in range(24):
            a, b = 2 * math.pi * i / 24, 2 * math.pi * (i + 1) / 24
            for r in (REEL_R, 0.52):
                add_beam(bm, c + Vector((r * math.cos(a), y, r * math.sin(a))), c + Vector((r * math.cos(b), y, r * math.sin(b))),
                         0.06, 0.1, YE)
        for i in range(8):
            a = 2 * math.pi * i / 8
            add_beam(bm, c + Vector((0.12 * math.cos(a), y, 0.12 * math.sin(a))),
                     c + Vector((REEL_R * math.cos(a), y, REEL_R * math.sin(a))), 0.06, 0.1, YE)
    add_cyl(bm, c + Vector((0, -0.9, 0)), c + Vector((0, 0.9, 0)), 0.14, ST, 12)
    add_cyl(bm, c + Vector((0, -0.52, 0)), c + Vector((0, 0.52, 0)), 0.45, DK, 24)
    for k in range(8):                                                             # turns of the cable
        y = -0.46 + 0.92 * k / 7
        add_cyl(bm, c + Vector((0, y - 0.05, 0)), c + Vector((0, y + 0.05, 0)), 0.78 if k % 2 else 0.75, RU, 28)
    return done(bm, "BWE_Reel", col, c, parent)


# ---- platform ------------------------------------------------------------------------------------------------------
def build_upper(col, parent):
    bm = bmesh.new()
    prof = [(-8.6, 2.95), (-8.0, 2.62), (-3.0, RING_Z), (3.3, RING_Z), (3.9, 2.75), (3.9, 3.2), (3.5, DECK_Z), (-8.6, DECK_Z)]
    add_plate(bm, prof, -1.75, 1.75, DK)
    for s in (-1, 1):                                                              # walkways beside the platform
        lo, hi = sorted((s * 1.75, s * 2.55))
        add_box(bm, (-7.2, lo, DECK_Z - 0.09), (2.2, hi, DECK_Z), ST)
        for x in (-6.6, -4.4, -2.2, 0.0, 1.8):
            add_beam(bm, (x, s * 1.75, DECK_Z - 0.55), (x, s * 2.5, DECK_Z - 0.12), 0.08, 0.1, DK)
        add_handrail(bm, (-7.15, s * 2.5, DECK_Z), (2.15, s * 2.5, DECK_Z), YE)
    mark(bm, "Platform")
    # counterweight: blocks at the tail
    add_plate(bm, [(-9.3, 3.15), (-8.7, 2.7), (-7.2, 2.7), (-7.2, 4.75), (-8.9, 4.75), (-9.3, 4.4)], -2.15, 2.15, YE)
    for y in (-1.45, -0.48, 0.48, 1.45):
        add_box(bm, (-9.36, y - 0.4, 3.3), (-9.28, y + 0.4, 4.25), DK)
    mark(bm, "Weight")
    # electric house, low enough for the loading boom to pass over it
    add_house(bm, (-7.1, -1.6, DECK_Z), (-3.2, 1.6, DECK_Z + 1.42), YE, DK)
    for x in (-6.4, -5.2, -4.0):                                                   # fans on its roof
        add_cyl(bm, (x, 0, DECK_Z + 1.5), (x, 0, DECK_Z + 1.62), 0.42, DK, 16)
    mark(bm, "House")
    # neck: two plates with the digging boom between them
    neck = [(-0.55, DECK_Z), (3.45, DECK_Z), (2.9, 4.5), (2.85, 5.6), (3.35, 6.5), (3.2, 7.35), (2.45, 7.75), (1.55, 7.6), (0.85, 6.6),
            (0.35, 5.2)]
    for s in (-1, 1):
        lo, hi = sorted((s * 1.42, s * 1.74))
        add_plate(bm, neck, lo, hi, DK)
        lo, hi = sorted((s * 1.74, s * 1.86))
        add_cyl(bm, (BOOM_P.x, lo, BOOM_P.z), (BOOM_P.x, hi, BOOM_P.z), 0.46, YE, 20)      # bearing
        add_cyl(bm, (BOOM_P.x, s * 1.86, BOOM_P.z), (BOOM_P.x, s * 1.95, BOOM_P.z), 0.2, ST, 12)
        add_beam(bm, (0.1, s * 1.79, 3.7), (1.55, s * 1.79, 6.5), 0.1, 0.3, YE)            # rib up the plate
    add_box(bm, (0.2, -1.45, DECK_Z), (2.9, 1.45, DECK_Z + 0.95), DK)
    add_cyl(bm, (0.95, -1.45, 5.0), (0.95, 1.45, 5.0), 0.2, DK, 12)
    mark(bm, "Neck")
    # pedestal of the loading boom
    add_prism(bm, (-2.75, -1.05, -0.6, 1.05), DECK_Z, (-2.4, -0.7, -1.0, 0.7), REAR_P.z - 0.3, DK)
    add_cyl(bm, (REAR_P.x, 0, REAR_P.z - 0.3), (REAR_P.x, 0, REAR_P.z), 0.95, ST, 28)
    mark(bm, "Platform")
    # cabin on brackets at the front, on the side away from the belt
    add_box(bm, (1.9, 1.74, 4.0), (4.6, 3.35, 4.14), DK)
    for x in (2.3, 3.3):
        add_beam(bm, (x, 1.7, 3.3), (x, 3.2, 4.02), 0.12, 0.16, DK)
    cab = [(2.55, 4.14), (4.35, 4.14), (4.75, 4.75), (4.35, 6.0), (2.55, 6.0)]
    add_plate(bm, cab, 1.95, 3.35, YE)
    add_plate(bm, [(4.36, 4.32), (4.72, 4.78), (4.4, 5.8), (4.3, 5.8)], 2.07, 3.23, GL, T(0.04, 0, 0))
    add_plate(bm, [(2.75, 4.85), (4.55, 4.85), (4.28, 5.78), (2.75, 5.78)], 3.35, 3.38, GL)
    add_box(bm, (2.4, 1.85, 6.0), (4.65, 3.45, 6.1), DK)
    for y in (2.15, 3.15):
        add_box(bm, (4.4, y - 0.14, 6.1), (4.6, y + 0.14, 6.3), DK)
        add_box(bm, (4.6, y - 0.1, 6.13), (4.615, y + 0.1, 6.27), LA)
    add_handrail(bm, (1.95, 3.3, 4.14), (2.5, 3.3, 4.14), YE, step=0.6)
    mark(bm, "Cabin")
    # ladders from the ground
    for s in (-1, 1):
        add_ladder(bm, (-2.6, s * 2.62, 2.2), DECK_Z, (1, 0, 0), YE)
    # rams of the digging boom are drawn by build_rams
    for s in (-1, 1):
        add_box(bm, (3.5, s * 0.95 - 0.2, 2.75), (4.15, s * 0.95 + 0.2, 3.25), DK)
    mark(bm, "Platform")
    for v in bm.verts:                                                             # wider: the middle stays, the sides move out
        k = max(0.0, min(1.0, (abs(v.co.y) - 1.0) / 0.4))
        v.co.y += math.copysign(WIDER * k, v.co.y)
    return done(bm, "BWE_Upper", col, (0, 0, 0), parent)


# ---- digging boom --------------------------------------------------------------------------------------------------
def build_boom(col, parent):
    """Built level along +X with the pivot at the origin, turned by BOOM_PITCH afterwards."""
    bm = bmesh.new()
    m = T(*BOOM_P)
    tail = REAR_P.x - BOOM_P.x                                                     # head of its belt, above the slew axis of the rear boom
    # two box girders; the one on the wheel side ends before the wheel
    for y, end in ((-1.22, BOOM_LEN + 0.45), (0.12, BOOM_LEN - WHEEL_R - 0.35)):
        add_plate(bm, [(-1.0, -0.42), (1.2, -0.62), (end - 1.2, -0.5), (end, -0.34), (end, 0.34), (end - 1.2, 0.36), (1.2, 0.42),
                       (-1.0, 0.3)], y - 0.13, y + 0.13, YE, m)
    # the wheel-side girder cranks over to carry the inner bearing of the shaft
    x0 = BOOM_LEN - WHEEL_R - 0.5
    add_beam(bm, m @ Vector((x0, 0.12, 0)), m @ Vector((BOOM_LEN + 0.45, 0.12, 0)), 0.2, 0.6, YE)
    add_beam(bm, m @ Vector((x0 - 0.6, 0.35, -0.05)), m @ Vector((x0 + 0.25, 0.35, -0.05)), 0.25, 0.85, YE)
    x = 0.6
    while x < BOOM_LEN - 1.0:                                                      # cross members and ribs
        add_box(bm, (x - 0.08, -1.2, -0.52), (x + 0.08, 0.12, -0.36), DK, m)
        add_box(bm, (x - 0.05, -1.39, -0.4), (x + 0.05, -1.35, 0.34), YE, m)
        x += 1.15
    for s in (-1, 1):                                                              # side plates at the pivot, up to the neck
        lo, hi = sorted((s * 0.25 if s > 0 else -1.09, s * 1.4))
        add_box(bm, (-0.5, lo, -0.4), (0.5, hi, 0.28), DK, m)
    mcyl(bm, m, (0, -1.75 - WIDER, 0), (0, 1.75 + WIDER, 0), 0.24, ST, 16)
    for s in (-1, 1):                                                              # sleeves between the boom and the neck
        mcyl(bm, m, (0, s * 1.38, 0), (0, s * (1.42 + WIDER), 0), 0.4, DK, 18)
    # its belt: from the wheel back to the head above the loading boom
    L = BOOM_LEN - 0.9 - tail
    add_open_conveyor(bm, m @ T(BOOM_LEN - 0.9, BELT_Y, 0.62) @ R("Z", 180), L, 0.5, RU, ST, YE, r=0.24, step=1.1, frame_k=0.86)
    add_box(bm, (tail - 0.05, -1.32, 0.2), (-0.9, -1.2, 0.5), YE, m)               # frame of the tail end
    add_box(bm, (tail - 0.05, -0.04, 0.2), (-0.9, 0.08, 0.5), YE, m)
    for x in (tail + 0.7, tail + 1.9):
        add_box(bm, (x - 0.05, -1.3, 0.12), (x + 0.05, 0.06, 0.22), DK, m)
    # stands of the belt on the girders
    x = 0.4
    while x < BOOM_LEN - 1.2:
        for y in (-1.22, 0.02):
            add_box(bm, (x - 0.05, y - 0.05, 0.3), (x + 0.05, y + 0.05, 0.42), DK, m)
        x += 1.15
    # hood of the belt head
    add_plate(bm, [(tail - 0.75, 0.1), (tail - 0.75, 0.95), (tail - 0.4, 1.25), (tail + 0.55, 1.25), (tail + 0.55, 0.1)], -1.36, 0.12, YE, m)
    add_box(bm, (tail + 0.54, -1.05, 0.62), (tail + 0.57, -0.2, 1.05), VO, m)
    # chute below the head: brings the rock from the belt line to the slew axis of the loading boom
    add_prism(bm, (tail - 0.45, -0.42, tail + 0.4, 0.42), -0.6, (tail - 0.72, -1.34, tail + 0.52, 0.1), 0.12, DK, m)
    # chute from the wheel onto the belt
    add_prism(bm, (BOOM_LEN - 1.75, -1.02, BOOM_LEN - 0.55, 0.1), 0.72, (BOOM_LEN - 1.85, -1.05, BOOM_LEN - 0.25, 0.26), 1.75, DK, m)
    add_plate(bm, [(BOOM_LEN - 1.85, 1.75), (BOOM_LEN - 0.25, 1.75), (BOOM_LEN - 0.45, 2.05), (BOOM_LEN - 1.6, 2.05)], -1.05, 0.26, DK, m)
    # shaft, bearings and the drive of the wheel outside the boom
    mcyl(bm, m, (BOOM_LEN, -1.6, 0), (BOOM_LEN, 0.3, 0), 0.2, ST, 16)
    for y in (-1.22, 0.12):
        mcyl(bm, m, (BOOM_LEN, y - 0.22, 0), (BOOM_LEN, y + 0.22, 0), 0.42, DK, 18)
    add_plate(bm, [(BOOM_LEN - 1.9, -0.42), (BOOM_LEN + 0.2, -0.55), (BOOM_LEN + 0.55, -0.2), (BOOM_LEN + 0.55, 0.2), (BOOM_LEN + 0.2, 0.55),
                   (BOOM_LEN - 1.9, 0.42)], -1.98, -1.44, DK, m)
    add_motor(bm, m @ T(BOOM_LEN - 1.9, -1.7, 0) @ R("Z", 180) @ Matrix.Scale(0.75, 4), YE, ST, 1.0)
    # walkway along the outer girder
    add_box(bm, (0.9, -2.0, -0.06), (BOOM_LEN - 4.0, -1.35, 0.0), ST, m)
    a, b = (m @ Vector((x, -1.96, 0.0)) for x in (0.95, BOOM_LEN - 4.05))
    add_handrail(bm, a, b, YE, h=0.95, step=1.3)
    for y in (-1.2, 0.1):                                                          # lamps
        add_box(bm, (BOOM_LEN - 3.3, y - 0.12, 0.5), (BOOM_LEN - 3.1, y + 0.12, 0.74), DK, m)
        add_box(bm, (BOOM_LEN - 3.1, y - 0.09, 0.54), (BOOM_LEN - 3.085, y + 0.09, 0.7), LA, m)
    for s in (-0.95, 0.12):                                                        # lugs of the rams
        add_box(bm, (RAM_X - 0.3, s - 0.13, -0.85), (RAM_X + 0.3, s + 0.13, -0.45), DK, m)
    return done(bm, "BWE_Boom", col, BOOM_P, parent)


# sections of a bucket from its tail to its mouth: degrees along the wheel, width, height above the rim
BUCKET = ((-19.0, 0.50, 0.16), (-14.0, 0.78, 0.42), (-5.0, 0.95, 0.66), (3.0, 1.0, 0.76))
MOUTH_LEAN = 9.0                                                # degrees the outer lip runs ahead of the rim


def add_bucket(bm, pt, a0, w):
    """Deep hood with bevelled shoulders, narrow at the tail; blunt teeth stand all round the lip. Open towards growing angles."""
    half = w + 0.03

    def outline(k, inner):
        a, kw, h = BUCKET[k]
        lean = MOUTH_LEAN if k == len(BUCKET) - 1 else 0.0
        t = 0.055 if inner else 0.0
        y, z = half * kw - t, h - t
        prof = [(-y, -0.06), (-y, z * 0.52), (-y * 0.60, z), (y * 0.60, z), (y, z * 0.52), (y, -0.06)]
        return [pt(DRUM_R + zz, a0 + a + lean * max(zz, 0) / h, yy) for yy, zz in prof]

    rings = []
    for k in range(len(BUCKET)):
        rings.append([bm.verts.new(q) for q in outline(k, False) + outline(k, True)[::-1]])
    n = 12
    for u, v in zip(rings, rings[1:]):
        for e in range(n):
            f = (e + 1) % n
            bm.faces.new((u[e], u[f], v[f], v[e])).material_index = DK
    for ring, mat in ((rings[0], DK), (rings[-1], ST)):                            # tail and lip edges
        for e in range(5):
            bm.faces.new((ring[e], ring[e + 1], ring[10 - e], ring[11 - e])).material_index = mat
    tail = outline(0, False)                                                       # plate closing the tail
    tail2 = [q + (outline(1, False)[e] - q) * 0.12 for e, q in enumerate(tail)]
    va, vb = [bm.verts.new(q) for q in tail], [bm.verts.new(q) for q in tail2]
    bm.faces.new(va).material_index = DK
    bm.faces.new(vb).material_index = DK
    for e in range(6):
        bm.faces.new((va[e], va[(e + 1) % 6], vb[(e + 1) % 6], vb[e])).material_index = DK
    # wear band round the lip and the teeth on it
    lip, back = outline(3, False), outline(2, False)
    mid = sum((q for q in lip), Vector()) / 6
    path = []
    for e, count in ((0, 1), (1, 2), (2, 3), (3, 2), (4, 1)):
        for x in range(count):
            f = 0.72 if e == 0 else 0.28 if e == 4 else (x + 0.5) / count
            path.append((e, f))
    for e in range(1, 4):
        a, b = lip[e], lip[e + 1]
        fwd = ((a + b) / 2 - (back[e] + back[e + 1]) / 2).normalized()
        out = (b - a).cross(fwd).normalized()
        out = -out if out.dot((a + b) / 2 - mid) < 0 else out
        q = [a - fwd * 0.2, b - fwd * 0.2, b + fwd * 0.02, a + fwd * 0.02]
        va, vb = [bm.verts.new(x - out * 0.01) for x in q], [bm.verts.new(x + out * 0.035) for x in q]
        bm.faces.new(va).material_index = ST
        bm.faces.new(vb).material_index = ST
        for x in range(4):
            bm.faces.new((va[x], va[(x + 1) % 4], vb[(x + 1) % 4], vb[x])).material_index = ST
    for e, f in path:
        a, b = lip[e], lip[e + 1]
        at = a.lerp(b, f)
        across = (b - a).normalized()
        fwd = (at - back[e].lerp(back[e + 1], f)).normalized()
        out = across.cross(fwd).normalized()
        out = -out if out.dot(at - mid) < 0 else out
        fwd = (fwd + out * 0.22).normalized()                                      # they bite a little outwards
        out = (out - fwd * out.dot(fwd)).normalized()
        m = Matrix((fwd, across, out)).transposed().to_4x4()
        m.translation = at
        add_box(bm, (-0.16, -0.07, -0.02), (0.09, 0.07, 0.065), DK, m)             # holder
        add_box(bm, (0.06, -0.085, -0.03), (0.24, 0.085, 0.05), ST, m)             # blunt tooth
    # hinge at the tail and brackets on the rims
    for b, h in ((-13.0, 0.1), (1.0, 0.06)):
        add_cyl(bm, pt(DRUM_R + h, a0 + b, -half - 0.05), pt(DRUM_R + h, a0 + b, half + 0.05), 0.05, ST, 8)
        for sgn in (-1, 1):
            add_beam(bm, pt(DRUM_R - 0.2, a0 + b, sgn * (half + 0.01)), pt(DRUM_R + h + 0.09, a0 + b, sgn * (half + 0.01)), 0.05, 0.2, YE)


def build_wheel(col, parent):
    """At +X the buckets move up: they dig from below, carry the rock over the top and drop it beside the wheel."""
    bm = bmesh.new()
    c = BOOM_P + Vector((BOOM_LEN, WHEEL_Y + 0.05, 0))
    w = WHEEL_W / 2

    def pt(r, a, y):
        """a in degrees, 0 at +X, growing upwards: the way the wheel turns."""
        return c + Vector((r * math.cos(math.radians(a)), y, r * math.sin(math.radians(a))))

    n = 40
    for i in range(n):                                                             # rims and the drum between them
        a, b = 360 * i / n, 360 * (i + 1) / n
        for s in (-1, 1):
            q = [pt(DRUM_R, a, s * w), pt(DRUM_R, b, s * w), pt(DRUM_R - 0.42, b, s * w), pt(DRUM_R - 0.42, a, s * w)]
            q2 = [p + Vector((0, -s * 0.09, 0)) for p in q]
            va, vb = [bm.verts.new(p) for p in q], [bm.verts.new(p) for p in q2]
            bm.faces.new(va).material_index = YE
            bm.faces.new(vb).material_index = YE
            for k in range(4):
                bm.faces.new((va[k], va[(k + 1) % 4], vb[(k + 1) % 4], vb[k])).material_index = YE
    # open wheel: flat spokes on the outer side carry the rims, the inner side is free for the chute
    for i in range(BUCKETS):
        a = 360 * (i + 0.5) / BUCKETS
        add_beam(bm, pt(0.35, a, w - 0.14), pt(DRUM_R - 0.36, a, w - 0.05), 0.09, 0.42, YE, h1=0.3)
        add_beam(bm, pt(DRUM_R - 0.2, a, -w + 0.05), pt(DRUM_R - 0.2, a, w - 0.05), 0.16, 0.2, YE)              # tie of the rims
        for k in range(3):                                                         # plate closing the gap between two buckets
            b0, b1 = a - 9 + 6 * k, a - 3 + 6 * k
            q = [pt(DRUM_R - 0.06, b0, -w + 0.03), pt(DRUM_R - 0.06, b1, -w + 0.03), pt(DRUM_R - 0.06, b1, w - 0.03), pt(DRUM_R - 0.06, b0, w - 0.03)]
            q2 = [c + Vector((0, x.y - c.y, 0)) + (x - c - Vector((0, x.y - c.y, 0))) * 0.97 for x in q]
            va, vb = [bm.verts.new(x) for x in q], [bm.verts.new(x) for x in q2]
            bm.faces.new(va).material_index = ST
            bm.faces.new(vb).material_index = ST
            for e in range(4):
                bm.faces.new((va[e], va[(e + 1) % 4], vb[(e + 1) % 4], vb[e])).material_index = ST
    add_cyl(bm, c + Vector((0, -w - 0.02, 0)), c + Vector((0, w + 0.02, 0)), 0.42, YE, 24)
    add_cyl(bm, c + Vector((0, w + 0.02, 0)), c + Vector((0, w + 0.2, 0)), 0.36, DK, 24)
    for i in range(BUCKETS):
        add_bucket(bm, pt, 360 * i / BUCKETS, w)
    return done(bm, "BWE_Wheel", col, c, parent)


# ---- loading boom --------------------------------------------------------------------------------------------------
def build_rear(col, parent):
    """Lattice boom towards -X with its belt, a stayed mast above the slew ring and the discharge chute."""
    bm = bmesh.new()
    base = T(*REAR_P)
    add_cyl(bm, base @ Vector((0, 0, 0)), base @ Vector((0, 0, 0.16)), 1.0, DK, 28)
    m = base @ T(0.55, 0, 0.62) @ R("Z", 180) @ R("Y", -REAR_PITCH)                # X along the belt, from its tail
    L = REAR_LEN + 0.55
    hw, lo, hi = 0.78, -0.55, 0.5                                                  # half width, chords below and above the belt line
    for s in (-1, 1):
        for z in (lo, hi):
            add_beam(bm, m @ Vector((0.9 if z == hi else 0.1, s * hw, z)), m @ Vector((L - 0.1, s * hw, z)), 0.13, 0.13, YE)
        n = 8
        step = (L - 1.2) / n
        for i in range(n + 1):
            x = 1.0 + i * step
            add_beam(bm, m @ Vector((x, s * hw, lo)), m @ Vector((x, s * hw, hi)), 0.09, 0.09, YE)
            if i < n:
                z0, z1 = (lo, hi) if i % 2 == 0 else (hi, lo)
                add_beam(bm, m @ Vector((x, s * hw, z0)), m @ Vector((x + step, s * hw, z1)), 0.08, 0.08, YE)
    for i in range(9):
        x = 0.5 + i * (L - 1.0) / 8
        add_box(bm, (x - 0.05, -hw, lo - 0.05), (x + 0.05, hw, lo + 0.05), YE, m)
        if i < 8:
            add_cyl(bm, m @ Vector((x, -hw, lo)), m @ Vector((x + (L - 1.0) / 8, hw, lo)), 0.035, YE, 5)
    add_open_conveyor(bm, m, L, 0.55, RU, ST, YE, r=0.24, step=1.15, stringers=False)
    for s in (-1, 1):                                                              # seat on the slew ring
        add_plate(bm, [(-0.75, 0.16), (0.75, 0.16), (0.6, 0.75), (-0.6, 0.55)], s * 0.86 - 0.07, s * 0.86 + 0.07, DK, base)
    # hopper under the head of the first belt; open top
    hz0, hz1 = 0.85, 1.3
    for s in (-1, 1):
        add_plate(bm, [(-0.5, hz0), (0.45, hz0), (0.75, hz1), (-0.8, hz1)], s * 0.6 - 0.03, s * 0.6 + 0.03, DK, base)
    add_beam(bm, base @ Vector((-0.5, 0, hz0)), base @ Vector((-0.8, 0, hz1)), 1.2, 0.05, DK)
    add_beam(bm, base @ Vector((0.45, 0, hz0)), base @ Vector((0.75, 0, hz1)), 1.2, 0.05, DK)
    # mast with stays
    top = base @ Vector((-2.2, 0, 4.0))
    for s in (-1, 1):
        t = top + Vector((0, s * 0.5, 0))
        add_beam(bm, m @ Vector((1.9, s * hw, hi)), t, 0.16, 0.2, YE)
        add_beam(bm, m @ Vector((4.0, s * hw, hi)), t, 0.12, 0.14, YE)
        for x in (7.2, L - 1.2):
            q = m @ Vector((x, s * hw, hi))
            add_cyl(bm, t, q, 0.05, ST, 8)
            add_box(bm, (q.x - 0.14, q.y - 0.07, q.z - 0.05), (q.x + 0.14, q.y + 0.07, q.z + 0.2), DK)
    add_beam(bm, top + Vector((0, -0.65, 0)), top + Vector((0, 0.65, 0)), 0.24, 0.24, DK)
    # head: hood and the chute straight down
    h = m @ Vector((L, 0, 0))
    k = T(*h) @ R("Z", 180)
    add_plate(bm, [(-0.75, -0.55), (-0.75, 0.55), (-0.35, 0.95), (0.4, 0.95), (0.8, 0.5), (0.8, -0.55)], -0.95, 0.95, YE, k)
    add_box(bm, (-0.78, -0.62, 0.02), (-0.745, 0.62, 0.5), VO, k)
    add_box(bm, (-0.45, -0.99, -0.62), (0.86, 0.99, -0.52), DK, k)
    add_prism(bm, (-0.2, -0.5, 0.6, 0.5), -1.35, (-0.4, -0.85, 0.8, 0.85), -0.6, DK, k)
    add_motor(bm, m @ T(L - 0.15, 1.05, -0.24) @ R("Z", 90) @ Matrix.Scale(0.42, 4), DK, ST, 1.0)
    # walkway on one side
    y = 1.35
    for i in range(6):
        x = 2.0 + i * 1.6
        add_box(bm, (x - 0.04, hw, lo - 0.04), (x + 0.04, y + 0.03, lo + 0.04), YE, m)
    add_box(bm, (1.8, hw + 0.05, lo + 0.04), (L - 1.7, y, lo + 0.08), ST, m)
    a, b = m @ Vector((1.85, y - 0.03, lo + 0.08)), m @ Vector((L - 1.75, y - 0.03, lo + 0.08))
    add_handrail(bm, a, b, YE, h=0.95, step=1.6)
    return done(bm, "BWE_Rear", col, REAR_P, parent)


def build_rams(col, upper, boom):
    """Luffing rams for the current pitch; in the game they are aimed every frame."""
    bpy.context.view_layer.update()
    bm = bmesh.new()
    for y0, y1 in ((-0.95, -0.95), (0.95, 0.12)):
        a = Vector((3.95, y0, 3.05 + LIFT))
        b = boom.matrix_world @ Vector((RAM_X, y1, -0.72))
        add_ram(bm, a, b, ST, 0.15)
    return done(bm, "BWE_Rams", col, (0, 0, 0), upper)


def check_slew(rear, others):
    """The loading boom may touch nothing but its slew ring anywhere in its range."""
    def tree(o, m):
        return BVHTree.FromPolygons([m @ v.co for v in o.data.vertices], [tuple(p.vertices) for p in o.data.polygons])

    bad = []
    for a in range(-REAR_SLEW, REAR_SLEW + 1, 5):
        t = tree(rear, rear.matrix_world @ Matrix.Rotation(math.radians(a), 4, "Z"))
        for o in others:
            if any(rear.data.polygons[i].center.length > 0.05 for i, _ in t.overlap(tree(o, o.matrix_world))):
                bad.append((a, o.name))
    print("BWE loading boom +-%d degrees:" % REAR_SLEW, bad or "clear")


def main():
    col = collection("BWE")
    chassis = build_chassis(col)
    build_reel(col, chassis)
    upper = build_upper(col, chassis)
    boom = build_boom(col, upper)
    build_wheel(col, boom)
    build_rear(col, upper)
    upper.location.z += LIFT
    boom.rotation_euler = (0, math.radians(-BOOM_PITCH), 0)
    build_rams(col, upper, boom)
    for o in col.objects:
        o.data.transform(Matrix.Scale(SCALE, 4))
        o.location *= SCALE
        inv = o.matrix_parent_inverse.copy()
        inv.translation *= SCALE
        o.matrix_parent_inverse = inv
    bpy.context.view_layer.update()
    tris = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in col.objects)
    pts = [o.matrix_world @ v.co for o in col.objects for v in o.data.vertices]
    turning = [o for o in col.objects if o.name not in ("BWE_Chassis", "BWE_Reel", "BWE_TrackL", "BWE_TrackR")]
    near = [v.z for o in turning for v in (o.matrix_world @ w.co for w in o.data.vertices)
            if abs(math.hypot(v.x, v.y) + REEL_P.x * SCALE) < (REEL_R + 0.2) * SCALE]
    top = max((bpy.data.objects["BWE_Reel"].matrix_world @ v.co).z for v in bpy.data.objects["BWE_Reel"].data.vertices)
    print("reel top %.2f, lowest part turning above it %.2f" % (top, min(near + [(RING_Z + LIFT) * SCALE])))
    size = [(round(min(p[i] for p in pts), 1), round(max(p[i] for p in pts), 1)) for i in range(3)]
    check_slew(bpy.data.objects["BWE_Rear"], [o for o in col.objects if o.name != "BWE_Rear"])
    print("BWE", tris, "triangles, extent", size)


main()
