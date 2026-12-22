using System.Collections.Generic;
using Mafi;
using Mafi.Core;
using Mafi.Core.Terrain;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Unity;
using UnityEngine;
using UnityEngine.Rendering;

namespace BucketWheelExcavator;

/// <summary>
/// Draws the cable of one slot, see <see cref="BweCable"/>: a mesh for the part that lies still, and a short one from there
/// to the reel of the machine, made anew while that moves. A new cable grows out of the substation, an old one goes back.
/// </summary>
internal sealed class BweCableVisual {
    /// <summary>Metres between two rings of the tube, and its radius: thicker than a real one, or nobody would see it.</summary>
    internal const float Spacing = 2f, Radius = 0.2f;
    private const float TextureLength = 9f, GrowSpeed = 45f, LaneWidth = 0.75f;
    /// <summary>So many rings at the end belong to the moving part.</summary>
    private const int Loose = 5;
    private const int LookTicks = 15;
    /// <summary>The guide behind the reel and the bottom of the reel, metres from the middle of the machine: REEL_P in build_bwe.py.</summary>
    private static readonly Vector3 s_guide = new Vector3(-9f, 0.89f, 0f), s_reel = new Vector3(-7.5f, 0.87f, 0f);

    private readonly BweStation m_station;
    private readonly int m_slot;
    private readonly TerrainManager m_terrain;
    private readonly Material m_material;
    private readonly GameObject m_lying, m_loose;
    private readonly Mesh m_lyingMesh, m_looseMesh;
    private readonly BweTube m_lyingTube = new BweTube(), m_looseTube = new BweTube();

    // of the simulation
    private int m_version = -1, m_ticks;
    private Vector3[] m_made;
    private bool m_isNew;
    private Excavator m_excavatorNext;
    // handed over
    private Vector3[] m_points;                 // null: no cable
    private Excavator m_excavator;
    private bool m_changed;

    private float m_length, m_shown = -1f;      // metres
    private Vector3 m_lastGuide;
    private int m_ringsDrawn;

    internal BweCableVisual(BweStation station, int slot, TerrainManager terrain, Material material, int layer) {
        m_station = station;
        m_slot = slot;
        m_terrain = terrain;
        m_material = material;
        m_lying = make("BweCable" + (slot + 1), layer, out m_lyingMesh);
        m_loose = make("BweCableEnd" + (slot + 1), layer, out m_looseMesh);
        SimEndUpdate();                                             // a game loaded while paused has no first step
        SyncUpdate();
    }

    private GameObject make(string name, int layer, out Mesh mesh) {
        var o = new GameObject(name) { layer = layer };
        mesh = new Mesh { name = name };
        mesh.MarkDynamic();
        o.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = o.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = m_material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;         // it lies on the ground
        o.SetActive(false);
        return o;
    }

    internal void Destroy() {
        Object.Destroy(m_lying);
        Object.Destroy(m_loose);
        Object.Destroy(m_lyingMesh);
        Object.Destroy(m_looseMesh);
    }

    internal void SimEndUpdate() {
        BweMachine machine = m_station.Machines[m_slot];
        BweCable cable = machine?.Cable;
        m_excavatorNext = machine?.Excavator;
        if (cable == null || cable.Points.Count == 0) {
            m_isNew |= m_made != null;
            m_made = null;
            m_version = -1;
            return;
        }
        // the ground under it changes too: the machines dig there
        bool moved = cable.Version != m_version;
        if (!moved && ++m_ticks < LookTicks) return;
        m_version = cable.Version;
        m_ticks = 0;
        Vector3[] made = Shape(m_station, m_slot, m_terrain);
        if (!moved && same(made, m_made)) return;
        m_made = made;
        m_isNew = true;
    }

