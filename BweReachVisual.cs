using System;
using System.Collections.Generic;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Entities.Static.Layout;
using Mafi.Core.Terrain;
using Mafi.Unity;
using Mafi.Unity.InputControl.Factory;
using Mafi.Unity.Mine;
using Mafi.Unity.Terrain;
using UnityEngine;

namespace BucketWheelExcavator;

/// <summary>
/// Shows how far the cable of a station reaches: a circle on the ground whenever the game shows the areas of the mine towers
/// (in the window of the station, while its area is edited), and around a station that is about to be placed.
/// </summary>
internal static class BweReachVisual {
    private static readonly Color s_color = new Color(1f, 0.62f, 0.1f, 0.9f);
    private const float Width = 1f;

    private sealed class Ring {
        internal LineMb Line;
        internal BweStation Station;
    }

    private static readonly List<Ring> s_stations = new List<Ring>();
    private static readonly Dictionary<LayoutEntityPreview, LineMb> s_previews = new Dictionary<LayoutEntityPreview, LineMb>();

    internal static void Apply(Harmony harmony) {
        // another game may have been loaded: its objects are gone
        s_stations.Clear();
        s_previews.Clear();
        HarmonyMethod own(string name) => new HarmonyMethod(typeof(BweReachVisual), name);
        harmony.Patch(BwePatches.Method(typeof(TowerAreasRenderer), "addTower"), postfix: own(nameof(AddStation)));
        harmony.Patch(BwePatches.Method(typeof(TowerAreasRenderer), "removeTower"), postfix: own(nameof(RemoveStation)));
        harmony.Patch(BwePatches.Method(typeof(TowerAreasRenderer), "activate"), postfix: own(nameof(DrawStations)));
        harmony.Patch(BwePatches.Method(typeof(LayoutEntityPreview), "applyTransform"), postfix: own(nameof(DrawPreview)));
        harmony.Patch(BwePatches.Method(typeof(LayoutEntityPreview), "clear"), prefix: own(nameof(RemovePreview)));
    }

    /// <summary>The circle belongs to the areas: it is shown and hidden with them.</summary>
    private static void AddStation(IAreaManagingTower tower, GameObject ___m_parentGo, DependencyResolver ___m_resolver) {
        if (tower is not BweStation station) return;
        LineMb line = make(___m_resolver.Resolve<LinesFactory>());
        line.transform.SetParent(___m_parentGo.transform, worldPositionStays: false);
        s_stations.Add(new Ring { Line = line, Station = station });
        draw(line, station.Position2f, station.Prototype.Reach, station.Context.TerrainManager);
    }

    private static void RemoveStation(IAreaManagingTower tower) {
        int i = s_stations.FindIndex(r => r.Station == tower);
        if (i < 0) return;
        if (s_stations[i].Line != null) UnityEngine.Object.Destroy(s_stations[i].Line.gameObject);
        s_stations.RemoveAt(i);
    }

    /// <summary>The ground may have changed since they were shown last.</summary>
    private static void DrawStations() {
        s_stations.RemoveAll(r => r.Line == null);
        foreach (Ring ring in s_stations) draw(ring.Line, ring.Station.Position2f, ring.Station.Prototype.Reach, ring.Station.Context.TerrainManager);
    }

    private static void DrawPreview(LayoutEntityPreview __instance, TileTransform transform, LayoutEntityPreviewManager ___m_manager, TerrainManager ___m_terrainManager) {
        if (__instance.LayoutEntityProto is not BweStationProto proto) return;
        if (!s_previews.TryGetValue(__instance, out LineMb line) || line == null) {
            line = make(___m_manager.LinesFactoryOf());
            s_previews[__instance] = line;
        }
        draw(line, transform.Position.Xy.CenterTile2f, proto.Reach, ___m_terrainManager);
    }

    private static void RemovePreview(LayoutEntityPreview __instance) {
        if (!s_previews.TryGetValue(__instance, out LineMb line)) return;
        s_previews.Remove(__instance);
        if (line != null) UnityEngine.Object.Destroy(line.gameObject);
    }

    private static readonly AccessTools.FieldRef<LayoutEntityPreviewManager, LinesFactory> s_lines =
        AccessTools.FieldRefAccess<LayoutEntityPreviewManager, LinesFactory>("LinesFactory");

    private static LinesFactory LinesFactoryOf(this LayoutEntityPreviewManager manager) => s_lines(manager);

    private static LineMb make(LinesFactory lines) {
        LineMb line = lines.CreateEmptyLine("BweReach");
        line.SetColor(s_color);
        line.SetWidth(Width);
        return line;
    }

    /// <summary>A point every two tiles, just above the ground.</summary>
    private static void draw(LineMb line, Tile2f middle, RelTile1i reach, TerrainManager terrain) {
        int count = (int)(Math.PI * reach.Value);
        var points = new Vector3[count + 1];
        for (int i = 0; i <= count; i++) {
            Fix32 angle = i * Fix32.Tau / count;
            var at = new Tile2f(middle.X + angle.Cos() * reach.Value, middle.Y + angle.Sin() * reach.Value);
            points[i] = at.ExtendZ(terrain.GetHeightOrJustAboveOceanSurfaceInclOutsideOfMap(at.Tile2i).Value).ToVector3() + new Vector3(0f, 0.3f, 0f);
        }
        line.SetPoints(points);
    }
}
