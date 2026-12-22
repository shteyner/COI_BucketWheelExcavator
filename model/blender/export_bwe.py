"""Export the excavator, its station and the load of a truck for Unity, a binary file each. Runs after build_bwe.py, build_station.py and texture.py.

Unity is left-handed with Y up: (x, y, z) here -> (x, z, y) there; the mapping mirrors, so triangles go as (0, 2, 1).
Every object keeps its own axes and its origin on its pivot; the digging boom is written level, Unity turns it.
File: count; per object name, parent, position in the parent, sub-meshes (material, vertices of 8 floats, indices).
Objects without sub-meshes only mark a place for the mod.
"""
import struct

NAMES = {"BWE_Chassis": ("Chassis", ""), "BWE_Reel": ("Reel", ""), "BWE_TrackL": ("TrackLeft", ""), "BWE_TrackR": ("TrackRight", ""),
         "BWE_Upper": ("rotate_base", ""), "BWE_Boom": ("Boom", "rotate_base"), "BWE_Wheel": ("Wheel", "Boom"),
         "BWE_Rear": ("Rear", "rotate_base")}
KEYS = {"BK_Yellow": "yellow", "BW_Dark": "dark", "BK_Railing": "steel", "BK_Belt": "belt", "BK_Glass": "glass", "BK_Void": "void",
        "BW_Lamp": "lamp", "BW_Track": "track", "BS_Concrete": "concrete", "BS_Wall": "wall", "BS_Roof": "roof", "BS_Black": "black", "BS_Wood": "wood",
        "BS_Gravel": "gravel", "BS_Ceramic": "ceramic", "BS_Tarp": "tarp"}
BELTS = {"BWE_Boom": (0, BOOM_P), "BWE_Rear": (1, REAR_P)}      # number of the conveyor in _open_belts, pivot it was built around
BELT_TILE = 2.0                                                 # metres per repeat of the belt texture, as in texture.py
PITCH_MIN, PITCH_MAX = -30, 2                                   # range of the digging boom in the game, see BweAnimation.cs
RAMS = [((3.95, -0.95, 3.05 + LIFT), (RAM_X, -0.95, -0.72)), ((3.95, 0.95, 3.05 + LIFT), (RAM_X, 0.12, -0.72))]     # as in build_rams


def conv(p):
    return (p[0], p[2], p[1])


def belt_u(number, pivot):
    """Texture of a belt: U runs against the travel all the way round, V across."""
    m, length, r = _open_belts[number]
    inv = m.inverted()

    def of(points):
        q = [inv @ (p / SCALE + pivot) for p in points]
        c = sum(q, Vector()) / len(q)

        def along(p):
            if c.x > length:
                return length + r * math.atan2(p.x - length, p.z + r)
            if c.x < 0:
                return 2 * length + math.pi * r + r * math.atan2(-p.x, -(p.z + r))
            return p.x if c.z > -r else length + math.pi * r + (length - p.x)

        return [(-along(p) * SCALE / BELT_TILE, p.y * SCALE / BELT_TILE) for p in q]
    return of


def subs_of(obj, keep, belt=None):
    me = obj.data
    me.calc_loop_triangles()
    uv = me.uv_layers["UVMap"]
    subs = {}
    for tri in me.loop_triangles:
        key = KEYS[me.materials[tri.material_index].name]
        if not keep(key):
            continue
        verts, index, lookup = subs.setdefault(key, ([], [], {}))
        points = [me.vertices[i].co for i in tri.vertices]
        tex = belt(points) if belt else [tuple(uv.data[l].uv) for l in tri.loops]
        if key == "track":                                                         # the game expects U to grow to the rear on the upper run
            tex = [(-u, v) for u, v in tex]
        for k in (0, 2, 1):
            v = tuple(round(x, 4) for x in (*conv(points[k]), *conv(tri.split_normals[k]), *tex[k]))
            i = lookup.get(v)
            if i is None:
                i = lookup[v] = len(verts)
                verts.append(v)
            index.append(i)
    return subs


