"""Pictures of the excavator from four sides into model/renders."""
sc = bpy.context.scene


def cam(loc, target, lens):
    o = bpy.data.objects.get("PV_Cam") or bpy.data.objects.new("PV_Cam", bpy.data.cameras.new("PV_Cam"))
    if o.name not in sc.collection.objects:
        sc.collection.objects.link(o)
    o.location, o.data.lens, o.data.clip_end = loc, lens, 2000
    o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    return o


sun = bpy.data.objects.get("PV_Sun")
if not sun:
    sun = bpy.data.objects.new("PV_Sun", bpy.data.lights.new("PV_Sun", "SUN"))
    sc.collection.objects.link(sun)
sun.data.energy, sun.data.angle = 4.2, 0.02
sun.rotation_euler = (math.radians(48), 0, math.radians(-20))
w = sc.world or bpy.data.worlds.new("World")
sc.world = w
w.use_nodes = True
w.node_tree.nodes["Background"].inputs[0].default_value = (0.62, 0.7, 0.8, 1)
w.node_tree.nodes["Background"].inputs[1].default_value = 0.7
if not bpy.data.objects.get("PV_Ground"):
    bpy.ops.mesh.primitive_plane_add(size=300, location=(0, 0, -0.01))
    g = bpy.context.object
    g.name = "PV_Ground"
    g.data.materials.append(material("PV_Sand", (0.42, 0.33, 0.23), 0.95))
for eng in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE"):
    try:
        sc.render.engine = eng
        break
    except TypeError:
        pass
sc.view_settings.view_transform = "Standard"
sc.view_settings.exposure = 0.15
sc.render.resolution_x, sc.render.resolution_y = 1500, 900
os.makedirs(MODEL + "renders", exist_ok=True)
VIEWS = {"side": ((0, -46, 9), (0.3, 0, 4.6), 50), "front": ((26, -24, 14), (1.0, 0, 4.2), 42),
         "other": ((14, 36, 13), (0.0, 0, 4.4), 44), "back": ((-30, -18, 17), (-0.5, 0, 4.2), 42)}
for name, (loc, target, lens) in VIEWS.items():
    sc.camera = cam(loc, target, lens)
    sc.render.filepath = MODEL + "renders/" + name + ".png"
    bpy.ops.render.render(write_still=True)
print("rendered")
