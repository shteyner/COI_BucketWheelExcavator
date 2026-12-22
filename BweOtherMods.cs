using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Mafi;

namespace BucketWheelExcavator;

/// <summary>What other mods need to work with the station. Nothing here is required: without them it does nothing.</summary>
internal static class BweOtherMods {
    /// <summary>Tiles from the middle of the station to ground beside it a vehicle can stand on, and some more.</summary>
    private const int GroundSteps = 32;

    /// <summary>All stations of this game, known even while it is paused right after loading.</summary>
    private static readonly List<WeakReference<BweStation>> s_stations = new List<WeakReference<BweStation>>();

    internal static void Apply(Harmony harmony) {
        lock (s_stations) s_stations.Clear();
        // Auto Terrain Designations leads the ramp of a mine to the ground around the tower and looks for it no farther than
        // 12 tiles from the middle: that is still inside the station, so there was never a ramp.
        try {
            Assembly atd = AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(a => a.GetName().Name == "AutoTerrainDesignations");
            if (atd == null) return;
            MethodInfo goals = atd.GetType("AutoTerrainDesignations.AutoDepthDesignation")?
                .GetMethod("SelectTowerRadialGroundGoals", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (goals == null || goals.GetParameters().All(p => p.Name != "maxSteps") || goals.GetParameters().All(p => p.Name != "towerCenter")) {
                Log.Warning("BucketWheelExcavator: Auto Terrain Designations has changed, its ramps may not reach the station");
                return;
            }
            harmony.Patch(goals, prefix: new HarmonyMethod(typeof(BweOtherMods), nameof(LookBesideStation)));
        } catch (Exception ex) {
            Log.Warning("BucketWheelExcavator: no ramps by Auto Terrain Designations: " + ex.Message);
        }
    }

    /// <summary>Called when a station is made or loaded; where it is may not be known yet.</summary>
    internal static void Register(BweStation station) {
        lock (s_stations) s_stations.Add(new WeakReference<BweStation>(station));
    }

    private static bool isStation(Tile2i middle) {
        lock (s_stations)
            return s_stations.Any(w => w.TryGetTarget(out BweStation s) && !s.IsDestroyed && s.Position2f.Tile2i == middle);
    }

    private static void LookBesideStation(Tile2i towerCenter, ref int maxSteps) {
        if (isStation(towerCenter)) maxSteps = Math.Max(maxSteps, GroundSteps);
    }
}
