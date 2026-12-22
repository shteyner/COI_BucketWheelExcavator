using System;
using System.Collections.Generic;
using Mafi;
using Mafi.Core;
using Mafi.Core.Terrain;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>
/// The cable on the ground from the substation to the reel at the tail of the machine. The machine lays it down behind itself
/// and winds it up when it comes back; while it moves, the cable is drawn a little tighter, but only over ground the machine
/// could drive on, so it stays out of buildings and steep slopes. It can only be seen: trucks drive over it, and how far the
/// machine gets depends on the distance to the station alone. Saved by the station.
/// </summary>
internal sealed class BweCable {
    /// <summary>From the middle of the machine back to the guide of the cable: build_bwe.py.</summary>
    private static readonly Fix32 s_tail = 4.5.ToFix32();
    private static readonly Fix32 s_look = 0.5.ToFix32(), s_apart = 2, s_tooNear = 1.2.ToFix32(), s_tooFar = 3;
    /// <summary>The machine winds up the cable that lies as near as this, if it saves a good part of the way.</summary>
    private const int Near = 14;

    private readonly List<Tile2f> m_points = new List<Tile2f>();
    private Tile2f m_lastTail;

    /// <summary>From the corner before the station to the machine; empty while it stands in the garage.</summary>
    internal IReadOnlyList<Tile2f> Points => m_points;
    /// <summary>Changes with the points.</summary>
    internal int Version { get; private set; }

    private static Tile2f tailOf(Excavator excavator) => excavator.Position2f - new RelTile2f(excavator.Direction.DirectionVector * s_tail);

    internal void SimUpdate(BweMachine machine, bool isInGarage) {
        Excavator excavator = machine.Excavator;
        if (isInGarage || !excavator.IsSpawned) {
            if (m_points.Count == 0) return;
            m_points.Clear();
            Version++;
            return;
        }
        Tile2f tail = tailOf(excavator);
        if (m_points.Count == 0) {
            lay(machine, tail);
            return;
        }
        if (tail.DistanceTo(m_lastTail) < s_look) return;
        m_lastTail = tail;
        windUp(machine, tail);
        while (m_points.Count > 1 && m_points[m_points.Count - 2].DistanceTo(tail) <= m_points[m_points.Count - 2].DistanceTo(m_points[m_points.Count - 1]))
            m_points.RemoveAt(m_points.Count - 1);
        extendTo(tail);
        tighten(machine);
        Version++;
    }

    /// <summary>For a machine that has just come out, and for one that has been working before there were cables.</summary>
    private void lay(BweMachine machine, Tile2f tail) {
        Tile2f corner = machine.Station.CableCorner(machine.Slot);
        m_points.Clear();
        m_points.Add(corner);
        foreach (Tile2f p in findWay(machine, corner, tail)) extendTo(p);
        extendTo(tail);
        for (int i = 0; i < 40; i++) tighten(machine);
        m_lastTail = tail;
        Version++;
    }

    private void extendTo(Tile2f end) {
        Tile2f last = m_points[m_points.Count - 1];
        Fix32 distance = last.DistanceTo(end);
        int count = (distance / s_apart).ToIntFloored();
        for (int i = 1; i <= count; i++) m_points.Add(last + (end - last) * (s_apart * i / distance));
    }

    /// <summary>The machine has come near a part of the cable it laid long ago: all behind that goes back onto the reel.</summary>
    private void windUp(BweMachine machine, Tile2f tail) {
        Fix32 behind = m_points[m_points.Count - 1].DistanceTo(tail);
        int best = -1;
        for (int i = m_points.Count - 1; i >= 0; i--) {
            if (i < m_points.Count - 1) behind += m_points[i].DistanceTo(m_points[i + 1]);
            Fix32 distance = m_points[i].DistanceTo(tail);
            if (distance <= Near && behind > distance * 3 / 2 + 3 && isFree(machine, m_points[i], tail)) best = i;
        }
        if (best >= 0) m_points.RemoveRange(best + 1, m_points.Count - best - 1);
    }

