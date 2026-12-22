using System;
using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Entities.Static.Layout;
using Mafi.Core.Products;
using Mafi.Core.PropertiesDb;
using Mafi.Core.Prototypes;
using Mafi.Core.Vehicles.Excavators;

namespace BucketWheelExcavator;

/// <summary>The home of the bucket wheel excavators: a mine tower of its own with an assembly pad and slots for substations.</summary>
public sealed class BweStationProto : MineTowerProto {
    /// <summary>
    /// Trucks that may be at the excavator or on the way to it. Three places of the line are always there; a larger crew gets
    /// more behind them where the ground is free.
    /// </summary>
    internal const int TrucksInLine = 3, MaxTrucksInLine = 6;

    /// <summary>Places for substations on the right side of the garage. Every substation feeds one excavator.</summary>
    internal const int Slots = 4;
    private const int SlotSize = 5;

    /// <summary>Where a substation stands in a slot: SLOTS in model/blender/build_station.py.</summary>
    internal static TileTransform SlotTransform(BweStation station, LayoutEntityProto substation, int slot) {
        TileTransform t = station.Transform;
        Tile3i corner = station.Prototype.Layout.Transform(new RelTile2i(1 + SlotSize * slot, 21), t).ExtendZ(t.Position.Z);
        return new TileTransform(corner - substation.Layout.TransformRelative(RelTile2i.Zero, new TileTransform(Tile3i.Zero, t.Rotation, t.IsReflected)).ExtendZ(0),
            t.Rotation, t.IsReflected);
    }

    /// <summary>Tiles from the middle of the building: the machine in the garage, and where it stops outside, the loading boom clear of the door.</summary>
    internal static readonly RelTile2f InGarage = new RelTile2f(-1, 5.5.ToFix32()), Outside = new RelTile2f(22, 5.5.ToFix32());
    /// <summary>A little farther out: there is room for the wheel while the machine turns its tail to the door.</summary>
    internal static readonly RelTile2f TurningPlace = new RelTile2f(26, 5.5.ToFix32());

    public readonly ExcavatorProto Excavator;
    /// <summary>How far from the station the excavator may dig: the length of its cable. Research makes it longer.</summary>
    public RelTile1i Reach { get; private set; }
    /// <summary>The reach before any research.</summary>
    public readonly RelTile1i BaseReach;
    /// <summary>What one excavator takes from its substation.</summary>
    public readonly Electricity Power;
    /// <summary>What the crane takes while it puts an excavator together.</summary>
    public readonly Electricity AssemblyPower;
    /// <summary>One of the parts an excavator is put together from.</summary>
    public readonly ProductProto Parts;

    public override Type EntityType => typeof(BweStation);

    public BweStationProto(ID id, Str strings, EntityLayout layout, EntityCosts costs, MineArea area,
        ExcavatorProto excavator, RelTile1i reach, Electricity power, Electricity assemblyPower, ProductProto parts, Gfx graphics)
        : base(id, strings, layout, costs, area, graphics) {
        Excavator = excavator;
        Reach = BaseReach = reach;
        Power = power;
        AssemblyPower = assemblyPower;
        Parts = parts;
    }

    protected override void OnInitialize(ProtosDb protosDb) {
        base.OnInitialize(protosDb);
        protosDb.TrackProperty(this, BweIds.CableReach.Value);
    }

    /// <summary>The game calls it after loading and whenever a level of the research is done.</summary>
    public override void OnPropertyUpdated(IProperty property) {
        base.OnPropertyUpdated(property);
        if (property.TryGetValueAs(BweIds.CableReach, out Percent share)) Reach = new RelTile1i(BaseReach.Value.ScaledByRounded(share));
    }

    /// <summary>
    /// 24 x 21 tiles, the door looks to +X: ten rows of garage, eleven of the assembly pad, and in front of the door a strip
    /// that has to stay free, as the vanilla depots have it. The model is model/blender/build_station.py.
    /// </summary>
    internal static EntityLayout CreateLayout(IEntityLayoutParser parser) {
        const int length = 24, garage = 10, pad = 11, strip = 5;
        var rows = new string[garage + pad];
        for (int i = 0; i < rows.Length; i++) {
            bool door = i > 0 && i < garage - 1;
            rows[i] = repeat(i < garage ? "[9]" : "[8]", length) + repeat(door ? "_1_" : "   ", strip);
        }
        return parser.ParseLayoutOrThrow(new EntityLayoutParams(tile => tile.HasVehicleSurface), rows);
    }

    /// <summary>The first tile of the mining area, in the layout: in front of the door.</summary>
    internal static readonly RelTile2i AreaOrigin = new RelTile2i(26, 16);

    private static string repeat(string token, int n) => string.Concat(System.Linq.Enumerable.Repeat(token, n));
}
