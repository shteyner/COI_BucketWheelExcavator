using System;
using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Unity;
using UnityEngine;

namespace BucketWheelExcavator;

/// <summary>
/// The bundle cannot carry the shaders of the game, so its materials "BWE_name" only hold textures. Here these go onto
/// copies of the materials of the Mega excavator: its tracks for whatever runs (tracks, belts), its body for the rest.
/// </summary>
internal static class BweMaterials {
    private const string SourcePrefab = "Assets/Base/Vehicles/ExcavatorT3.prefab";
    private const string Prefix = "BWE_";
    private const string BodyMap = "_MetalEmissSmoothMap", TrackMap = "_MetallicGlossMap";
    private static readonly string[] s_running = { "BWE_track", "BWE_belt" };

    private static readonly Dictionary<string, Material> s_made = new Dictionary<string, Material>();
    private static AssetsDb s_assets;
    private static Material s_body, s_track;

    /// <summary>Before the game sets up lights and tracks: it looks for the properties of its own shaders.</summary>
    internal static void Dress(GameObject machine, AssetsDb assets) {
        use(assets);
        if (s_body == null || s_track == null) return;
        foreach (Renderer r in machine.GetComponentsInChildren<Renderer>(true)) {
            Material[] all = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < all.Length; i++) {
                if (all[i] == null || !all[i].name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                all[i] = made(all[i]);
                changed = true;
            }
            if (changed) r.sharedMaterials = all;
        }
    }

    private static void use(AssetsDb assets) {
        if (s_assets == assets) return;                         // or another game was loaded
        s_assets = assets;
        s_made.Clear();
        findSources(assets);
    }

    /// <summary>Black rubber with a yellow band every few metres, on the material of the body.</summary>
    internal static Material Cable(AssetsDb assets) {
        use(assets);
        const string name = "BweCable";
        if (s_made.TryGetValue(name, out Material m) && m != null) return m;
        if (s_body == null) return null;
        const int length = 128;
        var colour = new Texture2D(length, 1, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        var pixels = new Color32[length];
        for (int i = 0; i < length; i++) pixels[i] = i < length / 8 ? new Color32(214, 150, 26, 255) : new Color32(27, 27, 29, 255);
        colour.SetPixels32(pixels);
        colour.Apply(true, true);
        // metal, glow, nothing, smoothness, as model/tex/to_unity.py has them
        var map = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { name = name + "Map" };
        map.SetPixels32(new[] { new Color32(0, 0, 0, 80) });
        map.Apply(false, true);
        var bump = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { name = name + "Normal" };
        bump.SetPixels32(new[] { new Color32(255, 128, 128, 128) });
        bump.Apply(false, true);
        m = new Material(s_body) { name = name };
        foreach (KeyValuePair<string, Texture> t in new Dictionary<string, Texture> { ["_MainTex"] = colour, [BodyMap] = map, ["_BumpMap"] = bump }) {
            if (!m.HasProperty(t.Key)) continue;
            m.SetTexture(t.Key, t.Value);
            m.SetTextureScale(t.Key, Vector2.one);
            m.SetTextureOffset(t.Key, Vector2.zero);
        }
        if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
        s_made[name] = m;
        return m;
    }

    private static void findSources(AssetsDb assets) {
        s_body = s_track = null;
        if (assets.TryGetSharedPrefab(SourcePrefab, out GameObject prefab)) {
            Material[] all = prefab.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).ToArray();
            s_body = all.FirstOrDefault(m => m.HasProperty(BodyMap) && m.HasProperty("_EmissionStrength"));
            s_track = all.FirstOrDefault(m => m.HasProperty("_TexOffset"));
        }
        if (s_body == null || s_track == null)
            Log.Error($"BucketWheelExcavator: materials of the Mega excavator not found: body {s_body != null}, tracks {s_track != null}");
        else
            Log.Info($"BucketWheelExcavator: materials from '{s_body.name}' [{s_body.shader.name}] and '{s_track.name}' [{s_track.shader.name}]");
    }

    private static Material made(Material placeholder) {
        if (s_made.TryGetValue(placeholder.name, out Material m)) return m;
        bool running = s_running.Contains(placeholder.name);
        m = new Material(running ? s_track : s_body) { name = "Bwe" + placeholder.name };       // must not look like a placeholder
        setTexture(m, "_MainTex", placeholder, "_MainTex");
        setTexture(m, "_BumpMap", placeholder, "_BumpMap");
        setTexture(m, running ? TrackMap : BodyMap, placeholder, "_MetallicGlossMap");
        if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
        s_made[placeholder.name] = m;
        return m;
    }

    private static void setTexture(Material to, string slot, Material from, string fromSlot) {
        Texture texture = from.HasProperty(fromSlot) ? from.GetTexture(fromSlot) : null;
        if (texture == null || !to.HasProperty(slot)) {
            Log.Warning($"BucketWheelExcavator: texture {fromSlot} of {from.name} has no place: {slot}");
            return;
        }
        to.SetTexture(slot, texture);
        to.SetTextureScale(slot, Vector2.one);
        to.SetTextureOffset(slot, Vector2.zero);
    }
}
