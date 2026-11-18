using System;
using System.Collections.Generic;
using UnityEngine;

namespace ViR.Editor
{
    /// <summary>
    /// Reduces a mesh by quadric-error edge collapse: repeatedly removes the edge whose loss changes the shape least. Each
    /// collapse moves one existing vertex onto another, so surfaces stay connected and no holes open. Open borders and
    /// texture seams are protected, and a collapse that would flip a triangle is refused.
    /// </summary>
    static class MeshReducer
    {
        const double BorderWeight = 50.0;

        public static void Reduce(List<Vector3> vertices, List<Vector3> normals, List<Vector2> uvs, List<int> triangles, int maxTriangles,
            out List<Vector3> outVertices, out List<Vector3> outNormals, out List<Vector2> outUvs, out List<int> outTriangles)
        {
            // Weld by position: the source splits vertices along seams, which would look like tears to the collapse.
            var bounds = new Bounds(vertices[0], Vector3.zero);
            foreach (var v in vertices) bounds.Encapsulate(v);
            // Work at unit size, so the limits below mean the same for a drinking glass and a car.
            float size = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            vertices = vertices.ConvertAll(v => v / size);
            double largest = 1.0;
            double weld = largest / 8192.0;
            var welded = new Dictionary<(long, long, long), int>();
            var points = new List<Vector3>();
            var pointOf = new int[vertices.Count];
            for (int i = 0; i < vertices.Count; i++)
            {
                var p = vertices[i];
                var key = ((long)Math.Round(p.x / weld), (long)Math.Round(p.y / weld), (long)Math.Round(p.z / weld));
                if (!welded.TryGetValue(key, out int index))
                {
                    index = points.Count;
                    welded[key] = index;
                    points.Add(p);
                }
                pointOf[i] = index;
            }

            int triangleCount = triangles.Count / 3;
            var corner = new int[triangleCount * 3];      // welded point per triangle corner
            var attribute = new int[triangleCount * 3];   // source vertex (texture position, normal) per corner
            var alive = new bool[triangleCount];
            var around = new List<int>[points.Count];
            var quadric = new double[points.Count][];
            for (int i = 0; i < points.Count; i++)
            {
                around[i] = new List<int>(6);
                quadric[i] = new double[10];
            }
            int live = 0;
            for (int t = 0; t < triangleCount; t++)
            {
                for (int c = 0; c < 3; c++)
                {
                    attribute[t * 3 + c] = triangles[t * 3 + c];
                    corner[t * 3 + c] = pointOf[triangles[t * 3 + c]];
                }
                int a = corner[t * 3], b = corner[t * 3 + 1], d = corner[t * 3 + 2];
                if (a == b || b == d || a == d) continue;
                alive[t] = true;
                live++;
                around[a].Add(t);
                around[b].Add(t);
                around[d].Add(t);
                var normal = Vector3.Cross(points[b] - points[a], points[d] - points[a]);
                double area = normal.magnitude;
                if (area < 1e-12) continue;
                normal /= (float)area;
                var plane = Plane(normal, points[a], area);
                Add(quadric[a], plane);
                Add(quadric[b], plane);
                Add(quadric[d], plane);
            }

            // Texture seams: points where one position has more than one texture position.
            var firstUv = new Vector2?[points.Count];
            var seam = new bool[points.Count];
            for (int i = 0; i < vertices.Count; i++)
            {
                int p = pointOf[i];
                if (firstUv[p] == null) firstUv[p] = uvs[i];
                else if ((firstUv[p].Value - uvs[i]).sqrMagnitude > 1e-6f) seam[p] = true;
            }

            // Open borders get a steep wall of error, so edges keep their outline.
            var edgeUse = new Dictionary<(int, int), int>();
            for (int t = 0; t < triangleCount; t++)
            {
                if (!alive[t]) continue;
                for (int c = 0; c < 3; c++)
                {
                    int a = corner[t * 3 + c], b = corner[t * 3 + (c + 1) % 3];
                    var key = a < b ? (a, b) : (b, a);
                    edgeUse.TryGetValue(key, out int count);
                    edgeUse[key] = count + 1;
                }
            }
            for (int t = 0; t < triangleCount; t++)
            {
                if (!alive[t]) continue;
                var face = Vector3.Cross(points[corner[t * 3 + 1]] - points[corner[t * 3]], points[corner[t * 3 + 2]] - points[corner[t * 3]]);
                if (face.sqrMagnitude < 1e-20f) continue;
                for (int c = 0; c < 3; c++)
                {
                    int a = corner[t * 3 + c], b = corner[t * 3 + (c + 1) % 3];
                    if (edgeUse[a < b ? (a, b) : (b, a)] != 1) continue;
                    var along = points[b] - points[a];
                    var wall = Vector3.Cross(along, face).normalized;
                    var plane = Plane(wall, points[a], along.sqrMagnitude * BorderWeight);
                    Add(quadric[a], plane);
                    Add(quadric[b], plane);
                }
            }

            double seamPenalty = largest * largest * 1e-4;
            var stamp = new int[points.Count];
            var removed = new bool[points.Count];
            var queue = new SortedSet<(double cost, int remove, int keep, int stampRemove, int stampKeep)>();

            void Push(int remove, int keep)
            {
                var sum = new double[10];
                for (int i = 0; i < 10; i++) sum[i] = quadric[remove][i] + quadric[keep][i];
                double cost = Evaluate(sum, points[keep]);
                if (seam[remove] && !seam[keep]) cost += seamPenalty;
                queue.Add((cost, remove, keep, stamp[remove], stamp[keep]));
            }

            foreach (var edge in edgeUse.Keys)
            {
                Push(edge.Item1, edge.Item2);
                Push(edge.Item2, edge.Item1);
            }

            var neighbours = new HashSet<int>();
            while (live > maxTriangles && queue.Count > 0)
            {
                var next = queue.Min;
                queue.Remove(next);
                int r = next.remove, k = next.keep;
                if (removed[r] || removed[k] || stamp[r] != next.stampRemove || stamp[k] != next.stampKeep) continue;
                if (WouldFlip(r, k, corner, points, around)) continue;

                // Corners that moved take the kept point's texture position from a triangle across the collapsed edge.
                int keepAttribute = -1;
                foreach (int t in around[r])
                    for (int c = 0; c < 3; c++)
                        if (corner[t * 3 + c] == k) keepAttribute = attribute[t * 3 + c];

                foreach (int t in around[r])
                {
                    bool hasKeep = corner[t * 3] == k || corner[t * 3 + 1] == k || corner[t * 3 + 2] == k;
                    if (hasKeep)
                    {
                        alive[t] = false;
                        live--;
                        for (int c = 0; c < 3; c++)
                        {
                            int other = corner[t * 3 + c];
                            if (other != r) around[other].Remove(t);
                        }
                        continue;
                    }
                    for (int c = 0; c < 3; c++)
                    {
                        if (corner[t * 3 + c] != r) continue;
                        corner[t * 3 + c] = k;
                        if (!seam[r] && keepAttribute >= 0) attribute[t * 3 + c] = keepAttribute;
                    }
                    around[k].Add(t);
                }
                around[r].Clear();
                removed[r] = true;
                Add(quadric[k], quadric[r]);
                seam[k] |= seam[r];
                stamp[k]++;

                neighbours.Clear();
                foreach (int t in around[k])
                    for (int c = 0; c < 3; c++)
                        if (corner[t * 3 + c] != k) neighbours.Add(corner[t * 3 + c]);
                foreach (int n in neighbours)
                {
                    Push(n, k);
                    Push(k, n);
                }
            }

            outVertices = new List<Vector3>();
            outNormals = new List<Vector3>();
            outUvs = new List<Vector2>();
            outTriangles = new List<int>();
            var finalIndex = new Dictionary<(int, int), int>();
            for (int t = 0; t < triangleCount; t++)
            {
                if (!alive[t]) continue;
                for (int c = 0; c < 3; c++)
                {
                    var key = (corner[t * 3 + c], attribute[t * 3 + c]);
                    if (!finalIndex.TryGetValue(key, out int index))
                    {
                        index = outVertices.Count;
                        finalIndex[key] = index;
                        outVertices.Add(points[key.Item1] * size);
                        outNormals.Add(normals[key.Item2]);
                        outUvs.Add(uvs[key.Item2]);
                    }
                    outTriangles.Add(index);
                }
            }
        }