def ram_mesh(parts):
    bm = bmesh.new()
    for a, b, radius, n in parts:
        add_cyl(bm, a, b, radius, ST, n)
    o = obj_from_bm(bm, "BWX_Ram", collection("BWX"), mats())
    box_uv(o)
    return subs_of(o, lambda k: True)


def export():
    rows = []                                                                      # name, parent, position, subs
    for src, (name, parent) in NAMES.items():
        obj = bpy.data.objects[src]
        inv = bpy.data.objects[next(s for s, n in NAMES.items() if n[0] == parent)].matrix_world.inverted() if parent else Matrix()
        belt = src in BELTS
        rows.append((name, parent, (inv @ obj.matrix_world).translation, subs_of(obj, lambda k: k != "lamp" and not (belt and k == "belt"))))
        lamps = subs_of(obj, lambda k: k == "lamp")
        if lamps:                                                                  # apart: the game dims the first material of a renderer
            rows.append((name + "Lamps", name, Vector(), lamps))
        if belt:
            number, pivot = BELTS[src]
            rows.append((name + "Belt", name, Vector(), subs_of(obj, lambda k: k == "belt", belt_u(number, pivot))))
            note = _belt_notes[number][1]
            for i, mark in enumerate(("Start", "End", "Top")):
                rows.append((f"{name}Load{mark}", name, (Vector(note[3 * i:3 * i + 3]) - pivot) * SCALE, {}))
    upper, boom = bpy.data.objects["BWE_Upper"], bpy.data.objects["BWE_Boom"]
    pivot = upper.matrix_world.inverted() @ boom.matrix_world.translation
    for i, (a, b) in enumerate(RAMS):
        a = upper.matrix_world.inverted() @ (Vector(a) * SCALE)
        b = Vector(b) * SCALE
        d = [(pivot + Matrix.Rotation(math.radians(-p), 3, "Y") @ b - a).length for p in range(PITCH_MIN, PITCH_MAX + 1)]
        r, barrel = 0.18, min(d) - 0.15
        rod = max(d) - barrel + 0.25
        x = Vector((1, 0, 0))
        eye = [(Vector((0, -r * 1.3, 0)), Vector((0, r * 1.3, 0)), r * 1.1, 8)]
        rows.append((f"RamBarrel{i}", "rotate_base", a,
                     ram_mesh([(Vector(), x * barrel, r, 10), (x * (barrel - 0.2), x * (barrel + 0.02), r * 1.25, 10)] + eye)))
        rows.append((f"RamRod{i}", "rotate_base", a, ram_mesh([(Vector(), x * rod, r * 0.5, 8)] + eye)))
        rows.append((f"RamEnd{i}", "Boom", b, {}))
        print("ram", i, "length %.2f..%.2f, barrel %.2f, rod %.2f" % (min(d), max(d), barrel, rod))

    write("excavator", rows)


# the origin of the station in the game is the middle of its 24 x 21 tiles
STATION_MIDDLE = Vector(((PAD[0] + PAD[2]) / 2, (PAD[1] + PAD[3]) / 2, 0))
STATION = ["BWS_Base", "BWS_Yard", "BWS_Hall", "BWS_Crane", "BWS_Gantry", "BWS_Trolley", "BWS_Hook", "BWS_Ropes"] + ["BWS_Door%d" % (i + 1) for i in range(DOOR_N)]


