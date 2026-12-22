using System;
using System.Reflection;
using HarmonyLib;
using Mafi;
using Mafi.Base;
using Mafi.Collections;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.VehicleDepots;
using Mafi.Core.Economy;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Static.Commands;
using Mafi.Core.Entities.Static.Layout;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.PathFinding.Goals;
using Mafi.Core.Products;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Core.Vehicles.Trucks.JobProviders;
using Mafi.Localization;
using Mafi.Unity;
using Mafi.Unity.Entities.Static;
using UnityEngine;

namespace BucketWheelExcavator;

/// <summary>What the vanilla classes must do differently for a station and its excavator. Everything else is left alone.</summary>
internal static class BwePatches {
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly FieldInfo s_providerTower = Field(typeof(MineTowerTruckJobProvider), "m_mineTower");

    private static readonly MethodInfo s_nextInDepot = Method(typeof(VehicleDepotBase), "onTipOfQueueChange");

    private static readonly FieldInfo s_entitiesToCut = Field(typeof(CutEntitiesForPasteCmd), "EntitiesToCut");

    internal static void Apply(Harmony harmony) {
        // The game makes the mod anew for every game it starts or loads, and the patches of the last time are still there.
        harmony.UnpatchAll(harmony.Id);
        // an excavator can be taken off the work, but only its own station takes it back; it works within the reach of the cable
        Prefix(harmony, typeof(MineTower), nameof(MineTower.AssignVehicle), nameof(TakeOwnExcavator));
        Postfix(harmony, typeof(MineTower), nameof(MineTower.CanVehicleBeAssigned), nameof(OnlyOwnExcavators));
        Postfix(harmony, typeof(MineTower), nameof(MineTower.UnassignVehicle), nameof(TakeApartUnassigned));
        Postfix(harmony, typeof(MineTower), "isWithinArea", nameof(WithinReach));
        // the excavator is scrapped and recovered in its station instead of a vehicle depot
        Prefix(harmony, typeof(VehiclesManager), nameof(VehiclesManager.CanScrapVehicle), nameof(CanScrapInStation));
        Prefix(harmony, typeof(VehiclesManager), nameof(VehiclesManager.TryEnqueueScrapJob), nameof(ScrapInStation));
        Prefix(harmony, typeof(Vehicle), nameof(Vehicle.TryRequestRecovery), nameof(RecoverToStation));
        Prefix(harmony, typeof(VehiclesManager), nameof(VehiclesManager.CanRecoverVehicle), nameof(CanRecoverToStation));
        Prefix(harmony, typeof(Excavator), "SimUpdateInternal", nameof(OnlyWithPower));
        Prefix(harmony, typeof(Excavator), "handleWaitingForTruck", nameof(LoadByBelt));
        Postfix(harmony, typeof(Excavator), "SkipNoMovementMonitoring", nameof(DiggingIsWork));
        // a vehicle depot makes the parts of the excavator instead of the machine itself
        Prefix(harmony, typeof(VehicleDepotBase), "tryBuildAndSpawnVehicle", nameof(MakeParts));
        Postfix(harmony, typeof(VehicleDepotBaseProto), nameof(VehicleDepotBaseProto.CanAcceptForUpgrade), nameof(NoReplacement));
        // only one kind of trucks carries the parts, covered with a tarpaulin
        Postfix(harmony, typeof(RegisteredInputBuffer), nameof(RegisteredInputBuffer.IsTruckAllowed), nameof(OnlyTrucksT2));
        Postfix(harmony, typeof(RegisteredOutputBuffer), nameof(RegisteredOutputBuffer.IsTruckAllowed), nameof(OnlyTrucksT2));
        BweTarp.Apply(harmony);
        BweBuffer.Apply(harmony);
        BweStrip.Apply(harmony);
        BweOtherMods.Apply(harmony);
        BweUi.Apply(harmony);
        BweReachVisual.Apply(harmony);
        Prefix(harmony, typeof(MineTowerTruckJobProvider), "tryGetQueuedAtExcavatorJob", nameof(QueueAtOwn));
        Prefix(harmony, typeof(MineTowerTruckJobProvider), "balanceTruckExcavatorQueues", nameof(ShareTrucks));
        harmony.Patch(AccessTools.Method(typeof(EntitiesCommandsProcessor), "Invoke", new[] { typeof(CutEntitiesForPasteCmd) }),
            prefix: new HarmonyMethod(typeof(BwePatches), nameof(NoCut)));
        Prefix(harmony, Type.GetType("Mafi.Unity.Vehicles.ExcavatorMb, Mafi.Unity", throwOnError: true), "Initialize", nameof(DressModel));
        Postfix(harmony, typeof(LayoutEntityModelFactory), nameof(LayoutEntityModelFactory.Create), nameof(DressStation));
        // trucks stand in a line at fixed places
        harmony.Patch(Method(typeof(DynamicEntityVehicleGoal), "GetGoalTilesInternal"), prefix: new HarmonyMethod(typeof(BweLane), nameof(BweLane.GoToPlace)));
        harmony.Patch(Method(typeof(DynamicEntityVehicleGoal), "ShouldCheckGoalHeights"), prefix: new HarmonyMethod(typeof(BweLane), nameof(BweLane.AnyHeight)));
        harmony.Patch(Method(typeof(DynamicEntityVehicleGoal), "IsGoalValid"), prefix: new HarmonyMethod(typeof(BweLane), nameof(BweLane.StayAtPlace)));
    }

