"""Garage of the excavator with four slots for substations on its right side (seen from outside, facing the door). Runs after build_bwe.py and uses its helpers.

Metres of the game, no scaling. The excavator stands inside with its origin at (0, 0) and drives out towards +X.
The garage and the assembly pad are ONE building, 48 x 42 m = 24 x 21 tiles: X -22..26, Y -32..10; the slots are 5 x 5 tiles each, X -20..20, Y 10..20.
Every substation feeds one excavator. The assembly pad is the part Y -32..-10, where the
parts of the next excavator are delivered. Collection BWS:
  BWS_Base               pad, apron, connections of the slots
  BWS_Module1..4         substations, the same mesh
  BWS_Yard               assembly pad, crane rails, lights, crates
  BWS_Part_*             parts of the excavator laid down on the pad (meshes of the machine or pieces of them), BWS_Rest_* their timbers
  BWS_Gantry             gantry crane, moves along X; its child BWS_Trolley moves along Y; below that hang BWS_Hook (origin: where the
                         load hangs) and BWS_Ropes (origin at the drum, one metre long: the mod stretches them)
  BWS_Hall               walls, roof, frames, equipment inside
  BWS_Door1..5           panels of the lifting door, bottom one first; panel i rises by (5 - i + 1) * DOOR_P
  BWS_Crane              overhead crane, moves along X
"""
PAD = (-22.0, -32.0, 26.0, 10.0)                                # garage and assembly pad: one building on one slab
SLOTS = (-15.0, -5.0, 5.0, 15.0)                                # middles of the slots along X
GX0, GX1, GY = -20.5, 23.5, 9.0                                 # hall, outer faces
EAVE, RIDGE = 15.2, 17.4
DOOR_W, DOOR_H, DOOR_N = 7.0, 12.6, 5                           # half width, height, panels
DOOR_P = DOOR_H / DOOR_N
FRAMES = [GX0 + 0.7 + i * (41.6 / 7) for i in range(8)]         # steel frames of the hall

CO, GR, WA, RF, CE, BL, WO = range(8, 15)


def smats():
    return mats() + [material("BS_Concrete", (0.3, 0.29, 0.27), 0.9), material("BS_Gravel", (0.25, 0.23, 0.2), 0.95),
                     material("BS_Wall", (0.35, 0.34, 0.31), 0.65), material("BS_Roof", (0.09, 0.1, 0.11), 0.65),
                     material("BS_Ceramic", (0.2, 0.09, 0.05), 0.25), material("BS_Black", (0.015, 0.015, 0.015), 0.7),
                     material("BS_Wood", (0.16, 0.1, 0.055), 0.9)]


def sdone(bm, name, col, pivot=(0, 0, 0)):
    pivot = Vector(pivot)
    bmesh.ops.translate(bm, verts=bm.verts, vec=-pivot)
    o = obj_from_bm(bm, name, col, smats())
    o.location = pivot
    return o


def add_gable(bm, prof, x0, x1, mat):
    """Plate with the outline prof (y, z), from x0 to x1."""
    a, b = [[bm.verts.new((x, y, z)) for y, z in prof] for x in (x0, x1)]
    for i in range(len(prof)):
        j = (i + 1) % len(prof)
        bm.faces.new((a[i], a[j], b[j], b[i])).material_index = mat
    bm.faces.new(a).material_index = mat
    bm.faces.new(b).material_index = mat


def add_insulator(bm, foot, h, r=0.13, n=6):
    foot = Vector(foot)
    up = Vector((0, 0, 1))
    add_cyl(bm, foot, foot + up * h, r * 0.55, CE, 8)
    for i in range(n):
        z = h * (i + 0.6) / (n + 0.2)
        add_cyl(bm, foot + up * z, foot + up * (z + h * 0.35 / n), r, CE, 12)
    add_cyl(bm, foot + up * h, foot + up * (h + 0.1), r * 0.7, ST, 8)


def add_hazard(bm, x, y, z0, z1, w=0.34, d=0.3):
    """Post with black and yellow bands."""
    n = round((z1 - z0) / 0.5)
    for i in range(n):
        a, b = z0 + (z1 - z0) * i / n, z0 + (z1 - z0) * (i + 1) / n
        add_box(bm, (x - d / 2, y - w / 2, a), (x + d / 2, y + w / 2, b), YE if i % 2 else BL)


def add_fence(bm, a, b, h=2.3):
    a, b = Vector(a), Vector(b)
    L = (b - a).length
    n = max(1, round(L / 2.5))
    up = Vector((0, 0, 1))
    for i in range(n + 1):
        add_cyl(bm, a.lerp(b, i / n), a.lerp(b, i / n) + up * (h + 0.15), 0.05, ST, 6)
    for z in (0.15, h * 0.5, h):
        add_cyl(bm, a + up * z, b + up * z, 0.025, ST, 4)
    k = round(L / 0.24)
    for i in range(1, k):
        p = a.lerp(b, i / k)
        add_cyl(bm, p + up * 0.15, p + up * h, 0.011, ST, 3)


def add_sign(bm, x, y, z, s=1):
    """Yellow warning triangle on a fence that runs along X; s = side it looks to."""
    lo, hi = sorted((y, y + s * 0.03))
    add_plate(bm, [(x - 0.32, z), (x + 0.32, z), (x, z + 0.56)], lo, hi, YE)
    lo, hi = sorted((y + s * 0.03, y + s * 0.04))
    add_plate(bm, [(x + 0.05, z + 0.42), (x - 0.09, z + 0.2), (x, z + 0.22), (x - 0.04, z + 0.06), (x + 0.1, z + 0.27), (x + 0.01, z + 0.26)], lo, hi, BL)


# ---- hall ----------------------------------------------------------------------------------------------------------
def roof_z(y):
    return EAVE + (RIDGE - EAVE) * (1 - abs(y) / GY)