def export_station():
    """The parts of the next machine on the pad are hidden, the mod shows those that have been delivered."""
    rows = []
    for src in STATION:
        obj = bpy.data.objects[src]
        parent = {"BWS_Trolley": "BWS_Gantry", "BWS_Hook": "BWS_Trolley", "BWS_Ropes": "BWS_Trolley"}.get(src, "")
        origin = bpy.data.objects[parent].matrix_world.translation if parent else STATION_MIDDLE
        rows.append((src[4:], parent[4:], obj.matrix_world.translation - origin, subs_of(obj, lambda k: k != "lamp")))
        lamps = subs_of(obj, lambda k: k == "lamp")
        if lamps:
            rows.append((src[4:] + "Lamps", src[4:], Vector(), lamps))
    # Part1..16, one trip each; Mount1..16: where the crane puts them, the machine grows on its chassis
    place = bpy.data.objects["BWS_Part_Chassis"].matrix_world @ bpy.data.objects["BWE_Chassis"].matrix_world.inverted()
    upper = bpy.data.objects["BWE_Upper"]
    deck = [place @ upper.matrix_world @ v.co for v in upper.data.vertices]
    for i, part in enumerate(PART_ORDER):
        lying = bpy.data.objects["BWS_Part_" + part]
        machine = piece_of(part)[0] if part not in ("Crates", "Pipes") else None
        if machine:
            mount = place @ machine.matrix_world
        else:                                                                      # crates and pipes: onto the deck behind the turntable
            pts = [v.co for v in lying.data.vertices]
            mid = Vector(((min(p.x for p in pts) + max(p.x for p in pts)) / 2, (min(p.y for p in pts) + max(p.y for p in pts)) / 2, TOP))
            at = place @ Vector((-3.6, 0, 0))
            top = max(p.z for p in deck if abs(p.x - at.x) < 1.8 and abs(p.y - at.y) < 1.5)
            mount = Matrix.Translation(Vector((at.x, at.y, top)) - mid)
        rows.append((f"Mount{i + 1}", "", mount.translation - STATION_MIDDLE, {}, mount.to_quaternion()))
        rows.append((f"Part{i + 1}", "", Vector(), {}))
        for src in ("BWS_Part_" + part, "BWS_Rest_" + part):
            obj = bpy.data.objects.get(src)
            if obj:
                rows.append((f"Part{i + 1}{src[4:8]}", f"Part{i + 1}", obj.matrix_world.translation - STATION_MIDDLE,
                             subs_of(obj, lambda k: k != "lamp"), obj.matrix_world.to_quaternion()))
    write("station", rows)


# in this order the crane takes them
PART_ORDER = ("Chassis", *WITH_CHASSIS, "Reel", "Platform", "Weight", "House", "Neck", "Cabin", "Boom", "Wheel", "Rear", "Crates", "Pipes")


def export_substation():
    obj = bpy.data.objects["BWS_Module1"]
    rows = [("Module", "", Vector((0, -5, 0)), subs_of(obj, lambda k: k != "lamp"))]            # origin of the game: the middle of its 5 x 5 tiles
    lamps = subs_of(obj, lambda k: k == "lamp")
    if lamps:
        rows.append(("ModuleLamps", "Module", Vector(), lamps))
    write("substation", rows)


def export_tarp():
    write("tarp", [(n, "", Vector(), subs_of(bpy.data.objects["BWT_" + n], lambda k: True)) for n in ("Tarp", "Ropes")])


def write(file, rows):
    out = os.path.dirname(MODEL[:-1]) + f"/unity/BweExport/{file}.bin"
    os.makedirs(os.path.dirname(out), exist_ok=True)

    def wstr(f, s):
        f.write(struct.pack("<i", len(s)) + s.encode("ascii"))

    total = 0
    with open(out, "wb") as f:
        f.write(struct.pack("<i", len(rows)))
        for name, parent, pos, subs, *turn in rows:
            q = turn[0] if turn else (1, 0, 0, 0)
            wstr(f, name)
            wstr(f, parent)
            f.write(struct.pack("<3f", *conv(pos)))
            f.write(struct.pack("<4f", -q[1], -q[3], -q[2], q[0]))                  # Y and Z swapped: a mirror, so the turn goes the other way
            f.write(struct.pack("<i", len(subs)))
            for key, (verts, index, _) in subs.items():
                wstr(f, key)
                f.write(struct.pack("<i", len(verts)))
                for v in verts:
                    f.write(struct.pack("<8f", *v))
                f.write(struct.pack("<i%di" % len(index), len(index), *index))
                total += len(index) // 3
            print("%-14s in %-12s at %s %s" % (name, parent or "-", tuple(round(c, 2) for c in conv(pos)),
                                               {k: len(s[1]) // 3 for k, s in subs.items()}))
    print("exported", len(rows), "objects,", total, "triangles")


export()
export_station()
export_substation()
export_tarp()
