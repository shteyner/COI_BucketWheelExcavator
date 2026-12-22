using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Entities.Static;
using Mafi.Core.Factory.ElectricPower;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Localization;

namespace BucketWheelExcavator;

/// <summary>
/// One excavator of a station: its power, its way through the mine, its line of trucks. It belongs to a slot of the station
/// and gets its power from the substation there. Saved by the station.
/// </summary>
internal sealed class BweMachine {
    /// <summary>How often the output of the excavator is written to the log, in ticks. For balancing.</summary>
    private const int OutputLogTicks = 600;

    private static readonly AccessTools.FieldRef<Excavator, Option<ProductBuffer>> s_cargo =
        AccessTools.FieldRefAccess<Excavator, Option<ProductBuffer>>("m_cargoBufferConcrete");

    private static readonly AccessTools.FieldRef<Excavator, UnreachableTerrainDesignationsManager> s_unreachable =
        AccessTools.FieldRefAccess<Excavator, UnreachableTerrainDesignationsManager>("m_unreachableDesignationsManager");

    private static readonly AccessTools.FieldRef<DrivingEntity, SmoothDriver> s_speed =
        AccessTools.FieldRefAccess<DrivingEntity, SmoothDriver>("m_speedDriver");
    private static readonly AccessTools.FieldRef<DrivingEntity, SmoothDriver> s_steering =
        AccessTools.FieldRefAccess<DrivingEntity, SmoothDriver>("m_steeringDriver");

    private static readonly Func<PathFindingEntity, VehicleJobsSequence> s_jobs =
        AccessTools.MethodDelegate<Func<PathFindingEntity, VehicleJobsSequence>>(AccessTools.PropertyGetter(typeof(PathFindingEntity), "Jobs"));

    internal readonly BweStation Station;
    internal readonly Excavator Excavator;
    private string m_name;
    internal int Slot { get; private set; }
    internal readonly BweCable Cable = new BweCable();

    /// <summary>Where the trucks stand; null: anywhere near the excavator, as in vanilla.</summary>
    internal BweLane Lane { get; private set; }

    // the rest is not saved
    /// <summary>The excavator moves and digs only with power, workers and maintenance. Known after one tick.</summary>
    internal bool HasPower { get; private set; } = true;
    internal bool IsWorking { get; private set; }
    /// <summary>The wheel has cut something in the last ten seconds.</summary>
    internal bool IsDigging => m_notDugTicks < 100;
    private int m_notDugTicks;
    private QuantityLarge m_dugLast;
    private int m_noQueueTicks = NoQueueTicks;
    /// <summary>So long without a queue, and the trucks of the machine go to the others. Between two jobs it is much shorter.</summary>
    private const int NoQueueTicks = 100;
    /// <summary>It is at work and gets a share of the trucks.</summary>
    internal bool WantsTrucks => !IsUnassigned && !IsLeaving && m_noQueueTicks < NoQueueTicks;
    /// <summary>Trucks that have a place in its line.</summary>
    internal int QueueLimit => Lane?.Places.Length ?? BweStationProto.TrucksInLine;
    private int m_workTicks, m_idleTicks, m_laneTicks;
    private QuantityLarge m_dugBefore;
    private readonly BweRockMix m_mix = new BweRockMix();
    internal BweRockMix.Shown Mix => m_mix.Current;
    private BweStrip.Stand m_nextStand;     // where the machine is about to drive, its line is laid already
    private int m_nextStandTicks;
    internal BweStrip Strip { get; private set; } = new BweStrip();

    internal BweMachine(BweStation station, int slot, Excavator excavator, BweLane lane) {
        Station = station;
        Excavator = excavator;
        Lane = lane;
        SetSlot(slot);
        s_machines.Add(excavator, this);
    }

    internal void SetSlot(int slot) {
        Slot = slot;
        m_name = "BucketWheelExcavator " + (slot + 1);
    }