    /// <summary>The game offers the nearest free excavator, which may belong to another station: take an own one instead.</summary>
    private static bool TakeOwnExcavator(MineTower __instance, ref Vehicle vehicle) {
        if (vehicle is not Excavator) return true;
        if (__instance is not BweStation station) return vehicle.Prototype.Id != BweIds.Excavator;
        if (station.MachineOf(vehicle) is not BweMachine { IsUnassigned: true }) vehicle = station.UnassignedExcavator;
        return vehicle != null;
    }

    private static void OnlyOwnExcavators(MineTower __instance, DynamicEntityProto vehicleProto, ref bool __result) {
        if (vehicleProto is TruckProto truck && __instance is BweStation { Prototype: BweStationProto proto } && !proto.Excavator.IsTruckSupported(truck)) __result = false;
        if (vehicleProto is not ExcavatorProto) return;
        if (__instance is BweStation station) __result = vehicleProto.Id == BweIds.Excavator && station.UnassignedExcavator != null;
        else if (vehicleProto.Id == BweIds.Excavator) __result = false;
    }

    /// <summary>
    /// The minus button in the window of the station. The scrap button comes here too, but cancels these jobs right after that.
    /// </summary>
    private static void TakeApartUnassigned(MineTower __instance, Vehicle vehicle) {
        if (__instance is BweStation station && vehicle is Excavator { AssignedTo: { IsNone: true } }) station.MachineOf(vehicle)?.SendBack();
    }

    /// <summary>A truck that has parts on board already may bring them anywhere.</summary>
    private static void OnlyTrucksT2(RegisteredBufferBase __instance, Truck truck, ref bool __result) {
        if (!__result) return;
        ProductProto product = __instance is RegisteredInputBuffer input ? input.Product : ((RegisteredOutputBuffer)__instance).Product;
        if (product.Id == BweIds.Parts && truck.Prototype.VehicleGroup.Id != Ids.VehicleGroups.TrucksT2) __result = truck.Cargo.Product == product && truck.IsNotEmpty;
    }

    private static void WithinReach(MineTower __instance, IDesignation designation, ref bool __result) {
        // asked already by the MineTower constructor, when only the base field Prototype is set
        if (__result && __instance.Prototype is BweStationProto proto)
            __result = designation.CenterTileCoord.DistanceSqrTo(__instance.Position2f.Tile2i) <= proto.Reach.Squared;
    }

    private static bool CanScrapInStation(Vehicle vehicle, ref bool __result) {
        if (vehicle.Prototype.Id != BweIds.Excavator) return true;
        __result = BweMachine.Of(vehicle) is BweMachine machine && machine.CanScrap;
        return false;
    }

    private static bool ScrapInStation(Vehicle vehicle, ref bool __result) {
        if (vehicle.Prototype.Id != BweIds.Excavator) return true;
        BweMachine machine = BweMachine.Of(vehicle);
        __result = machine is { CanScrap: true };
        if (__result) machine.SendToScrap();
        return false;
    }

    private static bool RecoverToStation(Vehicle __instance, ref bool __result) {
        if (__instance.Prototype.Id != BweIds.Excavator) return true;
        __result = BweMachine.Of(__instance) is BweMachine machine && machine.TryRecover();
        return false;
    }

    /// <summary>For the button in the window of the excavator: no vehicle depot is needed.</summary>
    private static bool CanRecoverToStation(Vehicle vehicle, ref LocStrFormatted errorReason, ref bool __result) {
        if (vehicle.Prototype.Id != BweIds.Excavator) return true;
        errorReason = Tr.NoVehicleDepotAvailable;
        __result = BweMachine.Of(vehicle) is BweMachine machine && machine.CanRecover(out errorReason);
        return false;
    }

    /// <summary>
    /// The parts wait in the depot for the trucks, the same way as the materials of a scrapped vehicle do.
    /// </summary>
    private static bool MakeParts(VehicleDepotBase __instance, Queueue<DrivingEntityProto> ___m_buildQueue, Queueue<DrivingEntityProto> ___m_replaceQueue,
        ref bool __result) {
        if (___m_replaceQueue.IsNotEmpty || ___m_buildQueue.IsEmpty || ___m_buildQueue.First.Id != BweIds.Excavator) return true;
        ___m_buildQueue.Dequeue();
        s_nextInDepot.Invoke(__instance, null);
        BweDepots.Store(__instance, new Quantity(BwePad.Parts));
        BweStation.OnPartsMade(__instance.Context);
        Log.Info($"BucketWheelExcavator: depot #{__instance.Id.Value} has made the parts of an excavator");
        __result = true;
        return false;
    }

