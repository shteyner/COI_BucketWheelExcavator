using System.Collections.Generic;
using Mafi;
using Mafi.Core;
using Mafi.Core.Terrain;
using Mafi.Unity;
using Mafi.Unity.Entities;
using Mafi.Unity.Particles;
using UnityEngine;

namespace BucketWheelExcavator;

/// <summary>Moves the door and the crane of every station and draws the cables of its machines. The game finds this class by its attribute.</summary>
[GlobalDependency(RegistrationMode.AsAllInterfaces, false, false)]
public sealed class BweStationVisualFactory : IParticlesControllerFactory {
    private readonly AssetsDb m_assets;
    private readonly TerrainManager m_terrain;
    private readonly Dictionary<EntityMb, BweStationVisual> m_all = new Dictionary<EntityMb, BweStationVisual>();

    public BweStationVisualFactory(AssetsDb assets, TerrainManager terrain) {
        m_assets = assets;
        m_terrain = terrain;
    }

    public bool TryCreate(EntityMb entityMb, out IParticlesController controller) {
        controller = null;
        if (entityMb.Entity is not BweStation station) return false;
        try {
            var visual = new BweStationVisual(station, entityMb.transform, m_terrain, BweMaterials.Cable(m_assets));
            m_all[entityMb] = visual;
            controller = visual;
            return true;
        } catch (System.Exception ex) {
            Log.Error("BucketWheelExcavator: no door and no crane: " + ex);
            return false;
        }
    }

    public void Remove(EntityMb entityMb) {
        if (!m_all.TryGetValue(entityMb, out BweStationVisual visual)) return;
        m_all.Remove(entityMb);
        visual.Destroy();
    }
}

/// <summary>The lifting door: five panels, the lowest one goes first and takes the next one along when it has reached it.</summary>
internal sealed class BweStationVisual : IParticlesController {
    private const int Panels = 5;
    /// <summary>What one panel rises before the next one follows, metres: DOOR_P in model/blender/build_station.py, less a little.</summary>
    private const float Step = 2.52f * 0.98f;

    private readonly BweStation m_station;
    private readonly Transform[] m_panels = new Transform[Panels];
    private readonly float[] m_closed = new float[Panels];
    private float m_prepared, m_target, m_shown = -1f;
    private readonly BweCraneVisual m_crane;
    private readonly BweCableVisual[] m_cables = new BweCableVisual[BweStationProto.Slots];

    internal BweStationVisual(BweStation station, Transform root, TerrainManager terrain, Material cable) {
        m_station = station;
        for (int i = 0; i < Panels; i++) {
            string name = "Door" + (i + 1);
            m_panels[i] = root.Find(name);
            if (m_panels[i] == null) throw new KeyNotFoundException(name + " in " + root.name);
            m_closed[i] = m_panels[i].localPosition.y;
        }
        m_crane = new BweCraneVisual(station.Pad, root);
        for (int i = 0; i < m_cables.Length; i++) m_cables[i] = new BweCableVisual(station, i, terrain, cable, root.gameObject.layer);
    }

    internal void Destroy() {
        foreach (BweCableVisual cable in m_cables) cable.Destroy();
    }

    public void SimEndUpdate() {
        m_prepared = m_station.DoorOpen;
        m_crane.SimEndUpdate();
        foreach (BweCableVisual cable in m_cables) cable.SimEndUpdate();
    }

    public void SyncUpdate() {
        m_target = m_prepared;
        m_crane.SyncUpdate();
        foreach (BweCableVisual cable in m_cables) cable.SyncUpdate();
    }

    public void RenderUpdateAfterSync(GameTime time) { }

    public void RenderUpdate(GameTime time) {
        m_crane.RenderUpdate(time);
        foreach (BweCableVisual cable in m_cables) cable.RenderUpdate(time);
        if (time.IsGamePaused && m_shown >= 0f) return;
        // ten steps a second in the simulation, smooth here
        float open = m_shown < 0f ? m_target
            : Mathf.MoveTowards(m_shown, m_target, 1.1f * Time.deltaTime * time.GameSpeedMult * 10f / BweStation.DoorTicks);
        if (open == m_shown) return;
        m_shown = open;
        float lift = Mathf.SmoothStep(0f, Panels * Step, open);
        for (int i = 0; i < Panels; i++) {
            Vector3 p = m_panels[i].localPosition;
            p.y = m_closed[i] + Mathf.Max(0f, lift - i * Step);
            m_panels[i].localPosition = p;
        }
    }
}