    private static readonly ConditionalWeakTable<Excavator, BweMachine> s_machines = new ConditionalWeakTable<Excavator, BweMachine>();

    /// <summary>
    /// The player has taken it off the work. It keeps its slot, lets its trucks go and stands where it is, as any vanilla
    /// excavator does, until the station takes it back.
    /// </summary>
    internal bool IsUnassigned => Excavator.AssignedTo.IsNone;

    /// <summary>The player has sent it to be scrapped or taken apart, or it is still in the garage after they changed their mind.</summary>
    internal bool IsLeaving => Excavator.IsOnWayToDepotForScrap || lastWay != null;

    /// <summary>It is going to be taken apart, not scrapped.</summary>
    internal bool KeepsParts => lastWay is { KeepsParts: true };

    /// <summary>The job is behind the one that empties the machine at first.</summary>
    private BweScrapJob lastWay {
        get {
            VehicleJobsSequence jobs = s_jobs(Excavator);
            for (int i = 0; i < jobs.Count; i++)
                if (jobs[i] is BweScrapJob job) return job;
            return null;
        }
    }

    internal bool CanScrap => Station.IsConstructed && Excavator.IsSpawned;

    internal void SendToScrap() {
        Station.EnqueueScrapJobs(Excavator, keepParts: false);
        Log.Info($"{m_name}: excavator #{Excavator.Id.Value} goes back to station #{Station.Id.Value} to be scrapped");
    }

    /// <summary>To be taken apart by the crane. Only without other jobs.</summary>
    internal void SendBack() {
        if (!CanScrap || IsLeaving) return;
        Station.EnqueueScrapJobs(Excavator, keepParts: true);
        Log.Info($"{m_name}: excavator #{Excavator.Id.Value} goes back to station #{Station.Id.Value} to be taken apart");
    }

    /// <summary>Null for any other vehicle.</summary>
    internal static BweMachine Of(Vehicle vehicle) =>
        vehicle is Excavator excavator && excavator.Prototype.Id == BweIds.Excavator && s_machines.TryGetValue(excavator, out BweMachine machine)
            && machine.Station.MachineOf(excavator) == machine ? machine : null;

    /// <summary><paramref name="power"/>: null without a substation.</summary>
    internal void SimUpdate(bool ready, IElectricityConsumer power) {
        ready &= power != null;
        m_noQueueTicks = Excavator.TruckQueue.IsEnabled ? 0 : m_noQueueTicks + 1;
        if (power == null && !IsLeaving && Excavator.CurrentJob.ValueOrNull is not BweExitJob) {         // leaves its part of the mine and its trucks to the others
            if (Excavator.HasJobs) Excavator.CancelAllJobsAndResetState();
            if (Excavator.TruckQueue.IsEnabled) Excavator.TruckQueue.Disable();
        }
        Cable.SimUpdate(this, Station.IsInGarage(Excavator));
        logIdle(ready);
        IsWorking = ready && Excavator.IsEnabled && (Excavator.State != ExcavatorState.Idle || Excavator.HasJobs || Excavator.IsMoving);
        // standing still costs nothing, but the excavator must know whether it may start
        HasPower = ready && (IsWorking ? power.TryConsume() : power.CanConsume(doNotNotify: true));
        HasPower |= IsLeaving;              // its last way needs no substation, or nobody could get rid of it
        if (!HasPower) return;
        m_mix.Look(Excavator);
        // on a long way the upper part does not look back at the last cut
        if (Excavator.IsMoving && Excavator.CabinTarget is Tile2f cut && cut.DistanceSqrTo(Excavator.Position2f) > Fix64.FromInt(20 * 20)) Excavator.ResetCabinTarget();
        // Its trucks were sent away while it had no substation: with rock on board it would wait for one for ever.
        if (Excavator.State == ExcavatorState.WaitingForTruck && !Excavator.TruckQueue.IsEnabled && !IsUnassigned) Excavator.TruckQueue.Enable();
        // for saves from before 0.2.1, where it waits for a truck on its last way
        if (Excavator.State == ExcavatorState.WaitingForTruck && IsLeaving && Excavator.IsNotEmpty) Excavator.ClearCargoImmediately();
        layLane();
        if (Excavator.State == ExcavatorState.DoJob) LoadFirstTruck(Excavator);
        m_mix.Handed(Excavator);
        m_notDugTicks = Excavator.LifetimeLoadedQuantity != m_dugLast ? 0 : m_notDugTicks + 1;
        m_dugLast = Excavator.LifetimeLoadedQuantity;
        if (IsWorking) logOutput();
    }

