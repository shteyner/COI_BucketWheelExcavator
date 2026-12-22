using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mafi;
using Mafi.Collections;
using Mafi.Collections.ReadonlyCollections;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.PathFinding.Goals;
using Mafi.Core.Products;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Jobs;

namespace BucketWheelExcavator;

/// <summary>
/// The way of the machine through the mine. It stands with its face to the rock, digs everything in the sector before it
/// from one spot, and moves on sideways or forwards to the next one. A spot counts only if the machine and the trucks can
/// get there: on a ramp or in a trench that leaves the middle of it, with the trucks behind the machine.
/// Not saved: after loading the machine starts again from where it stands.
/// </summary>
internal sealed class BweStrip {
    private const int Size = TerrainDesignation.SIZE_TILES;
    /// <summary>Tiles from the middle of the machine to the middle of the row; the wheel hangs 9 tiles ahead.</summary>
    private static readonly int[] s_standOff = { 8, 7 };
    private const int MaxAside = 6;
    /// <summary>Of the designations ready to dig only so many are looked at in one go: the nearest ones, and if there is no place, the next ones.</summary>
    private const int Looked = 40;
    /// <summary>Tiles of level ground across the way of the machine: with less it digs to the sides first, for one machine and for each other one.</summary>
    private const int Wide = 28, WiderForEach = 22;
    /// <summary>How many of the best places are tried for a line of trucks.</summary>
    private const int Tried = 60;

    /// <summary>A place to dig from.</summary>
    internal sealed class Stand {
        internal Tile2i Tile;
        /// <summary>From the machine to the rock.</summary>
        internal AngleDegrees1f Facing;
        internal RelTile2i Ahead;
        /// <summary>The way along the row.</summary>
        internal AngleDegrees1f Way;
        internal TerrainDesignation First;
        internal Fix32 Cost;
    }

    private int m_side = 1;
    private Stand m_chosen;
    private int m_wait;
    private int m_skip;             // designations looked at in vain so far

    internal Stand Current { get; private set; }
    /// <summary>There is rock ready to dig, but no place left for this machine and its trucks. For the window.</summary>
    internal bool HasNoRoom { get; private set; }

    // ---- which designation is next, and from where ---------------------------------------------------------------------

    /// <summary>All of it is within reach and before the machine, so the loading boom stays over the line of trucks.</summary>
    private static bool covers(Tile2i stand, RelTile2i ahead, TerrainDesignation d, int maxSqr) {
        RelTile2i to = d.OriginTileCoord - stand;
        int x = to.X * ahead.X + to.Y * ahead.Y, y = -to.X * ahead.Y + to.Y * ahead.X;      // ahead, to the left
        int x2 = x + Size * (ahead.X + ahead.Y), y2 = y + Size * (ahead.X - ahead.Y);
        int near = x.Min(x2), far = x.Max(x2), aside = y.Abs().Max(y2.Abs());
        return near >= 4 && far * far + aside * aside <= maxSqr && ((y + y2) / 2).Abs() <= near + Size / 2;
    }

    private TerrainDesignation next(Excavator excavator, BweMachine machine, Lyst<TerrainDesignation> ready, TerrainDesignation closest) {
        // the middle of the last tile counts for the game, the corner may be a little farther: two rows of two fit on each side
        int maxSqr = excavator.Prototype.MaxMiningDistance.Value.Squared() + 1;
        Tile2i now = excavator.GroundPositionTile2i;
        // everything before the machine first, with as little turning as possible
        if (Current != null && (Current.Tile - now).LengthSqr <= 4) {
            TerrainDesignation best = null;
            Fix32 least = Fix32.MaxValue;
            foreach (TerrainDesignation d in ready) {
                if (!covers(Current.Tile, Current.Ahead, d, maxSqr)) continue;
                Fix32 turn = (d.CenterTileCoord - now).Vector2f.AngleTo(excavator.CabinDirection.DirectionVector).Abs.Radians;
                if (turn >= least) continue;
                least = turn;
                best = d;
            }
            if (best != null) {
                m_chosen = Current;
                return best;
            }
        }
        // a failed search is not repeated every time the machine asks for work
        if (m_wait > 0 && m_chosen == null) {
            m_wait--;
            return alone(machine) ? closest : null;
        }
        m_chosen = choose(excavator, machine, ready, maxSqr);
        m_wait = m_chosen == null ? 20 : 0;
        return m_chosen?.First ?? (alone(machine) ? closest : null);
    }

