using Mafi;
using Mafi.Core;
using Mafi.Core.Entities.Static;
using Mafi.Core.Products;
using Mafi.Core.Vehicles;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>
/// The assembly pad of a station. A vehicle depot makes the parts of an excavator, trucks bring them here one by one, and
/// once all of them are there the crane puts the machine together. The other way round it takes a machine apart, and trucks
/// carry the parts back to a depot, see <see cref="BweReturns"/>. Every part has a place of its own that holds just one, so
/// every trip moves one part, however large the truck is.
/// </summary>
internal sealed class BwePad {
    /// <summary>Parts of one excavator: as many trips. PART_ORDER in model/blender/export_bwe.py.</summary>
    internal const int Parts = 16;
    /// <summary>The chassis, the frames of the tracks and their bands are unloaded where they belong, the crane moves the rest.</summary>
    internal const int First = 5;
    /// <summary>The share of the assembly after the last part: the crane goes back to its place.</summary>
    internal const float Return = 0.04f;
    /// <summary>A month and a half.</summary>
    internal const int AssemblyTicks = 900;
    internal const string RegistryField = nameof(m_registry);

    /// <summary>Saved as a number.</summary>
    private enum Mode { Idle, In, Out }

    private readonly BweStation m_station;
    private readonly IVehicleBuffersRegistry m_registry;
    private readonly ProductBuffer[] m_places = new ProductBuffer[Parts];
    private int m_assembled;        // ticks
    private Mode m_mode;
    private int m_missing;          // not saved: parts an older save does not know, it had fewer of them

    /// <summary>A substation waits for its excavator.</summary>
    internal bool IsWanted => m_mode == Mode.In;
    /// <summary>The parts here go back to a depot.</summary>
    internal bool IsReturning => m_mode == Mode.Out;
    /// <summary>All parts of an excavator are here and the crane has to put them together: that takes electricity.</summary>
    internal bool NeedsCrane => m_mode == Mode.In && m_assembled < AssemblyTicks && Delivered == Parts;
    /// <summary>The crane works.</summary>
    internal bool IsAssembling { get; private set; }    // not saved
    internal float Progress => (float)m_assembled / AssemblyTicks;

    internal BwePad(BweStation station, IVehicleBuffersRegistry registry) {
        m_station = station;
        m_registry = registry;
    }

    internal int Delivered {
        get {
            int n = 0;
            foreach (ProductBuffer place in m_places)
                if (place != null && place.IsNotEmpty) n++;
            return n;
        }
    }

    /// <summary>The part has been delivered; while the crane works, it is on the pad or already on the machine.</summary>
    internal bool IsHere(int part) => m_places[part] is ProductBuffer place && place.IsNotEmpty;

    /// <summary>
    /// True when an excavator is ready and may roll into the garage. <paramref name="wanted"/>: a substation waits for one;
    /// <paramref name="expected"/>: it would, but is not finished or is paused, so the parts stay here;
    /// <paramref name="powered"/>: the crane has electricity for the assembly; <paramref name="leaving"/>: the station is being
    /// demolished, that must not wait for workers.
    /// </summary>
    internal bool SimUpdate(bool ready, bool wanted, bool expected, bool powered, bool leaving) {
        if (m_missing > 0) addMissing();
        setMode(wanted ? Mode.In : !expected && Delivered > 0 ? Mode.Out : Mode.Idle);
        IsAssembling = false;
        switch (m_mode) {
            case Mode.In:
                IsAssembling = ready && powered && NeedsCrane;
                if (IsAssembling) m_assembled++;
                return m_assembled >= AssemblyTicks && !m_station.IsGarageTaken;
            case Mode.Out:
                IsAssembling = (ready || leaving) && m_assembled > 0;
                if (IsAssembling) m_assembled--;
                if (m_station.Returns.IsOpen) offerParts();
                break;
            case Mode.Idle:
                if (Delivered == 0) m_assembled = 0;
                break;
        }
        return false;
    }

    private void offerParts() {
        var priority = new StaticPriorityProvider(new BufferStrategy(3, Quantity.One));
        for (int i = 0; i < Parts; i++)
            if (IsHere(i) && m_assembled <= freeAt(i)) m_registry.TryRegisterOutputBuffer(m_station, m_places[i], priority, alwaysEnabled: true);
    }

    /// <summary>By then the crane has put the part back onto the pad, see BweCraneVisual.</summary>
    private static int freeAt(int part) => part < First ? 0 : (int)(AssemblyTicks * (1f - Return) * (part - First) / (Parts - First));