    private void tighten(BweMachine machine) {
        for (int i = 1; i < m_points.Count - 1; i++) {
            Tile2f p = m_points[i], to = m_points[i - 1].Average(m_points[i + 1]);
            RelTile2f way = to - p;
            if (way.Vector2f.LengthSqr < Fix64.FromFraction(1, 1000)) continue;
            Tile2f next = p + way * 2 / 5;
            if (canLie(machine, next) || !canLie(machine, p)) m_points[i] = next;
        }
        for (int i = m_points.Count - 1; i > 0; i--) {
            Fix32 distance = m_points[i].DistanceTo(m_points[i - 1]);
            if (distance > s_tooFar) m_points.Insert(i, m_points[i].Average(m_points[i - 1]));
            else if (distance < s_tooNear && i < m_points.Count - 1) m_points.RemoveAt(i);
        }
    }

    private static bool canLie(BweMachine machine, Tile2f at) {
        Tile2i tile = at.Tile2i;
        return !machine.Excavator.Terrain.IsOffLimitsOrInvalid(tile) && machine.Excavator.IsPathable(tile) && !machine.Station.IsUnder(at);
    }

    private static bool isFree(BweMachine machine, Tile2f from, Tile2f to) {
        int steps = from.DistanceTo(to).ToIntCeiled();
        for (int i = 1; i < steps; i++)
            if (!canLie(machine, from + (to - from) * i / steps)) return false;
        return true;
    }

    // ---- the way from the station --------------------------------------------------------------------------------------

    private const int Step = 2, MaxNodes = 250000;
    private static readonly int[] s_dx = { 1, 0, -1, 0, 1, -1, -1, 1 }, s_dy = { 0, 1, 0, -1, 1, 1, -1, -1 };

    /// <summary>The shortest way for a machine, or none: then the cable lies straight. From the machine back to the station.</summary>
    private static List<Tile2f> findWay(BweMachine machine, Tile2f corner, Tile2f tail) {
        var way = new List<Tile2f>();
        Tile2i start = tail.Tile2i, end = corner.Tile2i;
        var from = new Dictionary<Tile2i, Tile2i>();
        var cost = new Dictionary<Tile2i, int> { [start] = 0 };
        var open = new SortedSet<(int, int, int)> { (0, start.X, start.Y) };
        var done = new HashSet<Tile2i>();
        while (open.Count > 0 && done.Count < MaxNodes) {
            (int, int, int) first = open.Min;
            open.Remove(first);
            var tile = new Tile2i(first.Item2, first.Item3);
            if (!done.Add(tile)) continue;
            if ((tile - end).LengthSqr <= 9) {
                while (tile != start) {
                    way.Add(tile.CenterTile2f);
                    tile = from[tile];
                }
                return way;
            }
            for (int k = 0; k < 8; k++) {
                var next = new Tile2i(tile.X + s_dx[k] * Step, tile.Y + s_dy[k] * Step);
                if (done.Contains(next)) continue;
                // the machine may stand on bad ground, and the corner lies close to the building
                bool atEnd = (next - end).LengthSqr <= 12 * 12 || (next - start).LengthSqr <= 6 * 6;
                if (!canLie(machine, next.CenterTile2f) && (!atEnd || machine.Station.IsUnder(next.CenterTile2f))) continue;
                int c = cost[tile] + (k < 4 ? 10 : 14);
                if (cost.TryGetValue(next, out int known) && known <= c) continue;
                cost[next] = c;
                from[next] = tile;
                RelTile2i left = next - end;
                int dx = left.X.Abs() / Step, dy = left.Y.Abs() / Step;
                open.Add((c + 10 * dx.Max(dy) + 4 * dx.Min(dy), next.X, next.Y));
            }
        }
        return way;
    }

    // ---- save ----------------------------------------------------------------------------------------------------------

    internal void Write(BlobWriter writer) {
        writer.WriteInt(m_points.Count);
        foreach (Tile2f p in m_points) Tile2f.Serialize(p, writer);
    }

    internal void Read(BlobReader reader) {
        int count = reader.ReadInt();
        for (int i = 0; i < count; i++) m_points.Add(Tile2f.Deserialize(reader));
        Version++;
    }
}
