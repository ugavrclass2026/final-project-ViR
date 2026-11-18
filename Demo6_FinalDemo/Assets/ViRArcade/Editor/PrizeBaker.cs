using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ViR.Editor
{
    /// <summary>
    /// Generates the prize toys with VelChat (TRELLIS text-to-3D), then turns each .glb into a Quest-ready
    /// mesh + small texture and collects them in the PrizeLibrary the arcade uses.
    /// Needs Secrets/velchat.local.json ({"host": "…"}, git-ignored). Models already generated are kept.
    /// CLI: -executeMethod ViR.Editor.PrizeBaker.Run   then   ViR.Editor.PrizeBaker.Preview
    /// </summary>
    public static class PrizeBaker
    {
        public const string SourceFolder = "Assets/ViRArcade/Art/Prizes/Source";
        public const string Folder = "Assets/ViRArcade/Art/Prizes";
        public const string LibraryPath = "Assets/ViRArcade/Data/PrizeLibrary.asset";
        const string ConfigPath = "Secrets/velchat.local.json";
        const int ModelTimeoutMs = 120000;
        const int MaxTriangles = 1400;

        static readonly (string id, float size, string description)[] Prizes =
        {
            ("teddy_bear", 0.17f, "a cute plush teddy bear toy with soft pink fur and a red bow, a claw machine prize"),
            ("alien", 0.15f, "a cute plush alien toy, lime green with three big eyes and little antennae, a claw machine prize"),
            ("rubber_duck", 0.11f, "a classic yellow rubber duck toy with an orange beak"),
            ("dinosaur", 0.17f, "a cute plush dinosaur toy, purple with spikes on its back, a claw machine prize"),
            ("bunny", 0.16f, "a cute plush bunny rabbit toy, white with long floppy ears and a pink nose"),
            ("robot", 0.14f, "a small retro tin wind-up toy robot, shiny blue with red buttons"),
            ("octopus", 0.15f, "a cute plush octopus toy, hot pink with big smiling eyes"),
            ("unicorn", 0.17f, "a cute plush unicorn toy, white with a rainbow mane and a gold horn"),
            ("capsule", 0.09f, "a round plastic gacha prize capsule ball, top half clear and bottom half bright red"),
            ("frog", 0.13f, "a cute plush frog toy, bright green with a big smile"),
            ("cat", 0.15f, "a cute plush cat toy, orange tabby, sitting"),
            ("penguin", 0.14f, "a cute plush penguin toy, black and white with an orange beak"),
        };

        [Serializable] class Config { public string host; }
        [Serializable] class Model { public string model_url; }

        [MenuItem("ViR Arcade/Bake Prizes (VelChat)")]
        public static void Run() => CliUtil.Run("PrizeBaker", () =>
        {
            Generate();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return BuildLibrary();
        });

        // ---------------------------------------------------------------- 1. generate with VelChat

        static void Generate()
        {
            Directory.CreateDirectory(SourceFolder);
            var missing = Prizes.Where(p => !File.Exists($"{SourceFolder}/{p.id}.glb")).ToArray();
            if (missing.Length == 0) { CliUtil.Log("All prize models already generated."); return; }
            if (!File.Exists(ConfigPath)) { CliUtil.Error($"No {ConfigPath}; can't reach VelChat. Using shapes for missing prizes."); return; }
            string host = JsonUtility.FromJson<Config>(File.ReadAllText(ConfigPath))?.host?.Trim();
            if (string.IsNullOrEmpty(host)) { CliUtil.Error($"{ConfigPath} has no host."); return; }

            var log = new List<string>();
            // Off the main thread so blocking here can't deadlock the socket's continuations.
            Task.Run(async () =>
            {
                using var http = new HttpClient();
                foreach (var p in missing)
                {
                    try
                    {
                        byte[] bytes = await GenerateOne(host, p.description, http);
                        File.WriteAllBytes($"{SourceFolder}/{p.id}.glb", bytes);
                        lock (log) log.Add($"{p.id}: {bytes.Length / 1024} KB");
                    }
                    catch (Exception e) { lock (log) log.Add($"{p.id}: FAILED {e.Message}"); }
                }
            }).GetAwaiter().GetResult();
            foreach (var l in log) CliUtil.Log("VelChat " + l);
        }

        static async Task<byte[]> GenerateOne(string host, string description, HttpClient http)
        {
            using var connection = new SocketIoConnection();
            var model = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.EventReceived += (name, data) =>
            {
                if (name == "model_response") model.TrySetResult(JsonUtility.FromJson<Model>(data).model_url);
                else if (name == "error_response") model.TrySetException(new Exception("VelChat error"));
            };
            await connection.ConnectAsync(host);
            await connection.EmitAsync("chat_message", "{\"prompt\":" + Json.Quote("Create a 3D model of " + description) + ",\"model3d_backend\":\"trellis\"}");
            if (await Task.WhenAny(model.Task, Task.Delay(ModelTimeoutMs)) != model.Task) throw new TimeoutException("no model in time");
            string url = await model.Task;
            if (string.IsNullOrEmpty(url)) throw new Exception("empty model address");
            string absolute = url.StartsWith("http") ? url : host.TrimEnd('/') + "/" + url.TrimStart('/');
            return await http.GetByteArrayAsync(absolute);
        }

        // ---------------------------------------------------------------- 2. reduce + library

        static bool BuildLibrary()
        {
            CliUtil.EnsureFolder(Folder);
            CliUtil.EnsureFolder("Assets/ViRArcade/Data");
            var list = new List<PrizeLibrary.Prize>();
            foreach (var p in Prizes)
            {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>($"{SourceFolder}/{p.id}.glb");
                if (source == null) { CliUtil.Log($"{p.id}: no model, skipped"); continue; }
                var prize = Prepare(p.id, p.size, source);
                if (prize != null) list.Add(prize);
            }
            var lib = AssetDatabase.LoadAssetAtPath<PrizeLibrary>(LibraryPath);
            if (lib == null)
            {
                lib = ScriptableObject.CreateInstance<PrizeLibrary>();
                AssetDatabase.CreateAsset(lib, LibraryPath);
            }
            lib.prizes = list.ToArray();
            EditorUtility.SetDirty(lib);
            AssetDatabase.SaveAssets();
            CliUtil.Log($"Prize library: {list.Count} of {Prizes.Length} prizes");
            return list.Count > 0;
        }

        static PrizeLibrary.Prize Prepare(string id, float size, GameObject source)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            foreach (var filter in source.GetComponentsInChildren<MeshFilter>())
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;
                int offset = vertices.Count;
                var matrix = filter.transform.localToWorldMatrix;
                vertices.AddRange(mesh.vertices.Select(v => matrix.MultiplyPoint3x4(v)));
                var n = mesh.normals;
                normals.AddRange(n.Length == mesh.vertexCount ? n.Select(x => matrix.MultiplyVector(x).normalized) : new Vector3[mesh.vertexCount]);
                var uv = mesh.uv;
                uvs.AddRange(uv.Length == mesh.vertexCount ? uv : new Vector2[mesh.vertexCount]);
                triangles.AddRange(mesh.triangles.Select(t => t + offset));
            }
            if (vertices.Count == 0) { CliUtil.Error($"{id}: model has no mesh"); return null; }

            // Normalise: largest side 1 m, origin at the bottom centre (scaled to real size at runtime).
            var bounds = new Bounds(vertices[0], Vector3.zero);
            foreach (var v in vertices) bounds.Encapsulate(v);
            float scale = 1f / Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z, 1e-4f);
            var pivot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            for (int i = 0; i < vertices.Count; i++) vertices[i] = (vertices[i] - pivot) * scale;

            MeshReducer.Reduce(vertices, normals, uvs, triangles, MaxTriangles, out var ov, out var on, out var ouv, out var ot);
            var reduced = new Mesh { name = id, indexFormat = ov.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            reduced.SetVertices(ov);
            reduced.SetNormals(on);
            reduced.SetUVs(0, ouv);
            reduced.SetTriangles(ot, 0);
            if (on.Count == 0 || on.All(x => x == Vector3.zero)) reduced.RecalculateNormals();
            reduced.RecalculateBounds();
            string meshPath = $"{Folder}/{id}.asset";
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(reduced, meshPath);

            Texture2D tex = null;
            var mat = source.GetComponentInChildren<Renderer>()?.sharedMaterial;
            if (mat != null)
                foreach (var prop in mat.GetTexturePropertyNames())
                    if (prop.ToLowerInvariant().Contains("basecolor") || prop == "_BaseMap" || prop == "_MainTex")
                        if (mat.GetTexture(prop) is Texture t) { tex = SaveSmallTexture(id, t, 256); break; }

            CliUtil.Log($"{id}: {triangles.Count / 3} → {ot.Count / 3} triangles{(tex == null ? " (no texture)" : "")}");
            return new PrizeLibrary.Prize { id = id, mesh = reduced, texture = tex, size = size };
        }

        static Texture2D SaveSmallTexture(string id, Texture texture, int size)
        {
            string path = $"{Folder}/{id}_color.png";
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(texture, target);
            RenderTexture.active = target;
            var image = new Texture2D(size, size, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(target);
            File.WriteAllBytes(path, image.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(image);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ---------------------------------------------------------------- 3. contact sheet

        /// <summary>Renders every prize in a grid to Builds/Previews/prizes.png (needs a GPU: no -nographics).</summary>
        [MenuItem("ViR Arcade/Render Prize Sheet")]
        public static void Preview() => CliUtil.Run("PrizeSheet", () =>
        {
            var lib = AssetDatabase.LoadAssetAtPath<PrizeLibrary>(LibraryPath);
            if (lib == null || lib.Count == 0) { CliUtil.Error("No prizes baked yet."); return false; }
            ShaderUtil.allowAsyncCompilation = false;
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            Shader.SetGlobalVector("_ArcadeDissolve", Vector4.zero);
            var cam = new GameObject("Camera").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.05f, 0.14f);
            cam.orthographic = true;
            var shader = Shader.Find("ViR/PrizeToy");
            const int columns = 4;
            const float cell = 1.25f;
            for (int i = 0; i < lib.prizes.Length; i++)
            {
                var p = lib.prizes[i];
                var go = new GameObject(p.id);
                go.AddComponent<MeshFilter>().sharedMesh = p.mesh;
                var m = new Material(shader);
                if (p.texture != null) m.SetTexture("_BaseMap", p.texture);
                go.AddComponent<MeshRenderer>().sharedMaterial = m;
                go.transform.position = new Vector3((i % columns) * cell, -(i / columns) * cell - 0.5f, 0);
                go.transform.rotation = Quaternion.Euler(0, 200, 0);
            }
            int rows = Mathf.CeilToInt(lib.prizes.Length / (float)columns);
            cam.orthographicSize = rows * cell * 0.5f;
            cam.aspect = columns / (float)rows;
            cam.transform.position = new Vector3((columns - 1) * cell * 0.5f, -(rows - 1) * cell * 0.5f, -10f);
            var rt = new RenderTexture(columns * 300, rows * 300, 24) { antiAliasing = 4 };
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var img = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            img.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            Directory.CreateDirectory("Builds/Previews");
            File.WriteAllBytes("Builds/Previews/prizes.png", img.EncodeToPNG());
            CliUtil.Log("Saved Builds/Previews/prizes.png");
            return true;
        });
    }
}
