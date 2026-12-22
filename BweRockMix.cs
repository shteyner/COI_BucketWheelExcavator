using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Factory;
using Mafi.Core.Products;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Unity.Terrain;
using UnityEngine;

namespace BucketWheelExcavator;

/// <summary>
/// What the last cuts were made of. The game holds dug material as one product "mixed", which has no look of its own; the
/// piles on trucks show its parts, and so do the belts. Not saved: known again after the next cut.
/// </summary>
internal sealed class BweRockMix {
    /// <summary>What remains of the older cuts with every new one: the belts change from rock to ore gradually.</summary>
    private const float Memory = 0.6f;

    /// <summary>One state of the mix, never changed again: it goes from the simulation to the renderer.</summary>
    internal sealed class Shown {
        public ProductProto Product;
        public KeyValuePair<ProductSlimId, Quantity>[] Parts;
        public int Count;
    }

    private static readonly MethodInfo s_prepare =
        Type.GetType("Mafi.Unity.Terrain.MixedLoosePileGfx, Mafi.Unity")?.GetMethod("PrepareForSlots", BindingFlags.Public | BindingFlags.Static);

    private readonly Dictionary<ProductSlimId, float> m_parts = new Dictionary<ProductSlimId, float>();
    private readonly Lyst<ProductQuantity> m_cut = new Lyst<ProductQuantity>();
    private Quantity m_cargoBefore;

    internal Shown Current { get; private set; }

    /// <summary>Every tick, before the cargo goes to a truck.</summary>
    internal void Look(Excavator excavator) {
        Quantity cargo = excavator.TotalCargoQuantity;
        bool more = cargo > m_cargoBefore;
        m_cargoBefore = cargo;
        if (!more || s_prepare == null) return;
        excavator.GetCargoBreakdown(m_cut.ClearAndReturn());
        if (m_cut.IsEmpty) return;
        foreach (ProductSlimId id in m_parts.Keys.ToArray()) {
            m_parts[id] *= Memory;
            if (m_parts[id] < 0.5f) m_parts.Remove(id);
        }
        foreach (ProductQuantity part in m_cut) {
            m_parts.TryGetValue(part.Product.SlimId, out float before);
            m_parts[part.Product.SlimId] = before + part.Quantity.Value;
        }
        var parts = new KeyValuePair<ProductSlimId, Quantity>[Math.Max(m_parts.Count, 8)];
        int n = 0;
        foreach (KeyValuePair<ProductSlimId, float> p in m_parts)
            parts[n++] = new KeyValuePair<ProductSlimId, Quantity>(p.Key, new Quantity(Mathf.CeilToInt(p.Value * 10f)));
        n = (int)s_prepare.Invoke(null, new object[] { parts, n });
        Current = new Shown { Product = excavator.Cargo.Product, Parts = parts, Count = n };
    }

    /// <summary>After the cargo was handed over.</summary>
    internal void Handed(Excavator excavator) => m_cargoBefore = excavator.TotalCargoQuantity;
}

/// <summary>Draws a heap as the game draws the pile on a truck. The class that does it is internal, hence the reflection.</summary>
internal sealed class BweRockGfx {
    private static readonly Type s_type = Type.GetType("Mafi.Unity.Terrain.MixedLoosePileGfx, Mafi.Unity", throwOnError: true);
    private static readonly ConstructorInfo s_new =
        s_type.GetConstructor(new[] { typeof(LooseProductMaterialManager), typeof(Renderer), typeof(LoosePileTextureParams), typeof(bool) })
        ?? throw new MissingMethodException(s_type.Name, "constructor");
    private static readonly MethodInfo s_show = s_type.GetMethod("ShowPrepared") ?? throw new MissingMethodException(s_type.Name, "ShowPrepared");
    private static readonly MethodInfo s_render = s_type.GetMethod("Render") ?? throw new MissingMethodException(s_type.Name, "Render");

    private readonly object m_gfx;
    private BweRockMix.Shown m_shown;

    internal BweRockGfx(LooseProductMaterialManager materials, Renderer renderer) {
        m_gfx = s_new.Invoke(new object[] { materials, renderer, LoosePileTextureParams.Default, false });
    }

    internal bool HasTexture => m_shown != null;

    internal void Show(BweRockMix.Shown mix) {
        if (mix == null || mix == m_shown) return;
        m_shown = mix;
        s_show.Invoke(m_gfx, new object[] { mix.Product, mix.Parts, mix.Count });
        s_render.Invoke(m_gfx, null);
    }
}