    /// <summary>No other vehicle can be exchanged for this excavator or the other way round.</summary>
    private static void NoReplacement(DrivingEntityProto currentProto, DrivingEntityProto newProto, ref bool __result) {
        if (currentProto?.Id == BweIds.Excavator || newProto?.Id == BweIds.Excavator) __result = false;
    }

    /// <summary>Without power the machine stands still as it is, trucks wait beside it.</summary>
    private static bool OnlyWithPower(Excavator __instance) => BweMachine.Of(__instance) is not BweMachine { HasPower: false };

    /// <summary>
    /// Under a high face the rock slides down to the wheel, which cuts on without turning. After a minute the game would take
    /// that for a vehicle that hangs, and cancel its job.
    /// </summary>
    private static void DiggingIsWork(Excavator __instance, ref bool __result) {
        if (!__result && BweMachine.Of(__instance) is BweMachine { IsDigging: true }) __result = true;
    }

    /// <summary>Waiting with a full machine: the belt hands over as soon as a truck is there, the wheel stays at the face.</summary>
    private static bool LoadByBelt(Excavator __instance, ref ExcavatorState __result) {
        if (__instance.Prototype.Id != BweIds.Excavator || __instance.Cargo.IsEmpty) return true;
        if (__instance.TruckQueue.TryGetFirstTruckFor(__instance.Cargo.Product).IsNone) return true;    // vanilla calls for one
        BweMachine.LoadFirstTruck(__instance);
        __result = BweBuffer.MayGoOn(__instance) ? ExcavatorState.Idle : ExcavatorState.WaitingForTruck;
        return false;
    }

    /// <summary>Every excavator of a station has its own trucks, see <see cref="BweCrews"/>.</summary>
    private static bool QueueAtOwn(MineTowerTruckJobProvider __instance, Truck truck, Mafi.Core.Vehicles.Jobs.VehicleQueueJobFactory ___m_queueJobFactory,
        ref bool __result) {
        if (s_providerTower.GetValue(__instance) is not BweStation station) return true;
        __result = BweCrews.QueueAtOwn(station, truck, ___m_queueJobFactory);
        return false;
    }

    /// <summary>Vanilla evens out the queues when an excavator starts or waits in vain; here the crews are even already.</summary>
    private static bool ShareTrucks(MineTowerTruckJobProvider __instance) {
        if (s_providerTower.GetValue(__instance) is not BweStation station) return true;
        station.Crews.Changed();
        return false;
    }

    /// <summary>The cut tool would move the station and its substations at once and for free: they are left out of the selection.</summary>
    private static void NoCut(CutEntitiesForPasteCmd cmd, EntitiesManager ___m_entitiesManager) {
        var kept = cmd.EntitiesToCut
            .Filter(id => !___m_entitiesManager.TryGetEntity<BweStation>(id, out _) && !___m_entitiesManager.TryGetEntity<BweSubstation>(id, out _));
        if (kept.Length != cmd.EntitiesToCut.Length) s_entitiesToCut.SetValue(cmd, kept);
    }

    private static void DressModel(MonoBehaviour __instance, Excavator excavator, AssetsDb assetsDb) {
        if (excavator.Prototype.Id == BweIds.Excavator) BweMaterials.Dress(__instance.gameObject, assetsDb);
    }

    /// <summary>Every model of a building is made here, the one under the cursor too.</summary>
    private static void DressStation(ILayoutEntityProto proto, GameObject __result, AssetsDb ___m_assetsDb) {
        if ((proto.Id == BweIds.Station || proto.Id == BweIds.Substation) && __result != null) BweMaterials.Dress(__result, ___m_assetsDb);
    }

    private static FieldInfo Field(Type type, string name) =>
        type.GetField(name, Any) ?? throw new MissingFieldException(type.FullName, name);

    internal static MethodInfo Method(Type type, string name) {
        MethodInfo found = null;
        foreach (MethodInfo m in type.GetMethods(Any)) {
            if (m.Name != name) continue;
            if (found != null) throw new AmbiguousMatchException(type.FullName + "." + name);
            found = m;
        }
        return found ?? throw new MissingMethodException(type.FullName, name);
    }

    private static void Prefix(Harmony h, Type type, string name, string patch) =>
        h.Patch(Method(type, name), prefix: new HarmonyMethod(typeof(BwePatches), patch));

    private static void Postfix(Harmony h, Type type, string name, string patch) =>
        h.Patch(Method(type, name), postfix: new HarmonyMethod(typeof(BwePatches), patch));
}
