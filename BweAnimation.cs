using System.Collections.Generic;
using Mafi;
using Mafi.Core;
using Mafi.Core.Terrain;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Unity;
using Mafi.Unity.Entities;
using Mafi.Unity.Particles;
using Mafi.Unity.Terrain;
using UnityEngine;

namespace BucketWheelExcavator;

/// <summary>Gives every bucket wheel excavator on the map its animation. The game finds this class by its attribute.</summary>
[GlobalDependency(RegistrationMode.AsAllInterfaces, false, false)]
public sealed class BweAnimationFactory : IParticlesControllerFactory {
    private readonly LooseProductMaterialManager m_materials;
    private readonly Dictionary<EntityMb, BweAnimation> m_all = new Dictionary<EntityMb, BweAnimation>();

    public BweAnimationFactory(LooseProductMaterialManager materials) {
        m_materials = materials;
    }

    public bool TryCreate(EntityMb entityMb, out IParticlesController controller) {
        controller = null;
        if (entityMb.Entity is not Excavator excavator || excavator.Prototype.Id != BweIds.Excavator) return false;
        try {
            var animation = new BweAnimation(excavator, entityMb.transform, m_materials);
            m_all[entityMb] = animation;
            controller = animation;
            return true;
        } catch (System.Exception ex) {
            Log.Error("BucketWheelExcavator: no animation: " + ex);
            return false;
        }
    }

    public void Remove(EntityMb entityMb) {
        if (!m_all.TryGetValue(entityMb, out BweAnimation animation)) return;
        m_all.Remove(entityMb);
        animation.Destroy();
    }
}

/// <summary>
/// Moves the parts of one machine: the wheel, both belts with their rock, the digging boom up to the face, the loading
/// boom to the truck, the rams and the cable reel. The game itself drives the tracks and turns the upper part.
/// </summary>
internal sealed class BweAnimation : IParticlesController {
    /// <summary>Range of the digging boom, degrees. The rams of the model are made for it: export_bwe.py.</summary>
    private const float PitchMin = -30f, PitchMax = 2f, PitchRest = -8f;
    /// <summary>The loading boom turns this far to each side; it passes clear of the machine there.</summary>
    internal const float RearSlew = 45f;
    private const float PitchSpeed = 8f, RearSpeed = 12f, WheelSpeed = 45f;     // degrees per second
    private const float WheelRadius = 3.3f, ReelRadius = 0.9f;

    /// <summary>What the simulation last said; written on its thread, handed over in SyncUpdate.</summary>
    private struct State {
        public bool Digging, Driving, Waiting, TruckReady, Unloading;
        public float? FaceHeight;
        public Vector3? Truck;
        public float Speed;
        public BweRockMix.Shown Mix;
    }

    private readonly Excavator m_excavator;
    private readonly Transform m_root, m_upper, m_boom, m_wheel, m_rear, m_reel;
    private readonly Transform[] m_barrels = new Transform[2], m_rods = new Transform[2];
    private readonly Vector3[] m_ramEnds = new Vector3[2];
    private readonly BweBeltLoad m_frontBelt, m_rearBelt;
    private readonly float m_boomLength;
    private State m_prepared, m_now;
    private float m_pitch = PitchRest, m_rearAngle, m_wheelAngle, m_wheelSpeed, m_reelAngle, m_sweep;

    internal BweAnimation(Excavator excavator, Transform root, LooseProductMaterialManager materials) {
        m_excavator = excavator;
        m_root = root;
        m_upper = find(root, "rotate_base");
        m_reel = find(root, "Reel");
        m_boom = find(m_upper, "Boom");
        m_wheel = find(m_boom, "Wheel");
        m_rear = find(m_upper, "Rear");
        m_boomLength = m_wheel.localPosition.x;
        for (int i = 0; i < 2; i++) {
            m_barrels[i] = find(m_upper, "RamBarrel" + i);
            m_rods[i] = find(m_upper, "RamRod" + i);
            m_ramEnds[i] = find(m_boom, "RamEnd" + i).localPosition;
        }
        m_frontBelt = new BweBeltLoad(m_boom, 0.42f, 0.12f, materials);
        m_rearBelt = new BweBeltLoad(m_rear, 0.46f, 0.13f, materials);
        aimBoom();
        s_roots[excavator] = root;
    }

    private static readonly Dictionary<Excavator, Transform> s_roots = new Dictionary<Excavator, Transform>();

    /// <summary>The model of a machine, or null. For its cable; only on the thread of Unity.</summary>
    internal static Transform RootOf(Excavator excavator) => s_roots.TryGetValue(excavator, out Transform root) && root != null ? root : null;

    private static Transform find(Transform parent, string name) {
        Transform t = parent.Find(name);
        return t != null ? t : throw new KeyNotFoundException(name + " in " + parent.name);
    }

