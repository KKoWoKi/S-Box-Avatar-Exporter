using System;
using System.Collections.Generic;
using UnityEngine;

namespace SboxExport
{
    /// <summary>
    /// Works out a mesh's normals from its shape, like Unity's "Calculate" import setting: faces that meet at a point are
    /// blended unless they meet at a sharp edge. Vertices a UV seam splits count as one point, so seams don't show.
    /// </summary>
    public sealed class SboxNormals
    {
        /// <summary>Cosine of the sharpest angle that's still smoothed (60 degrees, Unity's default).</summary>
        const float SmoothUpTo = 0.5f;

        readonly int[] corners;      // three vertices per triangle
        readonly int[] point;        // vertex -> the point it's at (vertices split by a seam share one)
        readonly int[] first, next;  // point -> its first triangle corner, corner -> the next one at the same point
        readonly bool[] used;

        public SboxNormals(Vector3[] positions, IEnumerable<int[]> triangles)
        {
            var all = new List<int>();
            foreach (var t in triangles) all.AddRange(t);
            corners = all.ToArray();
            used = new bool[positions.Length];
            foreach (var v in corners) used[v] = true;

            // Vertices closer than a hundred-thousandth of the mesh's size are the same point.
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            for (int i = 0; i < positions.Length; i++)
            {
                if (!used[i] || !Finite(positions[i])) continue;
                min = Vector3.Min(min, positions[i]);
                max = Vector3.Max(max, positions[i]);
            }
            float size = Mathf.Max(max.x - min.x, Mathf.Max(max.y - min.y, max.z - min.z));
            double cell = size > 0f && !float.IsInfinity(size) ? size * 1e-5 : 1e-5;
            var points = new Dictionary<(long, long, long), int>();
            point = new int[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                if (!used[i] || !Finite(positions[i])) { point[i] = -1; continue; }
                var p = positions[i];
                var key = ((long)Math.Round(p.x / cell), (long)Math.Round(p.y / cell), (long)Math.Round(p.z / cell));
                if (!points.TryGetValue(key, out point[i])) points[key] = point[i] = points.Count;
            }

            first = new int[points.Count];
            for (int i = 0; i < first.Length; i++) first[i] = -1;
            next = new int[corners.Length];
            for (int c = 0; c < corners.Length; c++)
            {
                int p = point[corners[c]];
                if (p < 0) { next[c] = -1; continue; }
                next[c] = first[p];
                first[p] = c;
            }
        }

        /// <summary>No direction at all: zero-length, or not a number. Such a normal can't light anything.</summary>
        public static bool Empty(Vector3 n) => !(n.sqrMagnitude > 1e-12f) || float.IsInfinity(n.sqrMagnitude);

        public static bool Finite(Vector3 v) =>
            !(float.IsNaN(v.x) || float.IsInfinity(v.x) || float.IsNaN(v.y) || float.IsInfinity(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.z));

        /// <summary>How many vertices that triangles use have an empty normal, and how many are used.</summary>
        public int CountEmpty(Vector3[] normals, out int ofUsed)
        {
            int empty = 0;
            ofUsed = 0;
            for (int i = 0; i < used.Length; i++)
            {
                if (!used[i]) continue;
                ofUsed++;
                if (normals.Length != used.Length || Empty(normals[i])) empty++;
            }
            return empty;
        }

        /// <summary>The normals of the mesh with its vertices at these positions (the same ones, or moved by a blend shape).</summary>
        public Vector3[] For(Vector3[] positions)
        {
            // Each face's direction, and how much it counts at each of its corners: by its size and its angle there.
            var face = new Vector3[corners.Length / 3];
            var weight = new float[corners.Length];
            var own = new Vector3[positions.Length];
            for (int f = 0; f < face.Length; f++)
            {
                int ia = corners[f * 3], ib = corners[f * 3 + 1], ic = corners[f * 3 + 2];
                Vector3 a = positions[ia], b = positions[ib], c = positions[ic];
                var n = Vector3.Cross(b - a, c - a);
                float twiceArea = n.magnitude;
                if (!(twiceArea > 1e-30f) || float.IsInfinity(twiceArea)) continue;
                n /= twiceArea;
                face[f] = n;
                weight[f * 3] = twiceArea * Angle(b - a, c - a);
                weight[f * 3 + 1] = twiceArea * Angle(c - b, a - b);
                weight[f * 3 + 2] = twiceArea * Angle(a - c, b - c);
                own[ia] += n * weight[f * 3];
                own[ib] += n * weight[f * 3 + 1];
                own[ic] += n * weight[f * 3 + 2];
            }

            var result = new Vector3[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                result[i] = Vector3.up;
                if (point[i] < 0) continue;
                var mine = own[i].normalized;
                bool flat = mine == Vector3.zero;   // only collapsed triangles: take everything that meets here
                var sum = Vector3.zero;
                for (int c = first[point[i]]; c >= 0; c = next[c])
                {
                    var n = face[c / 3];
                    if (flat || Vector3.Dot(n, mine) >= SmoothUpTo) sum += n * weight[c];
                }
                if (sum.sqrMagnitude < 1e-30f) sum = own[i];
                float length = sum.magnitude;
                if (length > 1e-20f) result[i] = sum / length;
            }
            return result;
        }

        static float Angle(Vector3 u, Vector3 v)
        {
            float d = Mathf.Sqrt(u.sqrMagnitude * v.sqrMagnitude);
            return d > 1e-30f ? Mathf.Acos(Mathf.Clamp(Vector3.Dot(u, v) / d, -1f, 1f)) : 0f;
        }
    }
}
