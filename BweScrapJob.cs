using System;
using Mafi;
using Mafi.Core;
using Mafi.Core.PathFinding;
using Mafi.Core.PathFinding.Goals;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Localization;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>
/// The last way of an excavator: to its station and backwards into the garage, where the station scraps it or takes it apart
/// once the door is closed. If there is no way to the garage, that happens where it stands, as in vanilla.
/// </summary>
public sealed class BweScrapJob : VehicleJob {
    private enum State { Drive, Retry, WaitForDoor, Enter, Inside, NoWay }

    private const int Attempts = 3, RetryTicks = 100;
    /// <summary>Saved together with the state: a save from before 0.0.17 has none.</summary>
    private const int KeepsPartsBit = 0x100;

    private readonly Excavator m_excavator;
    private readonly BweStation m_station;
    private readonly RobustNavHelper m_way;
    private State m_state;
    private int m_attempts, m_wait;
    private bool m_isEnded;         // not saved

    /// <summary>The crane takes it apart; otherwise it is scrapped.</summary>
    internal bool KeepsParts { get; private set; }
    /// <summary>It stands before the door or is on its way in.</summary>
    internal bool NeedsDoor => m_state == State.WaitForDoor || m_state == State.Enter;
    /// <summary>Nobody else may come into the garage.</summary>
    internal bool IsInGarage => m_state == State.Enter || m_state == State.Inside;
    /// <summary>It has left its place in the mine and is not taken to pieces yet: the next one waits.</summary>
    internal bool IsUnderWay => m_state != State.NoWay && (m_state != State.Drive || m_way.IsNavigating);
    /// <summary>The station may take the machine to pieces.</summary>
    internal bool IsDone => m_state == State.Inside || m_state == State.NoWay;
    internal bool FoundNoWay => m_state == State.NoWay;

    public override LocStrFormatted JobInfo => KeepsParts ? BweStrings.Dismantling.AsFormatted : Tr.VehicleJob__GoingToDepotForScrap.AsFormatted;
    public override bool IsTrueJob => true;
    public override VehicleFuelConsumption CurrentFuelConsumption => VehicleFuelConsumption.None;
    public override bool SkipNoMovementMonitoring => m_state != State.Enter && (m_state != State.Drive || !m_way.IsNavigating);

    internal BweScrapJob(VehicleJobId id, Excavator excavator, BweStation station, IVehiclePathFindingManager ways, bool keepParts) : base(id) {
        m_excavator = excavator;
        m_station = station;
        KeepsParts = keepParts;
        m_way = new RobustNavHelper(ways);
        excavator.EnqueueJob(this);
    }

    protected override bool DoJobInternal() {
        if (m_station.IsDestroyed) return false;
        switch (m_state) {
            case State.Drive:
                if (!m_way.IsNavigating) {
                    if (m_station.IsOtherOnWayBack(m_excavator)) break;         // two would stand one inside the other before the door
                    m_way.StartNavigationTo(m_excavator, m_station.GoalBeforeDoor());
                }
                RobustNavResult result = m_way.StepNavigation();
                if (result == RobustNavResult.Navigating) break;
                m_wait = 0;
                m_state = result == RobustNavResult.GoalReachedSuccessfully ? State.WaitForDoor : ++m_attempts < Attempts ? State.Retry : State.NoWay;
                break;
            case State.Retry:
                if (++m_wait >= RetryTicks) m_state = State.Drive;
                break;
            case State.WaitForDoor:
                if (!m_station.IsDoorOpen || m_station.IsGarageTakenByOther(m_excavator)) break;
                m_excavator.SetDrivingTarget(m_station.GaragePosition, isTerminal: true, driveBackwards: true);
                m_state = State.Enter;
                break;
            case State.Enter:
                if (!m_excavator.IsDriving) m_state = State.Inside;
                break;
        }
        return true;                // the station ends it
    }

    /// <summary>In the door there is no way back: the station lets the machine out again.</summary>
    protected override Duration RequestCancelReturnDeadline() {
        if (IsInGarage && !m_isEnded) return 3.Minutes();
        if (m_way.IsNavigating) m_way.CancelAndClear();
        return Duration.Zero;
    }

    /// <summary>The station has decided about the machine and may cancel the job even inside.</summary>
    internal void End() => m_isEnded = true;

    protected override void OnDestroy() => m_way.Clear();

    // ---- save ----------------------------------------------------------------------------------------------------------

    private static readonly Action<object, BlobWriter> s_serialize = (o, w) => ((BweScrapJob)o).SerializeData(w);
    private static readonly Action<object, BlobReader> s_deserialize = (o, r) => ((BweScrapJob)o).DeserializeData(r);

    public static void Serialize(BweScrapJob value, BlobWriter writer) {
        if (writer.TryStartClassSerialization(value)) writer.EnqueueDataSerialization(value, s_serialize);
    }

    protected override void SerializeData(BlobWriter writer) {
        base.SerializeData(writer);
        writer.WriteGeneric(m_excavator);
        BweStation.Serialize(m_station, writer);
        RobustNavHelper.Serialize(m_way, writer);
        writer.WriteInt((int)m_state | (KeepsParts ? KeepsPartsBit : 0));
        writer.WriteInt(m_attempts);
        writer.WriteInt(m_wait);
    }

    public static BweScrapJob Deserialize(BlobReader reader) {
        if (reader.TryStartClassDeserialization(out BweScrapJob obj)) reader.EnqueueDataDeserialization(obj, s_deserialize);
        return obj;
    }

    protected override void DeserializeData(BlobReader reader) {
        base.DeserializeData(reader);
        reader.SetField(this, nameof(m_excavator), reader.ReadGenericAs<Excavator>());
        reader.SetField(this, nameof(m_station), BweStation.Deserialize(reader));
        reader.SetField(this, nameof(m_way), RobustNavHelper.Deserialize(reader));
        int state = reader.ReadInt();
        m_state = (State)(state & ~KeepsPartsBit);
        KeepsParts = (state & KeepsPartsBit) != 0;
        m_attempts = reader.ReadInt();
        m_wait = reader.ReadInt();
    }
}
