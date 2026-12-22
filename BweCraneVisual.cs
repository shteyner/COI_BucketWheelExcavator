using System.Collections.Generic;
using Mafi.Core;
using UnityEngine;

namespace BucketWheelExcavator;

/// <summary>
/// The pad of a station: shows the parts that are there. During the assembly the gantry crane takes them one after another and
/// puts them onto the chassis, which stays where it was unloaded, so the machine grows there. Taking a machine apart is the
/// same film backwards. Part1..16 and Mount1..16 come from model/blender/export_bwe.py.
/// </summary>
internal sealed class BweCraneVisual {
    private const int First = BwePad.First;
    /// <summary>Reach of the crane from the middle of the building, metres.</summary>
    private const float MinX = -19f, MaxX = 19f, MinZ = -17.5f, MaxZ = -2.5f, MaxHook = 12.4f;
    /// <summary>From the origin of the hook up to the end of the ropes, metres: build_gantry in model/blender/build_station.py.</summary>
    private const float RopesEnd = 1.3f;
    private const float Return = BwePad.Return;

    /// <summary>One part: how it lies, where it goes, and the middle of its top in both places.</summary>
    private struct Load {
        internal GameObject Whole;
        internal Transform Body;
        internal Vector3 Middle, From, To;                // middle of the mesh in its own space, and in the station's
        internal Quaternion Lying, Mounted;
        internal float FromTop, ToTop;                    // from the middle to the top
        internal float Hover;                             // height of the middle on the way
    }

    private readonly BwePad m_pad;
    private readonly Load[] m_loads = new Load[BwePad.Parts];
    private readonly Transform m_gantry, m_trolley, m_hook, m_ropes;
    private readonly Vector3 m_rest;                      // of the hook, in the station's space
    private int m_here, m_hereNext, m_hereShown = -1;
    private float m_progress, m_progressNext, m_shown = -1f;

    internal BweCraneVisual(BwePad pad, Transform root) {
        m_pad = pad;
        m_gantry = find(root, "Gantry");
        m_trolley = find(m_gantry, "Trolley");
        m_hook = find(m_trolley, "Hook");
        m_ropes = find(m_trolley, "Ropes");
        m_rest = m_gantry.localPosition + m_trolley.localPosition + m_hook.localPosition;
        for (int i = 0; i < m_loads.Length; i++) {
            Transform whole = find(root, "Part" + (i + 1)), mount = find(root, "Mount" + (i + 1));
            Transform body = find(whole, "Part" + (i + 1) + "Part");
            Bounds mesh = body.GetComponent<MeshFilter>().sharedMesh.bounds;
            var load = new Load { Whole = whole.gameObject, Body = body, Middle = mesh.center, Lying = body.localRotation, Mounted = mount.localRotation };
            load.From = body.localPosition + load.Lying * mesh.center;
            load.To = mount.localPosition + load.Mounted * mesh.center;
            load.FromTop = halfHeight(load.Lying, mesh.extents);
            load.ToTop = halfHeight(load.Mounted, mesh.extents);
            load.Hover = Mathf.Max(load.From.y, load.To.y) + 0.7f;
            m_loads[i] = load;
        }
        SimEndUpdate();                                             // a game loaded while paused has no first step
        SyncUpdate();
    }

    private static Transform find(Transform parent, string name) => parent.Find(name) ?? throw new KeyNotFoundException(name + " in " + parent.name);

    private static float halfHeight(Quaternion turn, Vector3 half) =>
        Mathf.Abs((turn * Vector3.right).y) * half.x + Mathf.Abs((turn * Vector3.up).y) * half.y + Mathf.Abs((turn * Vector3.forward).y) * half.z;

    internal void SimEndUpdate() {
        int here = 0;
        for (int i = 0; i < BwePad.Parts; i++)
            if (m_pad.IsHere(i)) here |= 1 << i;
        m_hereNext = here;
        m_progressNext = m_pad.Progress;
    }

    internal void SyncUpdate() {
        m_here = m_hereNext;
        m_progress = m_progressNext;
    }

