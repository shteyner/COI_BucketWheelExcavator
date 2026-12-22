using Mafi.Core.Prototypes;
using Mafi.Localization;

namespace BucketWheelExcavator;

/// <summary>
/// Every text of the mod a player sees. The game wants the ID of the mod in front of theirs; the translations are in
/// Translations/(language).json.
/// </summary>
internal static class BweStrings {
    private const string P = "BucketWheelExcavator.";

    private static Proto.Str proto(string id, string name, string description, string comment) =>
        new Proto.Str(Loc.Str(P + id + "__name", name, "name of " + comment), Loc.Str(P + id + "__desc", description, "description of " + comment));

    internal static readonly Proto.Str Excavator = proto("Excavator", "Bucket wheel excavator",
        "Electric excavator that works within the reach of the power cable of its station. The depot makes its parts, trucks bring"
        + " them to a station with a free substation, and it is put together there.", "a large electric excavator with a bucket wheel");
    internal static readonly Proto.Str Station = proto("Station", "Bucket wheel excavator station",
        "Home of up to four bucket wheel excavators, one for every substation built in its slots. Order the excavator at a"
        + " vehicle depot: trucks (T2) bring its parts to the assembly pad. It digs mining designations within the reach of its cable"
        + " and loads the trucks assigned to the station.", "a building where bucket wheel excavators are put together and which powers them");
    internal static readonly Proto.Str Substation = proto("Substation", "Excavator substation",
        "Module of the bucket wheel excavator station. Each one powers one excavator. If it is removed, its excavator comes back to the station and is taken apart.",
        "a module of the bucket wheel excavator station");
    internal static readonly Proto.Str Cables = proto("Cables", "Durable cables", "Longer cables for the bucket wheel excavators.",
        "a research that can be repeated: the cables of the bucket wheel excavators get longer");
    internal static readonly LocStr2 CablesBonus = Loc.Str2(P + "Cables__bonus", "+{0} m ({1} tiles) to the reach of bucket wheel excavator cables",
        "effect of the research 'Durable cables', for example +50 m (25 tiles)");
    internal static readonly LocStr PartsName = Loc.Str(P + "Parts__name", "Bucket wheel excavator parts", "name of a product: parts of a bucket wheel excavator on the way to its station");