def build_hall(col):
    bm = bmesh.new()
    t = 0.2
    # long walls: concrete base, sheets, a band of windows in every bay
    for s in (-1, 1):
        lo, hi = sorted((s * (GY - 0.35), s * GY))
        add_box(bm, (GX0, lo, 0.2), (GX1, hi, 1.4), CO)
        lo, hi = sorted((s * (GY - 0.05 - t), s * (GY - 0.05)))
        add_box(bm, (GX0, lo, 1.4), (GX1, hi, 8.6), WA)
        add_box(bm, (GX0, lo, 10.6), (GX1, hi, EAVE), WA)
        for x0, x1 in zip([GX0] + FRAMES[1:-1], FRAMES[1:-1] + [GX1]):
            add_box(bm, (x0, lo, 8.6), (x0 + 0.5, hi, 10.6), WA)
            add_box(bm, (x1 - 0.5, lo, 8.6), (x1, hi, 10.6), WA)
            add_box(bm, (x0 + 0.5, s * (GY - 0.16) - 0.02, 8.6), (x1 - 0.5, s * (GY - 0.16) + 0.02, 10.6), GL)
            n = 4
            for i in range(n + 1):
                x = x0 + 0.5 + (x1 - x0 - 1.0) * i / n
                add_box(bm, (x - 0.04, s * (GY - 0.13) - 0.07, 8.6), (x + 0.04, s * (GY - 0.13) + 0.07, 10.6), DK)
            for z in (8.6, 9.6, 10.6):
                add_box(bm, (x0 + 0.5, s * (GY - 0.13) - 0.09, z - 0.05), (x1 - 0.5, s * (GY - 0.13) + 0.09, z + 0.05), DK)
        for x in FRAMES:                                                           # pilasters outside
            lo, hi = sorted((s * (GY - 0.06), s * (GY + 0.16)))
            add_box(bm, (x - 0.17, lo, 0.2), (x + 0.17, hi, EAVE - 0.05), DK)
        # gutter and downpipes
        add_box(bm, (GX0 - 0.4, s * (GY + 0.52) - 0.14, EAVE - 0.38), (GX1 + 0.4, s * (GY + 0.52) + 0.14, EAVE - 0.14), DK)
        for x in (FRAMES[1] + 0.5, FRAMES[4] + 0.5, FRAMES[6] + 0.5):
            y = s * (GY + 0.12)
            add_cyl(bm, (x, s * (GY + 0.52), EAVE - 0.38), (x, y, EAVE - 1.0), 0.09, DK, 8)
            add_cyl(bm, (x, y, EAVE - 1.0), (x, y, 0.35), 0.09, DK, 8)
    # rear wall with a door for people
    add_gable(bm, [(-GY, 0.2), (GY, 0.2), (GY, 1.4), (-GY, 1.4)], GX0, GX0 + 0.35, CO)
    add_gable(bm, [(-GY + 0.05, 1.4), (GY - 0.05, 1.4), (GY - 0.05, EAVE), (0, RIDGE), (-GY + 0.05, EAVE)], GX0 + 0.05, GX0 + 0.05 + t, WA)
    add_box(bm, (GX0 - 0.06, 5.4, 0.2), (GX0 + 0.1, 6.7, 2.6), DK)
    add_box(bm, (GX0 - 0.1, 5.5, 0.2), (GX0 - 0.02, 6.6, 2.5), YE)
    # front: two piers, header above the door
    for s in (-1, 1):
        lo, hi = sorted((s * DOOR_W, s * GY))
        add_gable(bm, [(lo, 0.2), (hi, 0.2), (hi, 1.4), (lo, 1.4)], GX1 - 0.4, GX1, CO)
        lo, hi = sorted((s * DOOR_W, s * (GY - 0.05)))
        add_gable(bm, [(lo, 1.4), (hi, 1.4), (hi, DOOR_H), (lo, DOOR_H)], GX1 - 0.05 - t, GX1 - 0.05, WA)
        add_box(bm, (GX1 - 1.75, s * (DOOR_W + 0.28) - 0.18, 0.2), (GX1 - 0.25, s * (DOOR_W + 0.28) + 0.18, EAVE - 0.1), DK)   # door guides
        add_hazard(bm, GX1 + 0.05, s * (DOOR_W + 0.2), 0.2, DOOR_H + 0.2, 0.42, 0.3)
        add_box(bm, (GX1 + 0.04, s * 8.4 - 0.25, 7.2), (GX1 + 0.42, s * 8.4 + 0.25, 7.5), DK)       # lamps beside the door
        add_box(bm, (GX1 + 0.1, s * 8.4 - 0.2, 7.12), (GX1 + 0.38, s * 8.4 + 0.2, 7.2), LA)
    g = GY - 0.05
    add_gable(bm, [(-g, DOOR_H), (g, DOOR_H), (g, EAVE), (0, RIDGE), (-g, EAVE)], GX1 - 0.05 - t, GX1 - 0.05, WA)
    add_box(bm, (GX1 - 0.12, -DOOR_W - 0.4, DOOR_H), (GX1 + 0.2, DOOR_W + 0.4, DOOR_H + 0.42), YE)
    for y in (-0.7, 0.7):                                                          # beacons above the door
        add_cyl(bm, (GX1 + 0.12, y * 8, DOOR_H + 0.42), (GX1 + 0.12, y * 8, DOOR_H + 0.72), 0.13, YE, 10)
    # roof
    for s in (-1, 1):
        k = (RIDGE - EAVE) / GY
        y1, z1 = GY + 0.6, RIDGE - k * (GY + 0.6)
        lo = [(0, RIDGE + 0.02), (s * y1, z1 + 0.02), (s * y1, z1 + 0.2), (0, RIDGE + 0.2)]
        add_gable(bm, lo, GX0 - 0.5, GX1 + 0.6, RF)
        for x in (FRAMES[1], FRAMES[3], FRAMES[5]):                                # roof lights
            a = [(s * 2.6, RIDGE - k * 2.6 + 0.2), (s * 7.4, RIDGE - k * 7.4 + 0.2), (s * 7.4, RIDGE - k * 7.4 + 0.3), (s * 2.6, RIDGE - k * 2.6 + 0.3)]
            add_gable(bm, a, x + 1.9, x + 3.4, GL)
            for q in (x + 1.82, x + 3.4):
                add_gable(bm, [(y, z + (0.05 if i > 1 else 0)) for i, (y, z) in enumerate(a)], q, q + 0.08, DK)
        for x in (GX0 - 0.55, GX1 + 0.6):                                          # verge boards
            add_beam(bm, (x, 0, RIDGE + 0.06), (x, s * (y1 + 0.02), z1 + 0.06), 0.1, 0.42, DK)
    add_box(bm, (GX0 + 4, -0.9, RIDGE - 0.05), (GX1 - 4, 0.9, RIDGE + 0.75), DK)      # ridge ventilator
    add_gable(bm, [(-1.25, RIDGE + 0.75), (1.25, RIDGE + 0.75), (0, RIDGE + 1.15)], GX0 + 3.7, GX1 - 3.7, RF)
    for i in range(16):
        x = GX0 + 5 + i * 2
        for s in (-1, 1):
            add_box(bm, (x - 0.85, s * 0.93 - 0.05, RIDGE + 0.32), (x + 0.85, s * 0.93 + 0.05, RIDGE + 0.6), ST)
    # frames inside
    for x in FRAMES[:-1]:
        for s in (-1, 1):
            lo, hi = sorted((s * (GY - 0.3), s * (GY - 0.8)))
            add_box(bm, (x - 0.16, lo, 0.2), (x + 0.16, hi, EAVE - 0.1), DK)
            add_beam(bm, (x, s * (GY - 0.4), EAVE - 0.35), (x, 0, RIDGE - 0.35), 0.24, 0.55, DK)
            lo, hi = sorted((s * (GY - 0.8), s * (GY - 1.35)))
            add_box(bm, (x - 0.12, lo, 12.6), (x + 0.12, hi, 13.0), DK)            # bracket of the crane rail
    for s in (-1, 1):
        add_box(bm, (GX0 + 0.4, s * (GY - 1.1) - 0.15, 13.0), (GX1 - 2.4, s * (GY - 1.1) + 0.15, 13.4), YE)
        for y in (3.0, 6.0):                                                       # purlins
            add_box(bm, (GX0 + 0.3, s * y - 0.06, roof_z(y) - 0.18), (GX1 - 0.3, s * y + 0.06, roof_z(y) - 0.02), DK)
    for x in (FRAMES[1] + 2.7, FRAMES[3] + 2.7, FRAMES[5] + 2.7):                  # lamps
        for y in (-4.0, 4.0):
            add_box(bm, (x - 0.7, y - 0.16, 14.75), (x + 0.7, y + 0.16, 14.9), DK)
            add_box(bm, (x - 0.65, y - 0.12, 14.7), (x + 0.65, y + 0.12, 14.75), LA)
    # equipment along the walls, outside the lane of the machine
    for x in (-15.5, -10.2, -4.8):                                                 # shelves
        for z in (0.2, 1.1, 2.0, 2.9):
            add_box(bm, (x - 1.5, -8.0, z), (x + 1.5, -7.2, z + 0.08), ST)
        for px in (-1.5, 0, 1.5):
            for y in (-7.95, -7.25):
                add_box(bm, (x + px - 0.04, y - 0.04, 0.2), (x + px + 0.04, y + 0.04, 3.0), YE)
        for i, (px, w, h) in enumerate(((-1.0, 0.7, 0.5), (0.1, 0.9, 0.65), (1.0, 0.6, 0.4))):
            for k, z in enumerate((0.28, 1.18, 2.08)):
                if (i + k + int(abs(x))) % 4:
                    add_box(bm, (x + px - w / 2, -7.9, z), (x + px + w / 2, -7.3, z + h), (DK, ST, YE)[(i + 2 * k) % 3])
    add_box(bm, (4.0, -8.0, 1.0), (8.6, -7.1, 1.12), ST)                             # bench
    for x in (4.2, 6.3, 8.4):
        add_box(bm, (x - 0.1, -7.9, 0.2), (x + 0.1, -7.2, 1.0), DK)
    add_box(bm, (4.4, -8.05, 1.6), (8.2, -7.95, 2.8), DK)
    for x in [c + d for c in SLOTS for d in (0.6, 1.7)]:                            # cabinets of the feeders, two for each slot
        add_box(bm, (x - 0.5, 7.3, 0.2), (x + 0.5, 8.05, 2.5), ST)
        add_box(bm, (x - 0.4, 7.25, 0.5), (x + 0.4, 7.3, 2.3), DK)
        add_cyl(bm, (x + 0.25, 7.2, 1.9), (x + 0.25, 7.25, 1.9), 0.06, YE, 8)
    # socket of the trailing cable behind the machine
    add_box(bm, (-19.6, -0.7, 0.2), (-18.7, 0.7, 1.5), YE)
    add_box(bm, (-19.75, -0.8, 1.5), (-18.6, 0.8, 1.6), DK)
    add_cyl(bm, (-18.7, 0, 0.75), (-18.35, 0, 0.75), 0.2, BL, 12)
    add_cyl(bm, (-18.75, 0, 0.75), (-18.6, 0, 0.75), 0.3, ST, 12)
    return sdone(bm, "BWS_Hall", col)