    internal void RenderUpdate(GameTime time) {
        if (m_here != m_hereShown) {
            for (int i = 0; i < m_loads.Length; i++) m_loads[i].Whole.SetActive((m_here >> i & 1) != 0);
            m_hereShown = m_here;
        }
        if (time.IsGamePaused && m_shown >= 0f) return;
        // ten steps a second in the simulation, smooth here
        float p = m_shown < 0f || Mathf.Abs(m_progress - m_shown) > 0.03f ? m_progress
            : Mathf.MoveTowards(m_shown, m_progress, 1.1f * Time.deltaTime * time.GameSpeedMult * 10f / BwePad.AssemblyTicks);
        if (p == m_shown) return;
        m_shown = p;
        show(p);
    }

    private void show(float progress) {
        int count = m_loads.Length - First;
        float t = progress / (1f - Return) * count;
        int now = Mathf.Min(First + (int)t, m_loads.Length);        // the part in work; past the last one: on the way back
        for (int i = First; i < m_loads.Length; i++)
            if (i != now) place(m_loads[i], i < now ? m_loads[i].To : m_loads[i].From, i < now ? 1f : 0f);
        if (progress <= 0f) {
            moveCrane(m_rest);
            return;
        }
        Vector3 start = now == First ? m_rest : above(m_loads[now - 1].To);
        if (now == m_loads.Length) {
            moveCrane(Vector3.Lerp(start, m_rest, smooth(0f, 1f, (progress - 1f + Return) / Return)));
            return;
        }
        Load load = m_loads[now];
        float f = t - (now - First);
        if (f < 0.35f) {                                            // to the part, the hook goes down at the end
            place(load, load.From, 0f);
            Vector3 hook = Vector3.Lerp(start, above(load.From), smooth(0f, 0.24f, f));
            hook.y = Mathf.Lerp(hook.y, load.From.y + load.FromTop, smooth(0.24f, 0.35f, f));
            moveCrane(hook);
        } else if (f < 0.93f) {                                     // up, across, down
            float across = smooth(0.46f, 0.8f, f);
            Vector3 middle = Vector3.Lerp(load.From, load.To, across);
            middle.y = f < 0.5f ? Mathf.Lerp(load.From.y, load.Hover, smooth(0.35f, 0.5f, f)) : Mathf.Lerp(load.Hover, load.To.y, smooth(0.8f, 0.93f, f));
            place(load, middle, across);
            middle.y += Mathf.Lerp(load.FromTop, load.ToTop, across);
            moveCrane(middle);
        } else {                                                    // the hook lets go
            place(load, load.To, 1f);
            Vector3 hook = load.To;
            hook.y = Mathf.Lerp(load.To.y + load.ToTop, MaxHook, smooth(0.93f, 1f, f));
            moveCrane(hook);
        }
    }

    private static Vector3 above(Vector3 p) => new Vector3(p.x, MaxHook, p.z);

    private static float smooth(float from, float to, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));

    private static void place(Load load, Vector3 middle, float turn) {
        Quaternion q = Quaternion.Slerp(load.Lying, load.Mounted, turn);
        load.Body.localRotation = q;
        load.Body.localPosition = middle - q * load.Middle;
    }

    /// <summary>The hook to this place of the station; the end places of the crane may be a little short of it.</summary>
    private void moveCrane(Vector3 hook) {
        Vector3 g = m_gantry.localPosition, t = m_trolley.localPosition, h = m_hook.localPosition, r = m_ropes.localScale;
        g.x = Mathf.Clamp(hook.x, MinX, MaxX);
        t.z = Mathf.Clamp(hook.z, MinZ, MaxZ) - g.z;
        h.y = Mathf.Min(hook.y, MaxHook) - g.y - t.y;
        r.y = m_ropes.localPosition.y - h.y - RopesEnd;
        m_gantry.localPosition = g;
        m_trolley.localPosition = t;
        m_hook.localPosition = h;
        m_ropes.localScale = r;
    }
}
