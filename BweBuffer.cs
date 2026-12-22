using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Jobs;

namespace BucketWheelExcavator;

/// <summary>
/// The machine holds several cuts, so the wheel goes on while the trucks change. The vanilla job empties the bucket after
/// every cut and throws its content away at the end of the job; here it unloads only when the next cut has no room, and the
/// content stays for the next job. When there is no next job, a truck takes the rest.
/// </summary>
internal static class BweBuffer {
    internal const int BitesPerCut = 5;
    private const int Bite = 8;
    private const int Cut = Bite * BitesPerCut;
    internal const int Capacity = 3 * Cut;
    /// <summary>The loading belt: three times faster than the wheel, to empty the buffer into the next truck.</summary>
    internal const int BeltPerTick = 3;

    private static readonly AccessTools.FieldRef<Excavator, bool> s_unload =
        AccessTools.FieldRefAccess<Excavator, bool>("m_forceUnloadToTruck");

    private static bool s_limitBite;

    internal static void Apply(Harmony harmony) {
        HarmonyMethod own(string name) => new HarmonyMethod(typeof(BweBuffer), name);
        harmony.Patch(BwePatches.Method(typeof(MiningJob), "handleDecideMiningOnReachableTile"), transpiler: own(nameof(UnloadWhenFull)));
        // No transpiler here: Auto Terrain Designations looks for the same call in this method and gives up without it.
        harmony.Patch(BwePatches.Method(typeof(Excavator), nameof(Excavator.ClearCargoImmediately)), prefix: own(nameof(KeepCargo)));
        harmony.Patch(BwePatches.Method(typeof(MiningJob), "cleanup"), prefix: own(nameof(EndStarts)), finalizer: own(nameof(EndEnds)));
        harmony.Patch(BwePatches.Method(typeof(Excavator), "MineMixedAt"), prefix: own(nameof(BiteStarts)), finalizer: own(nameof(BiteEnds)));
        Type tracker = typeof(Excavator).Assembly.GetType("Mafi.Core.Vehicles.Excavators.PartialMinedProductTracker", throwOnError: true);
        harmony.Patch(BwePatches.Method(tracker, "Reset"), prefix: own(nameof(LimitBite)));
        harmony.Patch(BwePatches.Method(typeof(ExcavatorJobProvider), "tryEnqueueCleaningJobIfNotClean"), prefix: own(nameof(UnloadRest)));
    }

    private static bool isOwn(Excavator excavator) => excavator.Prototype.Id == BweIds.Excavator;

    /// <summary>No room for one more cut; for vanilla excavators: anything in the bucket.</summary>
    private static bool MustUnload(Excavator excavator) =>
        isOwn(excavator) ? excavator.TotalCargoQuantity.Value > Capacity - Cut : excavator.IsNotEmpty;

    private static bool CanCut(Excavator excavator) => !MustUnload(excavator);

    /// <summary>While unloading: may the wheel start again? Without work the machine is emptied to the end.</summary>
    internal static bool MayGoOn(Excavator excavator) {
        if (excavator.IsEmpty) return true;
        if (!excavator.HasJobs || MustUnload(excavator)) return false;
        s_unload(excavator) = false;
        return true;
    }

    // The end of a mining job: the content stays for the next job, and the next job is mostly beside this one, so the upper
    // part does not turn forwards in between.
    private static bool s_jobEnds;

    private static void EndStarts(Excavator ___m_excavator, out Tile2f? __state) {
        s_jobEnds = ___m_excavator != null && isOwn(___m_excavator);
        __state = s_jobEnds ? ___m_excavator.CabinTarget : null;
    }

    private static void EndEnds(Excavator ___m_excavator, Tile2f? __state) {
        s_jobEnds = false;
        if (__state is Tile2f target) ___m_excavator.SetCabinTarget(target);
    }

    private static bool KeepCargo(Excavator __instance) => !s_jobEnds || !isOwn(__instance) || __instance.IsEmpty;

    private static IEnumerable<CodeInstruction> UnloadWhenFull(IEnumerable<CodeInstruction> instructions) =>
        replace(replace(instructions, "get_IsNotEmpty", nameof(MustUnload)), "get_IsEmpty", nameof(CanCut));

    /// <summary>The only call of a method of the excavator goes to a method of this class.</summary>
    private static List<CodeInstruction> replace(IEnumerable<CodeInstruction> code, string from, string to) {
        MethodInfo old = BwePatches.Method(typeof(Excavator), from), own = AccessTools.Method(typeof(BweBuffer), to);
        var result = new List<CodeInstruction>(code);
        int n = 0;
        foreach (CodeInstruction c in result) {
            if (!c.Calls(old)) continue;
            c.opcode = OpCodes.Call;
            c.operand = own;
            n++;
        }
        return n == 1 ? result : throw new InvalidOperationException($"{from}: {n} calls instead of one, the game has changed");
    }

    // The belt takes rock away between the bites, so free room alone would not limit what a cut brings.
    private static void BiteStarts(Excavator __instance) => s_limitBite = isOwn(__instance);
    private static void BiteEnds() => s_limitBite = false;

    private static void LimitBite(ref Quantity maxCapacity) {
        if (s_limitBite) maxCapacity = maxCapacity.Min(new Quantity(Bite));
    }

    /// <summary>No more work: the vanilla cleaning would throw the cargo away, so a truck is called for it first.</summary>
    private static bool UnloadRest(Excavator excavator, ref bool __result) {
        if (!isOwn(excavator) || excavator.IsEmpty) return true;
        excavator.TruckQueue.Enable();
        excavator.UnloadToTruck();
        __result = false;
        return false;
    }
}
