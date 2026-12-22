using System;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.VehicleDepots;
using Mafi.Core.Economy;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Entities.Priorities;
using Mafi.Core.Entities.Validators;
using Mafi.Core.Entities.Static;
using Mafi.Core.Factory.ElectricPower;
using Mafi.Core.Maintenance;
using Mafi.Core.PathFinding;
using Mafi.Core.PathFinding.Goals;
using Mafi.Core.Population;
using Mafi.Core.Products;
using Mafi.Core.Prototypes;
using Mafi.Core.Simulation;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Core.Vehicles.Trucks.JobProviders;
using Mafi.Localization;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>
/// The home of up to four excavators: one for every substation in its slots. Their parts are delivered to the assembly pad,
/// see <see cref="BwePad"/>. Everything about areas, designations and assigned trucks is the vanilla mine tower.
/// </summary>
public sealed class BweStation : MineTower, IElectricityConsumingEntity, IEntityWithWorkers, IMaintainedEntity,
    IEntityWithSimUpdate {
    private static readonly System.Reflection.MethodInfo s_setTruckQueue =
        AccessTools.PropertySetter(typeof(Excavator), nameof(Excavator.TruckQueue));

    public new readonly BweStationProto Prototype;

    private readonly IElectricityConsumer m_electricity;
    private readonly EntitiesCreator m_creator;
    private readonly BweMachine[] m_machines = new BweMachine[BweStationProto.Slots];
    private readonly BweSubstation[] m_substations = new BweSubstation[BweStationProto.Slots];
    /// <summary>A station from before the substations keeps feeding its first excavator by itself until it gets one.</summary>
    private bool m_feedsFirst;
    /// <summary>Slots the player has emptied: no new excavator is wanted there until they ask for one.</summary>
    private readonly bool[] m_vacant = new bool[BweStationProto.Slots];
    internal BwePad Pad { get; private set; }
    internal BweReturns Returns { get; private set; }
    internal BweCrews Crews { get; private set; }       // not saved
    private VehicleJobId.Factory m_jobIds;
    private IVehiclesConnectivityManager m_connectivity;
    private IVehiclePathFindingManager m_ways;
    private VehicleGoalsFactory m_goals;
    private CleanExcavatorJob.Factory m_cleaning;
    private IConstructionManager m_construction;
    private int m_doorTicks;        // not saved: opens again if an excavator is still inside
    private bool m_isWorking;       // not saved
    private int m_knownReach;       // the designations are chosen by it

    /// <summary>The excavators, by slot; null where there is none.</summary>
    internal System.Collections.Generic.IReadOnlyList<BweMachine> Machines => m_machines;

    internal BweMachine MachineOf(Vehicle excavator) {
        foreach (BweMachine machine in m_machines)
            if (machine != null && machine.Excavator == excavator) return machine;
        return null;
    }

    /// <summary>An excavator of this station the player has taken off the work, or null.</summary>
    internal Excavator UnassignedExcavator {
        get {
            if (IsBeingRemoved) return null;
            foreach (BweMachine machine in m_machines)
                if (machine != null && machine.Excavator.CanBeAssigned) return machine.Excavator;
            return null;
        }
    }

    /// <summary>For the crane; the excavators get theirs from the substations.</summary>
    public Electricity PowerRequired => (m_feedsFirst ? Prototype.Power : Electricity.Zero) + (Pad is { NeedsCrane: true } ? Prototype.AssemblyPower : Electricity.Zero);
    internal bool IsCraneWithoutPower => Pad.NeedsCrane && m_electricity.NotEnoughPower;
    public Option<IElectricityConsumerReadonly> ElectricityConsumer => ((IElectricityConsumerReadonly)m_electricity).SomeOption();

    int IEntityWithWorkers.WorkersNeeded => Prototype.Costs.Workers;
    bool IEntityWithWorkers.HasWorkersCached { get; set; }      // not saved, the game restores it

    MaintenanceCosts IMaintainedEntity.MaintenanceCosts => Prototype.Costs.Maintenance;
    public IEntityMaintenanceProvider Maintenance { get; private set; }
    public bool IsIdleForMaintenance => !m_isWorking;
    protected override bool IsEnabledNow => base.IsEnabledNow && Maintenance.CanWork();

    public BweStation(EntityId id, BweStationProto proto, TileTransform transform, EntityContext context, ProtosDb protosDb,
        ITerrainDumpingManager dumpingManager, IMineTowerTruckJobProviderFactory truckJobProviderFactory,
        IVehiclesManager vehiclesManager, ITerrainDesignationsManager designationManager, ICalendar calendar,
        MineTowersManager manager, IElectricityConsumerFactory electricityFactory,
        IEntityMaintenanceProvidersFactory maintenanceFactory, EntitiesCreator creator, VehicleJobId.Factory jobIds,
        IVehiclesConnectivityManager connectivity, IVehicleBuffersRegistry buffers, IVehiclePathFindingManager ways,
        VehicleGoalsFactory goals, CleanExcavatorJob.Factory cleaning, IConstructionManager construction)
        : base(id, proto, transform, context, protosDb, dumpingManager, truckJobProviderFactory, vehiclesManager,
            designationManager, calendar, manager) {
        Prototype = proto;
        m_knownReach = proto.Reach.Value;
        m_creator = creator;
        m_jobIds = jobIds;
        m_connectivity = connectivity;
        m_ways = ways;
        m_goals = goals;
        m_cleaning = cleaning;
        m_construction = construction;
        m_electricity = electricityFactory.CreateConsumer(this);
        Maintenance = maintenanceFactory.CreateFor(this);
        Pad = new BwePad(this, buffers);
        Returns = new BweReturns(this, buffers);
        Crews = new BweCrews(this);
        BweOtherMods.Register(this);
    }

    // ---- door ----------------------------------------------------------------------------------------------------------

    /// <summary>How long the door takes to open.</summary>
    internal const int DoorTicks = 60;
    internal bool IsDoorOpen => m_doorTicks >= DoorTicks;
    internal float DoorOpen => (float)m_doorTicks / DoorTicks;
    private AngleDegrees1f WayOut => Prototype.Layout.TransformDirection(new RelTile2f(1, 0), Transform).Vector2f.Angle;
    internal Tile2f ExitPosition => at(BweStationProto.Outside);
    internal Tile2f GaragePosition => at(BweStationProto.InGarage);

    /// <summary>Where a machine turns to come in backwards.</summary>
    internal IVehicleGoalFull GoalBeforeDoor() => m_goals.CreateGoal(at(BweStationProto.TurningPlace).Tile2i, RelTile1i.One, isShip: false);

    /// <summary>
    /// The start of the cable of a slot: from the drum of its substation (or the cabinet in the wall, if there is none) out
    /// under the fence. Then it goes along the substations to its corner. Every cable has a lane of its own.
    /// </summary>
    internal Tile2f[] CableStart(int slot) {
        Fix32 x = -15 + 10 * slot, lane = cableLane(slot);
        bool has = m_substations[slot] != null;
        return new[] { ofModel(x + (has ? 2.6 : 3.6).ToFix32(), (has ? 18.4 : 9.9).ToFix32()), ofModel(x + (has ? 2.6 : 3.6).ToFix32(), 21 + lane) };
    }

    internal Tile2f CableCorner(int slot) => ofModel(29 + cableLane(slot), 21 + cableLane(slot));

    private static Fix32 cableLane(int slot) => (BweStationProto.Slots - 1 - slot) * 0.8.ToFix32();

    /// <summary>Metres of model/blender/build_station.py.</summary>
    private Tile2f ofModel(Fix32 x, Fix32 y) => at(new RelTile2f((x - 2) / 2, (y + 11) / 2));

    /// <summary>The station or its substations stand there.</summary>
    internal bool IsUnder(Tile2f tile) {
        RelTile2f from = tile - ofModel(0, 0);
        RelTile2f along = Prototype.Layout.TransformDirection(new RelTile2f(1, 0), Transform), across = Prototype.Layout.TransformDirection(new RelTile2f(0, 1), Transform);
        Fix32 x = 2 * (from.X * along.X + from.Y * along.Y), y = 2 * (from.X * across.X + from.Y * across.Y);
        return x > -22 && x < 26 && y > -32 && y < 10 || x > -20 && x < 20 && y > 0 && y < 20;
    }

    private Tile2f at(RelTile2f fromMiddle) => Prototype.Layout.GetModelOrigin(Transform).Xy + Prototype.Layout.TransformDirection(fromMiddle, Transform);

    /// <summary>An excavator stands inside or is about to.</summary>
    internal bool IsGarageTaken => IsGarageTakenByOther(null);

    internal bool IsGarageTakenByOther(Vehicle than) {
        foreach (BweMachine machine in m_machines)
            if (machine != null && machine.Excavator != than && IsInGarage(machine.Excavator)) return true;
        return false;
    }

    internal bool IsInGarage(Excavator excavator) => excavator.IsSpawned
        && (excavator.CurrentJob.ValueOrNull is BweExitJob or BweScrapJob { IsInGarage: true }
            || excavator.Position2f.DistanceSqrTo(GaragePosition) < Fix64.FromInt(9 * 9));

    internal bool IsOtherOnWayBack(Vehicle than) {
        foreach (BweMachine machine in m_machines)
            if (machine != null && machine.Excavator != than && machine.Excavator.CurrentJob.ValueOrNull is BweScrapJob { IsUnderWay: true }) return true;
        return false;
    }

    /// <summary>It closes behind a machine that is going to be taken to pieces, even if the next one waits outside.</summary>
    private bool isDoorNeeded() {
        bool needed = false;
        foreach (BweMachine machine in m_machines) {
            if (machine == null) continue;
            var job = machine.Excavator.CurrentJob.ValueOrNull as BweScrapJob;
            if (job is { IsDone: true, FoundNoWay: false }) return false;
            needed |= job != null ? job.NeedsDoor : IsInGarage(machine.Excavator);
        }
        return needed;
    }

    /// <summary>Another excavator stands where this one stops outside.</summary>
    internal bool IsWayOutTaken(Vehicle by) {
        foreach (BweMachine machine in m_machines)
            if (machine != null && machine.Excavator != by && machine.Excavator.IsSpawned
                && machine.Excavator.Position2f.DistanceSqrTo(ExitPosition) < Fix64.FromInt(14 * 14)) return true;
        return false;
    }

    private void moveDoor() => m_doorTicks = (m_doorTicks + (isDoorNeeded() ? 1 : -1)).Clamp(0, DoorTicks);

    void IEntityWithSimUpdate.SimUpdate() {
        if (IsBeingRemoved) continueRemoval();
        if (!IsConstructed) return;
        if (m_knownReach != Prototype.Reach.Value) {
            m_knownReach = Prototype.Reach.Value;
            SetNewArea(Area);               // the longer cable reaches more designations
        }
        moveDoor();
        Crews.SimUpdate();
        bool ready = IsEnabled && !IsMissingWorkers(this);
        m_isWorking = false;
        int free = -1;
        bool expected = false;
        for (int i = 0; i < m_machines.Length; i++) {
            BweMachine machine = m_machines[i];
            IElectricityConsumer power = powerOf(i);
            if (machine == null) {
                if (m_substations[i] == null || m_vacant[i] || IsBeingRemoved) continue;
                expected = true;
                if (free < 0 && power != null) free = i;
                continue;
            }
            if (machine.Excavator.CurrentJob.ValueOrNull is BweScrapJob { IsDone: true } job && (job.FoundNoWay || m_doorTicks == 0)) {
                if (machine.Excavator.IsOnWayToDepotForScrap) {
                    takeToPieces(machine);
                    continue;
                }
                if (job.KeepsParts && machine.IsUnassigned) {
                    if (takeApart(machine)) continue;
                } else {
                    machine.StartFromGarage();          // the player has changed their mind
                }
            }
            machine.SimUpdate(ready, power);
            m_isWorking |= machine.IsWorking;
        }
        if (Pad.SimUpdate(ready, free >= 0, expected, ready && hasCranePower(), IsBeingRemoved) && releaseExcavator(free)) Pad.Clear();
        Returns.SimUpdate();
        m_isWorking |= Pad.IsAssembling;
    }

    /// <summary>An old station without a substation has one consumer for the crane and its first excavator: it takes both at once.</summary>
    private bool hasCranePower() {
        m_electricity.OnPowerRequiredChanged();
        if (Pad.NeedsCrane) return m_electricity.DidConsumeLastTick || m_electricity.TryConsume();
        if (!m_feedsFirst && m_electricity.NotEnoughPower) m_electricity.CanConsume();     // takes the warning away
        return false;
    }

    // ---- slots ---------------------------------------------------------------------------------------------------------

    private IElectricityConsumer powerOf(int slot) =>
        m_substations[slot] is BweSubstation substation ? substation.PowerNow : slot == 0 && m_feedsFirst ? m_electricity : null;

    /// <summary>Tiles from the station to the excavator, -1 without one or while it stands in the garage.</summary>
    internal int DistanceOf(int slot) =>
        m_machines[slot] is BweMachine { Excavator: { IsSpawned: true } excavator } && !IsInGarage(excavator) ? excavator.Position2f.DistanceTo(Position2f).ToIntRounded() : -1;

    internal BweSubstation SubstationAt(int slot) => m_substations[slot];

    /// <summary>For the windows.</summary>
    internal BweSlotState StateOf(int slot) {
        BweMachine machine = m_machines[slot];
        if (machine is { IsUnassigned: true, IsLeaving: true })
            return machine.Excavator.IsOnWayToDepotForScrap || !machine.KeepsParts ? BweSlotState.Leaving : BweSlotState.Dismantling;
        if (m_substations[slot] == null && !(slot == 0 && m_feedsFirst)) return BweSlotState.NoSubstation;
        IElectricityConsumer power = powerOf(slot);
        if (machine == null && m_vacant[slot]) return BweSlotState.Vacant;
        if (power == null || !IsConstructed) return BweSlotState.NotReady;
        if (machine == null) return BweSlotState.NoExcavator;
        if (machine.IsUnassigned) return BweSlotState.Unassigned;
        if (power.NotEnoughPower) return BweSlotState.NoPower;
        if (machine.IsWorking && machine.HasPower) return BweSlotState.Working;
        return machine.Strip.HasNoRoom ? BweSlotState.NoRoom : BweSlotState.Idle;
    }

    internal void Attach(BweSubstation substation, int slot) {
        if (m_substations[slot] != null) Log.Error($"BucketWheelExcavator: slot {slot + 1} of station #{Id.Value} is taken");
        m_substations[slot] = substation;
        m_vacant[slot] = false;
        stopFeedingFirst(slot);
    }

    private void stopFeedingFirst(int slot) {
        if (slot != 0 || !m_feedsFirst) return;
        m_feedsFirst = false;
        m_electricity.OnPowerRequiredChanged();
    }

    /// <summary>The substation is gone: its excavator is taken apart.</summary>
    internal void Detach(BweSubstation substation) {
        int slot = Array.IndexOf(m_substations, substation);
        if (slot < 0) return;
        m_substations[slot] = null;
        m_vacant[slot] = false;
        if (m_machines[slot] != null && !IsDestroyed) Do(BweAction.TakeApart, slot);
    }

    // ---- demolition ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The player has demolished the station as a whole: first the substations go, then the excavators come back, the crane
    /// takes them apart and trucks carry the parts to a depot, and the building itself is the last.
    /// </summary>
    internal bool IsBeingRemoved { get; private set; }

    internal bool HasSubstations => Array.Exists(m_substations, s => s != null);

    private bool isEmpty() => !HasSubstations && Array.TrueForAll(m_machines, m => m == null) && Pad.Delivered == 0 && !Returns.IsOpen;

    public override void StartDeconstructionIfCan() {
        if (IsBeingRemoved) return;
        if (isEmpty()) {
            base.StartDeconstructionIfCan();
            return;
        }
        Log.Info($"BucketWheelExcavator: station #{Id.Value} is going to be demolished");
        IsBeingRemoved = true;
        if (IsPaused) SetPaused(false);
        foreach (BweSubstation substation in (BweSubstation[])m_substations.Clone()) substation?.StartDeconstructionIfCan();
    }

    private void continueRemoval() {
        foreach (BweSubstation substation in m_substations) {
            if (substation == null || substation.ConstructionState == ConstructionState.InDeconstruction) continue;
            CancelRemoval();                                // the player keeps this one, so the station has to stay
            return;
        }
        for (int i = 0; i < m_machines.Length; i++)
            if (m_machines[i] != null && m_substations[i] == null) Do(BweAction.TakeApart, i);
        if (Returns.Depot == null) Pad.Recycle(m_construction);
        if (!isEmpty()) return;
        IsBeingRemoved = false;
        base.StartDeconstructionIfCan();
    }

    /// <summary>The substations that still stand are kept. Excavators on their way back can be stopped one by one.</summary>
    internal bool CancelRemoval() {
        if (!IsBeingRemoved) return false;
        IsBeingRemoved = false;
        foreach (BweSubstation substation in m_substations)
            if (substation is { ConstructionState: ConstructionState.InDeconstruction }) substation.AbortDeconstruction();
        return true;
    }

    /// <summary>The buttons of a slot. False if that is not possible now.</summary>
    internal bool Do(BweAction action, int slot) {
        if (action == BweAction.CancelRemoval) return CancelRemoval();
        if (slot < 0 || slot >= m_machines.Length || IsBeingRemoved && action != BweAction.TakeApart) return false;
        BweMachine machine = m_machines[slot];
        switch (action) {
            case BweAction.TakeApart:
                if (machine == null || machine.IsLeaving) return false;
                if (machine.IsUnassigned) machine.SendBack();
                else UnassignVehicle(machine.Excavator);            // the patch behind it sends the machine back
                return true;
            case BweAction.Keep:
                if (machine is not { IsUnassigned: true } || machine.Excavator.IsOnWayToDepotForScrap || powerOf(slot) == null) return false;
                AssignVehicle(machine.Excavator);
                return true;
            case BweAction.Assemble:
                if (machine != null || !m_vacant[slot]) return false;
                m_vacant[slot] = false;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// A depot has made the parts of an excavator. If all substations have theirs, one of the emptied slots gets it: nobody
    /// orders an excavator to leave it in the depot.
    /// </summary>
    internal static void OnPartsMade(EntityContext context) {
        int parts = 0, wanted = 0;
        foreach (VehicleDepotBase depot in BweDepots.All(context)) parts += BweDepots.PartsIn(depot);
        foreach (BweStation station in context.EntitiesManager.GetAllEntitiesOfType<BweStation>()) {
            parts += station.Pad.Delivered;
            for (int i = 0; i < station.m_machines.Length; i++)
                if (station.m_machines[i] == null && station.m_substations[i] != null && !station.m_vacant[i] && !station.IsBeingRemoved) wanted += BwePad.Parts;
        }
        if (parts <= wanted) return;
        foreach (BweStation station in context.EntitiesManager.GetAllEntitiesOfType<BweStation>())
            for (int i = 0; i < station.m_machines.Length; i++)
                if (station.m_machines[i] == null && station.m_vacant[i] && station.Do(BweAction.Assemble, i)) return;
    }

    private bool releaseExcavator(int slot) {
        if (!m_creator.TryCreateVehicle(Prototype.Excavator, out Vehicle vehicle)) {
            Log.Error("BucketWheelExcavator: the excavator could not be created");
            return false;
        }
        vehicle.SetLogisticsZone(Context.LogisticsZonesManager.GetDefaultLogisticsZoneFor(this));
        var result = ((EntitiesManager)Context.EntitiesManager).TryAddEntity(vehicle);
        if (result.IsError) {
            Log.Warning($"BucketWheelExcavator: the excavator was refused: {result.ErrorMessage}");
            ((IEntityFriend)vehicle).Destroy();
            return false;
        }
        m_machines[slot] = new BweMachine(this, slot, (Excavator)vehicle, null);
        s_setTruckQueue.Invoke(vehicle, new object[] { new BweTruckQueue(vehicle) });
        AssignVehicle(vehicle);                             // takes away all jobs, so the way out comes after it
        PutIntoGarage(vehicle);
        Log.Info($"BucketWheelExcavator {slot + 1}: excavator #{vehicle.Id.Value} stands in station #{Id.Value}");
        return true;
    }

    /// <summary>First the vanilla job that folds the boom, empties the machine and lets the trucks go.</summary>
    internal void EnqueueScrapJobs(Excavator excavator, bool keepParts) {
        excavator.ClearCargoImmediately();                  // waiting with rock for a truck it would never start with its jobs
        m_cleaning.EnqueueJob(excavator);
        new BweScrapJob(m_jobIds.GetNextId(), excavator, this, m_ways, keepParts);
    }

    /// <summary>
    /// The machine in the garage goes to the crane. If another substation waits for an excavator, it gets this one as it is.
    /// False while the pad is not free yet.
    /// </summary>
    private bool takeApart(BweMachine machine) {
        Excavator excavator = machine.Excavator;
        int slot = Array.IndexOf(m_machines, machine);
        int other = IsBeingRemoved ? -1 : Array.FindIndex(m_machines, m => m == null);
        while (other >= 0 && (powerOf(other) == null || m_vacant[other])) other = Array.FindIndex(m_machines, other + 1, m => m == null);
        if (other < 0 && !Pad.TryTakeApart()) return false;
        machine.CancelJobs();
        m_machines[slot] = null;
        m_vacant[slot] = m_substations[slot] != null;
        stopFeedingFirst(slot);
        if (other >= 0) {
            Log.Info($"BucketWheelExcavator {slot + 1}: excavator #{excavator.Id.Value} moves to substation {other + 1}");
            m_machines[other] = machine;
            machine.SetSlot(other);
            AssignVehicle(excavator);
            machine.StartFromGarage();
            return true;
        }
        Log.Info($"BucketWheelExcavator {slot + 1}: excavator #{excavator.Id.Value} is taken apart in station #{Id.Value}");
        excavator.Destroy();
        return true;
    }

    /// <summary>The slot is free again, and the storages get the materials, as many as for any scrapped vehicle.</summary>
    private void takeToPieces(BweMachine machine) {
        Excavator excavator = machine.Excavator;
        int slot = Array.IndexOf(m_machines, machine);
        AssetValue materials = excavator.Prototype.Costs.BaseConstructionCost.Apply(m_construction.DeconstructionRatio);
        Log.Info($"BucketWheelExcavator {slot + 1}: excavator #{excavator.Id.Value} taken to pieces at {excavator.Position2f}: {materials}");
        machine.CancelJobs();
        m_machines[slot] = null;
        m_vacant[slot] = m_substations[slot] != null;
        excavator.Destroy();
        foreach (ProductQuantity product in materials.Products)
            if (product.IsNotEmpty) Context.AssetTransactionManager.StoreProduct(product, CreateReason.Deconstruction);
        stopFeedingFirst(slot);                             // the next one needs a substation
    }

    internal void PutIntoGarage(Vehicle vehicle) {
        vehicle.Spawn(at(BweStationProto.InGarage), WayOut);
        new BweExitJob(m_jobIds.GetNextId(), vehicle, this);
    }

    // ---- ways ----------------------------------------------------------------------------------------------------------

    private static readonly System.Reflection.MethodInfo s_component = BwePatches.Method(typeof(VehiclesConnectivityManager), "tryResolveNodeRoot");

    /// <summary>False if the game knows that there is no way between the two tiles.</summary>
    internal bool Connected(Vehicle vehicle, Tile2i from, Tile2i to) {
        if (m_connectivity is not VehiclesConnectivityManager manager || vehicle.PathabilityProvider is not ClearancePathabilityProvider provider) return true;
        VehiclePathFindingParams p = vehicle.PathFindingParams;
        int kind = provider.GetPathabilityClassIndex(p.PathabilityQueryMask);
        return component(manager, p.ConvertToCornerTileSpace(from), kind) is not int a
            || component(manager, p.ConvertToCornerTileSpace(to), kind) is not int b || a == b;
    }

    private static int? component(VehiclesConnectivityManager manager, Tile2i tile, int kind) {
        object[] args = { tile, kind, 0 };
        return Convert.ToInt32(s_component.Invoke(manager, args)) == 0 ? (int)args[2] : null;       // 0: Valid
    }

    internal bool IsUnreachable(Truck truck, IEntity target) => Context.UnreachablesManager.GetUnreachableEntitiesFor(truck).Contains(target);

    /// <summary>The excavator whose line the truck is in or on the way to, or null.</summary>
    internal BweMachine MachineOfTruck(Truck truck) {
        if (truck == null) return null;
        foreach (BweMachine machine in m_machines)
            if (machine?.Excavator.TruckQueue is BweTruckQueue queue && queue.PlaceFor(truck) >= 0) return machine;
        return null;
    }

    internal Truck LongestTruck() {
        Truck longest = null;
        foreach (Vehicle vehicle in AllVehicles)
            if (vehicle is Truck truck && (longest == null || truck.Prototype.EntitySize.X > longest.Prototype.EntitySize.X)) longest = truck;
        return longest;
    }

    protected override void OnDestroy() {
        BweMachine[] machines = (BweMachine[])m_machines.Clone();
        Array.Clear(m_machines, 0, m_machines.Length);
        Pad.Destroy();
        Returns.Destroy();
        base.OnDestroy();                                   // unassigns all vehicles
        foreach (BweMachine machine in machines) {
            if (machine == null || machine.Excavator.IsDestroyed) continue;
            machine.Excavator.CancelAllJobsAndResetState();
            machine.Excavator.Destroy();
        }
        foreach (BweSubstation substation in m_substations) substation?.Leave();
    }

    // ---- save ----------------------------------------------------------------------------------------------------------

    private static readonly Action<object, BlobWriter> s_serialize = (o, w) => ((BweStation)o).SerializeData(w);
    private static readonly Action<object, BlobReader> s_deserialize = (o, r) => ((BweStation)o).DeserializeData(r);

    public static void Serialize(BweStation value, BlobWriter writer) {
        if (writer.TryStartClassSerialization(value)) writer.EnqueueDataSerialization(value, s_serialize);
    }

    protected override void SerializeData(BlobWriter writer) {
        base.SerializeData(writer);
        writer.WriteInt(6);     // format; 2: the line of the trucks, 3: slots and the assembly pad, 4: the way back to a depot, 5: the cables, 6: the reach, the demolition
        writer.WriteGeneric(Prototype);
        writer.WriteGeneric(m_electricity);
        writer.WriteGeneric(Maintenance);
        writer.WriteBool(m_feedsFirst);
        writer.WriteInt(m_machines.Length);
        for (int i = 0; i < m_machines.Length; i++) {
            Option<Excavator>.Serialize(Option.Create(m_machines[i]?.Excavator), writer);
            if (m_machines[i] != null) {
                BweLane.Write(m_machines[i].Lane, writer);
                m_machines[i].Cable.Write(writer);
            }
            writer.WriteBool(m_substations[i] != null);
            if (m_substations[i] != null) BweSubstation.Serialize(m_substations[i], writer);
            writer.WriteBool(m_vacant[i]);
        }
        Pad.Write(writer);
        Returns.Write(writer);
        writer.WriteInt(m_knownReach);
        writer.WriteBool(IsBeingRemoved);
    }

    public new static BweStation Deserialize(BlobReader reader) {
        if (reader.TryStartClassDeserialization(out BweStation obj)) reader.EnqueueDataDeserialization(obj, s_deserialize);
        return obj;
    }

    protected override void DeserializeData(BlobReader reader) {
        base.DeserializeData(reader);
        int format = reader.ReadInt();
        reader.SetField(this, nameof(Prototype), reader.ReadGenericAs<BweStationProto>());
        reader.SetField(this, nameof(m_electricity), reader.ReadGenericAs<IElectricityConsumer>());
        Maintenance = reader.ReadGenericAs<IEntityMaintenanceProvider>();
        reader.SetField(this, nameof(m_machines), new BweMachine[BweStationProto.Slots]);
        reader.SetField(this, nameof(m_substations), new BweSubstation[BweStationProto.Slots]);
        reader.SetField(this, nameof(m_vacant), new bool[BweStationProto.Slots]);
        Pad = new BwePad(this, null);
        Returns = new BweReturns(this, null);
        Crews = new BweCrews(this);
        if (format < 3) {
            Excavator first = Option<Excavator>.Deserialize(reader).ValueOrNull;
            BweLane lane = format >= 2 ? BweLane.Read(reader) : null;
            if (first != null) m_machines[0] = new BweMachine(this, 0, first, lane);
            m_feedsFirst = first != null;
        } else {
            m_feedsFirst = reader.ReadBool();
            int slots = reader.ReadInt();
            for (int i = 0; i < slots; i++) {
                Excavator excavator = Option<Excavator>.Deserialize(reader).ValueOrNull;
                if (excavator != null) {
                    m_machines[i] = new BweMachine(this, i, excavator, BweLane.Read(reader));
                    if (format >= 5) m_machines[i].Cable.Read(reader);
                }
                if (reader.ReadBool()) m_substations[i] = BweSubstation.Deserialize(reader);
                if (format >= 4) m_vacant[i] = reader.ReadBool();
            }
            Pad.Read(reader, format);
            if (format >= 4) Returns.Read(reader);
            if (format >= 6) {
                m_knownReach = reader.ReadInt();
                IsBeingRemoved = reader.ReadBool();
            }
        }
        reader.RegisterResolvedMember(Pad, BwePad.RegistryField, typeof(IVehicleBuffersRegistry), isField: true);
        reader.RegisterResolvedMember(Returns, BweReturns.RegistryField, typeof(IVehicleBuffersRegistry), isField: true);
        reader.RegisterResolvedMember(this, nameof(m_creator), typeof(EntitiesCreator), isField: true);
        reader.RegisterResolvedMember(this, nameof(m_jobIds), typeof(VehicleJobId.Factory), isField: true);
        reader.RegisterResolvedMember(this, nameof(m_connectivity), typeof(IVehiclesConnectivityManager), isField: true);
        reader.RegisterResolvedMember(this, nameof(m_ways), typeof(IVehiclePathFindingManager), isField: true);
        reader.RegisterResolvedMember(this, nameof(m_goals), typeof(VehicleGoalsFactory), isField: true);
        reader.RegisterResolvedMember(this, nameof(m_cleaning), typeof(CleanExcavatorJob.Factory), isField: true);
        reader.RegisterResolvedMember(this, nameof(m_construction), typeof(IConstructionManager), isField: true);
        BweOtherMods.Register(this);
    }
}
