using System;
using Mafi;
using Mafi.Core;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Localization;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>The first job of a new excavator: wait inside for the door and drive straight out. As the vanilla job of the vehicle depots.</summary>
public sealed class BweExitJob : VehicleJob {
    private readonly Vehicle m_vehicle;
    private readonly BweStation m_station;
    private bool m_driving;
    private int m_waited;           // not saved

    /// <summary>Ticks to wait for another excavator before the door. It may have no work and stay there.</summary>
    private const int MaxWait = 600;

    /// <summary>False while it waits inside for the door.</summary>
    internal bool IsDriving => m_driving;

    public override LocStrFormatted JobInfo => Tr.VehicleJob__DrivingFromDepot.AsFormatted;
    public override bool IsTrueJob => true;
    public override VehicleFuelConsumption CurrentFuelConsumption => VehicleFuelConsumption.None;
    public override bool SkipNoMovementMonitoring => true;

    internal BweExitJob(VehicleJobId id, Vehicle vehicle, BweStation station) : base(id) {
        m_vehicle = vehicle;
        m_station = station;
        vehicle.EnqueueJob(this, enqueueFirst: true);
    }

    protected override bool DoJobInternal() {
        if (!m_driving) {
            if (!m_station.IsDestroyed && (!m_station.IsDoorOpen || m_station.IsWayOutTaken(m_vehicle) && ++m_waited < MaxWait)) return true;
            m_vehicle.SetDrivingTarget(m_station.ExitPosition, isTerminal: true);
            m_driving = true;
            return true;
        }
        return m_vehicle.IsDriving;
    }

    protected override Duration RequestCancelReturnDeadline() => 3.Minutes();    // not in the middle of the garage

    protected override void OnDestroy() { }

    // ---- save ----------------------------------------------------------------------------------------------------------

    private static readonly Action<object, BlobWriter> s_serialize = (o, w) => ((BweExitJob)o).SerializeData(w);
    private static readonly Action<object, BlobReader> s_deserialize = (o, r) => ((BweExitJob)o).DeserializeData(r);

    public static void Serialize(BweExitJob value, BlobWriter writer) {
        if (writer.TryStartClassSerialization(value)) writer.EnqueueDataSerialization(value, s_serialize);
    }

    protected override void SerializeData(BlobWriter writer) {
        base.SerializeData(writer);
        writer.WriteGeneric(m_vehicle);
        BweStation.Serialize(m_station, writer);
        writer.WriteBool(m_driving);
    }

    public static BweExitJob Deserialize(BlobReader reader) {
        if (reader.TryStartClassDeserialization(out BweExitJob obj)) reader.EnqueueDataDeserialization(obj, s_deserialize);
        return obj;
    }

    protected override void DeserializeData(BlobReader reader) {
        base.DeserializeData(reader);
        reader.SetField(this, nameof(m_vehicle), reader.ReadGenericAs<Vehicle>());
        reader.SetField(this, nameof(m_station), BweStation.Deserialize(reader));
        m_driving = reader.ReadBool();
    }
}
