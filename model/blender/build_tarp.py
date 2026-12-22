"""A part of the excavator on the bed of a truck: one large load under a tarpaulin. Runs after build_station.py.

Collection BWT: BWT_Tarp and BWT_Ropes; the origin is the middle of the bed of a T2 truck, X its heading. It stands away from the station.
"""
TARP_L, TARP_W = 2.35, 1.2                                      # half length and width of the load
TARP_AT = (0.0, 60.0, 0.0)


def bump(x, lo, hi, soft):
    """1 between lo and hi, soft edges outside."""
    def up(t):
        t = max(0.0, min(1.0, t))
        return t * t * (3 - 2 * t)
    return up((x - lo + soft) / soft) * up((hi + soft - x) / soft)


def tarp_top(x, y):
    """What lies below: a tall block, something round before it, the rest is low."""
    return (1.15 + 0.75 * bump(x, -1.5, 0.35, 0.35) * bump(abs(y), -1, 0.65, 0.45) + 0.38 * bump(x, 1.0, 1.7, 0.4) * bump(abs(y), -1, 0.5, 0.5)
            + 0.03 * math.sin(3.1 * x + 1) * math.cos(4.3 * y))


def build_tarp():
    col = collection("BWT")
    m = smats() + [material("BS_Tarp", (0.1, 0.12, 0.08), 0.85)]
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    n = 72
    # rings from the middle of the top over the shoulder down to the hem: share of the outline, share of the height
    rings = [(0.18, 1.0), (0.36, 1.0), (0.54, 1.0), (0.7, 1.0), (0.83, 0.995), (0.92, 0.97), (0.975, 0.91), (1.0, 0.8), (1.01, 0.6),
             (1.025, 0.4), (1.045, 0.2), (1.07, 0.0)]
    rows = []
    for share, height in rings:
        row = []
        for i in range(n):
            a = 2 * math.pi * i / n
            c, s = math.cos(a), math.sin(a)
            r = (abs(c) ** 7 + abs(s) ** 7) ** (-1 / 7)                            # a rectangle with round corners
            fold = (1 - height) * (0.045 * math.sin(11 * a + 0.6) + 0.03 * math.sin(23 * a + 2.1) + 0.02 * math.sin(37 * a))
            x, y = TARP_L * r * c * share, TARP_W * r * s * share
            top = tarp_top(max(-TARP_L, min(TARP_L, x)), max(-TARP_W, min(TARP_W, y)))
            hem = 0.07 + 0.05 * math.sin(7 * a + 1.3)
            row.append(bm.verts.new((x + c * fold, y + s * fold, hem + (top - hem) * height)))
        rows.append(row)
    middle = bm.verts.new((0, 0, tarp_top(0, 0)))
    around = [0.0]                                                                 # texture: U round the load, V down its sides
    for i in range(n):
        around.append(around[-1] + (rows[7][(i + 1) % n].co - rows[7][i].co).length)
    laps = round(around[-1] / 2.0)
    down = [0.0] * n
    for k, hi in enumerate(rows):
        lo = rows[k - 1] if k else None
        after = [d + (hi[i].co - (lo[i].co if lo else middle.co)).length for i, d in enumerate(down)]
        for i in range(n):
            j = (i + 1) % n
            f = bm.faces.new((lo[i], hi[i], hi[j], lo[j]) if lo else (middle, hi[i], hi[j]))
            f.material_index = len(m) - 1
            f.smooth = True
            for l in f.loops:
                if rings[k][1] > 0.94:                                             # flat on the top
                    l[uv].uv = (l.vert.co.x / 2.0, l.vert.co.y / 2.0)
                else:
                    e = i + 1 if l.vert in (hi[j], lo[j]) else i
                    l[uv].uv = (around[e] / around[-1] * laps, (after if l.vert in (hi[i], hi[j]) else down)[e % n] / 2.0)
        down = after
    bm.normal_update()
    skin = BVHTree.FromBMesh(bm)
    tarp = obj_from_bm(bm, "BWT_Tarp", col, m)

    bm = bmesh.new()

    def rope(origin, side, w):
        """Pulled tight across the load: from one high place of the skin to the next, as seen from the line through its middle."""
        points = []
        for i in range(-50, 51):
            d = side * math.sin(math.radians(i * 2)) + Vector((0, 0, math.cos(math.radians(i * 2))))
            hit = skin.ray_cast(origin + d * 8, -d)[0]
            if not hit:
                continue
            while len(points) > 1:                                                 # convex: the last place is lower than the rope over it
                a, b = points[-2] - origin, points[-1] - origin
                c = hit - origin
                (ax, ay), (bx, by), (cx, cy) = ((v.dot(side), v.z) for v in (a, b, c))
                if (bx - ax) * (cy - ay) - (by - ay) * (cx - ax) < 0:
                    break
                points.pop()
            points.append(hit)
        points = [p + (p - origin).normalized() * 0.02 for p in points]
        for p, q in zip(points, points[1:]):
            add_beam(bm, p, q, w, 0.03, BL)

    for x in (-1.75, -0.6, 0.55, 1.7):
        rope(Vector((x, 0, 0.35)), Vector((0, 1, 0)), 0.08)
        for s in (-1, 1):                                                          # ratchets on the sides
            hit = skin.ray_cast(Vector((x, s * 4, 0.55)), Vector((0, -s, 0)))[0]
            add_box(bm, (x - 0.07, hit.y - 0.05, 0.45), (x + 0.07, hit.y + 0.05, 0.68), ST)
    rope(Vector((0, 0, 0.35)), Vector((1, 0, 0)), 0.06)
    for x in (-1.8, -0.6, 0.6, 1.8):                                               # beams the load stands on
        add_box(bm, (x - 0.09, -TARP_W - 0.12, 0.0), (x + 0.09, TARP_W + 0.12, 0.13), WO)
    ropes = obj_from_bm(bm, "BWT_Ropes", col, m)
    both = (tarp, ropes)
    size = [tuple(round(f(v.co[i] for o in both for v in o.data.vertices), 2) for f in (min, max)) for i in range(3)]
    for o in both:
        o.location = TARP_AT
    bpy.context.view_layer.update()
    print("BWT", sum(len(p.vertices) - 2 for o in both for p in o.data.polygons), "triangles, extent", size)


build_tarp()
