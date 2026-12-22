using System.Linq;
using Mafi;
using Mafi.Base;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.ResearchLab;
using Mafi.Core.Buildings.Settlements;
using Mafi.Core.Buildings.VehicleDepots;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Entities.Static;
using Mafi.Core.Entities.Static.Layout;
using Mafi.Core.Maintenance;
using Mafi.Core.Mods;
using Mafi.Core.Products;
using Mafi.Core.PropertiesDb;
using Mafi.Core.Prototypes;
using Mafi.Core.Research;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Localization;

namespace BucketWheelExcavator;

/// <summary>The excavator has its own model, the station too. Numbers are a first draft.</summary>
internal sealed class BweData : IModData {
    /// <summary>Against the Mega excavator (T3).</summary>
    internal const double Scale = 1.2;
    private const double Speed = 0.7;
    /// <summary>Reach of the cable. Every level of the research adds 50 tiles.</summary>
    private const int ReachTiles = 250, ReachPerLevel = 50, ReachLevels = 5;
    private const int PowerKw = 2000, AssemblyKw = 640;
    private const string Icons = "Assets/BucketWheelExcavator/Icons/";

    public void RegisterData(ProtoRegistrator registrator) {
        ProtosDb db = registrator.PrototypesDb;
        ExcavatorProto t3 = db.GetOrThrow<ExcavatorProto>(Ids.Vehicles.ExcavatorT3);
        MineTowerProto tower = db.GetOrThrow<MineTowerProto>(Ids.Buildings.MineTower);

        // Loading goes on while digging, so a cut has no swing to the truck: about 43 ticks against about 130 of T3.
        // Two thirds of its bucket in that time are twice its output. The bites are small and even, see BweBuffer.
        ImmutableArray<ExcavatorProto.MineTimings> mine = t3.MineAnimations.Map(m => new ExcavatorProto.MineTimings(
            m.SelectorPredicate, m.PrepareToMineAnimationName, m.PrepareToMineDuration, m.MineAnimationName, m.MineDuration,
            BweBuffer.BitesPerCut, 5.Ticks()));
        ImmutableArray<ExcavatorProto.DumpTimings> dump = t3.DumpAnimations.Map(d => new ExcavatorProto.DumpTimings(
            d.SelectorPredicate, d.PrepareToDumpAnimationName, d.PrepareToDumpDuration, d.DumpAnimationName, d.DumpDuration,
            d.DumpDelay));
        DrivingData drive = t3.DrivingData;
        ExcavatorProto.Gfx g = t3.Graphics;
        // sizes of the tracks come from model/blender/build_bwe.py; the states of the animator are empty, see BweAnimation
        var contact = new RelTile2f(2.6.ToFix32(), 2.1.ToFix32());
        var graphics = new ExcavatorProto.Gfx("Assets/BucketWheelExcavator/BucketWheelExcavator.prefab", contact, contact, g.DustParticles,
            Option<VehicleExhaustParticlesSpec>.None, null, null, "rotate_base", "TrackLeft", "TrackRight",
            8.52.Meters(), 3.47.Meters(), "Idle", "rotate_base/PileParent", "Pile",
            customIconPath: Icons + "Excavator.png");

        // the same upkeep as the hydrogen Mega excavator
        MaintenanceCosts t3H = db.GetOrThrow<ExcavatorProto>(Ids.Vehicles.ExcavatorT3H).Costs.Maintenance;
        EntityCostsTpl excavatorCosts = Costs.Build.Product(270, Ids.Products.VehicleParts3).Product(140, Ids.Products.Steel)
            .Product(60, Ids.Products.Electronics2).Maintenance(t3H.MaintenancePerMonth.Value, t3H.Product.Id);
        ExcavatorProto excavator = db.Add(new ExcavatorProto(
            BweIds.Excavator,
            BweStrings.Excavator,
            t3.EntitySize * Scale.ToFix32(),
            excavatorCosts.MapToEntityCosts(registrator),
            new DrivingData(drive.MaxForwardsSpeed * Speed.ToFix32(), drive.MaxBackwardsSpeed * Speed.ToFix32(),
                drive.SteeringSpeedMult, drive.Acceleration, drive.Braking, drive.MaxSteeringAngle, drive.MaxSteeringSpeed,
                drive.BrakingConservativness, drive.SteeringAxleOffset, drive.NonSteeringAxleOffset),
            t3.RotatingCabinDriverProto,
            new Quantity(BweBuffer.Capacity),
            5.Tiles(),                          // the wheel hangs 9 tiles ahead of the middle of the machine
            12.Tiles(),                         // the far corner of three designations, see BweStrip
            t3.MinedThicknessByDistance.Map(x => x * 0.2.ToFix32()),
            mine,
            dump,
            Option<FuelTankProto>.None,         // powered by the station
            t3.PathFindingParams,
            t3.DisruptionByDistance,
            t3.BuildExtraDuration,
            truck => t3.IsTruckSupported(truck) && truck.VehicleGroup.Id == Ids.VehicleGroups.TrucksT3,
            graphics,
            vehicleQuotaCost: 0));

        db.GetOrThrow<VehicleDepotProto>(Ids.Buildings.VehiclesDepotT3).AddBuildableEntity(excavator);

        // TODO: a model of its own; now it looks like vehicle parts
        CountableProductProto.Gfx pg = db.GetOrThrow<CountableProductProto>(Ids.Products.VehicleParts3).Graphics;
        CountableProductProto parts = db.Add(new CountableProductProto(BweIds.Parts,
            new Proto.Str(BweStrings.PartsName),
            new CountableProductProto.Gfx(Icons + "Parts.png", pg.MeshFamily.Value, pg.Textures, pg.CustomLodMeshes, pg.PackingModeOverride, pg.Size,
                pg.StorageRackYawDegrees),
            maxQuantityPerTransportedProduct: Quantity.One, doNotTrackSourceProducts: true));

        EntityCostsTpl costsTpl = Costs.Build.CP4(120).Workers(6).MaintenanceT2(2);
        LayoutEntityProto.Gfx tg = tower.Graphics;
        db.Add(new BweStationProto(
            BweIds.Station,
            BweStrings.Station,
            BweStationProto.CreateLayout(registrator.LayoutParser),
            costsTpl.MapToEntityCosts(registrator),
            new MineTowerProto.MineArea(BweStationProto.AreaOrigin, tower.Area.InitialSize, (2 * (ReachTiles + ReachLevels * ReachPerLevel)).Tiles()),
            excavator,
            ReachTiles.Tiles(),
            PowerKw.Kw(),
            AssemblyKw.Kw(),
            parts,
            new LayoutEntityProto.Gfx("Assets/BucketWheelExcavator/BweStation.prefab", default, Icons + "Station.png", tg.Color, tg.HideBlockedPortsIcon,
                tg.VisualizedLayers, tg.Categories)));

        EntityCostsTpl substationCosts = Costs.Build.Product(60, Ids.Products.Steel).Product(40, Ids.Products.Copper)
            .Product(120, Ids.Products.Electronics).Product(20, Ids.Products.Electronics2).Product(20, Ids.Products.ConcreteSlab);
        LayoutEntityProto.Gfx sg = db.All<SettlementTransformerProto>().First().Graphics;
        db.Add(new BweSubstationProto(
            BweIds.Substation,
            BweStrings.Substation,
            BweSubstationProto.CreateLayout(registrator.LayoutParser),
            substationCosts.MapToEntityCosts(registrator),
            PowerKw.Kw(),
            new LayoutEntityProto.Gfx("Assets/BucketWheelExcavator/BweSubstation.prefab", default, Icons + "Substation.png", tg.Color,
                false, null, tg.Categories)));

        ResearchNodeProto t3Research = db.All<ResearchNodeProto>().First(n =>
            Mafi.Core.UnlockingTree.ProtoUnlock.GetUnlockedProtos(n.Units.AsEnumerable()).Contains(t3));
        ResearchNodeProto research = registrator.ResearchNodeProtoBuilder
            .Start(BweIds.Research, 3 * t3Research.ResearchDuration.Months.ToIntRounded())
            .UseNameFrom(BweIds.Excavator)
            .AddLayoutEntityToUnlock(BweIds.Station)
            .AddLayoutEntityToUnlock(BweIds.Substation)
            .AddVehicleToUnlock(BweIds.Excavator)
            .AddProductToUnlock(BweIds.Parts, hideInUi: true)
            .AddParents(t3Research)
            .BuildAndAdd();
        // above the docks: free places, and the lines cross no other node. The game wants no negative ones in the constructor.
        research.GridPosition = t3Research.GridPosition + new Vector2i(4, -10);

        db.Add(new PercentPropertyProto(BweIds.CableReach, Percent.Hundred));
        // costs what the endless research of the maintenance output costs, level by level; that one is done in the next lab, which
        // makes twice as much science in the same time
        ResearchNodeProto model = db.GetOrThrow<ResearchNodeProto>(Ids.Research.MaintenanceProductionInc);
        Fix32 science(StaticEntityProto.ID lab) => db.GetOrThrow<ResearchLabProto>(lab).SciencePerMinute;
        db.Add(new ResearchNodeProto(
            BweIds.CablesResearch,
            BweStrings.Cables,
            ImmutableArray.Create(research),
            ImmutableArray<Mafi.Core.UnlockingTree.IUnlockNodeUnit>.Empty,
            ImmutableArray<IResearchNodeUnlockingCondition>.Empty,
            ReachLevels,
            ImmutableArray.Create(Make.Kvp(BweIds.CableReach, Percent.FromRatio(ReachPerLevel, ReachTiles))),
            model.ResearchDuration * (science(Ids.Buildings.ResearchLab5) / science(Ids.Buildings.ResearchLab4)).ToIntRounded(),
            int.MaxValue,                       // no level needs space points
            Vector2i.Zero,
            false,
            new ResearchNodeProto.Gfx(ImmutableArray.Create(Icons + "Cables.png"), ImmutableArray<IProtoWithIcon>.Empty),
            model.CostFn,
            level => BweStrings.CablesBonus.Format((ReachPerLevel * level).ToString())))
            .GridPosition = research.GridPosition + new Vector2i(4, 0);
    }
}
