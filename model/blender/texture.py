"""Texture kit on the materials and UVs on every mesh of the excavator. Runs after build_bwe.py."""
MAPS = {"BK_Yellow": ("yellow", 0.1), "BW_Dark": ("dark", 0.1), "BK_Railing": ("steel", 0.6), "BK_Belt": ("belt", 0.0),
        "BW_Track": ("track", 0.3), "BS_Concrete": ("concrete", 0.0), "BS_Gravel": ("gravel", 0.0),
        "BS_Wall": ("wall", 0.2), "BS_Roof": ("roof", 0.2), "BS_Ceramic": ("ceramic", 0.0), "BS_Tarp": ("tarp", 0.0)}
PLANAR = {"BS_Concrete": 6.0, "BS_Gravel": 4.0, "BS_Wall": 4.0, "BS_Roof": 4.0}      # metres per tile; V runs up the wall or the slope


def box_uv(obj):
    me = obj.data
    uv = me.uv_layers.get("UVMap") or me.uv_layers.new(name="UVMap")
    mw = obj.matrix_world
    rot = mw.to_3x3()
    curved = round_faces(me)
    smooth_round(me, curved)
    for poly in me.polygons:
        name = me.materials[poly.material_index].name
        if name in ("BW_Track", "BS_Tarp"):                                        # have their UVs from build_band and build_tarp
            poly.use_smooth = True
            continue
        n = (rot @ poly.normal).normalized()
        loops = list(poly.loop_indices)
        pts = [mw @ me.vertices[me.loops[li].vertex_index].co for li in loops]
        if name in PLANAR:
            h = Vector((0, 0, 1)).cross(n)
            h = h.normalized() if h.length > 0.01 else Vector((1, 0, 0))
            up = n.cross(h)
            for li, p in zip(loops, pts):
                uv.data[li].uv = (p.dot(h) / PLANAR[name], p.dot(up) / PLANAR[name])
            continue
        if name in METALS:
            metal_uv(pts, n, poly.index in curved, uv, loops)
            continue
        e = max(((pts[(i + 1) % len(pts)] - pts[i]) for i in range(len(pts))), key=lambda d: d.length).normalized()
        side = n.cross(e).normalized()
        for li, p in zip(loops, pts):
            uv.data[li].uv = (p.dot(side) / 2.0, p.dot(e) / 2.0)


for name, (stem, metal) in MAPS.items():
    m = bpy.data.materials.get(name)
    if m:
        setup(m, stem, metal)
bpy.context.view_layer.update()
for o in [o for c in ("BWE", "BWS", "BWT") if c in bpy.data.collections for o in bpy.data.collections[c].objects
          if not o.name.startswith("BWS_Part_") or o.data.name.startswith("BWS_")]:         # the others share the meshes of the machine
    box_uv(o)
for area in bpy.context.screen.areas if bpy.context.screen else []:
    if area.type == "VIEW_3D":
        area.spaces[0].shading.type = "MATERIAL"
print("textured")
