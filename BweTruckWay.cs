using System;
using Mafi;

namespace BucketWheelExcavator;

/// <summary>
/// The way of one truck into the line. A truck steers like a car and stops the way it came, so it has to come from behind
/// its place. If it does not, it first drives to an entry point behind the place, beside the line by what the turn takes,
/// and turns in from there without stopping.
/// It belongs to the truck and not to a goal: the game drops the goal and makes a new one whenever the target changes.
/// </summary>
internal sealed class BweTruckWay {
    private static readonly Fix32 s_entryBehind = 9, s_turnRadius = 3, s_entryReached = 3;
    /// <summary>Farther away than every entry point is: a truck out there is on a new trip.</summary>
    private static readonly Fix32 s_far = 16;

    private BweLane m_lane;
    private int m_place;
    private Tile2f? m_entry;
    private bool m_noEntry;

    /// <summary>Grows with every change of the target. A goal made for another step is out of date.</summary>
    internal int Step { get; private set; }
    internal bool IsAtEntry => m_entry.HasValue;
    internal Tile2f Target => m_entry ?? m_lane.Places[m_place.Min(m_lane.Places.Length - 1)];      // the line may have been shortened

    /// <summary><paramref name="fresh"/>: asked for a new goal.</summary>
    internal void Update(BweLane lane, int place, Tile2f position, AngleDegrees1f direction, bool fresh, Func<Tile2f, bool> isFree) {
        Fix32 distance = position.DistanceTo(lane.Places[place]);
        if (lane != m_lane || place != m_place) {
            m_lane = lane;
            m_place = place;
            m_noEntry = false;
            m_entry = entryFor(position, direction, isFree);
            Step++;
        } else if (m_entry is Tile2f entry) {
            if (position.DistanceTo(entry) > s_entryReached && (distance > s_far || !comesInLine(position, direction))) return;
            m_entry = null;                             // on to the place itself, still driving
            Step++;
        } else if (fresh && !m_noEntry && distance > s_far) {
            m_entry = entryFor(position, direction, isFree);
            if (m_entry.HasValue) Step++;
        }
    }

    /// <summary>There is no way to the target: no entry point any more for this place.</summary>
    internal void SkipEntry() {
        m_noEntry = true;
        if (!m_entry.HasValue) return;
        m_entry = null;
        Step++;
    }

    /// <summary>Whether a truck that drives straight to its place gets there in line with the others.</summary>
    private bool comesInLine(Tile2f position, AngleDegrees1f direction) {
        Vector2f to = (m_lane.Places[m_place] - position).Vector2f;
        Fix32 distance = to.Length;
        if (distance < 3) return true;                  // moves up a little: no loop for that
        AngleDegrees1f angle = to.Angle;
        return angle.IsNear(m_lane.HeadingAt(m_place), (distance > 12 ? 12 : 35).Degrees()) && angle.IsNear(direction, 60.Degrees());
    }

    private Tile2f? entryFor(Tile2f position, AngleDegrees1f direction, Func<Tile2f, bool> isFree) {
        if (comesInLine(position, direction)) return null;
        Tile2f place = m_lane.Places[m_place];
        Vector2f along = m_lane.HeadingAt(m_place).DirectionVector, across = new Vector2f(-along.Y, along.X);
        Tile2f behind = place - new RelTile2f(along * s_entryBehind);
        Vector2f way = (behind - position).Vector2f;
        Fix32 cos = way.Length < 1 ? Fix32.One : way.Normalized.Dot(along).ToFix32();
        // no turn for a truck that comes from behind, half a circle for one that comes from ahead
        Fix32 beside = s_turnRadius * (1 - cos);
        Fix32 side = (position - place).Vector2f.Dot(across) >= 0 ? 1 : -1;
        foreach (Fix32 s in new[] { side, -side }) {
            Tile2f entry = behind + new RelTile2f(across * (s * beside));
            if (isFree(entry) && isFree(entry.Average(place))) return entry;
        }
        return null;                                    // no room for the turn
    }
}
