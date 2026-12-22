"""Parts of machines shared by the model scripts (from the LandfillShip mod): boxes, beams, belts, drives, rails; and the
texture kit with its UV mapping. Executed before the other scripts of this folder."""
import math
import os

import bmesh
import bpy
from mathutils import Matrix, Vector

KIT = MODEL + "tex/kit/"
_belt_notes = []            # where the loads of the belts lie: (bmesh, 12 numbers)
_open_belts = []            # frame, length and pulley radius of every open conveyor, in the order they were built


def material(name, rgb, rough=0.8, metal=0.0):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*rgb, 1)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    mat.diffuse_color = (*rgb, 1)
    return mat


def collection(name):
    old = bpy.data.collections.get(name)
    if old:
        for obj in list(old.objects):
            bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.collections.remove(old)
    col = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(col)
    return col


def obj_from_bm(bm, name, col, mats):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    for m in mats:
        mesh.materials.append(m)
    col.objects.link(obj)
    return obj


BOX_FACES = ((0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7))


def add_box(bm, lo, hi, mat=0, matrix=None):
    x0, y0, z0 = lo
    x1, y1, z1 = hi
    pts = [Vector(p) for p in ((x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
                               (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1))]
    v = [bm.verts.new(matrix @ p if matrix else p) for p in pts]
    for idx in BOX_FACES:
        bm.faces.new([v[i] for i in idx]).material_index = mat


def add_cyl(bm, a, b, radius, mat=0, seg=16):
    a, b = Vector(a), Vector(b)
    axis = (b - a).normalized()
    side = axis.cross(Vector((0, 0, 1)))
    if side.length < 1e-4:
        side = Vector((1, 0, 0))
    side.normalize()
    up = side.cross(axis)
    rings = []
    for p in (a, b):
        rings.append([bm.verts.new(p + radius * (math.cos(t) * side + math.sin(t) * up))
                      for t in (2 * math.pi * i / seg for i in range(seg))])
    for i in range(seg):
        j = (i + 1) % seg
        bm.faces.new((rings[0][i], rings[0][j], rings[1][j], rings[1][i])).material_index = mat
    bm.faces.new(rings[0]).material_index = mat
    bm.faces.new(rings[1]).material_index = mat


def R(axis, deg):
    return Matrix.Rotation(math.radians(deg), 4, axis)


def T(x, y, z):
    return Matrix.Translation((x, y, z))


def frame(origin, yaw=0.0, pitch=0.0):
    """Local X runs along the heading (yaw, degrees from +X) and climbs by pitch degrees; Z stays in the vertical plane."""
    return Matrix.Translation(origin) @ R("Z", yaw) @ R("Y", -pitch)


def mcyl(bm, m, a, b, r, mat, seg=8):
    add_cyl(bm, m @ Vector(a), m @ Vector(b), r, mat, seg)


def add_prism(bm, r0, z0, r1, z1, mat, m=None):
    """Frustum between the rectangle r0 = (x0, y0, x1, y1) at z0 and r1 at z1."""
    pts = [(r0[0], r0[1], z0), (r0[2], r0[1], z0), (r0[2], r0[3], z0), (r0[0], r0[3], z0),
           (r1[0], r1[1], z1), (r1[2], r1[1], z1), (r1[2], r1[3], z1), (r1[0], r1[3], z1)]
    v = [bm.verts.new(m @ Vector(p) if m else Vector(p)) for p in pts]
    for idx in BOX_FACES:
        bm.faces.new([v[i] for i in idx]).material_index = mat


def add_handrail(bm, a, b, steel, h=1.05, step=1.6):
    """Posts, top rail, knee rail and a kick plate between two points (posts are vertical)."""
    a, b = Vector(a), Vector(b)
    n = max(1, round((b - a).length / step))
    for i in range(n + 1):
        p = a.lerp(b, i / n)
        add_box(bm, (p.x - 0.025, p.y - 0.025, p.z), (p.x + 0.025, p.y + 0.025, p.z + h), steel)
    up = Vector((0, 0, 1))
    add_cyl(bm, a + up * h, b + up * h, 0.03, steel, 5)
    add_cyl(bm, a + up * h * 0.52, b + up * h * 0.52, 0.022, steel, 4)
    add_cyl(bm, a + up * 0.06, b + up * 0.06, 0.03, steel, 4)


def add_ladder(bm, foot, top_z, across, steel):
    """Vertical ladder from foot up to top_z; across is the unit vector between the two stiles."""
    foot, across = Vector(foot), Vector(across)
    for s in (-1, 1):
        p = foot + across * (0.22 * s)
        add_box(bm, (p.x - 0.03, p.y - 0.03, foot.z), (p.x + 0.03, p.y + 0.03, top_z + 1.0), steel)
    z = foot.z + 0.3
    while z < top_z:
        add_cyl(bm, foot + across * -0.22 + Vector((0, 0, z - foot.z)), foot + across * 0.22 + Vector((0, 0, z - foot.z)),
                0.018, steel, 4)
        z += 0.32


def add_motor(bm, m, paint, steel, s=1.0):
    """Geared motor in the frame m: gearbox at the origin, motor along +X, output shaft towards -X."""
    add_box(bm, (0, -0.42 * s, -0.45 * s), (0.85 * s, 0.42 * s, 0.45 * s), paint, m)
    add_box(bm, (0.1 * s, -0.3 * s, 0.45 * s), (0.75 * s, 0.3 * s, 0.53 * s), paint, m)
    mcyl(bm, m, (0.85 * s, 0, 0), (1.0 * s, 0, 0), 0.31 * s, steel, 10)
    mcyl(bm, m, (1.0 * s, 0, 0), (2.1 * s, 0, 0), 0.29 * s, paint, 12)
    for i in range(5):                                                             # cooling fins
        x = (1.14 + i * 0.19) * s
        mcyl(bm, m, (x, 0, 0), (x + 0.05 * s, 0, 0), 0.36 * s, paint, 10)
    mcyl(bm, m, (2.1 * s, 0, 0), (2.36 * s, 0, 0), 0.33 * s, steel, 12)
    add_box(bm, (1.3 * s, -0.16 * s, 0.26 * s), (1.72 * s, 0.16 * s, 0.5 * s), steel, m)
    add_box(bm, (-0.1 * s, -0.5 * s, -0.58 * s), (2.3 * s, 0.5 * s, -0.45 * s), steel, m)
    mcyl(bm, m, (-0.45 * s, 0, 0), (0, 0, 0), 0.1 * s, steel, 8)
    mcyl(bm, m, (-0.3 * s, 0, 0), (-0.12 * s, 0, 0), 0.2 * s, steel, 8)             # coupling


def add_house(bm, lo, hi, paint, steel, glass=None):
    """Machine house or cabin: body, roof with an overhang, skid, door and louvres; glass gives a window band."""
    x0, y0, z0 = lo
    x1, y1, z1 = hi
    h = z1 - z0
    add_box(bm, lo, hi, paint)
    add_box(bm, (x0 - 0.12, y0 - 0.12, z1), (x1 + 0.12, y1 + 0.12, z1 + 0.08), steel)
    add_box(bm, (x0 - 0.05, y0 - 0.05, z0), (x1 + 0.05, y1 + 0.05, z0 + 0.1), steel)
    add_box(bm, (x0 + 0.25, y1, z0 + 0.1), (x0 + 1.05, y1 + 0.03, z0 + min(2.0, h - 0.15)), steel)      # door
    if glass is None:
        for k in range(4):                                                         # louvres
            z = z0 + h * 0.45 + k * h * 0.1
            add_box(bm, (x1 - 1.2, y0 - 0.05, z), (x1 - 0.25, y0, z + h * 0.06), steel)
    else:
        zb, zt = z0 + h * 0.42, z0 + h * 0.82
        add_box(bm, (x0 + 0.15, y0 - 0.02, zb), (x1 - 0.15, y0, zt), glass)
        add_box(bm, (x0 - 0.02, y0 + 0.15, zb), (x0, y1 - 0.15, zt), glass)
        add_box(bm, (x1, y0 + 0.15, zb), (x1 + 0.02, y1 - 0.15, zt), glass)


def void_mat():
    return material("BK_Void", (0.004, 0.004, 0.004), 1.0)


def glass_mat():
    return material("BK_Glass", (0.05, 0.08, 0.10), 0.2, 0.5)


def add_beam(bm, a, b, w, h, mat, w1=None, h1=None):
    """Box beam from a to b; w across, h in the plane of the beam and the vertical; w1, h1 at the far end (taper)."""
    a, b = Vector(a), Vector(b)
    d = (b - a).normalized()
    side = d.cross(Vector((0, 0, 1)))
    side = side.normalized() if side.length > 1e-4 else Vector((1, 0, 0))
    up = side.cross(d)
    w1, h1 = w if w1 is None else w1, h if h1 is None else h1
    v = [bm.verts.new(p + side * (sx * ww / 2) + up * (sy * hh / 2))
         for p, ww, hh in ((a, w, h), (b, w1, h1)) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    faces = [bm.faces.new([v[i] for i in idx]) for idx in BOX_FACES]
    for f in faces:
        f.material_index = mat
    bmesh.ops.recalc_face_normals(bm, faces=faces)


BELT_HALF, BELT_FLAT, BELT_RISE = 0.60, 0.20, 0.34          # half width, half of the flat middle, height of the edges


def belt_mat():
    return material("BK_Belt", (0.05, 0.05, 0.055), 0.85)


def add_belt_sheet(bm, path, mat, y=0.0, m=None, k=1.0):
    """Belt along path: rows (x, z, nx, nz, trough); n is the side that carries the rock, trough 0 (flat) .. 1."""
    rows = []
    for x, z, nx, nz, t in path:
        h = BELT_RISE * t * k
        yo = (BELT_HALF - 0.05 * t) * k
        pts = [Vector((x + nx * dh, y + yy, z + nz * dh))
               for yy, dh in ((-yo, h), (-BELT_FLAT * k, 0.0), (BELT_FLAT * k, 0.0), (yo, h))]
        rows.append([bm.verts.new(m @ q if m else q) for q in pts])
    for a, b in zip(rows, rows[1:]):
        for k in range(3):
            bm.faces.new((a[k], b[k], b[k + 1], a[k + 1])).material_index = mat


def add_idler(bm, m, steel, roll, trough=1.0):
    """Troughing set under the belt in the frame m: belt line at z = 0, X = travel. A cross bar, brackets, three rolls."""
    r = 0.06
    add_box(bm, (-0.04, -0.70, -0.26), (0.04, 0.70, -0.20), steel, m)
    mcyl(bm, m, (0, -BELT_FLAT + 0.01, -r - 0.012), (0, BELT_FLAT - 0.01, -r - 0.012), r, roll, 8)
    ang = math.atan2(BELT_RISE * trough, BELT_HALF - 0.05 - BELT_FLAT)
    for s in (-1, 1):
        off = Vector((0, s * math.sin(ang), -math.cos(ang))) * (r + 0.012)
        a = Vector((0, s * (BELT_FLAT + 0.03), 0.03 * math.tan(ang))) + off
        b = Vector((0, s * (BELT_FLAT + 0.03 + 0.36 * math.cos(ang)), 0.03 * math.tan(ang) + 0.36 * math.sin(ang))) + off
        mcyl(bm, m, a, b, r, roll, 8)
        add_box(bm, (-0.03, b.y - 0.02 if s > 0 else b.y - 0.05, -0.22), (0.03, b.y + 0.05 if s > 0 else b.y + 0.02, b.z + 0.03),
                steel, m)
        add_box(bm, (-0.025, s * BELT_FLAT - 0.02, -0.22), (0.025, s * BELT_FLAT + 0.02, -0.05), steel, m)


def add_open_conveyor(bm, m, L, w, rubber, steel, paint, load=None, r=0.28, step=1.25, frame_k=None, stringers=True):
    """Belt conveyor in the open, in the frame m (X = travel, belt line z = 0): the endless belt round two pulleys,
    troughing idlers and channel stringers. w as in add_conveyor (0.55 = the feed belt); the load lies as on that one."""
    k = w / 0.55
    fk = frame_k or k
    _open_belts.append((m.copy(), L, r))
    path = [(0.0, 0.0, 0.0, 1.0, 0.0), (0.45, 0.0, 0.0, 1.0, 1.0), (L - 0.45, 0.0, 0.0, 1.0, 1.0), (L, 0.0, 0.0, 1.0, 0.0)]
    for cx, a0 in ((L, math.pi / 2), (0.0, -math.pi / 2)):                         # round the head, back below, round the tail
        for i in range(1, 9):
            a = a0 - math.pi * i / 8
            path.append((cx + r * math.cos(a), -r + r * math.sin(a), math.cos(a), math.sin(a), 0.0))
    add_belt_sheet(bm, path, rubber, m=m, k=k)
    half = 0.62 * k
    for x in (0.0, L):
        mcyl(bm, m, (x, -half, -r), (x, half, -r), r - 0.012, rubber, 16)
        mcyl(bm, m, (x, -half - 0.12, -r), (x, half + 0.12, -r), 0.06, steel, 8)
        for s in (-1, 1):
            add_box(bm, (x - 0.14, s * 0.66 * fk - 0.06, -r - 0.12), (x + 0.14, s * 0.66 * fk + 0.06, -r + 0.12), steel, m)
    if stringers:
        for s in (-1, 1):
            y = s * 0.66 * fk
            add_box(bm, (-0.1, y - 0.035, -0.38), (L + 0.1, y + 0.035, -0.24), paint, m)
    n = max(1, round((L - 1.2) / step))
    for i in range(n + 1):
        add_idler(bm, m @ T(0.6 + (L - 1.2) * i / n, 0, 0) @ Matrix.Diagonal((1.0, fk, k, 1.0)), steel, steel)
    a, b = load or (0.4, L - 0.3)
    p0, p1, up = (m @ Vector((x, 0, z)) for x, z in ((a, 0.5 * w), (b, 0.5 * w), (a, 0.8 * w)))
    _belt_notes.append((bm, [*p0, *p1, *up, 0.7 * w, 0.2 * w, 0.0]))


def add_drum(bm, x, z, r, roll, steel, half=0.68, y=0.0):
    """Pulley across the belt with its shaft and plummer blocks."""
    add_cyl(bm, (x, y - half + 0.04, z), (x, y + half - 0.04, z), r, roll, 20)
    add_cyl(bm, (x, y - half - 0.16, z), (x, y + half + 0.16, z), 0.07, steel, 8)
    for s in (-1, 1):
        yy = y + s * (half + 0.06)
        add_box(bm, (x - 0.16, yy - 0.06, z - 0.14), (x + 0.16, yy + 0.06, z + 0.12), steel)


def add_ram(bm, a, b, steel, r=0.13):
    """Hydraulic cylinder from a to b: barrel, rod and the two eyes."""
    a, b = Vector(a), Vector(b)
    mid = a.lerp(b, 0.55)
    add_cyl(bm, a, mid, r, steel, 10)
    add_cyl(bm, mid, mid.lerp(b, 0.06), r * 1.25, steel, 10)
    add_cyl(bm, mid, b, r * 0.5, steel, 8)
    for p in (a, b):
        add_cyl(bm, p + Vector((0, -r * 1.3, 0)), p + Vector((0, r * 1.3, 0)), r * 1.1, steel, 8)


def img(path, non_color=False):
    im = bpy.data.images.get(path.split("/")[-1])
    if im:
        if im.packed_file:                      # reload() would bring back the packed copy, not the new file
            im.unpack(method="REMOVE")
        im.filepath = path
        im.reload()
    else:
        im = bpy.data.images.load(path)
    if non_color:
        im.colorspace_settings.name = "Non-Color"
    return im


def setup(mat, stem, metal):
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    for n in [n for n in nt.nodes if n.name.startswith("KIT_")]:
        nt.nodes.remove(n)

    def tex(name, file, non_color):
        n = nt.nodes.new("ShaderNodeTexImage")
        n.name = "KIT_" + name
        n.image = img(KIT + file, non_color)
        return n

    a = tex("albedo", stem + "_albedo.png", False)
    nt.links.new(a.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Metallic"].default_value = metal
    r = tex("smooth", stem + "_smooth.png", True)
    inv = nt.nodes.new("ShaderNodeInvert")
    inv.name = "KIT_inv"
    nt.links.new(r.outputs["Color"], inv.inputs["Color"])
    nt.links.new(inv.outputs["Color"], bsdf.inputs["Roughness"])
    nm = tex("normal", stem + "_normal.png", True)
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nmap.name = "KIT_nmap"
    nt.links.new(nm.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])


def apply_chamfer(obj):
    """The chamfer adds faces: left as a modifier it would stretch the UVs of its neighbours over them."""
    if "Chamfer" in obj.modifiers:
        others = [m.name for m in obj.modifiers if m.name != "Chamfer"]
        assert not others, (obj.name, others)
        me = bpy.data.meshes.new_from_object(obj.evaluated_get(bpy.context.evaluated_depsgraph_get()))
        obj.modifiers.clear()
        obj.data = me


METALS = {"BK_Yellow", "BK_Railing", "BW_Dark"}      # trim sheets, see model/tex/metals.py


def round_faces(me):
    """Facets of pipes, drums and rods: a neighbour across a long edge turns by less than a box corner would."""
    bm = bmesh.new()
    bm.from_mesh(me)
    out = set()
    for f in bm.faces:
        longest = max(e.calc_length() for e in f.edges)
        for e in f.edges:
            if e.calc_length() > 0.5 * longest and len(e.link_faces) == 2 and 0.05 < e.calc_face_angle(0.0) < math.radians(75):
                out.add(f.index)
                break
    bm.free()
    return out


def metal_uv(pts, n, is_round, uv, loops):
    """One face on the trim sheet: narrow faces show a whole beam with its worn edges, large ones a plate."""
    d = max((pts[(i + 1) % len(pts)] - pts[i] for i in range(len(pts))), key=lambda q: q.length)
    e = d.normalized()
    s = n.cross(e).normalized()
    lo, hi = min(p.dot(s) for p in pts), max(p.dot(s) for p in pts)
    w = max(hi - lo, 1e-4)
    mid = sum(pts, Vector()) / len(pts)
    shift = (mid.x * 0.37 + mid.y * 0.61 + mid.z * 0.23) % 1.0                      # every part shows another piece of the sheet
    if is_round:
        for li, p in zip(loops, pts):
            uv.data[li].uv = (p.dot(e) / 4.0 + shift, 0.125 + max(-0.05, min(0.05, (p.dot(s) - (lo + hi) / 2) / 4.0)))
    elif w < 1.0:
        scale = max(1.2, min(4.0, w * 10.0))
        for li, p in zip(loops, pts):
            uv.data[li].uv = (p.dot(e) / scale + shift, 0.006 + 0.238 * (p.dot(s) - lo) / w)
    else:
        if abs(n.z) < 0.75:                                                        # stains must run down: V along the slope
            h = Vector((0, 0, 1)).cross(n).normalized()
            down = n.cross(h).normalized()
            down = -down if down.z > 0 else down
            if max(p.dot(down) for p in pts) - min(p.dot(down) for p in pts) <= 3.0:
                e, s = h, down
        lo = min(p.dot(s) for p in pts)
        k = max(4.0, (max(p.dot(s) for p in pts) - lo) / 0.74)
        for li, p in zip(loops, pts):
            uv.data[li].uv = (p.dot(e) / 4.0 + shift, 0.997 - (p.dot(s) - lo) / k)


def smooth_round(me, faces):
    """Pipes and drums are shaded round; every real edge stays sharp."""
    names = [m.name if m else "" for m in me.materials]
    me.set_sharp_from_angle(angle=math.radians(50))        # first: it also turns every face smooth
    for p in me.polygons:
        p.use_smooth = p.index in faces and names[p.material_index] in METALS