def build_door(col):
    out = []
    for i in range(DOOR_N):                                                        # the lowest panel hangs outermost
        bm = bmesh.new()
        x = GX1 - 0.45 - i * 0.26
        z0, z1 = 0.2 + i * DOOR_P * (DOOR_H - 0.2) / DOOR_H, 0.2 + (i + 1) * DOOR_P * (DOOR_H - 0.2) / DOOR_H
        w = DOOR_W + 0.08
        add_box(bm, (x - 0.06, -w, z0), (x + 0.04, w, z1), WA)
        for z in (z0, z1 - 0.18):
            add_box(bm, (x - 0.1, -w, z), (x + 0.1, w, z + 0.18), DK)
        for k in range(6):
            y = -w + 0.09 + k * (2 * w - 0.18) / 5
            add_box(bm, (x - 0.09, y - 0.09, z0 + 0.18), (x + 0.09, y + 0.09, z1 - 0.18), DK)
        if i == 0:                                                                 # rubber edge with stripes
            for k in range(28):
                y = -w + k * 2 * w / 28
                add_box(bm, (x + 0.1, y, z0), (x + 0.13, y + 2 * w / 28, z0 + 0.3), YE if k % 2 else BL)
        if i == 1:
            for k in range(5):                                                     # windows
                y = -w + 0.09 + (k + 0.5) * (2 * w - 0.18) / 5
                add_box(bm, (x - 0.08, y - 0.75, z0 + 0.8), (x + 0.07, y + 0.75, z1 - 0.7), GL)
        out.append(sdone(bm, "BWS_Door%d" % (i + 1), col, (x, 0, z0)))
    return out


