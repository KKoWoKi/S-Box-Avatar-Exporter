using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace SboxExport
{
    /// <summary>
    /// s&box moves a mesh that hangs on up to 255 bones. With one more, the whole mesh stays in its rest pose, and nothing
    /// says so. Avatar optimisers make such meshes by merging everything into one. This cuts them into pieces that hang on
    /// few enough bones each. The pieces have the original's points, normals, materials and blend shapes, so side by side
    /// they look like it. It also cuts out the parts of a mesh that the avatar's menu hides on their own.
    /// </summary>
    public static class SboxMeshSplit
    {
        /// <summary>Tried in s&box 26.12.18: a mesh on 255 bones moves, one on 256 doesn't. A little less, to be safe.</summary>
        public const int MaxBones = 250;

        public sealed class Piece
        {
            public Mesh mesh;
            /// <summary>The sub-meshes of the original that this piece has triangles of, in order.</summary>
            public readonly List<int> subMeshes = new List<int>();
            public int morphCount;
        }

        /// <summary>How many bones move at least one point of the mesh.</summary>
        public static int CountBones(Mesh mesh)
        {
            var used = new HashSet<int>();
            var weights = mesh.GetAllBoneWeights();
            for (int i = 0; i < weights.Length; i++)
                if (weights[i].weight > 0f) used.Add(weights[i].boneIndex);
            return used.Count;
        }

        /// <summary>The mesh in pieces on at most maxBones bones each, or null when it can stay whole.</summary>
        public static List<Piece> Split(Mesh src, int maxBones = MaxBones)
        {
            int vc = src.vertexCount;
            var perVertex = src.GetBonesPerVertex();
            if (perVertex.Length != vc || CountBones(src) <= maxBones) return null;
            var weights = src.GetAllBoneWeights();
            var first = new int[vc];
            for (int i = 1; i < vc; i++) first[i] = first[i - 1] + perVertex[i - 1];

            // Each triangle goes to the first piece that has its bones, or still has room for them.
            var bones = new List<HashSet<int>>();
            var triangles = new List<List<int>[]>();
            var mine = new List<int>(12);
            for (int s = 0; s < src.subMeshCount; s++)
            {
                var tri = src.GetTriangles(s);
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    mine.Clear();
                    for (int c = 0; c < 3; c++)
                        for (int v = tri[i + c], k = 0; k < perVertex[v]; k++)
                        {
                            var w = weights[first[v] + k];
                            if (w.weight > 0f && !mine.Contains(w.boneIndex)) mine.Add(w.boneIndex);
                        }

                    int p = 0;
                    for (; p < bones.Count; p++)
                    {
                        int more = 0;
                        foreach (var b in mine) if (!bones[p].Contains(b)) more++;
                        if (bones[p].Count + more <= maxBones) break;
                    }
                    if (p == bones.Count)
                    {
                        bones.Add(new HashSet<int>());
                        triangles.Add(new List<int>[src.subMeshCount]);
                    }
                    bones[p].UnionWith(mine);
                    var list = triangles[p][s] ?? (triangles[p][s] = new List<int>());
                    list.Add(tri[i]); list.Add(tri[i + 1]); list.Add(tri[i + 2]);
                }
            }
            return bones.Count < 2 ? null : Make(src, triangles);
        }

        /// <summary>The mesh in pieces: for each, its triangles of every sub-mesh (null for none).</summary>
        public static List<Piece> Make(Mesh src, List<List<int>[]> triangles)
        {
            int vc = src.vertexCount;
            var perVertex = src.GetBonesPerVertex();
            var weights = src.GetAllBoneWeights();
            var first = new int[vc];
            for (int i = 1; i < vc; i++) first[i] = first[i - 1] + perVertex[i - 1];

            var positions = src.vertices;
            var normals = src.normals;
            var tangents = src.tangents;
            var uv = new List<Vector2>();
            src.GetUVs(0, uv);
            bool hasN = normals.Length == vc, hasT = tangents.Length == vc, hasUv = uv.Count == vc;

            var pieces = new List<Piece>();
            var points = new List<int[]>();
            foreach (var subs in triangles)
            {
                // The points this piece needs, in their old order. Those on a cut are in both pieces.
                var keep = new bool[vc];
                foreach (var list in subs)
                    if (list != null) foreach (var v in list) keep[v] = true;
                var from = Enumerable.Range(0, vc).Where(v => keep[v]).ToArray();
                var to = new int[vc];
                for (int i = 0; i < from.Length; i++) to[from[i]] = i;

                var piece = new Piece();
                var mesh = new Mesh { indexFormat = from.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.vertices = Pick(positions, from);
                if (hasN) mesh.normals = Pick(normals, from);
                if (hasT) mesh.tangents = Pick(tangents, from);
                if (hasUv) mesh.SetUVs(0, from.Select(v => uv[v]).ToList());

                for (int s = 0; s < subs.Length; s++) if (subs[s] != null) piece.subMeshes.Add(s);
                mesh.subMeshCount = piece.subMeshes.Count;
                for (int k = 0; k < piece.subMeshes.Count; k++)
                    mesh.SetTriangles(subs[piece.subMeshes[k]].Select(v => to[v]).ToArray(), k, false);

                var counts = Pick(perVertex, from);
                var own = new List<BoneWeight1>(from.Length * 2);
                foreach (var v in from)
                    for (int k = 0; k < perVertex[v]; k++) own.Add(weights[first[v] + k]);
                using (var c = new NativeArray<byte>(counts, Allocator.Temp))
                using (var w = new NativeArray<BoneWeight1>(own.ToArray(), Allocator.Temp))
                    mesh.SetBoneWeights(c, w);

                piece.mesh = mesh;
                pieces.Add(piece);
                points.Add(from);
            }

            // Blend shapes go to the pieces they change.
            var dv = new Vector3[vc];
            var dn = new Vector3[vc];
            var dt = new Vector3[vc];
            for (int s = 0; s < src.blendShapeCount; s++)
            {
                var name = src.GetBlendShapeName(s);
                int frames = src.GetBlendShapeFrameCount(s);
                var changes = new bool[pieces.Count];
                for (int pass = 0; pass < 2; pass++)
                    for (int f = 0; f < frames; f++)
                    {
                        src.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                        for (int p = 0; p < pieces.Count; p++)
                        {
                            if (pass == 0) { if (!changes[p]) changes[p] = points[p].Any(v => dv[v].sqrMagnitude > 1e-12f); }
                            else if (changes[p])
                                pieces[p].mesh.AddBlendShapeFrame(name, src.GetBlendShapeFrameWeight(s, f), Pick(dv, points[p]),
                                    Pick(dn, points[p]), hasT ? Pick(dt, points[p]) : null);
                        }
                    }
                for (int p = 0; p < pieces.Count; p++) if (changes[p]) pieces[p].morphCount++;
            }
            foreach (var piece in pieces) piece.mesh.RecalculateBounds();
            return pieces;
        }

        static T[] Pick<T>(IReadOnlyList<T> all, int[] which)
        {
            var some = new T[which.Length];
            for (int i = 0; i < which.Length; i++) some[i] = all[which[i]];
            return some;
        }

        static byte[] Pick(NativeArray<byte> all, int[] which)
        {
            var some = new byte[which.Length];
            for (int i = 0; i < which.Length; i++) some[i] = all[which[i]];
            return some;
        }
    }
}
