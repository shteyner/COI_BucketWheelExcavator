using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Mafi;
using Mafi.Collections;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Game;
using Mafi.Core.Mods;
using Mafi.Core.SaveGame;
using Mafi.Logging;
using Mafi.Core.Prototypes;

public static class Start {
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int go(string[] a) { return Sim.Run(a); }
    public static int Main(string[] a) {     // save, managed, our mod dir, dlc dir, ticks
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            string n = new AssemblyName(e.Name).Name + ".dll";
            foreach (string d in new[] { a[2], a[1], a[3] }) { string p = Path.Combine(d, n); if (File.Exists(p)) return Assembly.LoadFrom(p); }
            return null;
        };
        return go(a);
    }
}

public static class Dummy { }
public sealed class Fs : IFileSystemHelper {
    readonly string m_root, m_work;
    public Fs(string root, string work) { m_root = root; m_work = work; }
    public string GameDataRootDirPath => m_root;
    public string GameDataRootDirPathLegacy => m_root;
    public string WorkDirPath => m_work;
    public string BuiltInMapsPath => Path.Combine(m_work, "Maps");
    public string GetFileName(string f, FileType t, bool autoDetectExtension = false) => f + GetExtension(t);
    public string GetExtension(FileType t) => "." + t.ToString().ToLowerInvariant();
    public string GetDirName(FileType t) => t.ToString();
    public string GetDirPath(FileType t, bool ensureExists, string subDir = null) {
        string p = Path.Combine(m_root, t.ToString()); if (subDir != null) p = Path.Combine(p, subDir);
        if (ensureExists) Directory.CreateDirectory(p);
        return p;
    }
    public FileInfo[] GetAllFiles(FileType t, string pattern = "*", string subDir = null) => new FileInfo[0];
    public string AnonymizePath(string p) => p;
}

public static partial class Sim {
    internal const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static StreamWriter s_log;
    internal static DependencyResolver Resolver;

    static LoadedModData mod(string id, string type, Assembly asm) {
        Type t = asm.GetType(type, true);
        return new LoadedModData(ModManifest.CreateEmpty(id), Option<Type>.Some(t), ImmutableArray.Create(asm));
    }

    public static int Run(string[] a) {
        string here = Path.GetDirectoryName(typeof(Sim).Assembly.Location);
        s_log = new StreamWriter(Path.Combine(here, (Environment.GetEnvironmentVariable("LOG") ?? "sim") + ".log")) { AutoFlush = true };
        hookLog();
        System.Threading.Thread.CurrentThread.Name = "Main";
        Assembly core = typeof(DependencyResolver).Assembly == typeof(IMod).Assembly ? typeof(IMod).Assembly : typeof(IMod).Assembly;
        Assembly bas = Assembly.LoadFrom(Path.Combine(a[1], "Mafi.Base.dll"));
        string work = Path.GetDirectoryName(Path.GetDirectoryName(a[1]));
        Func<ImmutableArray<ModInfoRaw>, ImmutableArray<LoadedModData>> filter = infos => {
            Console.WriteLine("mods in save: " + string.Join(", ", infos.AsEnumerable().Select(x => x.Id)));
            var list = new List<LoadedModData> { mod("COI-Core", "Mafi.Core.CoreMod", core), mod("COI-CoreData", "Mafi.Base.BaseMod", bas) };
            if (infos.AsEnumerable().Any(x => x.Id == "COI-TrainsDlc")) {
                Assembly tr = Assembly.LoadFrom(Path.Combine(a[3], "Mafi.TrainsDlc.dll"));
                list.Add(mod("COI-TrainsDlc", tr.GetExportedTypes().First(t => typeof(IMod).IsAssignableFrom(t)).FullName, tr));
            }
            Assembly own = Assembly.LoadFrom(Path.Combine(a[2], "BucketWheelExcavator.dll"));
            list.Add(mod("BucketWheelExcavator", "BucketWheelExcavator.BweMod", own));
            return list.ToImmutableArray();
        };
        var stream = new MemoryStream(File.ReadAllBytes(a[0]));
        var args = new LoadGameArgs(stream, new Fs(here, work), null, true);
        MethodInfo build = typeof(IMod).Assembly.GetType("Mafi.Core.Game.GameBuilder", true).GetMethod("BuildLoadedGameTimeSliced", All);
        object[] p = build.GetParameters().Select(x => x.HasDefaultValue ? x.DefaultValue : null).ToArray();
        p[0] = args; p[1] = false; p[2] = filter; p[3] = (Action<DependencyResolver>)(r => Resolver = r);
        p[9] = (Action<DependencyResolverBuilder, ProtosDb, ImmutableArray<IMod>>)((b, db, m) => extra(b));
        try {
            var it = (IEnumerator<string>)build.Invoke(null, p);
            while (it.MoveNext()) s_log.WriteLine("- " + it.Current);
        } catch (Exception e) {
            Console.WriteLine("LOAD FAILED: " + e.ToString().Substring(0, Math.Min(6000, e.ToString().Length)));
            return 1;
        }
        Console.WriteLine("LOADED");
        return Play(a);
    }

    static void hookLog() {
        EventInfo ev = typeof(Log).GetEvents(All).First(e => e.Name.Contains("Log"));
        Console.WriteLine("log event " + ev);
        var h = new Action<LogEntry>(x => s_log.WriteLine(x.Type + " " + x.SimStep + " " + x.Message + (x.Type.ToString() == "Info" ? "" : "\n" + x.StackTrace)));
        ev.AddEventHandler(null, h);
    }
}