def build_crane(col):
    bm = bmesh.new()
    x = FRAMES[0] + 2.4
    y1 = GY - 1.1
    for d in (-0.6, 0.6):
        add_box(bm, (x + d - 0.16, -y1, 13.62), (x + d + 0.16, y1, 14.25), YE)
    for s in (-1, 1):
        add_box(bm, (x - 1.2, s * y1 - 0.16, 13.42), (x + 1.2, s * y1 + 0.16, 13.75), DK)
        for d in (-0.9, 0.9):
            add_cyl(bm, (x + d, s * y1 - 0.2, 13.55), (x + d, s * y1 + 0.2, 13.55), 0.16, ST, 12)
    add_box(bm, (x - 0.75, -4.4, 14.25), (x + 0.75, -2.9, 14.55), DK)               # trolley with the hoist
    add_cyl(bm, (x - 0.5, -3.65, 14.0), (x + 0.5, -3.65, 14.0), 0.3, ST, 14)
    for d in (-0.08, 0.08):
        add_cyl(bm, (x + d, -3.65, 12.5), (x + d, -3.65, 14.0), 0.025, BL, 5)
    add_box(bm, (x - 0.22, -3.8, 12.05), (x + 0.22, -3.5, 12.5), YE)
    add_cyl(bm, (x, -3.65, 11.8), (x, -3.65, 12.05), 0.07, ST, 8)
    return sdone(bm, "BWS_Crane", col, (x, 0, 13.4))


# ---- pad and substation --------------------------------------------------------------------------------------------
def build_base(col):
    bm = bmesh.new()
    x0, y0, x1, y1 = PAD
    add_box(bm, (x0, y0, -0.6), (x1, y1, 0.12), CO)
    add_box(bm, (GX0 - 0.1, -GY - 0.1, 0.12), (GX1 + 0.1, GY + 0.1, 0.2), CO)       # floor of the hall
    add_prism(bm, (GX1 + 0.1, -DOOR_W - 0.9, x1, DOOR_W + 0.9), 0.12, (GX1 + 0.1, -DOOR_W - 0.9, GX1 + 1.0, DOOR_W + 0.9), 0.2, CO)
    for s in (-1, 1):                                                              # lane of the machine
        for i in range(14):
            x = GX0 + 1.5 + i * 3.0
            add_box(bm, (x, s * 6.1 - 0.09, 0.2), (x + 1.9, s * 6.1 + 0.09, 0.206), YE)
        add_cyl(bm, (x1 - 0.7, s * (DOOR_W + 1.6), 0.12), (x1 - 0.7, s * (DOOR_W + 1.6), 1.25), 0.17, YE, 12)   # bollards
        add_cyl(bm, (x1 - 0.7, s * (DOOR_W + 1.6), 0.8), (x1 - 0.7, s * (DOOR_W + 1.6), 1.02), 0.175, BL, 12)
    for i, c in enumerate(SLOTS):                                                  # connection of each slot: trench, cabinet, number
        x = c + 3.6
        add_box(bm, (x - 0.45, GY, 0.12), (x + 0.45, 10.0, 0.24), ST)
        add_box(bm, (x - 0.5, GY - 0.02, 0.24), (x + 0.5, GY + 0.45, 2.3), DK)
        add_box(bm, (x - 0.42, GY + 0.45, 0.4), (x + 0.42, GY + 0.49, 2.2), YE)
        add_cyl(bm, (x, GY + 0.2, 2.3), (x, GY + 0.2, 2.55), 0.1, LA, 10)
        add_number(bm, i + 1, c, GY + 0.17, 5.4)
    # lightning mast at the rear corner
    add_cyl(bm, (-21.3, 9.3, 0.12), (-21.3, 9.3, 12.0), 0.15, ST, 10)
    add_cyl(bm, (-21.3, 9.3, 12.0), (-21.3, 9.3, 19.0), 0.09, ST, 8)
    add_cyl(bm, (-21.3, 9.3, 19.0), (-21.3, 9.3, 21.5), 0.03, ST, 6)
    return sdone(bm, "BWS_Base", col)


def add_number(bm, n, x, y, z):
    """Number of a slot on the wall that looks to +Y: yellow plate, digit of black bars. Read from outside, so +X is on the left."""
    add_box(bm, (x - 0.8, y, z - 1.1), (x + 0.8, y + 0.06, z + 1.1), YE)
    bars = {1: "bc", 2: "abged", 3: "abgcd", 4: "fgbc"}[n]
    w, h, t = 0.42, 0.72, 0.1
    place = {"a": (0, h, 1), "g": (0, 0, 1), "d": (0, -h, 1), "b": (1, h / 2, 0), "c": (1, -h / 2, 0), "f": (-1, h / 2, 0), "e": (-1, -h / 2, 0)}
    for b in bars:
        side, dz, flat = place[b]
        cx = x - side * w * (0 if n == 1 else 1)
        dx, hz = (w + t, t) if flat else (t, h / 2 + t)
        add_box(bm, (cx - dx, y + 0.06, z + dz - hz), (cx + dx, y + 0.09, z + dz + hz), BL)