    private static bool same(Vector3[] a, Vector3[] b) {
        if (b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (Mathf.Abs(a[i].y - b[i].y) > 0.03f) return false;
        return true;
    }

    internal void SyncUpdate() {
        m_excavator = m_excavatorNext;
        if (!m_isNew) return;
        m_isNew = false;
        m_changed = m_made != null;
        m_points = m_made;
    }

    internal void RenderUpdate(GameTime time) {
        if (m_changed) {
            m_changed = false;
            drawLying();
        }
        if (m_shown < 0f) m_shown = m_points != null ? float.MaxValue : 0f;             // was there already when the game was loaded
        if (m_length <= 0f) return;
        float step = time.IsGamePaused ? 0f : GrowSpeed * Time.deltaTime * time.GameSpeedMult;
        if (m_points == null) m_shown = Mathf.Min(m_shown, m_length) - step;
        else m_shown = Mathf.Min(m_shown + step, float.MaxValue);
        if (m_points == null && m_shown <= 0f) {
            m_lying.SetActive(false);
            m_loose.SetActive(false);
            m_length = 0f;
            m_shown = 0f;
            return;
        }
        int rings = m_lyingTube.RingsWithin(m_shown);
        if (rings != m_ringsDrawn) {
            m_ringsDrawn = rings;
            m_lyingMesh.SetTriangles(m_lyingTube.Triangles, 0, BweTube.IndicesFor(rings), 0, false);
        }
        bool whole = m_points != null && m_shown >= m_length;
        if (whole) m_shown = float.MaxValue;                        // from now on it follows the machine at once
        drawLoose(whole);
    }

    private void drawLying() {
        Vector3 origin = m_points[0];
        int count = Mathf.Max(2, m_points.Length - Loose + 1);
        m_lyingTube.Clear();
        for (int i = 0; i < count; i++) m_lyingTube.Add(m_points[i] - origin);
        m_lyingTube.Build(Radius, 0f, TextureLength, i => i + 1 < m_points.Length ? m_points[i + 1] - origin : (Vector3?)null);
        m_length = m_lyingTube.Length;
        m_lyingMesh.Clear();
        m_lyingMesh.SetVertices(m_lyingTube.Vertices);
        m_lyingMesh.SetNormals(m_lyingTube.Normals);
        m_lyingMesh.SetTangents(m_lyingTube.Tangents);
        m_lyingMesh.SetUVs(0, m_lyingTube.Uvs);
        m_ringsDrawn = m_lyingTube.Rings;
        m_lyingMesh.SetTriangles(m_lyingTube.Triangles, 0, BweTube.IndicesFor(m_ringsDrawn), 0, true);
        m_lying.transform.position = origin;
        m_lying.SetActive(true);
        m_lastGuide = Vector3.negativeInfinity;                     // the end has to fit
    }

    private void drawLoose(bool visible) {
        Transform machine = visible && m_excavator != null ? BweAnimation.RootOf(m_excavator) : null;
        if (machine == null || !machine.gameObject.activeInHierarchy) {
            m_loose.SetActive(false);
            m_lastGuide = Vector3.negativeInfinity;
            return;
        }
        Vector3 guide = machine.TransformPoint(s_guide);
        if ((guide - m_lastGuide).sqrMagnitude < 0.0004f) return;
        m_lastGuide = guide;
        List<Vector3> line = LooseEnd(m_points, machine.TransformPoint(s_reel), guide, m_terrain);
        Vector3 origin = line[0];
        m_looseTube.Clear();
        foreach (Vector3 p in line) m_looseTube.Add(p - origin);
        m_looseTube.Build(Radius, m_length, TextureLength, null);
        m_looseMesh.Clear();
        m_looseMesh.SetVertices(m_looseTube.Vertices);
        m_looseMesh.SetNormals(m_looseTube.Normals);
        m_looseMesh.SetTangents(m_looseTube.Tangents);
        m_looseMesh.SetUVs(0, m_looseTube.Uvs);
        m_looseMesh.SetTriangles(m_looseTube.Triangles, 0, BweTube.IndicesFor(m_looseTube.Rings), 0, true);
        m_loose.transform.position = origin;
        m_loose.SetActive(true);
    }

    // ---- shape ---------------------------------------------------------------------------------------------------------

    /// <summary>From where the lying part ends over the ground up to the guide and the reel.</summary>
    internal static List<Vector3> LooseEnd(Vector3[] points, Vector3 reel, Vector3 guide, TerrainManager terrain) {
        Vector3 back = guide - reel;
        back.y = 0f;
        Vector3 ground = guide + back.normalized * 1.6f;
        ground.y = Mathf.Min(heightAt(terrain, ground.x, ground.z), guide.y - 0.1f);
        int from = Mathf.Max(1, points.Length - Loose);
        var line = new List<Vector3> { points[from] };
        for (int i = from + 1; i < points.Length; i++) {
            Vector3 p = points[i];
            if ((new Vector2(p.x, p.z) - new Vector2(ground.x, ground.z)).sqrMagnitude > 1.5f * 1.5f) line.Add(p);
        }
        line.Add(ground);
        line.Add(guide);
        line.Add(reel);
        for (int pass = 0; pass < 2; pass++) line = cutCorners(line);
        return line;
    }

    private static List<Vector3> cutCorners(List<Vector3> line) {
        var cut = new List<Vector3> { line[0] };
        for (int i = 0; i < line.Count - 1; i++) {
            if (i > 0) cut.Add(Vector3.Lerp(line[i], line[i + 1], 0.25f));
            if (i < line.Count - 2) cut.Add(Vector3.Lerp(line[i], line[i + 1], 0.75f));
        }
        cut.Add(line[line.Count - 1]);
        return cut;
    }

    /// <summary>The cable on the ground, in metres of the scene, a point every two metres. It does not lie quite straight.</summary>
    internal static Vector3[] Shape(BweStation station, int slot, TerrainManager terrain) {
        var line = new List<Vector2>();
        foreach (Tile2f p in station.CableStart(slot)) line.Add(flat(p));
        int fixedPoints = line.Count;
        foreach (Tile2f p in station.Machines[slot].Cable.Points) line.Add(flat(p));
        line = evenly(line, 4f);
        for (int pass = 0; pass < 2; pass++) line = cutCorners(line);
        line = evenly(line, Spacing);
        var shape = new Vector3[line.Count];
        float side = (slot - 1.5f) * LaneWidth;
        for (int i = 0; i < line.Count; i++) {
            // side by side with the other cables, and a little wavy, but not at the drum and at the machine
            float free = Mathf.Clamp01((i * Spacing - 14f * fixedPoints) / 20f) * Mathf.Clamp01((line.Count - 1 - i) * Spacing / 24f);
            Vector2 p = line[i], along = (line[Mathf.Min(i + 1, line.Count - 1)] - line[Mathf.Max(i - 1, 0)]).normalized;
            float wave = 0.55f * Mathf.Sin(0.105f * p.x + 0.067f * p.y + slot * 1.7f) + 0.35f * Mathf.Sin(0.19f * p.y - 0.13f * p.x + slot * 2.9f);
            p += new Vector2(-along.y, along.x) * (free * (side + wave));
            Vector2 half = along * (Spacing / 2f);
            float height = Mathf.Max(heightAt(terrain, p.x, p.y), (heightAt(terrain, p.x - half.x, p.y - half.y) + heightAt(terrain, p.x + half.x, p.y + half.y)) / 2f);
            // the slabs of the station and its substations lie a little above the ground
            if (i * Spacing < 6f) height += 0.2f;
            shape[i] = new Vector3(p.x, height, p.y);
        }
        return shape;
    }

    private static Vector2 flat(Tile2f p) => new Vector2(p.X.ToFloat() * 2f, p.Y.ToFloat() * 2f);

    private static float heightAt(TerrainManager terrain, float x, float z) =>
        terrain.GetHeightOrDefault(new Tile2f((x / 2f).ToFix32(), (z / 2f).ToFix32())).Value.ToFloat() * 2f + Radius * 0.6f;

    private static List<Vector2> cutCorners(List<Vector2> line) {
        var cut = new List<Vector2> { line[0] };
        for (int i = 0; i < line.Count - 1; i++) {
            if (i > 0) cut.Add(Vector2.Lerp(line[i], line[i + 1], 0.25f));
            if (i < line.Count - 2) cut.Add(Vector2.Lerp(line[i], line[i + 1], 0.75f));
        }
        cut.Add(line[line.Count - 1]);
        return cut;
    }

    private static List<Vector2> evenly(List<Vector2> line, float spacing) {
        var even = new List<Vector2> { line[0] };
        float left = spacing;
        for (int i = 1; i < line.Count; i++) {
            Vector2 from = line[i - 1], to = line[i];
            float length = (to - from).magnitude, at = left;
            for (; at <= length; at += spacing) even.Add(Vector2.Lerp(from, to, at / length));
            left = at - length;
        }
        if ((even[even.Count - 1] - line[line.Count - 1]).magnitude > spacing * 0.4f || even.Count < 2) even.Add(line[line.Count - 1]);
        else even[even.Count - 1] = line[line.Count - 1];
        return even;
    }
}

/// <summary>A tube around a line of points: only numbers, so it can be tried without the game.</summary>
internal sealed class BweTube {
    private const int Sides = 7;

