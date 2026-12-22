using System.Collections.Generic;
using HarmonyLib;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Buildings.VehicleDepots;
using Mafi.Core.Economy;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Static;
using Mafi.Core.Products;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Excavators;

namespace BucketWheelExcavator;

/// <summary>
/// The parts of excavators in the vehicle depots. They lie among the other products of the depot, as the materials of a
/// scrapped vehicle do, until a station asks for them or the player has them recycled.
/// </summary>
internal static class BweDepots {
    /// <summary>The lowest one. The game never pairs two of them, so parts do not travel from one depot to another.</summary>
    internal const int StockPriority = 15;

    private static readonly AccessTools.FieldRef<VehicleDepotBase, Dict<ProductProto, ProductBuffer>> s_buffers =
        AccessTools.FieldRefAccess<VehicleDepotBase, Dict<ProductProto, ProductBuffer>>("m_buffers");
    private static readonly AccessTools.FieldRef<VehicleDepotBase, AutoBufferLogisticsHelper> s_logistics =
        AccessTools.FieldRefAccess<VehicleDepotBase, AutoBufferLogisticsHelper>("m_autoLogisticsHelper");
    private static readonly AccessTools.FieldRef<VehicleDepotBase, IVehicleBuffersRegistry> s_registry =
        AccessTools.FieldRefAccess<VehicleDepotBase, IVehicleBuffersRegistry>("m_vehicleBuffersRegistry");

    /// <summary>All depots that can make the excavator.</summary>
    internal static IEnumerable<VehicleDepotBase> All(EntityContext context) {
        foreach (VehicleDepotBase depot in context.EntitiesManager.GetAllEntitiesOfType<VehicleDepotBase>())
            if (depot.IsConstructed && CanMake(depot)) yield return depot;
    }

    internal static bool CanMake(VehicleDepotBase depot) {
        foreach (var vehicle in depot.Prototype.BuildableEntities)
            if (vehicle.Id == BweIds.Excavator) return true;
        return false;
    }

    internal static VehicleDepotBase Nearest(BweStation station) {
        VehicleDepotBase nearest = null;
        foreach (VehicleDepotBase depot in All(station.Context))
            if (nearest == null || depot.Position2f.DistanceSqrTo(station.Position2f) < nearest.Position2f.DistanceSqrTo(station.Position2f)) nearest = depot;
        return nearest;
    }

    private static ProductBuffer stockOf(VehicleDepotBase depot) {
        foreach (var pair in s_buffers(depot))
            if (pair.Key.Id == BweIds.Parts) return pair.Value;
        return null;
    }

    internal static int PartsIn(VehicleDepotBase depot) => stockOf(depot)?.Quantity.Value ?? 0;

    internal static void Store(VehicleDepotBase depot, Quantity parts) {
        ProductProto product = depot.Context.ProtosDb.GetOrThrow<ProductProto>(BweIds.Parts);
        depot.StoreMaterialsFromVehicleScrap(new AssetValue(product.WithQuantity(parts)));
        SetPriority(depot);
    }

    /// <summary>The game wants a depot emptied into any storage; parts may wait here. Needed once for the parts of an older save.</summary>
    internal static void SetPriority(VehicleDepotBase depot) {
        ProductBuffer stock = stockOf(depot);
        if (stock == null) return;
        IVehicleBuffersRegistry registry = s_registry(depot);
        RegisteredOutputBuffer registered = registry.TryGetOutputBuffer(depot, stock.Product).ValueOrNull;
        if (registered == null || registered.StrategySlow.Priority == StockPriority) return;
        registry.TryUnregisterOutputBuffer(stock);
        registry.TryRegisterOutputBuffer(depot, stock, new StaticPriorityProvider(new BufferStrategy(StockPriority, Quantity.One)), alwaysEnabled: true);
    }

    /// <summary>All parts in the depot become materials, as many as the scrapped machine would have given; trucks fetch them.</summary>
    internal static bool Recycle(VehicleDepotBase depot, IConstructionManager construction) {
        ProductBuffer stock = stockOf(depot);
        if (stock == null || stock.IsEmpty) return false;
        s_logistics(depot).TryRemoveOutputBuffer(stock);
        Quantity parts = stock.Quantity;
        stock.RemoveAndDestroyAsMuchAs(depot.Context.ProductsManager, parts, DestroyReason.Construction);
        stock.ForceNewCapacityTo(Quantity.Zero);
        AssetValue whole = depot.Context.ProtosDb.GetOrThrow<ExcavatorProto>(BweIds.Excavator).Costs.BaseConstructionCost.Apply(construction.DeconstructionRatio);
        string made = "";
        foreach (ProductQuantity product in whole.Products) {
            ProductQuantity share = product.Product.WithQuantity(product.Quantity.Value * parts.Value / BwePad.Parts);
            if (share.IsEmpty) continue;
            depot.StoreMaterialsFromVehicleScrap(new AssetValue(share));
            made += " " + share;
        }
        Log.Info($"BucketWheelExcavator: depot #{depot.Id.Value} has recycled {parts.Value} parts:{made}");
        return true;
    }
}