    private Stand choose(Excavator excavator, BweMachine machine, Lyst<TerrainDesignation> ready, int maxSqr) {
        Tile2i now = excavator.GroundPositionTile2i;
        ready.RemoveWhere(d => isOfOther(machine, d));
        ready.Sort((a, b) => (a.CenterTileCoord - now).LengthSqr.CompareTo((b.CenterTileCoord - now).LengthSqr));
        if (m_skip >= ready.Count) m_skip = 0;
        int wide = wideFor(machine);
        var cells = new Dict<Tile2i, TerrainDesignation>();
        foreach (TerrainDesignation d in ready) cells[d.OriginTileCoord] = d;
        var seen = new Set<Tile2i>();
        var stands = new Lyst<Stand>();
        foreach (RelTile2i ahead in new[] { new RelTile2i(1, 0), new RelTile2i(0, 1), new RelTile2i(-1, 0), new RelTile2i(0, -1) }) {
            var left = new RelTile2i(-ahead.Y, ahead.X);
            Fix32 turn = Current == null || Current.Ahead == ahead ? 0 : Current.Ahead == -ahead ? 4 : 2;
            seen.Clear();
            for (int i = m_skip; i < ready.Count && i < m_skip + Looked; i++)
                foreach (int off in s_standOff)
                    for (int aside = -MaxAside; aside <= MaxAside; aside++) {
                        Tile2i tile = ready[i].CenterTileCoord - ahead * off + left * aside;
                        if (!isGood(excavator, tile, ready[i]) || !seen.Add(tile) || isNearOther(machine, tile, ahead.Vector2f.Angle)) continue;
                        TerrainDesignation first = null;
                        int count = 0, firstAside = 0, sum = 0;
                        for (int x = -4; x <= 4; x++)
                            for (int y = -4; y <= 4; y++) {
                                var origin = new Tile2i((tile.X.FloorDiv(Size) + x) * Size, (tile.Y.FloorDiv(Size) + y) * Size);
                                if (!cells.TryGetValue(origin, out TerrainDesignation d) || !covers(tile, ahead, d, maxSqr)) continue;
                                count++;
                                RelTile2i to = d.CenterTileCoord - tile;
                                int at = (to.X * left.X + to.Y * left.Y) * m_side;
                                sum += at;
                                if (first != null && at >= firstAside) continue;
                                first = d;
                                firstAside = at;
                            }
                        if (first == null) continue;
                        RelTile2i move = tile - now;
                        int along = move.X * left.X + move.Y * left.Y;
                        Fix32 cost = move.Length / Size - 2 * count.Min(6) + turn
                            + (off == s_standOff[0] ? 0 : 1) + Fix32.FromInt((sum / count).Abs()) / 4;
                        if (along * m_side < 0) cost += 1;
                        cost += narrow(excavator, tile + ahead * 3, left, wide);
                        stands.Add(new Stand { Tile = tile, Ahead = ahead, Facing = ahead.Vector2f.Angle, First = first, Cost = cost,
                            Way = (left * m_side).Vector2f.Angle });
                    }
        }
        stands.Sort((a, b) => a.Cost.CompareTo(b.Cost));
        int tried = 0;
        foreach (Stand stand in stands) {
            if (!machine.Station.Connected(excavator, now, stand.Tile)) continue;
            if (++tried > Tried) break;
            if (!machine.HasRoomForTrucks(stand)) continue;
            RelTile2i move = stand.Tile - now;
            int along = move.X * -stand.Ahead.Y + move.Y * stand.Ahead.X;
            if (along.Abs() > Size) m_side = along > 0 ? 1 : -1;
            m_skip = 0;
            return stand;
        }
        Log.Info($"BucketWheelExcavator: no place for the machine and its trucks, {ready.Count} designations ready, {stands.Count} places looked at from {m_skip} on");
        m_skip += Looked;
        return null;
    }

    /// <summary>
    /// What it costs to go on ahead in a narrow trench. Nobody else finds a place there, and the trucks have no room to pass.
    /// Measured right before the face, so the corners beside the last cut come before the next cut.
    /// </summary>
    private static Fix32 narrow(Excavator excavator, Tile2i tile, RelTile2i left, int wide) {
        TerrainManager terrain = excavator.Terrain;
        HeightTilesF level = terrain.GetHeight(tile);
        int width = 0;
        foreach (int side in new[] { 1, -1 })
            for (int i = 2; i <= wide && width < wide; i += 2, width += 2) {
                Tile2i at = tile + left * (side * i);
                if (terrain.IsOffLimitsOrInvalid(at) || (terrain.GetHeight(at) - level).Value.Abs() > 2) break;
            }
        return Fix32.FromInt((wide - width).Max(0)) * 2 / 3;
    }