    private void setMode(Mode mode) {
        if (mode == m_mode) return;
        foreach (ProductBuffer place in m_places) {
            if (place == null) continue;
            if (m_mode == Mode.In) m_registry.TryUnregisterInputBuffer(place);
            if (m_mode == Mode.Out) m_registry.TryUnregisterOutputBuffer(place);
        }
        m_mode = mode;
        if (mode != Mode.In) return;
        makePlaces();
        var priority = new StaticPriorityProvider(new BufferStrategy(4, Quantity.One));
        // always enabled: the storages assigned to the mine have nothing to do with it
        foreach (ProductBuffer place in m_places) m_registry.TryRegisterInputBuffer(m_station, place, priority, alwaysEnabled: true);
    }

    private void makePlaces() {
        for (int i = 0; i < Parts; i++) m_places[i] ??= new ProductBuffer(Quantity.One, m_station.Prototype.Parts);
    }

    private void fill(ProductBuffer place) {
        if (place.IsNotEmpty) return;
        place.StoreAsMuchAs(Quantity.One);
        m_station.Context.ProductsManager.ProductCreated(m_station.Prototype, m_station.Prototype.Parts, Quantity.One, CreateReason.Deconstruction);
    }

    /// <summary>An order from before 0.0.17 had ten parts: the others are a gift, or that machine would never be finished.</summary>
    private void addMissing() {
        Mode mode = m_mode;
        setMode(Mode.Idle);
        bool made = Delivered > 0;
        foreach (var depot in BweDepots.All(m_station.Context)) made |= mode == Mode.In && BweDepots.PartsIn(depot) > 0;
        if (made) {
            makePlaces();
            for (int i = Parts - m_missing; i < Parts; i++) fill(m_places[i]);
        }
        m_missing = 0;
        setMode(mode);
    }

    /// <summary>A whole excavator has rolled in, the crane begins to take it apart. False while the pad is in use.</summary>
    internal bool TryTakeApart() {
        if (m_mode != Mode.Idle || Delivered > 0) return false;
        makePlaces();
        foreach (ProductBuffer place in m_places) fill(place);
        m_assembled = AssemblyTicks;
        return true;
    }

    /// <summary>There is no depot for the parts: they become materials, as if the machine had been scrapped.</summary>
    internal void Recycle(IConstructionManager construction) {
        int parts = Delivered;
        if (m_mode != Mode.Out || m_assembled > 0 || parts == 0) return;
        Clear();
        foreach (ProductQuantity product in m_station.Prototype.Excavator.Costs.BaseConstructionCost.Apply(construction.DeconstructionRatio).Products) {
            ProductQuantity share = product.Product.WithQuantity(product.Quantity.Value * parts / Parts);
            if (share.IsNotEmpty) m_station.Context.AssetTransactionManager.StoreProduct(share, CreateReason.Deconstruction);
        }
    }

    /// <summary>The parts have become an excavator.</summary>
    internal void Clear() {
        foreach (ProductBuffer place in m_places)
            place.RemoveAndDestroyAsMuchAs(m_station.Context.ProductsManager, Quantity.One, DestroyReason.Construction);
        m_assembled = 0;
    }

    internal void Destroy() {
        setMode(Mode.Idle);
        foreach (ProductBuffer place in m_places) place?.ClearAndStoreProduct(m_station.Context.AssetTransactionManager);
    }

    internal void Write(BlobWriter writer) {
        writer.WriteInt(m_assembled);
        writer.WriteInt((int)m_mode);
        writer.WriteInt(Parts);
        foreach (ProductBuffer place in m_places) {
            writer.WriteBool(place != null);
            if (place != null) ProductBuffer.Serialize(place, writer);
        }
    }

    /// <summary><paramref name="format"/>: of the station. Before 4 an assembly took 600 ticks and ten parts.</summary>
    internal void Read(BlobReader reader, int format) {
        m_assembled = reader.ReadInt();
        if (format < 4) {
            m_assembled = m_assembled * AssemblyTicks / 600;
            m_mode = reader.ReadBool() ? Mode.In : Mode.Idle;
        } else {
            m_mode = (Mode)reader.ReadInt();
        }
        int count = reader.ReadInt();
        for (int i = 0; i < count; i++)
            if (reader.ReadBool()) m_places[i] = ProductBuffer.Deserialize(reader);
        m_missing = Parts - count;
    }
}
