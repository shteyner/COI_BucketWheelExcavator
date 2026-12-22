using System;
using System.Runtime.CompilerServices;
using Mafi;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.PathFinding.Goals;
using Mafi.Core.Terrain;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>
/// The line of the trucks: fixed places one behind another. The first is under the head of the loading boom, across the
/// tail of the machine, so that a full truck drives on straight ahead; the others follow in a bend away from the machine.
/// The line stays where it is until the boom no longer reaches its first place.
/// </summary>
internal sealed class BweLane {
    /// <summary>The loading boom in tiles: its axis behind the middle of the machine, and from the axis to the discharge.</summary>
    private static readonly Fix32 s_pivot = 1.02.ToFix32(), s_reach = 7.4.ToFix32();
    /// <summary>How far the first place may be from the arc of the discharge; the bed of a truck is over three tiles wide.</summary>
    private static readonly Fix32 s_reachTolerance = 0.9.ToFix32();
    private static readonly AngleDegrees1f s_slew = 52.Degrees();
    private static readonly int[] s_offsets = { 0, 18, -18, 32, -32 };
    private static readonly int[] s_turns = { 0, 15, -15, 30, -30 };
    /// <summary>Bends of the line: degrees away from the tangent for the way to the next place, for each place.</summary>
    private static readonly int[][] s_straight = { new[] { 0, 0 }, new[] { 15, 25 }, new[] { 15, 40 }, new[] { 40, 75 }, new[] { 75, 90 } };
    private static readonly int[][] s_bends = { new[] { 15, 40 }, new[] { 0, 10 }, new[] { 40, 75 }, new[] { 75, 90 } };

    private static int s_lastVersion;

    internal Tile2f[] Places { get; private set; }
    /// <summary>Tells this line from every other one of this session.</summary>
    internal readonly int Version;
    private readonly int m_side;

    private BweLane(Tile2f[] places, int side) {
        Places = places;
        m_side = side;
        Version = ++s_lastVersion;
    }

    /// <summary>The first places. The ones behind them give way to other machines.</summary>
    internal System.Collections.Generic.IEnumerable<Tile2f> FirstPlaces => System.Linq.Enumerable.Take(Places, BweStationProto.TrucksInLine);

    internal void Shorten(int places) {
        Tile2f[] left = Places;
        Array.Resize(ref left, places);
        Places = left;
    }

    /// <summary>More places behind the last one, as long as there is room: straight on or in a slight bend.</summary>
    private void lengthen(int wanted, Truck truck, Tile2f excavator, Fix32 step, Func<Tile2f, bool> hasWay, Func<Tile2f, bool> isClear) {
        TerrainManager terrain = truck.Terrain;
        var places = new System.Collections.Generic.List<Tile2f>(Places);
        while (places.Count < wanted) {
            Tile2f last = places[places.Count - 1];
            AngleDegrees1f on = (last - places[places.Count - 2]).Vector2f.Angle;
            HeightTilesF before = terrain.GetHeight(last.Tile2i);
            bool found = false;
            foreach (int turn in s_turns) {
                RelTile2f half = new RelTile2f((on + turn.Degrees()).DirectionVector * (step / 2));
                Tile2f next = last + half + half;
                if (!isFree(truck, last + half, before, 2) || !isFree(truck, next, before, 4) || next.DistanceSqrTo(excavator) < Fix64.FromInt(9 * 9)
                    || places.Exists(p => p.DistanceSqrTo(next) < Fix64.FromInt(5 * 5)) || !isClear(next) || !hasWay(next)) continue;
                places.Add(next);
                found = true;
                break;
            }
            if (!found) break;
        }
        Places = places.ToArray();
    }

    private static Tile2f pivotOf(Tile2f excavator, AngleDegrees1f cabin) => excavator - new RelTile2f(cabin.DirectionVector * s_pivot);

    /// <summary>Whether the loading boom reaches the first place as the machine stands now.</summary>
    internal bool Fits(Excavator excavator) => Fits(excavator.Position2f, excavator.CabinDirection);

    internal bool Fits(Tile2f excavator, AngleDegrees1f cabin) {
        Vector2f to = (Places[0] - pivotOf(excavator, cabin)).Vector2f;
        return (to.Length - s_reach).Abs() <= s_reachTolerance
            && to.Angle.IsNear(cabin.Rotated180Deg, s_slew);
    }