def build_module(col):
    """Substation for one excavator: 5 x 5 tiles, origin in the middle of the edge at the hall, Y points away from it."""
    bm = bmesh.new()
    add_box(bm, (-4.9, 0.05, -0.6), (4.9, 9.95, 0.12), CO)
    add_box(bm, (-4.5, 0.75, 0.12), (4.5, 9.45, 0.16), GR)
    for lo, hi in (((-4.7, 0.55), (4.7, 0.75)), ((-4.7, 9.45), (4.7, 9.65)), ((-4.7, 0.75), (-4.5, 9.45)), ((4.5, 0.75), (4.7, 9.45))):
        add_box(bm, (*lo, 0.12), (*hi, 0.28), CO)
    c = [(-4.6, 0.65, 0.28), (4.6, 0.65, 0.28), (4.6, 9.55, 0.28), (-4.6, 9.55, 0.28)]
    for a, b in zip(c, c[1:] + c[:1]):
        add_fence(bm, a, b)
    add_box(bm, (0.55, 9.5, 0.3), (0.67, 9.62, 2.75), YE)                           # gate
    add_box(bm, (3.0, 9.5, 0.3), (3.12, 9.62, 2.75), YE)
    for z in (0.35, 1.4, 2.45):
        add_box(bm, (0.67, 9.53, z), (3.0, 9.59, z + 0.08), YE)
    add_sign(bm, 1.83, 9.6, 1.62, 1)
    add_sign(bm, -2.1, 9.6, 1.5, 1)
    # incoming cables, breakers, bars down to the transformer
    phases, BAR = (-3.4, -2.1, -0.8), 4.5
    add_box(bm, (-3.8, 8.6, 0.14), (-0.4, 9.1, 0.4), CO)
    for x in phases:
        add_box(bm, (x - 0.09, 8.75, 0.4), (x + 0.09, 8.93, 2.75), ST)
        add_cyl(bm, (x + 0.16, 8.84, 0.2), (x + 0.16, 8.84, 2.6), 0.06, BL, 8)
        add_box(bm, (x - 0.16, 8.66, 2.75), (x + 0.24, 9.0, 2.85), ST)
        add_insulator(bm, (x, 8.84, 2.85), BAR - 2.95, 0.16, 7)
        for y in (7.7, 6.4):
            add_insulator(bm, (x, y, 2.3), BAR - 2.4, 0.16, 8)
        add_cyl(bm, (x, 8.84, BAR), (x, 7.7, BAR), 0.045, ST, 8)
        add_cyl(bm, (x, 7.7, BAR), (x, 6.4, BAR), 0.12, ST, 12)
        add_cyl(bm, (x, 6.4, BAR), (x, 4.9, BAR), 0.045, ST, 8)
        add_cyl(bm, (x, 4.9, BAR), (x, 4.9, 4.05), 0.045, ST, 8)
        add_insulator(bm, (x, 4.9, 2.98), 1.0, 0.16, 6)
    for y in (7.7, 6.4):
        add_box(bm, (-3.75, y - 0.14, 2.12), (-0.45, y + 0.14, 2.3), ST)
        for x in (-3.4, -0.8):
            add_box(bm, (x - 0.3, y - 0.3, 0.14), (x + 0.3, y + 0.3, 0.4), CO)
            add_box(bm, (x - 0.09, y - 0.09, 0.4), (x + 0.09, y + 0.09, 2.12), ST)
    add_box(bm, (-2.55, 6.65, 0.4), (-1.65, 7.45, 1.6), ST)                         # drive of the breakers
    add_box(bm, (-2.7, 6.5, 0.14), (-1.5, 7.6, 0.4), CO)
    # transformer in its oil pit
    add_box(bm, (-4.3, 1.1, 0.14), (0.1, 5.75, 0.36), CO)
    add_box(bm, (-4.15, 1.25, 0.36), (-0.05, 5.6, 0.38), GR)
    for x in (-3.3, -0.9):
        add_box(bm, (x - 0.14, 2.3, 0.36), (x + 0.14, 5.5, 0.7), DK)
    add_box(bm, (-3.85, 2.7, 0.7), (-0.35, 5.3, 2.8), DK)
    add_box(bm, (-3.98, 2.57, 2.7), (-0.22, 5.43, 2.98), DK)
    for i in range(5):
        x = -3.6 + i * 0.75
        add_box(bm, (x - 0.05, 5.3, 0.8), (x + 0.05, 5.37, 2.7), DK)
    for i in range(14):                                                            # radiators towards the hall
        x = -3.65 + i * 0.238
        add_box(bm, (x - 0.035, 1.5, 0.9), (x + 0.035, 2.45, 2.6), ST)
    for z in (1.05, 2.45):
        add_cyl(bm, (-3.75, 2.0, z), (-0.45, 2.0, z), 0.08, DK, 8)
        for x in (-3.3, -0.9):
            add_cyl(bm, (x, 2.0, z), (x, 2.75, z), 0.07, DK, 8)
    add_cyl(bm, (-3.5, 3.2, 3.75), (-0.7, 3.2, 3.75), 0.38, DK, 18)                  # conservator
    for x in (-3.0, -1.2):
        add_box(bm, (x - 0.06, 3.05, 2.95), (x + 0.06, 3.35, 3.45), DK)
    # duct, switchgear, trench to the hall
    add_box(bm, (-0.36, 3.5, 1.5), (1.45, 4.2, 2.0), ST)
    add_box(bm, (1.2, 1.0, 0.14), (4.25, 5.9, 0.5), CO)
    add_box(bm, (1.4, 1.2, 0.5), (4.05, 5.7, 3.1), WA)
    add_box(bm, (1.25, 1.05, 3.1), (4.2, 5.85, 3.25), DK)
    for x in (1.4, 4.05):
        for y in (1.2, 5.7):
            add_box(bm, (x - 0.08, y - 0.08, 0.5), (x + 0.08, y + 0.08, 3.1), DK)
    for x in (2.1, 3.35):
        add_box(bm, (x - 0.55, 5.7, 0.6), (x + 0.55, 5.75, 2.7), YE)
        add_box(bm, (x - 0.35, 5.75, 2.05), (x + 0.35, 5.78, 2.4), DK)
    for k in range(5):
        add_box(bm, (4.04, 2.2, 1.1 + k * 0.25), (4.09, 4.4, 1.24 + k * 0.25), DK)
    add_box(bm, (1.9, 2.0, 3.25), (3.5, 4.0, 3.8), ST)
    add_cyl(bm, (2.7, 3.0, 3.8), (2.7, 3.0, 3.9), 0.6, DK, 16)
    add_box(bm, (3.15, 0.05, 0.12), (4.05, 1.0, 0.24), ST)
    # drum with the trailing cable of this excavator
    z = 0.16 + 1.1
    for s in (-1, 1):
        add_cyl(bm, (2.6 + s * 0.8 - 0.06, 7.6, z), (2.6 + s * 0.8 + 0.06, 7.6, z), 1.1, YE, 24)
    add_cyl(bm, (1.86, 7.6, z), (3.34, 7.6, z), 0.8, BL, 20)
    for q in range(6):
        add_cyl(bm, (1.95 + q * 0.23, 7.6, z), (2.0 + q * 0.23, 7.6, z), 0.86, BL, 20)
    for d in (-0.7, 0.7):
        add_box(bm, (1.65, 7.6 + d - 0.12, 0.16), (3.55, 7.6 + d + 0.12, 0.38), DK)
    first = sdone(bm, "BWS_Module1", col)
    for i, c in enumerate(SLOTS):
        o = first if i == 0 else bpy.data.objects.new("BWS_Module%d" % (i + 1), first.data)
        if i:
            col.objects.link(o)
        o.location = (c, 10.0, 0)
    return first


