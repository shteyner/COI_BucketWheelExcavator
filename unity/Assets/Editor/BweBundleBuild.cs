using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace BucketWheelExcavator.Editor {
    /// <summary>
    /// Builds the prefabs of the excavator and the station from BweExport/*.bin (model/blender/export_bwe.py) and the bundle.
    /// Materials are placeholders "BWE_name" with the mod's textures; the mod moves these onto materials of the game.
    /// </summary>
    public static class BweBundleBuild {
        private const string Dir = "Assets/BucketWheelExcavator";
        private const string PrefabPath = Dir + "/BucketWheelExcavator.prefab";
        private const string StationPath = Dir + "/BweStation.prefab";
        private const string SubstationPath = Dir + "/BweSubstation.prefab";
        private const string TarpPath = Dir + "/BweTarp.prefab";
        private const float RestPitch = -8f;
        /// <summary>States the game plays on every excavator; ours are empty, the mod moves the machine itself.</summary>
        private static readonly string[] States = { "Idle", "PrepareMine", "Mine", "PrepareDump", "Dump" };

        public static void Build() {
            AssetDatabase.Refresh();
            foreach (string sub in new[] { "Meshes", "Materials" }) {
                AssetDatabase.DeleteAsset(Dir + "/" + sub);
                AssetDatabase.CreateFolder(Dir, sub);
            }
            ConfigureTextures();
            var materials = new Dictionary<string, Material>();
            BuildExcavator(materials);
            BuildStation(materials);
            BuildSubstation(materials);
            GameObject tarp = Read("tarp", "Ta_", materials, new Dictionary<string, Transform>());
            Preview("tarp", new Vector3(0f, 0.8f, 0f), new Vector3(6f, 4f, -8f));
            Save(tarp, TarpPath);
            ImportIcons();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            if (!EditorApplication.ExecuteMenuItem("Assets/[MaFi] Build asset bundles"))
                throw new System.InvalidOperationException("The MaFi bundle command was not found.");
        }

        private static GameObject Read(string file, string prefix, Dictionary<string, Material> materials, Dictionary<string, Transform> made) {
            var root = new GameObject(file);
            int tris = 0;
            using (var r = new BinaryReader(File.OpenRead(Path.Combine(Application.dataPath, "..", "BweExport", file + ".bin")))) {
                string Str() => Encoding.ASCII.GetString(r.ReadBytes(r.ReadInt32()));
                Vector3 Vec() => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++) {
                    string name = Str(), parent = Str();
                    var go = new GameObject(name);
                    made[name] = go.transform;
                    go.transform.SetParent(parent.Length > 0 ? made[parent] : root.transform, false);
                    go.transform.localPosition = Vec();
                    go.transform.localRotation = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    int subs = r.ReadInt32();
                    if (subs == 0) continue;
                    var pos = new List<Vector3>();
                    var normals = new List<Vector3>();
                    var uv = new List<Vector2>();
                    var indices = new List<int[]>();
                    var used = new List<Material>();
                    for (int s = 0; s < subs; s++) {
                        used.Add(MaterialFor(Str(), materials));
                        int start = pos.Count, n = r.ReadInt32();
                        for (int v = 0; v < n; v++) {
                            pos.Add(Vec());
                            normals.Add(Vec());
                            uv.Add(new Vector2(r.ReadSingle(), r.ReadSingle()));
                        }
                        var index = new int[r.ReadInt32()];
                        for (int t = 0; t < index.Length; t++) index[t] = start + r.ReadInt32();
                        indices.Add(index);
                        tris += index.Length / 3;
                    }
                    var mesh = new Mesh { name = "BWE_" + name };
                    if (pos.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                    mesh.SetVertices(pos);
                    mesh.SetNormals(normals);
                    mesh.SetUVs(0, uv);
                    mesh.subMeshCount = subs;
                    for (int s = 0; s < subs; s++) mesh.SetTriangles(indices[s], s);
                    mesh.RecalculateTangents();
                    mesh.RecalculateBounds();
                    AssetDatabase.CreateAsset(mesh, $"{Dir}/Meshes/{prefix}{name}.asset");
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterials = used.ToArray();
                }
            }
            Debug.Log($"BWE {file}: {made.Count} objects, {tris} triangles");
            return root;
        }

        private static void Save(GameObject root, string path) {
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            AssetImporter imp = AssetImporter.GetAtPath(path);
            imp.assetBundleName = "bucket_wheel_excavator";
            imp.SaveAndReimport();
        }

        private static void BuildStation(Dictionary<string, Material> materials) {
            var made = new Dictionary<string, Transform>();
            GameObject root = Read("station", "St_", materials, made);
            Transform ropes = made["Ropes"];                                       // one metre long
            ropes.localScale = new Vector3(1f, ropes.localPosition.y - made["Hook"].localPosition.y - 1.3f, 1f);
            void Box(Vector3 center, Vector3 size) {
                var box = root.AddComponent<BoxCollider>();
                box.center = center;
                box.size = size;
            }
            foreach (var part in made.Where(p => System.Text.RegularExpressions.Regex.IsMatch(p.Key, "^Part[0-9]+$"))) part.Value.gameObject.SetActive(true);
            Box(new Vector3(0f, 8f, 11f), new Vector3(46f, 16f, 20f));
            Box(new Vector3(0f, 1f, -10f), new Vector3(48f, 2f, 22f));
            Preview("station", new Vector3(0f, 6f, 2f), new Vector3(62f, 34f, 44f), new Vector3(58f, 24f, -52f), new Vector3(-60f, 34f, 40f), new Vector3(44f, 7f, 11f));
            foreach (var part in made.Where(p => System.Text.RegularExpressions.Regex.IsMatch(p.Key, "^Part[0-9]+$"))) part.Value.gameObject.SetActive(false);    // the mod shows them
            Save(root, StationPath);
        }

        private static void BuildSubstation(Dictionary<string, Material> materials) {
            GameObject root = Read("substation", "Su_", materials, new Dictionary<string, Transform>());
            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 1.5f, 0f);
            box.size = new Vector3(9.8f, 3f, 9.8f);
            Preview("substation", new Vector3(0f, 1f, 0f), new Vector3(12f, 9f, 16f), new Vector3(-12f, 9f, -16f));
            Save(root, SubstationPath);
        }

        private static void ImportIcons() {
            foreach (string path in AssetDatabase.FindAssets("t:Texture2D", new[] { Dir + "/Icons" }).Select(AssetDatabase.GUIDToAssetPath)) {
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                imp.textureType = TextureImporterType.Default;
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = false;
                imp.npotScale = TextureImporterNPOTScale.None;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.assetBundleName = "bucket_wheel_excavator";
                imp.SaveAndReimport();
            }
        }

        private static void BuildExcavator(Dictionary<string, Material> materials) {
            var made = new Dictionary<string, Transform>();
            GameObject root = Read("excavator", "", materials, made);
            made["Boom"].localRotation = Quaternion.Euler(0f, 0f, RestPitch);

            // the game wants a bucket with a pile in it: an empty one that is never seen
            var pileParent = new GameObject("PileParent");
            pileParent.transform.SetParent(made["rotate_base"], false);
            var pile = new GameObject("Pile");
            pile.transform.SetParent(pileParent.transform, false);
            pile.AddComponent<MeshFilter>();
            pile.AddComponent<MeshRenderer>();

            var box = root.AddComponent<BoxCollider>();         // to click on
            box.center = new Vector3(2f, 4f, 0f);
            box.size = new Vector3(20f, 8f, 9f);

            AssetDatabase.DeleteAsset(Dir + "/States.controller");
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(Dir + "/States.controller");
            foreach (string s in States) controller.layers[0].stateMachine.AddState(s);
            root.AddComponent<Animator>().runtimeAnimatorController = controller;

            Preview("unity", new Vector3(2f, 5f, 0f), new Vector3(26f, 17f, -38f), new Vector3(-22f, 18f, 34f));
            Save(root, PrefabPath);
        }

        private static void ConfigureTextures() {
            foreach (string path in AssetDatabase.FindAssets("t:Texture2D", new[] { Dir + "/Textures" }).Select(AssetDatabase.GUIDToAssetPath)) {
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                bool normal = path.EndsWith("_normal.png"), ms = path.EndsWith("_ms.png");
                imp.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                imp.sRGBTexture = !normal && !ms;
                imp.alphaSource = ms ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.mipmapEnabled = true;
                imp.maxTextureSize = 1024;
                imp.SaveAndReimport();
            }
        }

        private static Material MaterialFor(string name, Dictionary<string, Material> materials) {
            if (materials.TryGetValue(name, out Material m)) return m;
            Texture2D Tex(string suffix) {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Dir}/Textures/BWE_{name}_{suffix}.png");
                return t != null ? t : throw new FileNotFoundException(name + "_" + suffix);
            }
            m = new Material(Shader.Find("Standard")) { name = "BWE_" + name };
            m.SetTexture("_MainTex", Tex("albedo"));
            m.SetTexture("_BumpMap", Tex("normal"));
            m.SetTexture("_MetallicGlossMap", Tex("ms"));
            m.EnableKeyword("_NORMALMAP");
            m.EnableKeyword("_METALLICGLOSSMAP");
            AssetDatabase.CreateAsset(m, $"{Dir}/Materials/BWE_{name}.mat");
            materials[name] = m;
            return m;
        }

        /// <summary>Pictures of the prefab, when BWE_PREVIEW names a folder.</summary>
        private static void Preview(string file, Vector3 target, params Vector3[] views) {
            string dir = System.Environment.GetEnvironmentVariable("BWE_PREVIEW");
            if (string.IsNullOrEmpty(dir)) return;
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.3f;
            sun.transform.rotation = Quaternion.Euler(45f, 30f, 0f);
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.52f);
            var cam = new GameObject("Cam").AddComponent<Camera>();
            cam.fieldOfView = 35f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.55f, 0.6f, 0.65f);
            var rt = new RenderTexture(1400, 800, 24);
            cam.targetTexture = rt;
            for (int i = 0; i < views.Length; i++) {
                cam.transform.position = views[i];
                cam.transform.LookAt(i == 3 ? new Vector3(0f, 6f, 11f) : target);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                File.WriteAllBytes(Path.Combine(dir, $"{file}_{i}.png"), tex.EncodeToPNG());
            }
            RenderTexture.active = null;
            Object.DestroyImmediate(cam.gameObject);
            Object.DestroyImmediate(sun.gameObject);
        }
    }
}