    // ---- line of trucks ------------------------------------------------------------------------------------------------

    /// <summary>A new line for the trucks once the machine has stopped and its loading boom does not reach the old one.</summary>
    private void layLane() {
        if (m_nextStand != null) {
            // the line does not fit the old place any more: leave it alone until the machine is at the new one
            bool there = !Excavator.IsMoving && m_nextStand.Tile.CenterTile2f.DistanceSqrTo(Excavator.Position2f) <= Fix64.FromInt(4);
            if (!there && (Excavator.IsNavigating || Excavator.IsMoving || ++m_nextStandTicks < 30)) return;
            m_nextStand = null;
        }
        if (--m_laneTicks > 0 || !Excavator.TruckQueue.IsEnabled || Excavator.IsMoving) return;
        bool waits = Excavator.State == ExcavatorState.WaitingForTruck;
        if (!waits && (Excavator.State != ExcavatorState.DoJob || !Excavator.CabinTarget.HasValue || !Excavator.CabinTargetDelta.IsNear(AngleDegrees1f.Zero, 10.Degrees()))) return;
        if (Lane != null && laneServes()) return;
        if (!findLane(Excavator.Position2f, standOf())) return;
        m_laneTicks = Lane == null ? 50 : 0;            // no room: look again in five seconds
    }

    /// <summary>The place on the strip where the machine stands, or null.</summary>
    private BweStrip.Stand standOf() {
        BweStrip.Stand stand = Strip.Current;
        return stand != null && stand.Tile.CenterTile2f.DistanceSqrTo(Excavator.Position2f) <= Fix64.FromInt(4) ? stand : null;
    }

    /// <summary>One line serves a whole place on the strip, even when the wheel is at its very end.</summary>
    private bool laneServes() =>
        Lane.Fits(Excavator) || standOf() is BweStrip.Stand stand && Lane.Fits(stand.Tile.CenterTile2f, stand.Facing);

    /// <summary>The machine is about to drive to its next place: the trucks go there at the same time.</summary>
    internal void MoveLane(BweStrip.Stand stand) {
        Tile2f position = stand.Tile.CenterTile2f;
        m_nextStand = stand;
        m_nextStandTicks = 0;
        if (Lane == null || !Lane.Fits(position, stand.Facing)) findLane(position, stand);
        else othersMakeWay();
    }

    /// <summary>False without trucks.</summary>
    private bool findLane(Tile2f position, BweStrip.Stand stand) {
        Truck longest = Station.LongestTruck();
        if (longest == null) return false;
        Lane = lineAt(longest, position, stand, Station.Crews.Share.Min(BweStationProto.MaxTrucksInLine));
        othersMakeWay();
        keepLimit();
        Log.Info($"{m_name}: line of trucks at {(Lane == null ? "none, no room" : string.Join(" ", Lane.Places))},"
            + $" excavator at {Excavator.Position2f}, {(stand == null ? "no strip" : $"strip place {stand.Tile}")}");
        return true;
    }

    /// <summary>The last places of the other lines are only good as long as nobody works there.</summary>
    private void othersMakeWay() {
        foreach (BweMachine other in Station.Machines)
            if (other != null && other != this) other.makeWay(this);
    }