# ---- assembly pad --------------------------------------------------------------------------------------------------
YARD = (-22.0, -32.0, 26.0, -10.0)
RAILS = (-30.5, -11.5)                                          # crane rails, Y
# part, rotation, smallest X, middle Y, height of the lowest point above the pad, places of the timbers along X (0..1)
PARTS = (("Chassis", (), -20.7, -22.8, 0.0, (0.49, 0.70)), ("Rear", (("Y", -REAR_PITCH),), -20.4, -14.6, 0.5, (0.12, 0.5, 0.86)),
         ("Boom", (), -2.2, -15.1, 0.5, (0.2, 0.5, 0.75)), ("Platform", (), -4.6, -22.0, 0.5, (0.2, 0.5, 0.86)),
         ("Weight", (("Z", 90),), -4.3, -27.95, 0.3, (0.2, 0.8)), ("Cabin", (), 3.0, -27.9, 0.3, (0.25, 0.7)),
         ("House", (), 12.0, -20.9, 0.3, (0.15, 0.85)), ("Neck", (("Z", 90),), 12.9, -27.0, 0.3, (0.2, 0.8)),
         ("Wheel", (("X", 90),), 17.9, -21.2, 0.45, (0.3, 0.7)), ("Reel", (("X", 90),), 20.0, -14.6, 0.35, (0.35, 0.65)))
# these lie where they belong, with the chassis
WITH_CHASSIS = ("FrameL", "FrameR", "TrackL", "TrackR")
TOP = 0.12


def piece_of(name):
    """An object with its mesh: BWE_<name>, or only this piece of the chassis or of the upper part, with the origin of the whole."""
    whole = bpy.data.objects.get("BWE_" + name)
    if name not in PIECES:
        return whole, whole.data
    whole = bpy.data.objects["BWE_Chassis" if PIECES.index(name) < 3 else "BWE_Upper"]
    bm = bmesh.new()
    bm.from_mesh(whole.data)
    layer = bm.faces.layers.int["piece"]
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if f[layer] != 1 + PIECES.index(name)], context="FACES")
    mesh = bpy.data.meshes.new("BWS_" + name)
    bm.to_mesh(mesh)
    bm.free()
    for m in whole.data.materials:
        mesh.materials.append(m)
    return whole, mesh


def build_yard(col):
    bm = bmesh.new()
    x0, y0, x1, y1 = YARD
    for y in RAILS:
        add_box(bm, (x0 + 0.3, y - 0.28, TOP), (x1 - 0.3, y + 0.28, TOP + 0.05), DK)
        add_box(bm, (x0 + 0.3, y - 0.05, TOP + 0.05), (x1 - 0.3, y + 0.05, TOP + 0.17), ST)
        for x in (x0 + 0.45, x1 - 0.45):                                           # end stops
            add_box(bm, (x - 0.15, y - 0.22, TOP), (x + 0.15, y + 0.22, TOP + 0.8), YE)
        s = 1 if y < -20 else -1
        n = 42
        for i in range(0, n, 2):                                                   # keep clear of the crane
            x = x0 + 1 + i * (x1 - x0 - 2) / n
            add_box(bm, (x, y + s * 0.95 - 0.08, TOP), (x + 1.0, y + s * 0.95 + 0.08, TOP + 0.006), YE)
    bpy.context.view_layer.update()
    for name, rots, xmin, ymid, z, timbers in PARTS:
        m = Matrix.Identity(4)
        for ax, deg in rots:
            m = R(ax, deg) @ m
        members = [(n, piece_of(n)[1]) for n in (name, *(WITH_CHASSIS if name == "Chassis" else ()))]
        src = members[0][1]
        pts = [m @ v.co for _, mesh in members for v in mesh.vertices]
        lo = [min(p[i] for p in pts) for i in range(3)]
        hi = [max(p[i] for p in pts) for i in range(3)]
        m = T(xmin - lo[0], ymid - (lo[1] + hi[1]) / 2, TOP + z - lo[2]) @ m
        for n, mesh in members:
            q = bpy.data.objects.new("BWS_Part_" + n, mesh)
            col.objects.link(q)
            q.matrix_world = m
        a, b = Vector((xmin, ymid - (hi[1] - lo[1]) / 2)), Vector((xmin + hi[0] - lo[0], ymid + (hi[1] - lo[1]) / 2))
        g, w = 0.2, 0.07                                                           # outline of the bay with corners
        for p, q in (((a.x - g, a.y - g), (b.x + g, a.y - g)), ((a.x - g, b.y + g), (b.x + g, b.y + g)),
                     ((a.x - g, a.y - g), (a.x - g, b.y + g)), ((b.x + g, a.y - g), (b.x + g, b.y + g))):
            add_box(bm, (p[0] - w, p[1] - w, TOP), (q[0] + w, q[1] + w, TOP + 0.005), YE)
        if timbers:
            t = BVHTree.FromPolygons([m @ v.co for v in src.vertices], [tuple(p.vertices) for p in src.polygons])
            rb = bmesh.new()
            for f in timbers:                                                      # stacks of beams up to the underside of the part
                x = a.x + (b.x - a.x) * f
                hits = {}
                for dx in (-0.12, 0.0, 0.12):
                    for i in range(61):
                        y = a.y + (b.y - a.y) * i / 60
                        h = t.ray_cast(Vector((x + dx, y, -1)), Vector((0, 0, 1)))[0]
                        if h:
                            hits[y] = min(hits.get(y, 99), h.z)
                if not hits:
                    continue
                low = min(hits.values())
                ys = [y for y, h in hits.items() if h < low + 0.12]
                n = max(1, round((low - TOP) / 0.3))
                for i in range(n):
                    z0, z1 = TOP + (low - TOP) * i / n, TOP + (low - TOP) * (i + 1) / n
                    if (n - i) % 2:                                                # the top layer runs across the part
                        add_box(rb, (x - 0.16, min(ys) - 0.35, z0), (x + 0.16, max(ys) + 0.35, z1), WO)
                    else:
                        for y in {min(ys), max(ys)}:
                            for d in (-0.2, 0.2):
                                add_box(rb, (x - 0.65, y + d - 0.14, z0), (x + 0.65, y + d + 0.14, z1), WO)
            sdone(rb, "BWS_Rest_" + name, col)
    # crates and pipes by the front edge: the last two deliveries
    yard, bm = bm, bmesh.new()
    for x, y, w, d, h, mt in ((7.7, -28.6, 1.5, 1.1, 1.0, WO), (9.3, -28.5, 1.2, 1.2, 1.2, WO), (7.8, -27.1, 1.2, 0.9, 0.8, ST), (9.2, -27.1, 0.9, 0.9, 0.7, YE)):
        add_box(bm, (x - w / 2, y - d / 2, TOP + 0.12), (x + w / 2, y + d / 2, TOP + 0.12 + h), mt)
        for s in (-1, 1):
            add_box(bm, (x - w / 2, y + s * d * 0.35 - 0.06, TOP), (x + w / 2, y + s * d * 0.35 + 0.06, TOP + 0.12), DK)
            add_box(bm, (x + s * w * 0.3 - 0.05, y - d / 2 - 0.02, TOP + 0.12), (x + s * w * 0.3 + 0.05, y + d / 2 + 0.02, TOP + 0.14 + h), DK)
    sdone(bm, "BWS_Part_Crates", col)
    bm = bmesh.new()
    for i, (y, z) in enumerate(((0, 0), (0.34, 0), (0.68, 0), (0.17, 0.29), (0.51, 0.29))):
        add_cyl(bm, (10.3, -28.3 + y, TOP + 0.32 + z), (12.5, -28.3 + y, TOP + 0.32 + z), 0.16, ST, 10)
    for x in (10.7, 12.1):
        add_box(bm, (x - 0.08, -28.6, TOP), (x + 0.08, -27.3, TOP + 0.16), WO)
    sdone(bm, "BWS_Part_Pipes", col)
    bm = yard
    for x in (-21.3, 25.3):                                                        # light masts
        s = 1 if x < 0 else -1
        add_box(bm, (x - 0.35, -31.7, TOP), (x + 0.35, -31.0, TOP + 0.5), CO)
        add_cyl(bm, (x, -31.35, TOP + 0.5), (x, -31.35, 15.5), 0.13, ST, 10)
        add_box(bm, (x - 1.1, -31.42, 15.4), (x + 1.1, -31.28, 15.55), DK)
        for d in (-0.8, 0, 0.8):
            add_box(bm, (x + d - 0.28, -31.3, 15.0), (x + d + 0.28, -31.05, 15.4), DK)
            add_box(bm, (x + d - 0.24, -31.06, 15.02), (x + d + 0.24, -31.03, 15.36), LA)
    return sdone(bm, "BWS_Yard", col)


