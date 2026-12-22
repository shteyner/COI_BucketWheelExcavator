using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.VehicleDepots;
using Mafi.Core.Entities.Static;
using Mafi.Core.Products;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>
/// The way of the parts from a station back to a vehicle depot: to the one the player has chosen, or to the nearest one. The
/// station opens an inbox at that depot, the ordinary logistics does the rest.
/// </summary>
internal sealed class BweReturns {
    internal const string RegistryField = nameof(m_registry);
    private const int LookTicks = 50;

    private readonly BweStation m_station;
    private readonly IVehicleBuffersRegistry m_registry;
    private VehicleDepotBase m_chosen;
    private VehicleDepotBase m_target;          // where the inbox is; null: closed
    private ProductBuffer m_inbox;
    private int m_ticks;                        // not saved

    /// <summary>Trucks may take parts away: they will find where to bring them.</summary>
    internal bool IsOpen => m_target != null;

    internal BweReturns(BweStation station, IVehicleBuffersRegistry registry) {
        m_station = station;
        m_registry = registry;
    }

    /// <summary>The choice of the player, or null for the nearest one.</summary>
    internal VehicleDepotBase Chosen {
        get => m_chosen != null && !m_chosen.IsDestroyed ? m_chosen : null;
        set {
            m_chosen = value;
            m_ticks = 0;
        }
    }

    /// <summary>Where the parts would go now, or null if there is no depot for them.</summary>
    internal VehicleDepotBase Depot => Chosen ?? BweDepots.Nearest(m_station);

    internal void SimUpdate() {
        if (m_target != null && m_target.IsDestroyed) close();
        if (m_target != null && m_inbox.IsNotEmpty) {
            Quantity parts = m_inbox.Quantity;
            m_inbox.RemoveAndDestroyAsMuchAs(m_station.Context.ProductsManager, parts, DestroyReason.Construction);
            BweDepots.Store(m_target, parts);
        }
        if (--m_ticks > 0) return;
        m_ticks = LookTicks;
        foreach (VehicleDepotBase any in BweDepots.All(m_station.Context)) BweDepots.SetPriority(any);      // parts from an older save
        VehicleDepotBase depot = Depot;
        bool needed = depot != null && (m_station.Pad.IsReturning || areTrucksLoaded(orphans: m_target == null));
        if (m_target != null && (!needed || depot != m_target)) close();
        if (needed && m_target == null && !isOtherOpen(depot)) open(depot);
    }

    /// <summary>A truck carries parts. <paramref name="orphans"/>: only one that has lost its job, as its substation or its depot is gone.</summary>
    private bool areTrucksLoaded(bool orphans) {
        foreach (Truck truck in m_station.Context.EntitiesManager.GetAllEntitiesOfType<Truck>())
            if (truck.IsNotEmpty && truck.Cargo.Product.Id == BweIds.Parts && (!orphans || !truck.HasJobs)) return true;
        return false;
    }

    /// <summary>Two inboxes at different depots at once would mix up the parts of two stations: one after the other.</summary>
    private bool isOtherOpen(VehicleDepotBase depot) {
        foreach (BweStation station in m_station.Context.EntitiesManager.GetAllEntitiesOfType<BweStation>())
            if (station != m_station && station.Returns.m_target is VehicleDepotBase other && other != depot) return true;
        return false;
    }

    private void open(VehicleDepotBase depot) {
        m_target = depot;
        m_inbox ??= new ProductBuffer(new Quantity(BwePad.Parts * 4), m_station.Prototype.Parts);
        m_registry.TryRegisterInputBuffer(depot, m_inbox,
            new StaticPriorityProvider(new BufferStrategy(BweDepots.StockPriority, Quantity.One)), alwaysEnabled: true);
        Log.Info($"BucketWheelExcavator: parts from station #{m_station.Id.Value} go to depot #{depot.Id.Value}");
    }

    private void close() {
        m_registry.TryUnregisterInputBuffer(m_inbox);
        m_target = null;
    }

    internal void Destroy() {
        if (m_target != null) close();
        m_inbox?.ClearAndStoreProduct(m_station.Context.AssetTransactionManager);
    }

    internal void Write(BlobWriter writer) {
        writer.WriteBool(Chosen != null);
        if (Chosen != null) writer.WriteGeneric(m_chosen);
        bool open = m_target != null && !m_target.IsDestroyed;
        writer.WriteBool(open);
        if (open) writer.WriteGeneric(m_target);
        writer.WriteBool(m_inbox != null);
        if (m_inbox != null) ProductBuffer.Serialize(m_inbox, writer);
    }

    internal void Read(BlobReader reader) {
        if (reader.ReadBool()) m_chosen = reader.ReadGenericAs<VehicleDepotBase>();
        if (reader.ReadBool()) m_target = reader.ReadGenericAs<VehicleDepotBase>();
        if (reader.ReadBool()) m_inbox = ProductBuffer.Deserialize(reader);
    }
}
