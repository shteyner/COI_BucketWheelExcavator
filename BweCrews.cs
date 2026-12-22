using System.Collections.Generic;
using Mafi;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Core.Vehicles.Trucks.JobProviders;

namespace BucketWheelExcavator;

/// <summary>
/// Every excavator at work has a crew of its own: the trucks of the station are shared out evenly, 20 trucks make 5 for each
/// of 4 excavators. A truck stays with its excavator until another one has fewer; it only helps out for one trip where nobody
/// is. With fewer trucks than excavators there are no crews, and a truck goes where it is needed most.
/// Not saved: after loading a truck belongs to the excavator it is queued at.
/// </summary>
internal sealed class BweCrews {
    private const int LookTicks = 10;

    private readonly BweStation m_station;
    private readonly Dictionary<Truck, BweMachine> m_crews = new Dictionary<Truck, BweMachine>();
    private readonly List<Truck> m_trucks = new List<Truck>();
    private readonly List<BweMachine> m_working = new List<BweMachine>();
    private int m_wait;

    internal BweCrews(BweStation station) => m_station = station;

    /// <summary>So many trucks one excavator has, rounded up.</summary>
    internal int Share => m_working.Count == 0 ? 0 : (m_trucks.Count + m_working.Count - 1) / m_working.Count;

    internal int CrewOf(BweMachine machine) {
        int count = 0;
        foreach (BweMachine m in m_crews.Values)
            if (m == machine) count++;
        return count;
    }

    /// <summary>An excavator has started or stopped: look at once.</summary>
    internal void Changed() => m_wait = 0;

    internal void SimUpdate() {
        if (--m_wait > 0) return;
        m_wait = LookTicks;
        letGoUnsupported();
        share();
    }

    /// <summary>Until 0.2.2 smaller trucks could be assigned too. The station has no work for them and its window does not list them.</summary>
    private void letGoUnsupported() {
        for (int i = m_station.AllVehicles.Count - 1; i >= 0; i--) {
            if (m_station.AllVehicles[i] is not Truck truck || m_station.Prototype.Excavator.IsTruckSupported(truck.Prototype)) continue;
            m_station.UnassignVehicle(truck);
            Log.Info($"BucketWheelExcavator: truck #{truck.Id.Value} ({truck.Prototype.Id}) leaves station #{m_station.Id.Value}: only haul trucks (T3) are loaded there");
        }
    }

    private void share() {
        m_working.Clear();
        foreach (BweMachine machine in m_station.Machines)
            if (machine is { WantsTrucks: true }) m_working.Add(machine);
        m_trucks.Clear();
        foreach (Vehicle vehicle in m_station.AllVehicles)
            if (vehicle is Truck { IsOnWayToDepotForScrap: false } truck && m_station.Prototype.Excavator.IsTruckSupported(truck.Prototype)) m_trucks.Add(truck);
        if (m_working.Count == 0 || m_trucks.Count < m_working.Count) {
            m_crews.Clear();
            return;
        }
        // who is still there
        var gone = new List<Truck>();
        foreach (KeyValuePair<Truck, BweMachine> pair in m_crews)
            if (!m_working.Contains(pair.Value) || !m_trucks.Contains(pair.Key)) gone.Add(pair.Key);
        foreach (Truck truck in gone) m_crews.Remove(truck);
        // who has none yet: first those that are queued already
        foreach (Truck truck in m_trucks)
            if (!m_crews.ContainsKey(truck) && m_station.MachineOfTruck(truck) is BweMachine machine && m_working.Contains(machine)) m_crews[truck] = machine;
        foreach (Truck truck in m_trucks)
            if (!m_crews.ContainsKey(truck) && smallest(truck) is BweMachine machine) m_crews[truck] = machine;
        for (int i = 0; i < m_trucks.Count && moveOne(); i++) { }
    }

    /// <summary>The excavator with the fewest trucks the truck can get to; of two the nearer one.</summary>
    private BweMachine smallest(Truck truck) {
        BweMachine best = null;
        int least = int.MaxValue;
        Fix64 nearest = 0;
        foreach (BweMachine machine in m_working) {
            if (m_station.IsUnreachable(truck, machine.Excavator)) continue;
            int count = CrewOf(machine);
            Fix64 distance = truck.Position2f.DistanceSqrTo(machine.Excavator.Position2f);
            if (count > least || count == least && distance >= nearest) continue;
            best = machine;
            least = count;
            nearest = distance;
        }
        return best;
    }