    private void makeWay(BweMachine machine) {
        if (Lane == null) return;
        for (int i = BweStationProto.TrucksInLine; i < Lane.Places.Length; i++) {
            if (!BweStrip.IsInWayOf(machine, Lane.Places[i], isFirst: false)) continue;
            Lane.Shorten(i);
            keepLimit();
            return;
        }
    }

    /// <summary>Trucks without a place in the new line wait at the station.</summary>
    private void keepLimit() {
        if (Lane != null && Excavator.TruckQueue.IsEnabled && Excavator.TruckQueue.TrucksCount > QueueLimit) Excavator.TruckQueue.ReleaseVehiclesOverLimit(QueueLimit);
    }

    /// <summary>Where it digs, or is going to: for the others.</summary>
    internal void PlaceAtWork(out Tile2f position, out AngleDegrees1f facing) {
        BweStrip.Stand stand = m_nextStand ?? standOf();
        position = stand?.Tile.CenterTile2f ?? Excavator.Position2f;
        facing = stand?.Facing ?? Excavator.CabinDirection;
    }

    /// <summary>Whether the trucks can stand in a line with the machine at this place.</summary>
    internal bool HasRoomForTrucks(BweStrip.Stand stand) {
        Truck truck = Station.LongestTruck();
        return truck == null || lineAt(truck, stand.Tile.CenterTile2f, stand) != null;
    }

    private BweLane lineAt(Truck truck, Tile2f position, BweStrip.Stand stand, int trucks = 0) {
        Tile2i door = Station.ExitPosition.Tile2i;
        return BweLane.TryFind(Excavator, position, stand?.Facing ?? Excavator.CabinDirection, stand?.Way, truck, Station.Position2f, Lane,
            at => Station.Connected(truck, door, at.Tile2i), at => !BweStrip.IsInWayOfOther(this, at, isFirst: true),
            trucks, at => !BweStrip.IsInWayOfOther(this, at, isFirst: false));
    }

    /// <summary>
    /// The belt: what the wheel has cut goes to the first truck at the speed of the belt, while the wheel cuts on. What the
    /// belt does not take stays in the buffer, see BweBuffer.
    /// </summary>
    internal static void LoadFirstTruck(Excavator excavator) {
        // the boom does not reach the line any more: the trucks will move first
        if (excavator.IsMoving || Of(excavator) is BweMachine { Lane: not null } machine && !machine.laneServes()) return;
        TruckQueue queue = excavator.TruckQueue;
        ProductBuffer cargo = s_cargo(excavator).ValueOrNull;
        if (!queue.IsEnabled || cargo == null || cargo.Quantity.IsNotPositive) return;
        Truck truck = queue.TryGetFirstTruckFor(cargo.Product).ValueOrNull;
        if (truck == null || !queue.FirstVehicleReadyAtQueueTip()
            || truck.Position2f.DistanceSqrTo(excavator.Position2f) > excavator.MaxServiceRadius.Squared) return;
        Quantity quantity = truck.RemainingCapacity.Min(cargo.Quantity).Min(new Quantity(BweBuffer.BeltPerTick));
        if (quantity.IsPositive) truck.ReceiveExactlyFrom(cargo, quantity);
        if (truck.IsFull) queue.ReleaseFirstVehicle();
        if (cargo.Quantity.IsNotPositive) excavator.ClearCargoImmediately();    // also takes back the request to unload
    }

    // ---- log -----------------------------------------------------------------------------------------------------------

    /// <summary>Once for every time the machine stands without work for ten seconds: why.</summary>
    private void logIdle(bool ready) {
        bool works = IsUnassigned || ready && HasPower && Excavator.IsEnabled && (Excavator.HasJobs || Excavator.State != ExcavatorState.Idle);
        m_idleTicks = works ? 0 : m_idleTicks + 1;
        if (m_idleTicks != 100) return;
        var unreachable = s_unreachable(Excavator).GetUnreachableDesignationsFor(Excavator);
        int open = 0, ways = 0, closed = 0;
        foreach (TerrainDesignation d in Station.ManagedDesignations) {
            if (d.IsMiningFulfilled) continue;
            open++;
            if (!d.IsReadyToBeMined(Excavator.Prototype)) closed++;
            else if (unreachable.Contains(d)) ways++;
        }
        Log.Info($"{m_name}: idle at {Excavator.Position2f}, station ready {ready}, power {HasPower}, designations to dig {open}:"
            + $" {closed} not open yet, {ways} without a way for the machine; it stands on ground it can {(Excavator.IsOnPathableTile() ? "" : "not ")}drive on,"
            + $" holds {Excavator.TotalCargoQuantity.Value}");
    }

