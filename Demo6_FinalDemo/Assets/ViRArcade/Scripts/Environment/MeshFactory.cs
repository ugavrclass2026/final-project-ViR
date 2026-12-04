using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>Small procedural meshes that Unity's primitives don't cover.</summary>
    public static class MeshFactory
    {
        static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

        /// <summary>Open cone pointing down -Y from the apex at the origin. uv.y = 0 at apex, 1 at the base.</summary>
        public static Mesh Cone(float length = 1f, float radius = 0.4f, int segments = 20)
        {
            string key = $"cone{length}_{radius}_{segments}";
            if (cache.TryGetValue(key, out var m)) return m;

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var n = (dir * length + Vector3.up * radius).normalized;
                verts.Add(Vector3.zero); norms.Add(n); uvs.Add(new Vector2(i / (float)segments, 0));
                verts.Add(dir * radius + Vector3.down * length); norms.Add(n); uvs.Add(new Vector2(i / (float)segments, 1));
            }
            for (int i = 0; i < segments; i++)
            {
                int b = i * 2;
                tris.AddRange(new[] { b, b + 3, b + 1, b, b + 2, b + 3 });
            }
            m = new Mesh { name = key };
            m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            cache[key] = m;
            return m;
        }

        /// <summary>Torus lying flat in the XZ plane.</summary>
        public static Mesh Torus(float radius = 1f, float tube = 0.03f, int segments = 48, int sides = 8)
        {
            string key = $"torus{radius}_{tube}_{segments}_{sides}";
            if (cache.TryGetValue(key, out var m)) return m;

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float u = i / (float)segments * Mathf.PI * 2f;
                var center = new Vector3(Mathf.Cos(u), 0, Mathf.Sin(u)) * radius;
                var outward = center.normalized;
                for (int j = 0; j <= sides; j++)
                {
                    float v = j / (float)sides * Mathf.PI * 2f;
                    var n = outward * Mathf.Cos(v) + Vector3.up * Mathf.Sin(v);
                    verts.Add(center + n * tube);
                    norms.Add(n);
                    uvs.Add(new Vector2(i / (float)segments, j / (float)sides));
                }
            }
            int row = sides + 1;
            for (int i = 0; i < segments; i++)
                for (int j = 0; j < sides; j++)
                {
                    int a = i * row + j, b = (i + 1) * row + j;
                    tris.AddRange(new[] { a, a + 1, b, b, a + 1, b + 1 });
                }
            m = new Mesh { name = key };
            m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            cache[key] = m;
            return m;
        }

        /// <summary>Flat arrow on the XZ plane pointing +Z, facing up. About 1 x 1 m; scale it down.</summary>
        public static Mesh Arrow()
        {
            const string key = "arrow";
            if (cache.TryGetValue(key, out var m)) return m;
            var v = new[]
            {
                new Vector3(0, 0, 0.5f),       // 0 tip
                new Vector3(-0.45f, 0, 0.02f), // 1 head left
                new Vector3(0.45f, 0, 0.02f),  // 2 head right
                new Vector3(-0.18f, 0, 0.02f), // 3 shaft top left
                new Vector3(0.18f, 0, 0.02f),  // 4 shaft top right
                new Vector3(-0.18f, 0, -0.5f), // 5 shaft bottom left
                new Vector3(0.18f, 0, -0.5f),  // 6 shaft bottom right
            };
            var tris = new[] { 0, 2, 1, 3, 4, 6, 3, 6, 5 };
            var uvs = new Vector2[v.Length];
            var n = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++) { uvs[i] = new Vector2(v[i].x + 0.5f, v[i].z + 0.5f); n[i] = Vector3.up; }
            m = new Mesh { name = key, vertices = v, triangles = tris, uv = uvs, normals = n };
            m.RecalculateBounds();
            cache[key] = m;
            return m;
        }

        /// <summary>
        /// A diamond-mesh net in the local XY plane, centred on the origin: thin strands on both faces so it reads
        /// from either side. One mesh per net, so a whole cage is a handful of draw calls.
        /// </summary>
        public static Mesh Net(float width, float height, float cell = 0.12f, float strand = 0.006f)
        {
            string key = $"net{width}x{height}c{cell}s{strand}";
            if (cache.TryGetValue(key, out var cached)) return cached;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var tri = new List<int>();
            float w = width * 0.5f, h = height * 0.5f;
            void Strand(Vector2 a, Vector2 b)
            {
                Vector2 d = (b - a).normalized;
                Vector2 side = new Vector2(-d.y, d.x) * strand * 0.5f;
                for (int face = 0; face < 2; face++)
                {
                    int i = v.Count;
                    float z = face == 0 ? -0.001f : 0.001f;
                    v.Add(new Vector3(a.x - side.x, a.y - side.y, z));
                    v.Add(new Vector3(a.x + side.x, a.y + side.y, z));
                    v.Add(new Vector3(b.x + side.x, b.y + side.y, z));
                    v.Add(new Vector3(b.x - side.x, b.y - side.y, z));
                    var nn = face == 0 ? Vector3.back : Vector3.forward;
                    for (int k = 0; k < 4; k++) n.Add(nn);
                    if (face == 0) tri.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
                    else tri.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
                }
            }
            // Clip a diagonal line x - y = c (or x + y = c) to the rectangle
            void Diagonal(float c, float slope)
            {
                var pts = new List<Vector2>();
                foreach (float x in new[] { -w, w }) { float y = slope * (x - c); if (y >= -h - 1e-4f && y <= h + 1e-4f) pts.Add(new Vector2(x, y)); }
                foreach (float y in new[] { -h, h }) { float x = y / slope + c; if (x > -w + 1e-4f && x < w - 1e-4f) pts.Add(new Vector2(x, y)); }
                if (pts.Count >= 2 && (pts[0] - pts[1]).sqrMagnitude > 1e-4f) Strand(pts[0], pts[1]);
            }
            float span = w + h;
            for (float c = -span; c <= span; c += cell) { Diagonal(c, 1f); Diagonal(c, -1f); }
            var m = new Mesh { name = "Net" };
            m.indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, new Vector2[v.Count]);
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            cache[key] = m;
            return m;
        }
    }
}