        static bool WouldFlip(int r, int k, int[] corner, List<Vector3> points, List<int>[] around)
        {
            foreach (int t in around[r])
            {
                int a = corner[t * 3], b = corner[t * 3 + 1], c = corner[t * 3 + 2];
                if (a == k || b == k || c == k) continue;
                var before = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                var pa = points[a == r ? k : a];
                var pb = points[b == r ? k : b];
                var pc = points[c == r ? k : c];
                var after = Vector3.Cross(pb - pa, pc - pa);
                if (after.sqrMagnitude < 1e-16f) return true;
                if (Vector3.Dot(before.normalized, after.normalized) < 0.25f) return true;
            }
            return false;
        }

        /// <summary>The symmetric 4x4 plane matrix, stored as its 10 distinct values, weighted by area.</summary>
        static double[] Plane(Vector3 n, Vector3 point, double weight)
        {
            double a = n.x, b = n.y, c = n.z, d = -(a * point.x + b * point.y + c * point.z);
            return new[]
            {
                a * a * weight, a * b * weight, a * c * weight, a * d * weight,
                b * b * weight, b * c * weight, b * d * weight,
                c * c * weight, c * d * weight,
                d * d * weight,
            };
        }

        static void Add(double[] to, double[] from)
        {
            for (int i = 0; i < 10; i++) to[i] += from[i];
        }

        static double Evaluate(double[] q, Vector3 p)
        {
            double x = p.x, y = p.y, z = p.z;
            return q[0] * x * x + 2 * q[1] * x * y + 2 * q[2] * x * z + 2 * q[3] * x
                 + q[4] * y * y + 2 * q[5] * y * z + 2 * q[6] * y
                 + q[7] * z * z + 2 * q[8] * z
                 + q[9];
        }
    }
}