    private void logOutput() {
        if (m_workTicks == 0) m_dugBefore = Excavator.LifetimeLoadedQuantity;
        if (++m_workTicks <= OutputLogTicks) return;
        Log.Info($"{m_name}: {(Excavator.LifetimeLoadedQuantity - m_dugBefore).Value} dug in {OutputLogTicks} ticks,"
            + $" trucks waiting {Excavator.TruckQueue.WaitingTrucksCount}, arriving {Excavator.TruckQueue.ArrivingTrucksCount}, crew {Station.Crews.CrewOf(this)}, places {QueueLimit}"
            + (Excavator.TruckQueue.WaitingTrucksCount > 0 ? "" : ": " + string.Join("; ", trucks())));
        m_workTicks = 0;
    }

    private System.Collections.Generic.IEnumerable<string> trucks() {
        foreach (Vehicle vehicle in Station.AllVehicles)
            if (vehicle is Truck truck) yield return BweLane.Describe(truck);
    }

    // ---- recovery ------------------------------------------------------------------------------------------------------

    /// <summary>The excavator can come back to the garage for the same Unity as any vehicle to its depot.</summary>
    internal bool CanRecover(out LocStrFormatted error) {
        error = LocStrFormatted.Empty;
        if (!Station.IsConstructed || !Excavator.IsSpawned) error = Tr.NoVehicleDepotAvailable;
        else if (IsLeaving) error = Tr.VehicleJob__GoingToDepotForScrap.AsFormatted;
        else if (Station.IsGarageTaken) error = Tr.VehicleJob__DrivingFromDepot.AsFormatted;                 // by this one or another
        else if (!Station.Context.UpointsManager.CanConsume(VehiclesManager.VEHICLE_RECOVERY_COST)) error = Tr.TradeStatus__NoUnity;
        else return true;
        return false;
    }

    /// <summary>
    /// The excavator stands in the garage again at once and drives out through the door. Its rock goes to the storages, its
    /// trucks are free, and it tries again the designations it found no way to.
    /// </summary>
    internal bool TryRecover() {
        if (!CanRecover(out _)
            || !Station.Context.UpointsManager.TryConsume(IdsCore.UpointsCategories.VehicleRecovery, VehiclesManager.VEHICLE_RECOVERY_COST)) return false;
        Tile2f from = Excavator.Position2f;
        StartFromGarage();
        Log.Info($"{m_name}: excavator #{Excavator.Id.Value} recovered from {from} to station #{Station.Id.Value}");
        return true;
    }

    internal void CancelJobs() {
        lastWay?.End();
        s_jobs(Excavator).CancelAllAndClear();
    }

    /// <summary>It stands in the garage at once, wherever it was, and drives out.</summary>
    internal void StartFromGarage() {
        CancelJobs();
        Excavator.Despawn();                                // leaves a road too, so the next call may forget the way
        Excavator.StopNavigating();
        s_speed(Excavator).SetSpeed(Fix32.Zero);            // or it would roll on inside the garage
        s_steering(Excavator).SetSpeed(Fix32.Zero);
        Excavator.ClearUnreachableGoal();
        s_unreachable(Excavator).OnVehicleRecovered(Excavator);
        Lane = null;
        Strip = new BweStrip();
        m_nextStand = null;
        m_laneTicks = 0;
        m_idleTicks = 0;
        Station.PutIntoGarage(Excavator);
    }
}