    internal static readonly LocStr Vacant = Loc.Str(P + "Vacant", "Empty", "state of a substation whose excavator the player has had taken apart, no new one is wanted; short");
    internal static readonly LocStr Dismantling = Loc.Str(P + "Dismantling", "To be taken apart", "state of an excavator that drives back to its station, where the crane will take it apart; short");
    internal static readonly LocStr TakeApart = Loc.Str(P + "TakeApart", "Take apart", "button: the excavator comes back to its station and is taken apart; short");
    internal static readonly LocStr TakeApartTooltip = Loc.Str(P + "TakeApart__tooltip",
        "The excavator comes back to the station, the crane takes it apart, and trucks (T2) carry its parts to the vehicle depot. A new excavator can be put together from them, or they can be recycled there."
        + " To get only the materials at once, use the scrap button of the excavator itself.", "explains the button 'Take apart'");
    internal static readonly LocStr Keep = Loc.Str(P + "Keep", "Keep", "button: the excavator on its way to be taken apart goes on working instead; short");
    internal static readonly LocStr Assemble = Loc.Str(P + "Assemble", "Assemble", "button: an excavator is wanted at this empty substation again; short");
    internal static readonly LocStr AssembleTooltip = Loc.Str(P + "Assemble__tooltip",
        "Trucks (T2) bring the parts that lie in the vehicle depots. If there are none, order an excavator at a depot.", "explains the button 'Assemble'");
    internal static readonly LocStr Disassembly = Loc.Str(P + "Disassembly", "Disassembly", "the excavator is being taken apart, shown after a percentage");
    internal static readonly LocStr1 PartsLeft = Loc.Str1(P + "PartsLeft", "Parts to carry to the depot: {0}", "how many parts of a dismantled excavator still wait for trucks, {0} is a number");
    internal static readonly LocStr NoDepot = Loc.Str(P + "NoDepot", "No vehicle depot for the parts", "the parts of a dismantled excavator wait, as there is no vehicle depot that takes them");
    internal static readonly LocStr Depot = Loc.Str(P + "Depot", "Depot for parts", "label before a list of vehicle depots: where the parts of a dismantled excavator go");
    internal static readonly LocStr DepotTooltip = Loc.Str(P + "Depot__tooltip", "Trucks (T2) carry the parts of a dismantled excavator to this vehicle depot.", "explains the choice of a depot");
    internal static readonly LocStr NearestDepot = Loc.Str(P + "NearestDepot", "Nearest", "first entry in a list of vehicle depots");
    internal static readonly LocStr1 PartsHere = Loc.Str1(P + "PartsHere", "Parts in the depot: {0}", "{0} is for example 7 / 16: 16 parts make an excavator");
    internal static readonly LocStr Recycle = Loc.Str(P + "Recycle", "Recycle", "button: turns the parts of excavators in this depot into materials; short");
    internal static readonly LocStr RecycleTooltip = Loc.Str(P + "Recycle__tooltip",
        "Turns all parts of bucket wheel excavators in this depot into materials, as many as for a scrapped vehicle.", "explains the button 'Recycle'");
    internal static readonly LocStr RemovalSubstations = Loc.Str(P + "RemovalSubstations", "Demolition: the substations go first", "state of a station the player has demolished: its modules are removed first");
    internal static readonly LocStr RemovalExcavators = Loc.Str(P + "RemovalExcavators", "Demolition: the excavators are taken apart and carried away", "state of a station the player has demolished: its excavators leave before the building is removed");
    internal static readonly LocStr CancelRemoval = Loc.Str(P + "CancelRemoval", "Cancel demolition", "button: the station the player has demolished stays");

    internal static readonly LocStr2 Cable = Loc.Str2(P + "Cable", "Cable: {0} / {1}", "how far an excavator is from its station and how far its cable reaches, in tiles, for example 87 / 250; short");
    internal static readonly LocStr CableTooltip = Loc.Str(P + "Cable__tooltip",
        "Distance from the station to the excavator, in tiles. It digs only within the reach of its cable: the orange circle on the map.", "explains the distance shown for an excavator");

    internal static readonly LocStr Slots = Loc.Str(P + "Slots", "Excavators", "title of a panel with the state of the excavators of a station, one for every substation");
    internal static readonly LocStr NoSubstation = Loc.Str(P + "NoSubstation", "No substation", "state of a slot of the excavator station: no substation has been built there; short");
    internal static readonly LocStr NoExcavator = Loc.Str(P + "NoExcavator", "No excavator", "state of a substation that has no excavator yet; short");
    internal static readonly LocStr Unassigned = Loc.Str(P + "Unassigned", "Unassigned", "state of an excavator the player has taken off the work of its station; short");
    internal static readonly LocStr Leaving = Loc.Str(P + "Leaving", "Being scrapped", "state of an excavator that drives back to its station to be scrapped there; short");
    internal static readonly LocStr NoRoom = Loc.Str(P + "NoRoom", "No room in the mine", "state of an excavator that waits because the others and their trucks take all the room at the rock face; short");
    internal static readonly LocStr SlotsTooltip = Loc.Str(P + "Slots__tooltip",
        "Every substation powers one excavator. Order it at a vehicle depot: trucks (T2) that are not assigned to this station bring its parts, and it is put together on the assembly pad."
        + " No room in the mine: the others take all the room at the rock face. The excavator starts once they have dug the mine wide enough; a wide ramp or a second one helps.",
        "explains how to get another excavator, and the state 'No room in the mine'");
    internal static readonly LocStr Assembly = Loc.Str(P + "Assembly", "Assembly", "the excavator is being put together, shown after a percentage");
    internal static readonly LocStr1 Parts = Loc.Str1(P + "Parts", "Parts delivered: {0}", "how many parts of a new excavator have been delivered, {0} is for example 3 / 16");
}