    private readonly List<Vector3> m_line = new List<Vector3>();
    private readonly List<float> m_at = new List<float>();
    internal readonly List<Vector3> Vertices = new List<Vector3>(), Normals = new List<Vector3>();
    internal readonly List<Vector4> Tangents = new List<Vector4>();
    internal readonly List<Vector2> Uvs = new List<Vector2>();
    /// <summary>For at least all rings there are; it only grows.</summary>
    internal readonly List<int> Triangles = new List<int>();

    internal int Rings => m_line.Count;
    internal float Length => m_at.Count == 0 ? 0f : m_at[m_at.Count - 1];

    internal static int IndicesFor(int rings) => Mathf.Max(0, rings - 1) * Sides * 6;

    internal void Clear() => m_line.Clear();
    internal void Add(Vector3 point) => m_line.Add(point);

    internal int RingsWithin(float length) {
        if (length >= Length) return Rings;
        int i = m_at.BinarySearch(length);
        return i >= 0 ? i + 1 : ~i;
    }

    /// <summary><paramref name="next"/>: the point behind the last one, so that two tubes meet without an edge.</summary>
    internal void Build(float radius, float from, float textureLength, System.Func<int, Vector3?> next) {
        Vertices.Clear();
        Normals.Clear();
        Tangents.Clear();
        Uvs.Clear();
        m_at.Clear();
        float at = 0f;
        for (int i = 0; i < m_line.Count; i++) {
            Vector3 before = m_line[Mathf.Max(i - 1, 0)], behind = i + 1 < m_line.Count ? m_line[i + 1] : next?.Invoke(i) ?? m_line[i];
            if (i > 0) at += (m_line[i] - before).magnitude;
            m_at.Add(at);
            Vector3 along = (behind - before).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, along);
            right = right.sqrMagnitude < 0.0001f ? Vector3.right : right.normalized;
            Vector3 up = Vector3.Cross(along, right);
            for (int s = 0; s <= Sides; s++) {
                float a = 2f * Mathf.PI * s / Sides;
                Vector3 normal = right * Mathf.Cos(a) + up * Mathf.Sin(a);
                Vertices.Add(m_line[i] + normal * radius);
                Normals.Add(normal);
                Tangents.Add(new Vector4(along.x, along.y, along.z, 1f));
                Uvs.Add(new Vector2((from + at) / textureLength, (float)s / Sides));
            }
        }
        for (int ring = Triangles.Count / (Sides * 6); ring < m_line.Count - 1; ring++)
            for (int s = 0; s < Sides; s++) {
                int a = ring * (Sides + 1) + s, b = a + Sides + 1;
                Triangles.Add(a);
                Triangles.Add(a + 1);
                Triangles.Add(b);
                Triangles.Add(b);
                Triangles.Add(a + 1);
                Triangles.Add(b + 1);
            }
    }
}
