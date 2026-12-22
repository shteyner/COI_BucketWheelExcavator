using System.Collections.Generic;
using Mafi;
using Mafi.Unity.InfoOverlays;
using Mafi.Unity.Terrain;
using UnityEngine;

namespace BucketWheelExcavator;

/// <summary>
/// A belt of the machine: its rubber runs, and the rock rides on it as a heap that looks like the pile on a truck. The heap
/// grows from the loading end, keeps lying on a stopped belt, and runs out when nothing more is loaded.
/// </summary>
internal sealed class BweBeltLoad {
    /// <summary>Metres per second of game time.</summary>
    private const float Speed = 3f;
    /// <summary>Metres per repeat: of the rock, and of the rubber (BELT_TILE in model/blender/export_bwe.py).</summary>
    private const float RockTile = 3.5f, RubberTile = 2f;

    private static readonly int s_texOffset = Shader.PropertyToID("_TexOffset");

    private readonly Renderer m_rubber, m_rock;
    private readonly InfoOverlaySyncedPropertyBlock m_rubberBlock = new InfoOverlaySyncedPropertyBlock();
    private readonly BweRockGfx m_texture;
    private readonly Mesh m_mesh;
    private readonly float m_length;
    private readonly Vector3[] m_vertices = new Vector3[20];
    private readonly Vector2[] m_uv = new Vector2[20];
    private readonly bool[] m_atHead = new bool[20];
    private readonly float[] m_across = new float[20];
    private float m_head, m_tail, m_scroll;

    internal bool HasRock => m_head > 0f;

    /// <summary>
    /// The machine part <paramref name="part"/> holds the rubber and the marks where the heap lies.
    /// <paramref name="bottom"/> and <paramref name="top"/>: half widths of the heap.
    /// </summary>
    internal BweBeltLoad(Transform part, float bottom, float top, LooseProductMaterialManager materials) {
        m_rubber = part.Find(part.name + "Belt").GetComponent<Renderer>();
        Vector3 start = part.Find(part.name + "LoadStart").localPosition;
        Vector3 along = part.Find(part.name + "LoadEnd").localPosition - start;
        Vector3 up = part.Find(part.name + "LoadTop").localPosition - start;
        m_length = along.magnitude;

        var go = new GameObject(part.name + "Rock") { layer = part.gameObject.layer };
        go.transform.SetParent(part, false);
        go.transform.localPosition = start;
        go.transform.localRotation = Quaternion.LookRotation(along, up);
        m_mesh = buildMesh(bottom, top, up.magnitude);
        go.AddComponent<MeshFilter>().sharedMesh = m_mesh;
        m_rock = go.AddComponent<MeshRenderer>();
        m_texture = new BweRockGfx(materials, m_rock);
        m_rock.enabled = false;
    }

    /// <summary>
    /// Every frame. <paramref name="running"/>: the belt moves; <paramref name="loaded"/>: rock keeps coming onto it.
    /// </summary>
    internal void Update(float seconds, bool running, bool loaded, BweRockMix.Shown mix) {
        m_texture.Show(mix);
        if (!running || seconds <= 0f) return;
        float move = Speed * seconds;
        m_scroll = (m_scroll + move) % (RockTile * RubberTile * 100f);

        MaterialPropertyBlock block = m_rubberBlock.ReadFrom(m_rubber);
        block.SetFloat(s_texOffset, m_scroll / RubberTile);
        m_rubber.SetPropertyBlock(block);

        if (loaded && m_tail > 0f) {                            // the heap goes on; the end of an old one far ahead is dropped
            if (m_tail > 3f) m_head = 0f;
            m_tail = 0f;
        }
        m_head = Mathf.Min(m_head + (loaded || m_head > 0f ? move : 0f), m_length);
        if (!loaded && m_head > 0f) m_tail += move;
        if (m_tail >= m_head) m_head = m_tail = 0f;
        bool visible = m_head - m_tail > 0.05f && m_texture.HasTexture;
        if (m_rock.enabled != visible) m_rock.enabled = visible;
        if (!visible) return;
        for (int i = 0; i < m_vertices.Length; i++) {
            float z = m_atHead[i] ? m_head : m_tail;
            m_vertices[i].z = z;
            m_uv[i] = new Vector2(m_across[i], z - m_scroll) / RockTile;
        }
        m_mesh.vertices = m_vertices;
        m_mesh.uv = m_uv;
    }

    /// <summary>A heap of three long faces and two ends; Z is the way of the belt.</summary>
    private Mesh buildMesh(float bottom, float top, float height) {
        var section = new[] { new Vector2(-bottom, 0f), new Vector2(-top, height), new Vector2(top, height), new Vector2(bottom, 0f) };
        float side = Vector2.Distance(section[0], section[1]);
        var across = new[] { 0f, side, side + 2f * top, 2f * side + 2f * top };
        var triangles = new List<int>();
        int n = 0;

        int corner(int k, bool head) {
            m_vertices[n] = new Vector3(section[k].x, section[k].y, head ? 1f : 0f);
            m_across[n] = across[k];
            m_atHead[n] = head;
            return n++;
        }

        void quad(int a, int b, int c, int d, Vector3 outward) {        // a-b at one end, c-d behind them
            Vector3 normal = Vector3.Cross(m_vertices[b] - m_vertices[a], m_vertices[c] - m_vertices[a]);
            triangles.AddRange(Vector3.Dot(normal, outward) >= 0f ? new[] { a, b, c, b, d, c } : new[] { a, c, b, b, c, d });
        }

        for (int f = 0; f < 3; f++) {
            Vector2 mid = (section[f] + section[f + 1]) / 2f;
            quad(corner(f, false), corner(f + 1, false), corner(f, true), corner(f + 1, true), new Vector3(mid.x, mid.y, 0f));
        }
        foreach (bool head in new[] { false, true })
            quad(corner(0, head), corner(1, head), corner(3, head), corner(2, head), new Vector3(0f, 0f, head ? 1f : -1f));

        var mesh = new Mesh { name = "BweBeltLoad" };
        mesh.MarkDynamic();
        mesh.vertices = m_vertices;
        mesh.uv = m_uv;
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateNormals();
        mesh.bounds = new Bounds(new Vector3(0f, height / 2f, m_length / 2f), new Vector3(2f * bottom, height, m_length));
        return mesh;
    }

    internal void Destroy() => UnityEngine.Object.Destroy(m_mesh);
}
