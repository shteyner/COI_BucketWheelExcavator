// Applies the mod's Harmony patches outside the game, on the same kind of runtime (Mono). Started by check_patches.ps1.
// Arguments: folder of the built mod, folder "Managed" of the game.
using System;
using System.IO;
using System.Reflection;

public static class CheckPatches {
    public static int Main(string[] dirs) {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            string n = new AssemblyName(e.Name).Name + ".dll";
            foreach (string d in dirs) { string p = Path.Combine(d, n); if (File.Exists(p)) return Assembly.LoadFrom(p); }
            return null;
        };
        try {
            Console.WriteLine(check(Path.Combine(dirs[0], "BucketWheelExcavator.dll")));
            return 0;
        } catch (Exception e) {
            Console.WriteLine("FAILED: " + e);
            return 1;
        }
    }

    private static string check(string dll) {
        Assembly a = Assembly.LoadFrom(dll);
        Type h = Assembly.Load("0Harmony").GetType("HarmonyLib.Harmony");
        MethodInfo apply = a.GetType("BucketWheelExcavator.BwePatches").GetMethod("Apply", BindingFlags.Static | BindingFlags.NonPublic);
        // the game makes the mod anew for the list of mods, for every new game and every load
        int before = 0, n = 0;
        for (int i = 0; i < 3; i++) {
            object harmony = Activator.CreateInstance(h, "BucketWheelExcavator");
            apply.Invoke(null, new[] { harmony });
            n = 0;
            foreach (MethodBase m in (System.Collections.IEnumerable)h.GetMethod("GetPatchedMethods").Invoke(harmony, null)) {
                object info = h.GetMethod("GetPatchInfo").Invoke(null, new object[] { m });
                foreach (string kind in new[] { "Prefixes", "Postfixes", "Transpilers", "Finalizers" })
                    n += ((System.Collections.ICollection)info.GetType().GetField(kind).GetValue(info)).Count;
            }
            if (i > 0 && n != before) throw new Exception("patches pile up: " + before + ", then " + n);
            before = n;
        }
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(a.GetType("BucketWheelExcavator.BweStation").TypeHandle);
        Type q = a.GetType("BucketWheelExcavator.BweTruckQueue");
        string line = "";
        foreach (Type i in q.GetInterfaces()) {
            if (!i.Name.StartsWith("IVehicleQueueFriend")) continue;
            foreach (MethodInfo m in q.GetInterfaceMap(i).TargetMethods)
                if (m.Name.EndsWith("GetWaitTargetFor")) line = m.DeclaringType.Name;
        }
        bool mono = Type.GetType("Mono.Runtime") != null;
        return "OK on " + (mono ? "Mono" : ".NET") + ", patches: " + n + ", truck line from: " + line;
    }
}