    /// <summary>From an excavator with too many trucks to one with too few. False if they are even.</summary>
    private bool moveOne() {
        BweMachine most = null, least = null;
        int max = 0, min = int.MaxValue;
        foreach (BweMachine machine in m_working) {
            int count = CrewOf(machine);
            if (count > max) {
                max = count;
                most = machine;
            }
            if (count < min) {
                min = count;
                least = machine;
            }
        }
        if (max - min < 2) return false;
        // best one that is not queued, then one on its way, then the last in the line; never one with rock from this excavator
        Truck chosen = null;
        int lowest = int.MaxValue;
        Fix64 nearest = 0;
        var queue = (BweTruckQueue)most.Excavator.TruckQueue;
        foreach (Truck truck in m_trucks) {
            if (!m_crews.TryGetValue(truck, out BweMachine of) || of != most || m_station.IsUnreachable(truck, least.Excavator)) continue;
            int place = queue.PlaceOf(truck);
            if (place >= 0 && truck.IsNotEmpty) continue;
            int rank = place >= 0 ? 1000 - place : queue.PlaceFor(truck) >= 0 ? 1 : 0;
            Fix64 distance = truck.Position2f.DistanceSqrTo(least.Excavator.Position2f);
            if (rank > lowest || rank == lowest && distance >= nearest) continue;
            chosen = truck;
            lowest = rank;
            nearest = distance;
        }
        if (chosen == null) return false;
        m_crews[chosen] = least;
        if (lowest > 0) queue.LetGo(chosen);
        return true;
    }

    /// <summary>The excavator an empty truck should queue at now, or null: it waits at the station.</summary>
    private BweMachine nextFor(Truck truck) {
        if (m_crews.TryGetValue(truck, out BweMachine own)) {
            if (!m_station.IsUnreachable(truck, own.Excavator)) {
                // one trip for another excavator that has no truck at all, if its own one can do without
                if (own.Excavator.TruckQueue.IsEnabled && own.Excavator.TruckQueue.TrucksCount < 2) return canQueue(own, truck) ? own : null;
                return withoutTrucks(truck) ?? (canQueue(own, truck) ? own : null);
            }
            BweMachine other = smallest(truck);
            if (other == null) return null;
            m_crews[truck] = other;
            return canQueue(other, truck) ? other : null;
        }
        // too few trucks for crews: where nobody is, and of those where the most rock waits
        BweMachine best = null;
        foreach (BweMachine machine in m_station.Machines) {
            if (machine == null || !canQueue(machine, truck) || m_station.IsUnreachable(truck, machine.Excavator)) continue;
            if (best == null || isBefore(machine, best, truck)) best = machine;
        }
        return best;
    }

    private BweMachine withoutTrucks(Truck truck) {
        BweMachine best = null;
        foreach (BweMachine machine in m_working)
            if (machine.Excavator.TruckQueue.TrucksCount == 0 && canQueue(machine, truck) && !m_station.IsUnreachable(truck, machine.Excavator)
                && (best == null || isBefore(machine, best, truck))) best = machine;
        return best;
    }

    private static bool isBefore(BweMachine a, BweMachine b, Truck truck) {
        int more = a.Excavator.TruckQueue.TrucksCount - b.Excavator.TruckQueue.TrucksCount;
        if (more != 0) return more < 0;
        bool waits = a.Excavator.State == ExcavatorState.WaitingForTruck;
        if (waits != (b.Excavator.State == ExcavatorState.WaitingForTruck)) return waits;
        return truck.Position2f.DistanceSqrTo(a.Excavator.Position2f) < truck.Position2f.DistanceSqrTo(b.Excavator.Position2f);
    }

    private static bool canQueue(BweMachine machine, Truck truck) {
        Excavator excavator = machine.Excavator;
        return excavator.TruckQueue.IsEnabled && excavator.TruckQueue.TrucksCount < machine.QueueLimit
            && excavator.Prototype.IsTruckSupported(truck.Prototype) && truck.CanLoad(excavator.Cargo.Product);
    }

    // ---- patches of the vanilla job provider ---------------------------------------------------------------------------

    /// <summary>Instead of MineTowerTruckJobProvider.tryGetQueuedAtExcavatorJob, which looks at the shortest queue only.</summary>
    internal static bool QueueAtOwn(BweStation station, Truck truck, VehicleQueueJobFactory jobs) {
        if (station.Crews.nextFor(truck) is not BweMachine machine) return false;
        truck.EnqueueJob(jobs.CreateJobForVehicleOwnedQueue(truck, machine.Excavator.TruckQueue));
        return true;
    }
}
