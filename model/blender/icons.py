"""Pictures for the icons, 1024 px on a transparent background, into model/renders. Runs last: it hides what is not in the picture."""
sc = bpy.context.scene
for eng in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE"):
    try:
        sc.render.engine = eng
        break
    except TypeError:
        pass
sc.render.film_transparent = True
sc.render.image_settings.color_mode = "RGBA"
sc.view_settings.view_transform = "Standard"
sc.view_settings.exposure = 0.05
sc.render.resolution_x = sc.render.resolution_y = 1024
os.makedirs(MODEL + "renders", exist_ok=True)
w = sc.world or bpy.data.worlds.new("World")
sc.world = w
w.use_nodes = True
w.node_tree.nodes["Background"].inputs[0].default_value = (0.8, 0.85, 0.9, 1)
w.node_tree.nodes["Background"].inputs[1].default_value = 0.9
sun = bpy.data.objects.new("IC_Sun", bpy.data.lights.new("IC_Sun", "SUN"))
sun.data.energy = 3.6
sc.collection.objects.link(sun)
eye = bpy.data.objects.new("IC_Cam", bpy.data.cameras.new("IC_Cam"))
eye.data.type, eye.data.clip_end = "ORTHO", 1000
sc.collection.objects.link(eye)
sc.camera = eye


def shot(name, objects, yaw, pitch=32):
    """Looks from yaw degrees (0: from +X, 90: from +Y) at just these objects."""
    objects = set(objects)
    for o in bpy.data.objects:
        if o.type == "MESH":
            o.hide_render = o not in objects
    a, p = math.radians(yaw), math.radians(pitch)
    to = Vector((-math.cos(a) * math.cos(p), -math.sin(a) * math.cos(p), -math.sin(p)))
    q = to.to_track_quat("-Z", "Y")
    axes = [q @ Vector(v) for v in ((1, 0, 0), (0, 1, 0), (0, 0, -1))]
    pts = [o.matrix_world @ v.co for o in objects for v in o.data.vertices]
    lo = [min(x.dot(ax) for x in pts) for ax in axes]
    hi = [max(x.dot(ax) for x in pts) for ax in axes]
    eye.location = sum((ax * m for ax, m in zip(axes, ((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, lo[2] - 20))), Vector())
    eye.rotation_mode = "QUATERNION"
    eye.rotation_quaternion = q
    eye.data.ortho_scale = max(hi[0] - lo[0], hi[1] - lo[1]) * 1.04
    sun.rotation_euler = (math.radians(42), 0, a + math.radians(90 - 35))
    sc.render.filepath = MODEL + "renders/icon_" + name + ".png"
    bpy.ops.render.render(write_still=True)


bpy.context.view_layer.update()
station = [o for o in bpy.data.collections["BWS"].objects if o.type == "MESH"]
shot("Excavator", [o for o in bpy.data.collections["BWE"].objects if o.type == "MESH"], -38, 24)
shot("Station", [o for o in station if "Module" not in o.name and "Part_" not in o.name and "Rest_" not in o.name], -40, 34)
shot("Substation", [bpy.data.objects["BWS_Module1"]], 55, 30)
shot("Parts", bpy.data.collections["BWT"].objects, -52, 26)
bm = bmesh.new()                       # a drum like the one of a substation, with more cable on it
for s in (-1, 1):
    add_cyl(bm, (s * 0.86 - 0.06, 0, 1.15), (s * 0.86 + 0.06, 0, 1.15), 1.15, YE, 40)
    add_cyl(bm, (s * 0.93 - 0.06, 0, 1.15), (s * 0.93 + 0.06, 0, 1.15), 0.3, DK, 20)
for q in range(10):
    add_cyl(bm, (-0.8 + q * 0.16, 0, 1.15), (-0.66 + q * 0.16, 0, 1.15), 0.92, YE if q in (3, 7) else BL, 40)
    add_cyl(bm, (-0.8 + q * 0.16, 0, 1.15), (-0.64 + q * 0.16, 0, 1.15), 0.84, BL, 32)
drum = sdone(bm, "IC_Drum", sc.collection)
bpy.context.view_layer.update()
shot("Cables", [drum], 35, 24)
print("icons rendered")
