using System;
using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.VehicleDepots;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Static;
using Mafi.Core.Input;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>What the player can do with our buttons. Saved as a number, as the game may save commands that wait.</summary>
internal enum BweAction {
    /// <summary>Station, slot: the excavator comes back and is taken apart, its parts go to a depot.</summary>
    TakeApart,
    /// <summary>Station, slot: it stays after all.</summary>
    Keep,
    /// <summary>Station, slot: an excavator is wanted here again.</summary>
    Assemble,
    /// <summary>Station, ID of a depot or 0 for the nearest one.</summary>
    ChooseDepot,
    /// <summary>Depot: its parts become materials.</summary>
    Recycle,
    /// <summary>Station: it is not demolished after all.</summary>
    CancelRemoval,
}

public sealed class BweCommand : InputCommand {
    public readonly EntityId Target;
    internal readonly BweAction Action;
    public readonly int Value;

    internal BweCommand(IEntity target, BweAction action, int value = 0) {
        Target = target.Id;
        Action = action;
        Value = value;
    }

    private static readonly Action<object, BlobWriter> s_serialize = (o, w) => ((BweCommand)o).SerializeData(w);
    private static readonly Action<object, BlobReader> s_deserialize = (o, r) => ((BweCommand)o).DeserializeData(r);

    public static void Serialize(BweCommand value, BlobWriter writer) {
        if (writer.TryStartClassSerialization(value)) writer.EnqueueDataSerialization(value, s_serialize);
    }

    protected override void SerializeData(BlobWriter writer) {
        base.SerializeData(writer);
        EntityId.Serialize(Target, writer);
        writer.WriteInt((int)Action);
        writer.WriteInt(Value);
    }

    public new static BweCommand Deserialize(BlobReader reader) {
        if (reader.TryStartClassDeserialization(out BweCommand obj)) reader.EnqueueDataDeserialization(obj, s_deserialize);
        return obj;
    }

    protected override void DeserializeData(BlobReader reader) {
        base.DeserializeData(reader);
        reader.SetField(this, nameof(Target), EntityId.Deserialize(reader));
        reader.SetField(this, nameof(Action), (BweAction)reader.ReadInt());
        reader.SetField(this, nameof(Value), reader.ReadInt());
    }
}

/// <summary>The game finds it by its attribute.</summary>
[GlobalDependency(RegistrationMode.AsAllInterfaces, false, false)]
internal sealed class BweCommandProcessor : ICommandProcessor<BweCommand>, IAction<BweCommand> {
    private readonly IEntitiesManager m_entities;
    private readonly IConstructionManager m_construction;

    public BweCommandProcessor(IEntitiesManager entities, IConstructionManager construction) {
        m_entities = entities;
        m_construction = construction;
    }

    public void Invoke(BweCommand cmd) {
        bool done;
        if (cmd.Action == BweAction.Recycle) {
            done = m_entities.TryGetEntity(cmd.Target, out VehicleDepotBase depot) && BweDepots.Recycle(depot, m_construction);
        } else if (!m_entities.TryGetEntity(cmd.Target, out BweStation station)) {
            done = false;
        } else if (cmd.Action == BweAction.ChooseDepot) {
            VehicleDepotBase chosen = null;
            done = cmd.Value == 0 || m_entities.TryGetEntity(new EntityId(cmd.Value), out chosen) && BweDepots.CanMake(chosen);
            if (done) station.Returns.Chosen = chosen;
        } else {
            done = station.Do(cmd.Action, cmd.Value);
        }
        if (done) cmd.SetResultSuccess();
        else cmd.SetResultError($"Bucket wheel excavator: '{cmd.Action}' is not possible now.");
    }
}