    private static int wideFor(BweMachine machine) {
        int wide = Wide - WiderForEach;
        foreach (BweMachine other in machine.Station.Machines)
            if (other is { IsUnassigned: false }) wide += WiderForEach;
        return wide.Max(Wide);
    }

    private static bool alone(BweMachine machine) {
        foreach (BweMachine other in machine.Station.Machines)
            if (other != null && other != machine && other.IsWorking) return false;
        return true;
    }

    // ---- several machines in one mine ----------------------------------------------------------------------------------

    /// <summary>Tiles between the middles of two machines side by side, and from a waiting one: it may still have to turn.</summary>
    private const int BesideOther = 16, BesideWaiting = 13;

    /// <summary>Where the wheel works from a place, and where the rock slides: nobody else may stand there.</summary>
    private static bool isBeforeWheel(Tile2f stand, AngleDegrees1f facing, Tile2f at, int spare) {
        Vector2f to = (at - stand).Vector2f, ahead = facing.DirectionVector;
        Fix32 x = to.X * ahead.X + to.Y * ahead.Y, y = to.Y * ahead.X - to.X * ahead.Y;
        return x > 0 && x < 13 + spare && y.Abs() < 8 + spare;
    }

    /// <summary>Another machine works too near for this one to stand there.</summary>
    private static bool isNearOther(BweMachine machine, Tile2i tile, AngleDegrees1f facing) {
        Tile2f at = tile.CenterTile2f;
        foreach (BweMachine other in machine.Station.Machines) {
            if (other == null || other == machine || !other.Excavator.IsSpawned) continue;
            if (!other.IsWorking) {
                if (other.Excavator.Position2f.DistanceSqrTo(at) < Fix64.FromInt(BesideWaiting * BesideWaiting)) return true;
                continue;
            }
            other.PlaceAtWork(out Tile2f there, out AngleDegrees1f itsFacing);
            if (there.DistanceSqrTo(at) < Fix64.FromInt(BesideOther * BesideOther)
                || other.Excavator.Position2f.DistanceSqrTo(at) < Fix64.FromInt(BesideOther * BesideOther)) return true;
            if (isBeforeWheel(at, facing, there, 6) || isBeforeWheel(there, itsFacing, at, 6)) return true;
            if (other.Lane == null) continue;
            foreach (Tile2f place in other.Lane.FirstPlaces)
                if (isBeforeWheel(at, facing, place, 2) || place.DistanceSqrTo(at) < Fix64.FromInt(6 * 6)) return true;
        }
        return false;
    }

    /// <summary>The rock belongs to another machine that stands before it.</summary>
    private static bool isOfOther(BweMachine machine, TerrainDesignation d) {
        foreach (BweMachine other in machine.Station.Machines) {
            if (other == null || other == machine || !other.IsWorking) continue;
            other.PlaceAtWork(out Tile2f there, out AngleDegrees1f facing);
            if (isBeforeWheel(there, facing, d.CenterTileCoord.CenterTile2f, 0)) return true;
        }
        return false;
    }

    /// <summary>
    /// A truck of this machine would stand in the way of another one there. The first places of a line do not care for the
    /// places at the end of another one, these give way.
    /// </summary>
    internal static bool IsInWayOfOther(BweMachine machine, Tile2f at, bool isFirst) {
        foreach (BweMachine other in machine.Station.Machines)
            if (other != null && other != machine && other.IsWorking && IsInWayOf(other, at, isFirst)) return true;
        return false;
    }

    internal static bool IsInWayOf(BweMachine other, Tile2f at, bool isFirst) {
        other.PlaceAtWork(out Tile2f there, out AngleDegrees1f facing);
        if (there.DistanceSqrTo(at) < Fix64.FromInt(7 * 7) || isBeforeWheel(there, facing, at, 2)) return true;
        if (other.Lane == null) return false;
        foreach (Tile2f place in isFirst ? other.Lane.FirstPlaces : other.Lane.Places)
            if (place.DistanceSqrTo(at) < Fix64.FromInt(5 * 5)) return true;
        return false;
    }

    /// <summary>The same limits of height as the vanilla goal has.</summary>
    private static bool isGood(Excavator excavator, Tile2i tile, TerrainDesignation d) {
        TerrainManager terrain = excavator.Terrain;
        if (terrain.IsOffLimitsOrInvalid(tile) || !excavator.IsPathable(tile)) return false;
        HeightTilesF height = terrain.GetHeight(tile);
        ThicknessTilesF spare = 2.0.TilesThick();
        return height > d.MinTargetHeight.HeightTilesF - spare && height < d.MaxTargetHeight.HeightTilesF + spare;
    }

    // ---- patches -------------------------------------------------------------------------------------------------------

