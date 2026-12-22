// Drives simple trucks into the line with the mod's own BweTruckWay, outside the game. As in the game, a target that has
// changed drops the goal, and the new goal asks again. Started by check_patches.ps1. Arguments: mod folder, "Managed".
using System;
using System.IO;
using System.Linq;
using System.Reflection;

public static class CheckWay {
    public static int Main(string[] dirs) {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            string n = new AssemblyName(e.Name).Name + ".dll";
            foreach (string d in dirs) { string p = Path.Combine(d, n); if (File.Exists(p)) return Assembly.LoadFrom(p); }
            return null;
        };
        return Way.Check(Path.Combine(dirs[0], "BucketWheelExcavator.dll"));
    }
}

public static class Way {
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static Type s_lane, s_way;

    static object lane(double ahead) {
        var places = new[] { 0.0, -7.5, -15.0 }.Select(x => tile(1000 + ahead + x, 1000)).ToArray();
        return s_lane.GetConstructors(All).First(c => !c.IsStatic).Invoke(new object[] { places, 1 });
    }
    static Mafi.Fix32 fix(double x) { return Mafi.Fix32.FromDouble(x); }
    static Mafi.Tile2f tile(double x, double y) { return new Mafi.Tile2f(fix(x), fix(y)); }
    static double wrap(double a) { return Math.IEEERemainder(a, 2 * Math.PI); }

    /// <summary>One truck from its start to its place; returns ticks, or -1 if it never gets there. x, y from the first place.</summary>
    static int drive(double x, double y, double h, int place, bool room, out double error, out int goals) {
        object way = Activator.CreateInstance(s_way, true), line = lane(0);
        MethodInfo update = s_way.GetMethod("Update", All);
        PropertyInfo step = s_way.GetProperty("Step", All), target = s_way.GetProperty("Target", All);
        Func<Mafi.Tile2f, bool> isFree = t => room;
        double v = 0, s = 0, tx = x, ty = y; bool fresh = true; int asked = -1, search = 0; goals = 0;
        for (int t = 0; t < 1200; t++) {
            update.Invoke(way, new object[] { line, place, tile(1000 + x, 1000 + y), Mafi.AngleDegrees1f.FromDegrees(fix(h * 180 / Math.PI)), fresh, isFree });
            int now = (int)step.GetValue(way, null);
            if (fresh || now != asked) {
                if (!fresh) { fresh = true; continue; }         // dropped: a new goal is made and asks again
                fresh = false; asked = now; search = 6; goals++;
            }
            if (search > 0 && --search == 0) { var g = (Mafi.Tile2f)target.GetValue(way, null); tx = g.X.ToDouble() - 1000; ty = g.Y.ToDouble() - 1000; }
            double d = Math.Sqrt((tx - x) * (tx - x) + (ty - y) * (ty - y)), a = wrap(Math.Atan2(ty - y, tx - x) - h);
            if (search == 0 && d < 0.7) { error = Math.Abs(wrap(h)) * 180 / Math.PI; return Math.Abs(x + 7.5 * place) < 1 && Math.Abs(y) < 1 ? t : -1; }
            double max = Math.PI / 3, want = Math.Max(-max, Math.Min(max, a));
            s += Math.Max(-0.26, Math.Min(0.26, want - s));
            double limit = Math.Min(0.7 * (1 - 0.5 * Math.Abs(s) / max), Math.Sqrt(0.12 * Math.Max(d - 0.2, 0.02)));
            v += Math.Max(-0.06, Math.Min(0.018, limit - v));
            h = wrap(h + v / 3 * Math.Tan(s)); x += v * Math.Cos(h); y += v * Math.Sin(h);
        }
        error = 180;
        return -1;
    }

    public static int Check(string dll) {
        Assembly a = Assembly.LoadFrom(dll);
        s_lane = a.GetType("BucketWheelExcavator.BweLane"); s_way = a.GetType("BucketWheelExcavator.BweTruckWay");
        int n = 0, lost = 0, most = 0, longest = 0; double worst = 0, near = 0;
        foreach (bool room in new[] { true, false })
            for (int place = 0; place < 3; place++)
                foreach (int far in new[] { 12, 25, 60 })
                    for (int from = 0; from < 360; from += 30)
                        for (int turn = -90; turn <= 90; turn += 45) {
                            double b = from * Math.PI / 180, error; int goals;
                            int ticks = drive(far * Math.Cos(b) - 7.5 * place, far * Math.Sin(b), b + Math.PI + turn * Math.PI / 180, place, room, out error, out goals);
                            n++; most = Math.Max(most, goals); longest = Math.Max(longest, ticks);
                            if (ticks < 0) { if (lost++ < 5) Console.WriteLine("lost: place " + place + " from " + far + " tiles, " + from + " deg, turned " + turn + ", room " + room + ", goals " + goals); }
                            else if (room && far > 12) worst = Math.Max(worst, error);
                            else if (room) near = Math.Max(near, error);   // no way to straighten out from so near
                        }
        Console.WriteLine((lost == 0 && most <= 3 && worst < 30 && near < 70 ? "OK" : "FAILED") + ": " + n + " trucks, never arrived " + lost + ", most goals " + most
            + ", worst angle in the line " + Math.Round(worst) + " degrees, " + Math.Round(near) + " from near by, longest way " + longest + " ticks");
        return lost == 0 && most <= 3 && worst < 30 && near < 70 ? 0 : 1;
    }
}