    /// <summary>
    /// The best line on ground the truck can drive on, or null if there is none. The end nearer to the station is better:
    /// the trucks come from there. An old line keeps its side if that is about as good. On a strip, with a
    /// <paramref name="way"/>, the line is rather straight along it and the trucks move on in the same direction.
    /// It is made for <paramref name="wanted"/> trucks if there is room behind the first ones.
    /// </summary>
    internal static BweLane TryFind(Excavator excavator, Tile2f position, AngleDegrees1f facing, AngleDegrees1f? way, Truck truck, Tile2f station, BweLane old,
        Func<Tile2f, bool> hasWay, Func<Tile2f, bool> isClear, int wanted = 0, Func<Tile2f, bool> isClearBehind = null) {
        Tile2f pivot = pivotOf(position, facing);
        AngleDegrees1f back = facing.Rotated180Deg;
        TerrainManager terrain = excavator.Terrain;
        int[][] bends = way.HasValue ? s_straight : s_bends;
        Fix32 step = truck.Prototype.EntitySize.X + 1.5.ToFix32();
        BweLane best = null;
        Fix32 bestCost = Fix32.MaxValue;
        bool isOpen = false;
        foreach (int side in new[] { 1, -1 })
            foreach (int offset in s_offsets) {
                AngleDegrees1f outward = back + offset.Degrees();
                Tile2f first = pivot + new RelTile2f(outward.DirectionVector * s_reach);
                if (!isFree(truck, first, terrain.GetHeight(position.Tile2i), 3) || !isClear(first) || !hasWay(first)) continue;
                for (int b = 0; b < bends.Length; b++) {
                    int[] bend = bends[b];
                    var places = new Tile2f[BweStationProto.TrucksInLine];
                    places[0] = first;
                    Fix32 cost = Fix32.FromInt(offset.Abs()) / 20;
                    bool open = true;
                    for (int i = 1; i < places.Length; i++) {
                        AngleDegrees1f on = outward + side * (90 - bend[Math.Min(i, bend.Length) - 1]).Degrees();
                        RelTile2f half = new RelTile2f(on.DirectionVector * (step / 2));
                        places[i] = places[i - 1] + half + half;
                        HeightTilesF before = terrain.GetHeight(places[i - 1].Tile2i);
                        open = open && isFree(truck, places[i - 1] + half, before, 2) && isFree(truck, places[i], before, 4) && isClear(places[i]);
                        if (!open) cost += 10;
                    }
                    cost += places[places.Length - 1].DistanceTo(station) / 20;
                    if (way.HasValue) {
                        cost += Fix32.FromInt(b) / 2;
                        if ((places[1] - places[0]).Vector2f.Dot(way.Value.DirectionVector) > 0) cost += 3;
                    }
                    if (old != null && old.m_side != side) cost += 1;
                    if (cost >= bestCost) continue;
                    bestCost = cost;
                    best = new BweLane(places, side);
                    isOpen = open;
                }
            }
        if (isOpen && wanted > best.Places.Length) best.lengthen(wanted, truck, position, step, hasWay, isClearBehind);
        return best;
    }

    /// <summary>A truck can stand there, and not far above or below the place before it.</summary>
    private static bool isFree(Truck truck, Tile2f place, HeightTilesF before, int step) {
        Tile2i tile = place.Tile2i;
        TerrainManager terrain = truck.Terrain;
        return !terrain.IsOffLimitsOrInvalid(tile) && truck.IsPathable(tile) && (terrain.GetHeight(tile) - before).Value.Abs() < Fix32.FromInt(step);
    }

    internal static void Write(BweLane lane, BlobWriter writer) {
        writer.WriteInt(lane == null ? 0 : lane.Places.Length);
        if (lane == null) return;
        writer.WriteInt(lane.m_side);
        foreach (Tile2f place in lane.Places) Tile2f.Serialize(place, writer);
    }

    internal static BweLane Read(BlobReader reader) {
        int count = reader.ReadInt();
        if (count == 0) return null;
        int side = reader.ReadInt();
        var places = new Tile2f[count];
        for (int i = 0; i < count; i++) places[i] = Tile2f.Deserialize(reader);
        return new BweLane(places, side);
    }

    // ---- the way of a truck to its place -------------------------------------------------------------------------------

    /// <summary>The way a truck stands on its place.</summary>
    internal AngleDegrees1f HeadingAt(int place) =>
        (place < Places.Length - 1 ? Places[place] - Places[place + 1] : Places[place - 1] - Places[place]).Vector2f.Angle;

    /// <summary>What a goal was made for.</summary>
    private sealed class Asked {
        public bool Known;
        public int Step;
        public PathFindingEntity Vehicle;
    }

    private static readonly ConditionalWeakTable<DynamicEntityVehicleGoal, Asked> s_asked = new ConditionalWeakTable<DynamicEntityVehicleGoal, Asked>();
    private static readonly ConditionalWeakTable<PathFindingEntity, BweTruckWay> s_ways = new ConditionalWeakTable<PathFindingEntity, BweTruckWay>();