    private static readonly ConditionalWeakTable<TerrainDesignationVehicleGoal, Stand> s_goals =
        new ConditionalWeakTable<TerrainDesignationVehicleGoal, Stand>();

    internal static void Apply(Harmony harmony) {
        HarmonyMethod own(string name) => new HarmonyMethod(typeof(BweStrip), name);
        harmony.Patch(BwePatches.Method(typeof(TerrainMiningManager), nameof(TerrainMiningManager.TryFindClosestReadyToMine)), postfix: own(nameof(NextInRow)));
        harmony.Patch(BwePatches.Method(typeof(RobustNavHelper), nameof(RobustNavHelper.StartNavigationTo)), prefix: own(nameof(ChooseStand)));
        harmony.Patch(BwePatches.Method(typeof(TerrainDesignationVehicleGoal), "GetGoalTilesInternal"), prefix: own(nameof(GoToStand)));
        harmony.Patch(BwePatches.Method(typeof(MiningJob), "targetTileCostFunction"), postfix: own(nameof(NearTheWheel)));
    }

    private static void NextInRow(MineTower tower, Excavator excavator, ref TerrainDesignation bestDesignation,
        Option<LooseProductProto> productToPrefer, bool tryIgnoreReservations, Lyst<TerrainDesignation> additionalNearbyDesignations,
        UnreachableTerrainDesignationsManager ___m_unreachableDesignationsManager, ref bool __result) {
        // with a product chosen by the player the vanilla choice stands
        if (BweMachine.Of(excavator) is not BweMachine machine) return;
        machine.Strip.HasNoRoom = false;
        if (!__result || productToPrefer.HasValue) return;
        IReadOnlySet<IDesignation> unreachable = ___m_unreachableDesignationsManager.GetUnreachableDesignationsFor(excavator);
        var ready = new Lyst<TerrainDesignation>();
        foreach (TerrainDesignation d in tower.ManagedDesignations)
            if (d.IsReadyToBeMined(excavator.Prototype) && d.CanBeAssigned(tryIgnoreReservations) && !unreachable.Contains(d)) ready.Add(d);
        TerrainDesignation next = machine.Strip.next(excavator, machine, ready, bestDesignation);
        machine.Strip.HasNoRoom = next == null;
        if (next == null) __result = false;             // the others work too near: wait
        else bestDesignation = next;
        additionalNearbyDesignations?.Clear();          // the job must not go on elsewhere by itself
    }

    private static void ChooseStand(Vehicle vehicle, IVehicleGoalFull goal, bool allowSimplePathsOnly) {
        // Simple paths only: the job found nothing in reach from where it stands and wants to get nearer, let it.
        if (allowSimplePathsOnly || goal is not TerrainDesignationVehicleGoal digging || BweMachine.Of(vehicle) is not BweMachine machine) return;
        if (digging.PrimaryGoalDesignation is not TerrainDesignation) return;
        Stand stand = machine.Strip.m_chosen;
        machine.Strip.Current = stand;
        if (stand == null) return;
        s_goals.Remove(digging);
        s_goals.Add(digging, stand);
        machine.MoveLane(stand);
    }

    /// <summary>Only the chosen place: elsewhere the machine would dig itself in where no truck can follow.</summary>
    private static bool GoToStand(TerrainDesignationVehicleGoal __instance, Tile2i startTile, Lyst<Tile2i> goalTiles,
        ref AngleDegrees1f? goalDirection, ref Tile2i distanceEstimationGoalTile, int retryNumber, ref bool __result) {
        if (!s_goals.TryGetValue(__instance, out Stand stand)) return true;
        goalDirection = null;
        distanceEstimationGoalTile = stand.Tile;
        __result = (startTile - stand.Tile).LengthSqr <= 1;
        goalTiles.Add(__result ? startTile : stand.Tile);
        return false;
    }

    /// <summary>
    /// Vanilla goes for the thickest spot wherever it is. The wheel goes on beside its last cut, so the machine turns little
    /// and its loading boom stays over the truck.
    /// </summary>
    private static void NearTheWheel(Excavator ___m_excavator, IDesignation designation, TerrainTile tile, RelTile2i coord, ref Fix32 __result) {
        if (__result >= Fix32.MaxValue || ___m_excavator.Prototype.Id != BweIds.Excavator) return;
        RelTile2i to = tile.TileCoordSlim - ___m_excavator.GroundPositionTile2i;
        if (to.IsZero) return;
        Fix32 turn = to.Vector2f.AngleTo(___m_excavator.CabinDirection.DirectionVector).Abs.Radians;
        Fix32 depth = (tile.Height - designation.GetTargetHeightAt(coord)).Value.Min(2).Max(0);
        __result = 3 * turn - depth / 2;
    }
}
