using System; using System.IO; using System.Linq; using System.Reflection; using System.Collections; using System.Collections.Generic; using System.Globalization;
using Mafi; using UnityEngine;
static class TubeDump {
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    internal static void Write(BucketWheelExcavator.BweStation st, string name) {
        var a = st.GetType().Assembly; var v = a.GetType("BucketWheelExcavator.BweCableVisual"); var tt = a.GetType("BucketWheelExcavator.BweTube");
        var ms = ((IEnumerable)st.GetType().GetProperty("Machines", All).GetValue(st, null)).Cast<object>().ToList();
        using (var o = new StreamWriter(AppDomain.CurrentDomain.BaseDirectory + "tube_" + name + ".obj")) {
            int b = 1; Func<float, string> f = x => x.ToString("0.000", CultureInfo.InvariantCulture); Vector3 off = new Vector3(st.Position2f.X.ToFloat() * 2, 0, st.Position2f.Y.ToFloat() * 2);
            for (int i = 0; i < 4; i++) { if (ms[i] == null) continue;
                var e = (Mafi.Core.Vehicles.Excavators.Excavator)ms[i].GetType().GetField("Excavator", All).GetValue(ms[i]);
                var pts = (Vector3[])v.GetMethod("Shape", All).Invoke(null, new object[] { st, i, e.Terrain });
                float an = e.Direction.Radians.ToFloat(); var d = new Vector3((float)Math.Cos(an), 0, (float)Math.Sin(an));
                var c = new Vector3(e.Position2f.X.ToFloat() * 2, e.Terrain.GetHeight(e.Position2f.Tile2i).Value.ToFloat() * 2, e.Position2f.Y.ToFloat() * 2);
                var loose = (List<Vector3>)v.GetMethod("LooseEnd", All).Invoke(null, new object[] { pts, c - d * 7.5f + new Vector3(0, .87f, 0), c - d * 9f + new Vector3(0, .89f, 0), e.Terrain });
                Console.WriteLine("  slot " + i + " points " + pts.Length + " loose " + string.Join(" ", loose.Select(p => "(" + f(p.x - c.x) + "," + f(p.y - c.y) + "," + f(p.z - c.z) + ")").ToArray()));
                foreach (var line in new[] { pts.Take(Math.Max(2, pts.Length - 4)).ToList(), loose }) {
                    object t = Activator.CreateInstance(tt, true); foreach (var p in line) tt.GetMethod("Add", All).Invoke(t, new object[] { p - off });
                    tt.GetMethod("Build", All).Invoke(t, new object[] { 0.2f, 0f, 9f, null });
                    var vs = (List<Vector3>)tt.GetField("Vertices", All).GetValue(t); var ns = (List<Vector3>)tt.GetField("Normals", All).GetValue(t); var tr = (List<int>)tt.GetField("Triangles", All).GetValue(t);
                    int bad = 0; for (int k = 0; k < tr.Count; k += 3) if (Vector3.Dot(Vector3.Cross(vs[tr[k + 1]] - vs[tr[k]], vs[tr[k + 2]] - vs[tr[k]]), ns[tr[k]]) <= 0) bad++;
                    if (bad > 0 || vs.Any(p => float.IsNaN(p.x + p.y + p.z))) Console.WriteLine("  WRONG triangles " + bad + " of " + tr.Count / 3);
                    foreach (var p in vs) o.WriteLine("v " + f(p.x) + " " + f(p.y) + " " + f(p.z));
                    for (int k = 0; k < tr.Count; k += 3) o.WriteLine("f " + (b + tr[k]) + " " + (b + tr[k + 1]) + " " + (b + tr[k + 2])); b += vs.Count;
                }
            }
        }
    }
}