    public void SimEndUpdate() {
        var s = new State();
        if (m_excavator.IsSpawned) {
            bool powered = m_excavator.IsEnabled && BweMachine.Of(m_excavator) is not BweMachine { HasPower: false };
            ExcavatorShovelState shovel = m_excavator.NextShovelState;
            s.Digging = powered && m_excavator.State == ExcavatorState.DoJob
                && (shovel == ExcavatorShovelState.PrepareToMine || shovel == ExcavatorShovelState.Mine);
            s.Waiting = !powered || m_excavator.State == ExcavatorState.WaitingForTruck;
            s.Driving = m_excavator.IsMoving;
            s.Speed = m_excavator.Speed.ToUnityUnits() * 10f;       // ten steps a second
            if (m_excavator.CurrentJob.ValueOrNull is MiningJob { TileToMine: not null } job) {
                TerrainTile tile = job.TileToMine.Value;
                s.FaceHeight = tile.CenterTile3f.ToVector3().y;
            }
            s.Mix = BweMachine.Of(m_excavator)?.Mix;
            if (m_excavator.TruckQueue.IsEnabled) {
                Truck truck = m_excavator.TruckQueue.FirstVehicle.ValueOrNull;
                if (truck != null) {
                    s.Truck = truck.Position3f.ToVector3();
                    s.TruckReady = powered && m_excavator.TruckQueue.FirstVehicleReadyAtQueueTip();
                    s.Unloading = s.TruckReady && !s.Driving && m_excavator.IsNotEmpty;
                }
            }
        }
        m_prepared = s;
    }

    public void SyncUpdate() => m_now = m_prepared;

    public void RenderUpdateAfterSync(GameTime time) { }

    public void RenderUpdate(GameTime time) {
        if (time.IsGamePaused) return;
        float dt = Time.deltaTime * time.GameSpeedMult;
        if (dt <= 0f) return;

        // the wheel takes a moment to start and to stop
        m_wheelSpeed = Mathf.MoveTowards(m_wheelSpeed, m_now.Digging ? WheelSpeed : 0f, WheelSpeed * dt / 1.5f);
        m_wheelAngle = (m_wheelAngle + m_wheelSpeed * dt) % 360f;
        m_wheel.localRotation = Quaternion.Euler(0f, 0f, m_wheelAngle);

        // the digging boom: the wheel cuts into the top of the face and goes slowly up and down it
        float pitch = m_pitch;
        if (m_now.Driving) {
            pitch = PitchRest;
        } else if (m_now.FaceHeight.HasValue && !m_now.Waiting) {
            float axis = m_now.FaceHeight.Value + 0.4f * WheelRadius;
            pitch = Mathf.Asin(Mathf.Clamp((axis - m_boom.position.y) / m_boomLength, -0.9f, 0.9f)) * Mathf.Rad2Deg;
            if (m_now.Digging) m_sweep += dt;
            pitch += 2.5f * Mathf.Sin(m_sweep * 0.8f);
        }
        m_pitch = Mathf.MoveTowards(m_pitch, Mathf.Clamp(pitch, PitchMin, PitchMax), PitchSpeed * dt);
        aimBoom();

        // the loading boom: over the first truck, straight back on the way
        float angle = m_rearAngle;
        if (m_now.Truck.HasValue) {
            Vector3 to = m_upper.InverseTransformPoint(m_now.Truck.Value) - m_rear.localPosition;
            angle = Mathf.Clamp(Mathf.Atan2(to.z, -to.x) * Mathf.Rad2Deg, -RearSlew, RearSlew);
        } else if (m_now.Driving) {
            angle = 0f;
        }
        m_rearAngle = Mathf.MoveTowards(m_rearAngle, angle, RearSpeed * dt);
        m_rear.localRotation = Quaternion.Euler(0f, m_rearAngle, 0f);

        // Without a truck under it the rear belt stands still and keeps its rock, the wheel fills the buffer. With one it
        // empties the buffer even when the wheel stands.
        bool cutting = m_wheelSpeed > 5f;                       // does not break off between two cuts
        m_frontBelt.Update(dt, !m_now.Waiting && (cutting || m_frontBelt.HasRock), cutting, m_now.Mix);
        bool over = m_now.TruckReady && Mathf.Abs(m_rearAngle - angle) < 8f;
        bool fed = cutting || m_now.Unloading;
        m_rearBelt.Update(dt, over && (fed || m_rearBelt.HasRock), fed, m_now.Mix);

        m_reelAngle = (m_reelAngle + m_now.Speed / ReelRadius * Mathf.Rad2Deg * dt) % 360f;
        m_reel.localRotation = Quaternion.Euler(0f, 0f, m_reelAngle);
    }

    private void aimBoom() {
        m_boom.localRotation = Quaternion.Euler(0f, 0f, m_pitch);
        for (int i = 0; i < 2; i++) {
            Vector3 end = m_boom.localPosition + m_boom.localRotation * m_ramEnds[i];
            Vector3 along = end - m_barrels[i].localPosition;
            m_barrels[i].localRotation = Quaternion.FromToRotation(Vector3.right, along);
            m_rods[i].localPosition = end;
            m_rods[i].localRotation = Quaternion.FromToRotation(Vector3.right, -along);
        }
    }

    internal void Destroy() {
        if (s_roots.TryGetValue(m_excavator, out Transform root) && root == m_root) s_roots.Remove(m_excavator);
        m_frontBelt.Destroy();
        m_rearBelt.Destroy();
    }
}