    /// <summary>
    /// The place meant by a goal. Trucks on their way have places of their own behind the waiting ones, so they do not all
    /// drive to the same spot.
    /// </summary>
    private static bool tryGetPlace(DynamicEntityVehicleGoal goal, PathFindingEntity vehicle, out BweLane lane, out int place) {
        lane = null;
        place = 0;
        BweMachine machine;
        Truck ahead = null;
        switch (goal.GoalVehicle.ValueOrNull) {
            case Excavator excavator when excavator.Prototype.Id == BweIds.Excavator:
                machine = BweMachine.Of(excavator);
                break;
            case Truck truck when truck.AssignedTo.ValueOrNull is BweStation station:
                machine = station.MachineOfTruck(vehicle as Truck) ?? station.MachineOfTruck(truck);
                ahead = truck;
                break;
            default:
                return false;
        }
        lane = machine?.Lane;
        if (lane == null || goal.GoalVehicle.Value.IsDestroyed || !goal.GoalVehicle.Value.IsSpawned) return false;
        var queue = machine.Excavator.TruckQueue as BweTruckQueue;
        int own2 = queue != null && vehicle is Truck self ? queue.PlaceFor(self) : -1;
        if (own2 >= 0) {
            place = own2.Min(lane.Places.Length - 1);
            return true;
        }
        if (ahead == null) return true;
        place = queue != null ? queue.PlaceOf(ahead) + 1 : 0;
        return place > 0 && place < lane.Places.Length;         // 0: the truck ahead has left the line
    }

    private static BweTruckWay wayOf(PathFindingEntity vehicle, BweLane lane, int place, bool fresh) {
        BweTruckWay way = s_ways.GetOrCreateValue(vehicle);
        way.Update(lane, place, vehicle.Position2f, vehicle.Direction, fresh,
            at => vehicle is Truck truck && !truck.Terrain.IsOffLimitsOrInvalid(at.Tile2i) && truck.IsPathable(at.Tile2i));
        return way;
    }

    /// <summary>For the log: where a truck is and where it drives to.</summary>
    internal static string Describe(Truck truck) =>
        $"#{truck.Id.Value} {truck.Position2f} {truck.PfState}"
        + (s_ways.TryGetValue(truck, out BweTruckWay way) ? $" to {(way.IsAtEntry ? "entry " : "")}{way.Target}" : "");

    /// <summary>
    /// Harmony prefix of DynamicEntityVehicleGoal.GetGoalTilesInternal. If there is no way to the place, the second try is
    /// the vanilla one: anywhere near.
    /// </summary>
    internal static bool GoToPlace(DynamicEntityVehicleGoal __instance, Tile2i startTile, Mafi.Collections.Lyst<Tile2i> goalTiles,
        ref AngleDegrees1f? goalDirection, ref Tile2i distanceEstimationGoalTile, int retryNumber, ref bool __result) {
        // the game asks whether the goal is valid before every search, so the truck is known here
        if (!s_asked.TryGetValue(__instance, out Asked asked) || !tryGetPlace(__instance, asked.Vehicle, out BweLane lane, out int place)) return true;
        BweTruckWay way = wayOf(asked.Vehicle, lane, place, !asked.Known);
        asked.Known = true;
        asked.Step = way.Step;
        if (retryNumber > 0) {
            way.SkipEntry();                            // if it was one, the truck tries the place itself on the way
            return true;
        }
        Tile2i goal = way.Target.Tile2i;
        goalDirection = null;
        distanceEstimationGoalTile = goal;
        int around = place == 0 && !way.IsAtEntry ? 0 : 1;      // the first one has to stand right under the boom
        __result = (startTile - goal).LengthSqr <= around;
        if (__result) {
            goalTiles.Add(startTile);
            return false;
        }
        for (int dx = -around; dx <= around; dx++)
            for (int dy = -around; dy <= around; dy++)
                goalTiles.Add(goal + new RelTile2i(dx, dy));
        return false;
    }

    /// <summary>
    /// Harmony prefix of DynamicEntityVehicleGoal.ShouldCheckGoalHeights: vanilla takes only ground level with the machine, on
    /// a ramp the line stands higher. The line was laid on good ground already.
    /// </summary>
    internal static bool AnyHeight(DynamicEntityVehicleGoal __instance, int retryNumber, ref bool __result) {
        if (retryNumber > 0 || !s_asked.TryGetValue(__instance, out Asked asked) || !tryGetPlace(__instance, asked.Vehicle, out _, out _)) return true;
        __result = false;
        return false;
    }

    /// <summary>
    /// Harmony prefix of DynamicEntityVehicleGoal.IsGoalValid: a truck gets a new target when the line moves, when it moves
    /// up in it, and at its entry point.
    /// </summary>
    internal static bool StayAtPlace(DynamicEntityVehicleGoal __instance, PathFindingEntity vehicle, ref bool retryPf, ref bool __result) {
        if (!tryGetPlace(__instance, vehicle, out BweLane lane, out int place)) return true;
        retryPf = false;
        __result = true;
        Asked asked = s_asked.GetOrCreateValue(__instance);
        asked.Vehicle = vehicle;
        if (vehicle.PathFindingResult.ResultStatus != Mafi.Core.PathFinding.VehiclePfResultStatus.PathFound) return false;
        bool known = asked.Known;
        BweTruckWay way = wayOf(vehicle, lane, place, !known);
        if (known && asked.Step == way.Step) return false;
        asked.Known = true;
        asked.Step = way.Step;                          // the new search is started by the caller: ask for it once only
        if (!known) return false;                       // just made, or just loaded: its search is still to come or was done before
        retryPf = true;
        __result = false;
        return false;
    }
}
