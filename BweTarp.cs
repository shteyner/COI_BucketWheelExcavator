using HarmonyLib;
using Mafi;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Unity;
using UnityEngine;

namespace BucketWheelExcavator;

/// <summary>
/// A part on the bed of a truck: one large load covered with a tarpaulin instead of the small piece the game would show for a
/// single product. The model is build_tarp in model/blender/build_station.py, its origin is the middle of the bed.
/// </summary>
internal static class BweTarp {
    private const string PrefabPath = "Assets/BucketWheelExcavator/BweTarp.prefab";
    private const string Name = "BweTarp";
    /// <summary>The middle of the bed of a T2 truck: FlatBedAttachmentProto.Gfx.ProductOffsetsTruckT2.</summary>
    private static readonly Vector3 s_bed = new Vector3(-0.74f, 1.38f, 0f);

    /// <summary>Set when a game starts.</summary>
    internal static AssetsDb Assets;

    internal static void Apply(Harmony harmony) {
        System.Type bed = System.Type.GetType("Mafi.Unity.Vehicles.FlatBedAttachmentMb, Mafi.Unity", throwOnError: true);
        harmony.Patch(BwePatches.Method(bed, "SyncUpdate"), postfix: new HarmonyMethod(typeof(BweTarp), nameof(Cover)));
        harmony.Patch(BwePatches.Method(bed, "numProductsToRender"), postfix: new HarmonyMethod(typeof(BweTarp), nameof(HideProducts)));
        harmony.Patch(BwePatches.Method(bed, "Reset"), prefix: new HarmonyMethod(typeof(BweTarp), nameof(Uncover)));
    }

    private static bool isPart(Truck truck) => truck != null && truck.IsNotEmpty && truck.Cargo.Product.Id == BweIds.Parts;

    private static void Cover(MonoBehaviour __instance, Truck ___m_truck) {
        bool covered = isPart(___m_truck);
        Transform tarp = __instance.transform.Find(Name);
        if (tarp == null) {
            if (!covered) return;
            tarp = make(__instance);
            if (tarp == null) return;
        }
        if (tarp.gameObject.activeSelf != covered) tarp.gameObject.SetActive(covered);
    }

    private static Transform make(MonoBehaviour bed) {
        if (Assets == null || !Assets.TryGetSharedPrefab(PrefabPath, out GameObject prefab)) return null;
        GameObject tarp = Object.Instantiate(prefab, bed.transform, false);
        tarp.name = Name;
        BweMaterials.Dress(tarp, Assets);
        tarp.transform.localPosition = s_bed;
        return tarp.transform;
    }

    private static void HideProducts(Truck ___m_truck, ref int __result) {
        if (__result > 0 && isPart(___m_truck)) __result = 0;
    }

    /// <summary>The bed goes back to the pool and may carry something else next time.</summary>
    private static void Uncover(MonoBehaviour __instance) {
        Transform tarp = __instance.transform.Find(Name);
        if (tarp != null) tarp.gameObject.SetActive(false);
    }
}