GANTRY = (4.0, -20.0)                                           # rest place: X of the crane, Y of its trolley
HOOK = 9.2                                                      # underside of the hook block at rest
GIRDER = 12.6                                                   # underside of the girders


def build_gantry(col):
    bm = bmesh.new()
    x, z0 = GANTRY[0], TOP + 0.17
    a, b = RAILS
    for y in RAILS:
        for d in (-3.2, 3.2):                                                      # bogies
            for w in (-0.45, 0.45):
                add_cyl(bm, (x + d + w, y - 0.1, z0 + 0.26), (x + d + w, y + 0.1, z0 + 0.26), 0.26, ST, 14)
            for q in (-0.17, 0.17):
                add_box(bm, (x + d - 0.8, y + q - 0.04, z0 + 0.12), (x + d + 0.8, y + q + 0.04, z0 + 0.62), DK)
            s = -1 if d < 0 else 1
            add_box(bm, (x + d + s * 0.85 - 0.12, y - 0.2, z0 + 0.2), (x + d + s * 0.85 + 0.12, y + 0.2, z0 + 0.5), BL)
            add_beam(bm, (x + d, y, z0 + 1.0), (x + s * 1.05, y, GIRDER), 0.5, 0.62, YE, 0.6, 0.7)       # leg
        add_box(bm, (x - 3.9, y - 0.27, z0 + 0.6), (x + 3.9, y + 0.27, z0 + 1.15), YE)
        k = 0.52
        add_box(bm, (x - 2.1, y - 0.16, GIRDER * k), (x + 2.1, y + 0.16, GIRDER * k + 0.36), YE)
        add_box(bm, (x - 1.5, y - 0.3, GIRDER - 0.3), (x + 1.5, y + 0.3, GIRDER), YE)
        for i in range(8):                                                         # stripes on the lower beam
            add_box(bm, (x - 3.9 + i * 0.98, y - 0.28, z0 + 0.62), (x - 3.9 + i * 0.98 + 0.45, y + 0.28, z0 + 0.8), BL)
    for d in (-1.05, 1.05):                                                        # girders with the rails of the trolley
        add_box(bm, (x + d - 0.28, a - 0.9, GIRDER), (x + d + 0.28, b + 0.5, GIRDER + 1.25), YE)
        add_box(bm, (x + d - 0.05, a - 0.6, GIRDER + 1.25), (x + d + 0.05, b + 0.3, GIRDER + 1.35), ST)
        n = 12
        for i in range(n + 1):
            y = a - 0.6 + (b - a + 0.9) * i / n
            s = -1 if d < 0 else 1
            add_box(bm, (x + d + s * 0.28 - 0.03, y - 0.04, GIRDER + 0.05), (x + d + s * 0.28 + 0.03, y + 0.04, GIRDER + 1.2), YE)
    for y in (a - 0.8, b + 0.4):
        add_box(bm, (x - 1.3, y - 0.12, GIRDER + 0.3), (x + 1.3, y + 0.12, GIRDER + 0.95), YE)
    add_box(bm, (x + 1.33, a - 0.7, GIRDER + 1.2), (x + 2.05, b + 0.3, GIRDER + 1.25), ST)                 # walkway
    add_handrail(bm, (x + 2.02, a - 0.7, GIRDER + 1.25), (x + 2.02, b + 0.3, GIRDER + 1.25), YE)
    add_ladder(bm, (x + 1.7, a - 0.5, 1.4), GIRDER + 1.25, (1, 0, 0), YE)
    c = a + 2.0                                                                    # cabin below the girders
    add_box(bm, (x - 2.5, c - 0.85, GIRDER - 1.95), (x - 1.0, c + 0.85, GIRDER - 0.05), YE)
    add_box(bm, (x - 2.35, c + 0.85, GIRDER - 1.45), (x - 1.15, c + 0.88, GIRDER - 0.35), GL)
    add_box(bm, (x - 2.53, c - 0.65, GIRDER - 1.45), (x - 2.5, c + 0.65, GIRDER - 0.35), GL)
    crane = sdone(bm, "BWS_Gantry", col, (x, 0, 0))
    bm = bmesh.new()
    y = GANTRY[1]
    zt = GIRDER + 1.35
    for d in (-1.05, 1.05):
        for w in (-0.8, 0.8):
            add_cyl(bm, (x + d - 0.08, y + w, zt + 0.16), (x + d + 0.08, y + w, zt + 0.16), 0.16, ST, 12)
        add_box(bm, (x + d - 0.14, y - 1.15, zt + 0.2), (x + d + 0.14, y + 1.15, zt + 0.42), DK)
    add_box(bm, (x - 1.2, y - 1.05, zt + 0.42), (x + 1.2, y + 1.05, zt + 0.54), DK)
    add_cyl(bm, (x - 0.75, y, zt + 0.98), (x + 0.75, y, zt + 0.98), 0.4, ST, 18)
    for d in (-0.85, 0.85):
        add_box(bm, (x + d - 0.09, y - 0.45, zt + 0.54), (x + d + 0.09, y + 0.45, zt + 1.3), YE)
    add_motor(bm, T(x - 0.7, y + 0.78, zt + 0.82) @ Matrix.Scale(0.5, 4), DK, ST, 1.0)
    trolley = sdone(bm, "BWS_Trolley", col, (x, y, zt))
    bm = bmesh.new()
    drum = zt + 0.6
    for d in (-0.4, 0.4):
        for w in (-0.12, 0.12):
            add_cyl(bm, (x + d, y + w, drum - 1), (x + d, y + w, drum), 0.03, BL, 5)
    ropes = sdone(bm, "BWS_Ropes", col, (x, y, drum))
    ropes.scale.z = drum - HOOK - 0.5
    bm = bmesh.new()
    add_box(bm, (x - 0.55, y - 0.24, HOOK), (x + 0.55, y + 0.24, HOOK + 0.75), YE)
    for d in (-0.5, 0.5):
        add_box(bm, (x + d - 0.07, y - 0.26, HOOK + 0.1), (x + d + 0.07, y + 0.26, HOOK + 0.65), BL)
    add_cyl(bm, (x, y, HOOK - 0.35), (x, y, HOOK), 0.08, ST, 8)
    ring = [(0, -0.35), (0.22, -0.45), (0.26, -0.68), (0.08, -0.84), (-0.16, -0.78), (-0.22, -0.6)]
    for p, q in zip(ring, ring[1:]):
        add_cyl(bm, (x + p[0], y, HOOK + p[1]), (x + q[0], y, HOOK + q[1]), 0.07, ST, 8)
    hook = sdone(bm, "BWS_Hook", col, (x, y, HOOK - 0.8))
    for o in (ropes, hook):
        o.parent = trolley
        o.matrix_parent_inverse = Matrix.Translation((-x, -y, -zt))
    trolley.parent = crane
    trolley.matrix_parent_inverse = crane.matrix_world.inverted() if crane.matrix_world.translation.length else Matrix.Translation((-x, 0, 0))


