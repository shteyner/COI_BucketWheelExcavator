using System;
using Mafi;
using Mafi.Collections;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Static.Layout;
using Mafi.Core.Factory.ElectricPower;
using Mafi.Core.Prototypes;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>A module of the station: the supply of one excavator.</summary>
public sealed class BweSubstationProto : LayoutEntityProto {
    public readonly Electricity Power;

    public override Type EntityType => typeof(BweSubstation);

    public BweSubstationProto(ID id, Str strings, EntityLayout layout, EntityCosts costs, Electricity power, Gfx graphics)
        : base(id, strings, layout, costs, graphics) {
        Power = power;
    }

    /// <summary>5 x 5 tiles, the edge at the garage is the lowest row.</summary>
    internal static EntityLayout CreateLayout(IEntityLayoutParser parser) {
        const string row = "[3][3][3][3][3]";
        return parser.ParseLayoutOrThrow(row, row, row, row, row);
    }
}

/// <summary>
/// Stands in a slot of a station. The station takes the power from here for the excavator of the same slot; without a
/// substation that excavator stands still.
/// </summary>
public sealed class BweSubstation : LayoutEntity, IElectricityConsumingEntity {
    private readonly IElectricityConsumer m_electricity;
    private BweStation m_station;

    public new readonly BweSubstationProto Prototype;

    public override bool CanBePaused => true;
    public Electricity PowerRequired => Prototype.Power;
    public Option<IElectricityConsumerReadonly> ElectricityConsumer => ((IElectricityConsumerReadonly)m_electricity).SomeOption();

    /// <summary>Null while it is being built or is paused.</summary>
    internal IElectricityConsumer PowerNow => IsConstructed && IsEnabled ? m_electricity : null;

    /// <summary>The excavator it feeds, or null.</summary>
    internal BweMachine Machine {
        get {
            if (m_station != null)
                for (int i = 0; i < BweStationProto.Slots; i++)
                    if (m_station.SubstationAt(i) == this) return m_station.Machines[i];
            return null;
        }
    }

    internal BweStation Station => m_station;

    /// <summary>For its window.</summary>
    internal BweSlotState State {
        get {
            if (m_station != null)
                for (int i = 0; i < BweStationProto.Slots; i++)
                    if (m_station.SubstationAt(i) == this) return m_station.StateOf(i);
            return BweSlotState.NotReady;
        }
    }

    public BweSubstation(EntityId id, BweSubstationProto proto, TileTransform transform, EntityContext context,
        IElectricityConsumerFactory electricityFactory) : base(id, proto, transform, context) {
        Prototype = proto;
        m_electricity = electricityFactory.CreateConsumer(this);
    }

    /// <summary>Not in the constructor: the game makes the entity first and asks for the slot after that.</summary>
    protected override void OnAddedToWorld(EntityAddReason reason) {
        base.OnAddedToWorld(reason);
        if (m_station != null) return;
        foreach (BweStation station in Context.EntitiesManager.GetAllEntitiesOfType<BweStation>())
            for (int i = 0; i < BweStationProto.Slots; i++) {
                if (BweStationProto.SlotTransform(station, Prototype, i) != Transform) continue;
                m_station = station;
                station.Attach(this, i);
                return;
            }
        Log.Error($"BucketWheelExcavator: substation #{Id.Value} stands in no slot");
    }

    /// <summary>The station is gone.</summary>
    internal void Leave() => m_station = null;

    protected override void OnDestroy() {
        m_station?.Detach(this);
        m_station = null;
        base.OnDestroy();
    }

    // ---- save ----------------------------------------------------------------------------------------------------------

    private static readonly Action<object, BlobWriter> s_serialize = (o, w) => ((BweSubstation)o).SerializeData(w);
    private static readonly Action<object, BlobReader> s_deserialize = (o, r) => ((BweSubstation)o).DeserializeData(r);

    public static void Serialize(BweSubstation value, BlobWriter writer) {
        if (writer.TryStartClassSerialization(value)) writer.EnqueueDataSerialization(value, s_serialize);
    }

    protected override void SerializeData(BlobWriter writer) {
        base.SerializeData(writer);
        writer.WriteInt(1);     // format
        writer.WriteGeneric(Prototype);
        writer.WriteGeneric(m_electricity);
        writer.WriteBool(m_station != null);
        if (m_station != null) BweStation.Serialize(m_station, writer);
    }

    public static BweSubstation Deserialize(BlobReader reader) {
        if (reader.TryStartClassDeserialization(out BweSubstation obj)) reader.EnqueueDataDeserialization(obj, s_deserialize);
        return obj;
    }

    protected override void DeserializeData(BlobReader reader) {
        base.DeserializeData(reader);
        reader.ReadInt();
        reader.SetField(this, nameof(Prototype), reader.ReadGenericAs<BweSubstationProto>());
        reader.SetField(this, nameof(m_electricity), reader.ReadGenericAs<IElectricityConsumer>());
        m_station = reader.ReadBool() ? BweStation.Deserialize(reader) : null;
    }
}

/// <summary>
/// Substations can be placed only in the slots of a station. The game finds this class by its attribute; it has nothing to
/// save, so an old save gets a new one.
/// </summary>
[GlobalDependency(RegistrationMode.AsAllInterfaces, false, false)]
public sealed class BweSlots : LayoutEntitySlotBasedValidatorBase<BweSubstationProto> {
    private readonly IEntitiesManager m_entities;

    public BweSlots(IEntitiesManager entities) => m_entities = entities;

    public override ImmutableArray<LayoutEntitySlot> GetAvailableSlots(BweSubstationProto proto) {
        var slots = new Lyst<LayoutEntitySlot>();
        foreach (BweStation station in m_entities.GetAllEntitiesOfType<BweStation>())
            for (int i = 0; i < BweStationProto.Slots; i++)
                if (station.SubstationAt(i) == null && !station.IsBeingRemoved) slots.Add(new LayoutEntitySlot(BweStationProto.SlotTransform(station, proto, i)));
        return slots.ToImmutableArray();
    }
}
