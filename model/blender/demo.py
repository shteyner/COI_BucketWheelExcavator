"""Movement for looking at in the Blender window: the door opens, the excavator drives out, swings the loading boom over its
whole range with the wheel turning, and goes home. Not exported."""


def keys(o, path, axis, points, linear=False):
    for f, a in points:
        getattr(o, path)[axis] = a
        o.keyframe_insert(path, index=axis, frame=f)
    if linear:
        act = o.animation_data.action
        for c in act.fcurves if hasattr(act, "fcurves") else act.layers[0].strips[0].channelbags[0].fcurves:
            for k in c.keyframe_points:
                k.interpolation = "LINEAR"


OUT, FLOOR, END = 46.0, 0.2, 890
sc = bpy.context.scene
sc.frame_start, sc.frame_end = 1, END
body, rear, wheel = (bpy.data.objects[n] for n in ("BWE_Chassis", "BWE_Rear", "BWE_Wheel"))
for o in (body, rear, wheel):
    o.animation_data_clear()
keys(body, "location", 0, [(1, 0), (110, 0), (300, OUT), (600, OUT), (770, 0), (END, 0)])
keys(body, "location", 2, [(1, FLOOR), (195, FLOOR), (225, 0), (650, 0), (690, FLOOR), (END, FLOOR)])
s = math.radians(REAR_SLEW)
keys(rear, "rotation_euler", 2, [(1, 0), (310, 0), (370, s), (410, s), (510, -s), (550, -s), (600, 0)])
keys(wheel, "rotation_euler", 1, [(310, 0), (600, -math.radians(720))], True)      # the buckets go up at the face, empty at the top
for i in range(DOOR_N):                                                            # each panel takes the one below it along
    d = bpy.data.objects["BWS_Door%d" % (i + 1)]
    z = d.location.z
    d.animation_data_clear()
    up = z + (DOOR_N - i) * DOOR_P * 0.98
    first = 10 + i * 18                                                            # panel i starts when i panels hang behind it
    keys(d, "location", 2, [(first, z), (100, up), (790, up), (880 - first, z)], True)
crane, trolley = bpy.data.objects["BWS_Gantry"], bpy.data.objects["BWS_Trolley"]
for o in (crane, trolley):
    o.animation_data_clear()
x, y = crane.location.x, trolley.location.y
keys(crane, "location", 0, [(1, x), (60, x), (260, -14), (380, -14), (640, 15), (760, 15), (END, x)])
keys(trolley, "location", 1, [(1, y), (260, y), (340, -14.5), (640, -14.5), (740, -23), (END, y)])
sc.frame_set(1)
if not bpy.app.background:
    win = bpy.context.window_manager.windows[0]
    if not win.screen.is_animation_playing:
        area = next(a for a in win.screen.areas if a.type == "VIEW_3D")
        region = next(r for r in area.regions if r.type == "WINDOW")
        with bpy.context.temp_override(window=win, screen=win.screen, area=area, region=region):
            bpy.ops.screen.animation_play()
print("demo ready")