def check_gantry(col):
    """The crane may touch nothing on its whole way, whatever the place of the trolley."""
    def tree(o, dx=0.0, dy=0.0):
        m = Matrix.Translation((dx, dy, 0)) @ o.matrix_world
        return BVHTree.FromPolygons([m @ q.co for q in o.data.vertices], [tuple(p.vertices) for p in o.data.polygons])

    fixed = [(o.name, tree(o)) for o in col.objects if o.name.startswith(("BWS_Part", "BWS_Rest", "BWS_Hall"))]
    g, t = bpy.data.objects["BWS_Gantry"], bpy.data.objects["BWS_Trolley"]
    bad = set()
    for x in range(-17, 22, 2):
        moving = [("crane", tree(g, x - GANTRY[0]))] + [("trolley", tree(t, x - GANTRY[0], y - GANTRY[1])) for y in range(-28, -13, 2)]
        bad |= {(x, a, n) for a, f in moving for n, h in fixed if f.overlap(h)}
    print("BWS gantry crane:", sorted(bad)[:6] or "clear")
    names = [n for n, _ in fixed if n.startswith("BWS_Part")]
    trees = dict(fixed)
    print("BWS parts touching each other:", [(a, b) for i, a in enumerate(names) for b in names[i + 1:]
                                              if trees[a].overlap(trees[b]) and not all(n[9:] in ("Chassis", *WITH_CHASSIS) for n in (a, b))] or "none")


def build_station():
    col = collection("BWS")
    build_base(col)
    build_module(col)
    build_hall(col)
    build_door(col)
    build_crane(col)
    build_yard(col)
    build_gantry(col)
    bpy.context.view_layer.update()
    check_gantry(col)
    tris = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in col.objects)

    def tree(o, dz=0.0):
        m = Matrix.Translation((0, 0, dz)) @ o.matrix_world
        return BVHTree.FromPolygons([m @ q.co for q in o.data.vertices], [tuple(p.vertices) for p in o.data.polygons])

    # the machine drives out with the door open: nothing may touch it on the way (the floor is 0.2 m above the ground)
    hits = set()
    fixed = [(o.name, tree(o)) for o in col.objects if o.name in ("BWS_Hall", "BWS_Crane")]
    fixed += [(o.name, tree(o, (DOOR_N - i) * DOOR_P - (DOOR_P * 0.02))) for i, o in enumerate(o for o in col.objects if "Door" in o.name)]
    for step in range(0, 46, 1):
        for o in bpy.data.collections["BWE"].objects:
            m = Matrix.Translation((step, 0, 0.21)) @ o.matrix_world
            t = BVHTree.FromPolygons([m @ q.co for q in o.data.vertices], [tuple(p.vertices) for p in o.data.polygons])
            hits |= {(step, o.name, n) for n, f in fixed if t.overlap(f)}
    print("BWS", tris, "triangles, way out:", sorted(hits)[:8] or "clear")


build_station()
