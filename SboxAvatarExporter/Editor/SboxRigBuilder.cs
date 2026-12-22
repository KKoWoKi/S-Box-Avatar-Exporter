using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SboxExport
{
    public sealed class SboxMeshOut
    {
        public SboxRendererEntry entry;
        public string nodeName;
        /// <summary>The name of the mesh this is a piece of (its first piece's node name), or its own.</summary>
        public string wholeName;
        public GameObject go;
        public Mesh mesh;
        public readonly List<Material> sourceMaterials = new List<Material>();
        public int morphCount;
    }

    public sealed class SboxRig
    {
        public GameObject exportRoot;
        public readonly List<Transform> bones = new List<Transform>();
        public readonly Dictionary<Transform, Transform> boneMap = new Dictionary<Transform, Transform>();
        public readonly List<SboxMeshOut> meshes = new List<SboxMeshOut>();
        /// <summary>Source material -> stand-in material carrying the exported name.</summary>
        public readonly Dictionary<Material, Material> placeholders = new Dictionary<Material, Material>();
        public readonly List<string> log = new List<string>();
        /// <summary>Highest vertex (export space, metres).</summary>
        public float topY;
        public Matrix4x4 rootInv;
        public Quaternion rootRotInv;

        public string BoneName(Transform original) => original != null && boneMap.TryGetValue(original, out var t) ? t.name : null;
    }

    /// <summary>
    /// Rebuilds the avatar as a clean, unit-scale skeleton whose rest pose is the avatar's current pose,
    /// and re-binds every exported mesh to it on the CPU. Blend shapes that are not kept are baked at
    /// their current weights. Nothing in the user's scene is modified; the copy lives in a preview scene.
    /// </summary>
    public static class SboxRigBuilder
    {
        const int MaxInfluences = 4;

        public static SboxRig Build(SboxAvatarInfo info, SboxExportSettings settings, SboxFace face,
            Func<string, string> morphName, Scene scene, string modelName)
        {
            var rig = new SboxRig();
            var root = info.root.transform;
            rig.rootInv = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
            rig.rootRotInv = Quaternion.Inverse(root.rotation);

            var entries = settings.renderers.Where(e => e.include && e.renderer != null).ToList();

            // 1. Which transforms become bones.
            var keep = new HashSet<Transform>();
            foreach (var e in entries)
            {
                var smr = e.renderer as SkinnedMeshRenderer;
                if (smr != null && smr.sharedMesh != null && smr.bones.Length > 0 && smr.sharedMesh.bindposes.Length == smr.bones.Length)
                {
                    var used = UsedBones(smr);
                    foreach (var j in used) if (smr.bones[j] != null) keep.Add(smr.bones[j]);
                    if (used.Count == 0) keep.Add(smr.rootBone != null ? smr.rootBone : smr.transform);
                }
                else keep.Add(PlacedBy(e.renderer, root));
            }
            foreach (var t in info.humanoid.Values) if (t != null) keep.Add(t);
            if (info.leftEye != null) keep.Add(info.leftEye);
            if (info.rightEye != null) keep.Add(info.rightEye);
            foreach (var t in keep.ToList())
                for (var p = t.parent; p != null && p != root; p = p.parent) keep.Add(p);
            keep.Remove(root);

            // 2. New skeleton, parents first.
            rig.exportRoot = new GameObject(modelName);
            SceneManager.MoveGameObjectToScene(rig.exportRoot, scene);
            var nodeNames = new SboxNameTable();
            nodeNames.Take(modelName);
            foreach (var t in keep.OrderBy(Depth).ThenBy(x => x.GetSiblingIndex()))
            {
                var go = new GameObject(nodeNames.Take(SboxNames.Identifier(SboxNames.Unmangle(t.name), "bone")));
                var parent = t.parent != null && rig.boneMap.TryGetValue(t.parent, out var pn) ? pn : rig.exportRoot.transform;
                go.transform.SetParent(parent, false);
                go.transform.position = rig.rootInv.MultiplyPoint3x4(t.position);
                go.transform.rotation = rig.rootRotInv * t.rotation;
                go.transform.localScale = Vector3.one;
                rig.boneMap[t] = go.transform;
                rig.bones.Add(go.transform);
            }
            if (rig.bones.Count == 0)
            {
                var go = new GameObject(nodeNames.Take("root"));
                go.transform.SetParent(rig.exportRoot.transform, false);
                rig.bones.Add(go.transform);
            }
            var boneIndex = new Dictionary<Transform, int>();
            for (int i = 0; i < rig.bones.Count; i++) boneIndex[rig.bones[i]] = i;
            var bindposes = rig.bones.Select(b => b.worldToLocalMatrix).ToArray();
            var topBone = rig.bones[0];

            // 3. Meshes.
            rig.topY = float.MinValue;
            var placeholderShader = Shader.Find("Standard") ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Hidden/InternalErrorShader");
            var materialNames = new SboxNameTable();
            foreach (var e in entries)
            {
                var whole = BuildMesh(rig, info, e, face, morphName, boneIndex, settings);
                if (whole == null) continue;
                string wholeName = null;
                foreach (var mo in Pieces(rig, whole))
                {
                    mo.nodeName = nodeNames.Take(SboxNames.Identifier(e.renderer.name, "mesh"));
                    mo.wholeName = wholeName ?? (wholeName = mo.nodeName);
                    mo.mesh.name = mo.nodeName;
                    mo.go = new GameObject(mo.nodeName);
                    mo.go.transform.SetParent(rig.exportRoot.transform, false);
                    var nsmr = mo.go.AddComponent<SkinnedMeshRenderer>();
                    mo.mesh.bindposes = bindposes;
                    nsmr.sharedMesh = mo.mesh;
                    nsmr.bones = rig.bones.ToArray();
                    nsmr.rootBone = topBone;
                    var mats = new Material[mo.sourceMaterials.Count];
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var src = mo.sourceMaterials[i];
                        if (!rig.placeholders.TryGetValue(src, out var ph))
                        {
                            ph = new Material(placeholderShader) { name = materialNames.Take(SboxNames.File(src.name, "material")) };
                            rig.placeholders[src] = ph;
                        }
                        mats[i] = ph;
                    }
                    nsmr.sharedMaterials = mats;
                    nsmr.updateWhenOffscreen = true;
                    rig.meshes.Add(mo);
                }
            }
            if (rig.topY == float.MinValue) rig.topY = 0;
            return rig;
        }

        /// <summary>The mesh itself, or its pieces when it hangs on more bones than s&box can move in one mesh.</summary>
        static List<SboxMeshOut> Pieces(SboxRig rig, SboxMeshOut whole)
        {
            var cut = SboxMeshSplit.Split(whole.mesh);
            if (cut == null) return new List<SboxMeshOut> { whole };
            rig.log.Add(whole.entry.path + ": it hangs on " + SboxMeshSplit.CountBones(whole.mesh) + " bones, and s&box moves at most 255 in one mesh, " +
                        "so it was cut into " + cut.Count + " meshes. They look and switch as one.");
            UnityEngine.Object.DestroyImmediate(whole.mesh);
            return cut.Select(piece =>
            {
                var mo = new SboxMeshOut { entry = whole.entry, mesh = piece.mesh, morphCount = piece.morphCount };
                mo.sourceMaterials.AddRange(piece.subMeshes.Select(s => whole.sourceMaterials[s]));
                return mo;
            }).ToList();
        }

        static int Depth(Transform t) { int d = 0; for (var p = t.parent; p != null; p = p.parent) d++; return d; }

        /// <summary>
        /// The object Unity places a mesh by: its own, or for a skinned one its root bone, if it has one. That's where a
        /// skinned mesh without bones (only blend shapes) sits. And when this object is mirrored, Unity turns the triangles.
        /// </summary>
        static Transform PlacedBy(Renderer r, Transform root) =>
            r is SkinnedMeshRenderer smr && smr.rootBone != null && smr.rootBone.IsChildOf(root) ? smr.rootBone : r.transform;

        static HashSet<int> UsedBones(SkinnedMeshRenderer smr)
        {
            var used = new HashSet<int>();
            var mesh = smr.sharedMesh;
            var weights = mesh.GetAllBoneWeights();
            for (int i = 0; i < weights.Length; i++)
                if (weights[i].weight > 0f && weights[i].boneIndex < smr.bones.Length) used.Add(weights[i].boneIndex);
            return used;
        }

        static SboxMeshOut BuildMesh(SboxRig rig, SboxAvatarInfo info, SboxRendererEntry e, SboxFace face,
            Func<string, string> morphName, Dictionary<Transform, int> boneIndex, SboxExportSettings settings)
        {
            var r = e.renderer;
            var smr = r as SkinnedMeshRenderer;
            var mf = smr == null ? r.GetComponent<MeshFilter>() : null;
            Mesh src = smr != null ? smr.sharedMesh : (mf != null ? mf.sharedMesh : null);
            if (src == null) { rig.log.Add("Skipped " + e.path + ": no mesh."); return null; }

            // Sub-meshes Unity actually draws (material present, triangles).
            var mats = r.sharedMaterials;
            var subs = new List<int>();
            var mo = new SboxMeshOut { entry = e };
            for (int s = 0; s < src.subMeshCount; s++)
            {
                if (src.GetTopology(s) != MeshTopology.Triangles) continue;
                var m = s < mats.Length ? mats[s] : null;
                if (m == null) continue;
                subs.Add(s);
                mo.sourceMaterials.Add(m);
            }
            if (subs.Count == 0) { rig.log.Add("Skipped " + e.path + ": no sub-mesh with a material."); return null; }
            if (mats.Length > src.subMeshCount)
                rig.log.Add(e.path + ": " + (mats.Length - src.subMeshCount) + " extra material slot(s) (multi-pass effects like outlines/fur) were ignored.");

            int vc = src.vertexCount;
            var verts = src.vertices;
            var normals = src.normals;
            var tangents = src.tangents;
            bool hasN = normals != null && normals.Length == vc;
            bool hasT = tangents != null && tangents.Length == vc;
            if (!hasN) normals = new Vector3[vc];
            if (!hasT) tangents = new Vector4[vc];

            // Blend shapes: keep some as morphs, bake the rest at their current weight.
            var kept = new List<int>();
            var held = new List<string>();
            var dv = new Vector3[vc];
            var dn = new Vector3[vc];
            var dt = new Vector3[vc];
            if (smr != null)
            {
                for (int s = 0; s < src.blendShapeCount; s++)
                {
                    var name = src.GetBlendShapeName(s);
                    bool keepIt = (settings.keepAllBlendShapes || face.keep.Contains(name)) && morphName(name) != null;
                    if (keepIt && SboxFace.ShapeHasDeltas(src, s)) { kept.Add(s); continue; }
                    float set = smr.GetBlendShapeWeight(s), w = SboxFace.Held(src, s, set);
                    if (Mathf.Abs(set - w) > 0.01f) held.Add("'" + name + "' " + Short(set) + " -> " + Short(w));
                    if (Mathf.Abs(w) < 1e-4f) continue;
                    ApplyShape(src, s, w, verts, normals, tangents, hasN, hasT, dv, dn, dt);
                }
            }
            if (held.Count > 0)
                rig.log.Add(e.path + ": blend shapes past their range are held at its end, as VRChat does: " +
                            string.Join(", ", held.Take(8)) + (held.Count > 8 ? " and " + (held.Count - 8) + " more" : "") + ".");

            // Normals that point nowhere can't be lit: such a mesh comes out flat, as if it lit itself. Work those out from
            // the mesh's shape (all of them when most are broken, there are none, or the option asks for it).
            var triangles = subs.Select(x => src.GetTriangles(x)).ToList();
            SboxNormals calc = null;
            Vector3[] calcBase = null;
            bool allNew = !hasN || settings.recalculateNormals;
            bool[] renew = null;
            if (hasN && !allNew)
            {
                bool any = false;
                foreach (var n in normals) if (SboxNormals.Empty(n)) { any = true; break; }
                if (any)
                {
                    calc = new SboxNormals(verts, triangles);
                    int empty = calc.CountEmpty(normals, out int used);
                    allNew = empty * 2 > used;
                    if (empty > 0)
                        rig.log.Add(e.path + ": " + (allNew ? "its normals are missing (" : "") + empty + " of " + used + " normals point nowhere" +
                                    (allNew ? "), so all were worked out from its shape." : ", worked out from the mesh's shape."));
                    if (empty == 0) calc = null;
                    else if (!allNew)
                    {
                        renew = new bool[vc];
                        for (int i = 0; i < vc; i++) renew[i] = SboxNormals.Empty(normals[i]);
                    }
                }
            }
            else if (!hasN) rig.log.Add(e.path + ": it has no normals, so they were worked out from its shape.");
            if (allNew)
            {
                if (calc == null) calc = new SboxNormals(verts, triangles);
                hasN = true;
                hasT = false;   // tangents belong to the normals they were made with
            }
            if (calc != null)
            {
                calcBase = calc.For(verts);
                for (int i = 0; i < vc; i++) if (allNew || renew[i]) normals[i] = calcBase[i];
            }

            // Skinning matrices into export space.
            var placedBy = PlacedBy(r, info.root.transform);
            Matrix4x4[] skin;
            int[] newIndex;
            bool skinned = smr != null && smr.bones.Length > 0 && src.bindposes.Length == smr.bones.Length;
            int fallback;
            if (skinned)
            {
                var bones = smr.bones;
                var bp = src.bindposes;
                skin = new Matrix4x4[bones.Length];
                newIndex = new int[bones.Length];
                fallback = -1;
                for (int j = 0; j < bones.Length; j++)
                {
                    if (bones[j] != null && rig.boneMap.TryGetValue(bones[j], out var nb))
                    {
                        skin[j] = rig.rootInv * bones[j].localToWorldMatrix * bp[j];
                        newIndex[j] = boneIndex[nb];
                        if (fallback < 0) fallback = newIndex[j];
                    }
                    else
                    {
                        skin[j] = rig.rootInv * smr.transform.localToWorldMatrix;
                        newIndex[j] = -1;
                    }
                }
                if (fallback < 0) fallback = 0;
                for (int j = 0; j < newIndex.Length; j++) if (newIndex[j] < 0) newIndex[j] = fallback;
            }
            else
            {
                skin = new[] { rig.rootInv * placedBy.localToWorldMatrix };
                fallback = rig.boneMap.TryGetValue(placedBy, out var nb) ? boneIndex[nb] : 0;
                newIndex = new[] { fallback };
            }

            var outPos = new Vector3[vc];
            var outNrm = new Vector3[vc];
            var outTan = new Vector4[vc];
            var lin = new Matrix4x4[vc];
            var bonesPerVertex = new byte[vc];
            var outWeights = new List<BoneWeight1>(vc * 2);
            var tmp = new List<KeyValuePair<int, float>>(8);

            Unity.Collections.NativeArray<byte> bpv = default;
            Unity.Collections.NativeArray<BoneWeight1> bw = default;
            if (skinned) { bpv = src.GetBonesPerVertex(); bw = src.GetAllBoneWeights(); }
            int cursor = 0;
            int lost = 0;
            for (int i = 0; i < vc; i++)
            {
                var acc = new Matrix4x4();
                float total = 0;
                tmp.Clear();
                if (skinned)
                {
                    int n = bpv.Length == vc ? bpv[i] : 0;
                    for (int k = 0; k < n; k++)
                    {
                        var w = bw[cursor + k];
                        if (w.weight <= 0f || w.boneIndex >= skin.Length) continue;
                        AddScaled(ref acc, skin[w.boneIndex], w.weight);
                        total += w.weight;
                        Merge(tmp, newIndex[w.boneIndex], w.weight);
                    }
                    cursor += n;
                }
                if (total < 1e-6f)
                {
                    acc = skin[0];
                    tmp.Clear();
                    tmp.Add(new KeyValuePair<int, float>(newIndex[0], 1f));
                }
                else if (Mathf.Abs(total - 1f) > 1e-4f) Scale(ref acc, 1f / total);
                acc.m30 = 0; acc.m31 = 0; acc.m32 = 0; acc.m33 = 1;
                lin[i] = acc;

                outPos[i] = acc.MultiplyPoint3x4(verts[i]);
                if (!SboxNormals.Finite(outPos[i])) { outPos[i] = Vector3.zero; lost++; }
                if (outPos[i].y > rig.topY) rig.topY = outPos[i].y;
                float det = Det3(acc);
                float sign = det < 0 ? -1f : 1f;
                var nrm = Cofactor(acc, normals[i]) * sign;
                outNrm[i] = nrm.sqrMagnitude > 1e-20f ? nrm.normalized : Vector3.up;
                if (hasT)
                {
                    var t3 = acc.MultiplyVector(new Vector3(tangents[i].x, tangents[i].y, tangents[i].z));
                    t3 = t3.sqrMagnitude > 1e-20f ? t3.normalized : Vector3.right;
                    outTan[i] = new Vector4(t3.x, t3.y, t3.z, (tangents[i].w < 0 ? -1f : 1f) * sign);
                }

                // Influences: merged, strongest first, at most four, normalised.
                tmp.Sort((a, b) => b.Value.CompareTo(a.Value));
                int count = Mathf.Min(MaxInfluences, tmp.Count);
                float sum = 0;
                for (int k = 0; k < count; k++) sum += tmp[k].Value;
                if (sum <= 0) { count = 1; tmp.Clear(); tmp.Add(new KeyValuePair<int, float>(fallback, 1f)); sum = 1f; }
                bonesPerVertex[i] = (byte)count;
                for (int k = 0; k < count; k++)
                    outWeights.Add(new BoneWeight1 { boneIndex = tmp[k].Key, weight = tmp[k].Value / sum });
            }

            var mesh = new Mesh();
            mesh.indexFormat = vc > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices = outPos;
            mesh.normals = outNrm;
            if (hasT) mesh.tangents = outTan;
            var uv = new List<Vector2>();
            src.GetUVs(0, uv);
            if (uv.Count == vc) mesh.SetUVs(0, uv);
            mesh.subMeshCount = subs.Count;
            // The mesh carries its mirroring in its points now, so its triangles are turned around for good, as Unity turns
            // them when it draws it. Otherwise a mirrored part (an earring copied to the other side) would be inside out.
            bool mirrored = Det3(placedBy.localToWorldMatrix) < 0f;
            for (int k = 0; k < subs.Count; k++)
            {
                var tri = triangles[k];
                if (mirrored)
                    for (int i = 0; i + 2 < tri.Length; i += 3) { int x = tri[i]; tri[i] = tri[i + 1]; tri[i + 1] = x; }
                mesh.SetTriangles(tri, k, false);
            }
            if (lost > 0) rig.log.Add(SboxAvatarExporter.Warn + e.path + ": " + lost + " vertices have no valid position. Check the mesh in Unity.");

            using (var bpvOut = new Unity.Collections.NativeArray<byte>(bonesPerVertex, Unity.Collections.Allocator.Temp))
            using (var wOut = new Unity.Collections.NativeArray<BoneWeight1>(outWeights.ToArray(), Unity.Collections.Allocator.Temp))
                mesh.SetBoneWeights(bpvOut, wOut);

            // Kept blend shapes, deltas carried into export space by each vertex's skinning matrix.
            var odv = new Vector3[vc];
            var odn = new Vector3[vc];
            var odt = new Vector3[vc];
            var moved = calc != null ? new Vector3[vc] : null;
            foreach (var s in kept)
            {
                var name = morphName(src.GetBlendShapeName(s));
                int frames = src.GetBlendShapeFrameCount(s);
                float full = SboxFace.Full(src, s);
                float lastWeight = float.MinValue;
                for (int f = 0; f < frames; f++)
                {
                    float fw = src.GetBlendShapeFrameWeight(s, f);
                    if (fw <= lastWeight || fw <= 0f) continue;   // weights don't go below 0
                    lastWeight = fw;
                    src.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    if (calc != null)
                    {
                        // Normals worked out from the shape turn the way the blend shape bends it.
                        for (int i = 0; i < vc; i++) moved[i] = verts[i] + dv[i];
                        var bent = calc.For(moved);
                        for (int i = 0; i < vc; i++) if (allNew || renew[i]) dn[i] = bent[i] - calcBase[i];
                    }
                    for (int i = 0; i < vc; i++)
                    {
                        odv[i] = lin[i].MultiplyVector(dv[i]);
                        odn[i] = lin[i].MultiplyVector(dn[i]);
                        odt[i] = lin[i].MultiplyVector(dt[i]);
                    }
                    mesh.AddBlendShapeFrame(name, fw * 100f / full, odv, odn, hasT ? odt : null);
                }
                mo.morphCount++;
            }

            if (allNew && uv.Count == vc) mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mo.mesh = mesh;
            return mo;
        }

        static string Short(float weight) => weight.ToString("0.##", CultureInfo.InvariantCulture);

        static void Merge(List<KeyValuePair<int, float>> list, int bone, float w)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Key == bone) { list[i] = new KeyValuePair<int, float>(bone, list[i].Value + w); return; }
            list.Add(new KeyValuePair<int, float>(bone, w));
        }

        static void ApplyShape(Mesh mesh, int s, float weight, Vector3[] v, Vector3[] n, Vector4[] t, bool hasN, bool hasT,
            Vector3[] dv, Vector3[] dn, Vector3[] dt)
        {
            int fc = mesh.GetBlendShapeFrameCount(s);
            if (fc == 0) return;
            float w0 = mesh.GetBlendShapeFrameWeight(s, 0);
            if (fc == 1 || weight <= w0)
            {
                Accumulate(mesh, s, 0, Mathf.Approximately(w0, 0) ? 0 : weight / w0, v, n, t, hasN, hasT, dv, dn, dt);
                return;
            }
            float wl = mesh.GetBlendShapeFrameWeight(s, fc - 1);
            if (weight >= wl)
            {
                Accumulate(mesh, s, fc - 1, Mathf.Approximately(wl, 0) ? 0 : weight / wl, v, n, t, hasN, hasT, dv, dn, dt);
                return;
            }
            int k = 0;
            while (k < fc - 2 && mesh.GetBlendShapeFrameWeight(s, k + 1) < weight) k++;
            float wa = mesh.GetBlendShapeFrameWeight(s, k), wb = mesh.GetBlendShapeFrameWeight(s, k + 1);
            float u = Mathf.Approximately(wb, wa) ? 1f : (weight - wa) / (wb - wa);
            Accumulate(mesh, s, k, 1f - u, v, n, t, hasN, hasT, dv, dn, dt);
            Accumulate(mesh, s, k + 1, u, v, n, t, hasN, hasT, dv, dn, dt);
        }

        static void Accumulate(Mesh mesh, int s, int frame, float scale, Vector3[] v, Vector3[] n, Vector4[] t, bool hasN, bool hasT,
            Vector3[] dv, Vector3[] dn, Vector3[] dt)
        {
            if (Mathf.Abs(scale) < 1e-6f) return;
            mesh.GetBlendShapeFrameVertices(s, frame, dv, dn, dt);
            for (int i = 0; i < v.Length; i++)
            {
                v[i] += dv[i] * scale;
                if (hasN) n[i] += dn[i] * scale;
                if (hasT) t[i] += new Vector4(dt[i].x, dt[i].y, dt[i].z, 0) * scale;
            }
        }

        static void AddScaled(ref Matrix4x4 a, Matrix4x4 m, float w)
        {
            a.m00 += m.m00 * w; a.m01 += m.m01 * w; a.m02 += m.m02 * w; a.m03 += m.m03 * w;
            a.m10 += m.m10 * w; a.m11 += m.m11 * w; a.m12 += m.m12 * w; a.m13 += m.m13 * w;
            a.m20 += m.m20 * w; a.m21 += m.m21 * w; a.m22 += m.m22 * w; a.m23 += m.m23 * w;
        }

        static void Scale(ref Matrix4x4 a, float s)
        {
            a.m00 *= s; a.m01 *= s; a.m02 *= s; a.m03 *= s;
            a.m10 *= s; a.m11 *= s; a.m12 *= s; a.m13 *= s;
            a.m20 *= s; a.m21 *= s; a.m22 *= s; a.m23 *= s;
        }

        static float Det3(Matrix4x4 m) =>
            m.m00 * (m.m11 * m.m22 - m.m12 * m.m21) - m.m01 * (m.m10 * m.m22 - m.m12 * m.m20) + m.m02 * (m.m10 * m.m21 - m.m11 * m.m20);

        /// <summary>cofactor(M) * n: transforms a normal like the inverse transpose, up to scale.</summary>
        static Vector3 Cofactor(Matrix4x4 m, Vector3 n)
        {
            float c00 = m.m11 * m.m22 - m.m12 * m.m21, c01 = m.m12 * m.m20 - m.m10 * m.m22, c02 = m.m10 * m.m21 - m.m11 * m.m20;
            float c10 = m.m02 * m.m21 - m.m01 * m.m22, c11 = m.m00 * m.m22 - m.m02 * m.m20, c12 = m.m01 * m.m20 - m.m00 * m.m21;
            float c20 = m.m01 * m.m12 - m.m02 * m.m11, c21 = m.m02 * m.m10 - m.m00 * m.m12, c22 = m.m00 * m.m11 - m.m01 * m.m10;
            return new Vector3(c00 * n.x + c01 * n.y + c02 * n.z, c10 * n.x + c11 * n.y + c12 * n.z, c20 * n.x + c21 * n.y + c22 * n.z);
        }
    }
}
