using System;
using Mafi;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Serialization;

namespace BucketWheelExcavator;

/// <summary>
/// Trucks stand in a line: only the first one at the excavator, each other one behind the truck before it. The vanilla
/// queue sends all of them to the excavator itself. Listing the interface again redirects just this one member.
/// </summary>
public sealed class BweTruckQueue : TruckQueue, IVehicleQueueFriend<Truck> {
    public BweTruckQueue(Vehicle owner) : base(owner) { }

    /// <summary>0 for the truck being loaded, -1 for one that does not stand in the line.</summary>
    internal int PlaceOf(Truck truck) {
        for (int i = 0; i < WaitingVehicleJobs.Count; i++)
            if (WaitingVehicleJobs[i].Vehicle == truck) return i;
        return -1;
    }

    /// <summary>The place a waiting truck has or a truck on its way will get, -1 for any other truck.</summary>
    internal int PlaceFor(Truck truck) {
        int place = PlaceOf(truck);
        if (place >= 0) return place;
        for (int i = 0; i < ArrivingVehicleJobs.Count; i++)
            if (ArrivingVehicleJobs[i].Vehicle == truck) return WaitingVehicleJobs.Count + i;
        return -1;
    }

    /// <summary>Sends one truck out of the queue, from any place in it.</summary>
    internal void LetGo(Truck truck) {
        for (int i = 0; i < ArrivingVehicleJobs.Count; i++) {
            if (ArrivingVehicleJobs[i].Vehicle != truck) continue;
            ArrivingVehicleJobs[i].Released();
            ArrivingVehicleJobs.RemoveAt(i);
            return;
        }
        for (int i = 0; i < WaitingVehicleJobs.Count; i++) {
            if (WaitingVehicleJobs[i].Vehicle != truck) continue;
            WaitingVehicleJobs[i].Released();
            WaitingVehicleJobs.PopAt(i);
            return;
        }
    }

    Option<Vehicle> IVehicleQueueFriend<Truck>.GetWaitTargetFor(VehicleQueueJob<Truck> job) {
        Vehicle ahead = null;       // none: wait at the excavator
        for (int i = 0; i < WaitingVehicleJobs.Count; i++) {
            VehicleQueueJob<Truck> other = WaitingVehicleJobs[i];
            if (other == job) break;
            ahead = other.Vehicle;
        }
        return ahead == null ? Option<Vehicle>.None : Option<Vehicle>.Some(ahead);
    }

    // ---- save: no data of its own, but the type must be known ----------------------------------------------------------

    private static readonly Action<object, BlobWriter> s_serialize = (o, w) => ((BweTruckQueue)o).SerializeData(w);
    private static readonly Action<object, BlobReader> s_deserialize = (o, r) => ((BweTruckQueue)o).DeserializeData(r);

    public static void Serialize(BweTruckQueue value, BlobWriter writer) {
        if (writer.TryStartClassSerialization(value)) writer.EnqueueDataSerialization(value, s_serialize);
    }

    public new static BweTruckQueue Deserialize(BlobReader reader) {
        if (reader.TryStartClassDeserialization(out BweTruckQueue obj)) reader.EnqueueDataDeserialization(obj, s_deserialize);
        return obj;
    }
}
