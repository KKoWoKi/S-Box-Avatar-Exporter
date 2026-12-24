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
        /// <summary>For each of those, its slot on the renderer, and the stand-in material it has in the FBX.</summary>
        public readonly List<int> slots = new List<int>();
        public readonly List<Material> standIns = new List<Material>();
        public int morphCount;
        /// <summary>Outputs of the avatar's animator that all have to be on for it to show, besides those of its object.</summary>
        public List<int> cutBy = new List<int>();
        /// <summary>Triangles to cut out as meshes of their own, by those outputs; the first are the ones that stay.</summary>
        internal List<KeyValuePair<List<int>, List<int>[]>> cuts;
    }

    /// <summary>A material slot that the avatar's menu gives other materials. It has a material of its own in the model, so only it changes.</summary>
    public sealed class SboxSwap
    {
        public Renderer renderer;
        public int slot;
        public int output;
        public Material source;
        public Material standIn;
        /// <summary>What it can be, in the order of the output's numbers. Null for no material.</summary>
        public List<Material> choices;
    }

    public sealed class SboxRig
    {
        public GameObject exportRoot;
        public readonly List<Transform> bones = new List<Transform>();
        public readonly Dictionary<Transform, Transform> boneMap = new Dictionary<Transform, Transform>();
        public readonly List<SboxMeshOut> meshes = new List<SboxMeshOut>();
        /// <summary>Source material -> stand-in material carrying the exported name.</summary>
        public readonly Dictionary<Material, Material> placeholders = new Dictionary<Material, Material>();
        public readonly List<SboxSwap> swaps = new List<SboxSwap>();
        public readonly SboxNameTable materialNames = new SboxNameTable();
        public readonly List<string> log = new List<string>();
        /// <summary>Bones no mesh hangs on. The model names them, or s&box would leave them out.</summary>
        public readonly List<string> looseBones = new List<string>();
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

        public static SboxRig Build(SboxAvatarInfo info, SboxExportSettings settings, SboxMorphs morphs, SboxToggles toggles,
            Scene scene, string modelName)
        {
            var rig = new SboxRig();
            var root = info.root.transform;
            rig.rootInv = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
            rig.rootRotInv = Quaternion.Inverse(root.rotation);

            var entries = settings.renderers.Where(e => e.include && e.renderer != null).ToList();

            // 1. Which transforms become bones.
            var keep = Bones(info, settings, toggles);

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
            foreach (var e in entries)
            {
                var whole = BuildMesh(rig, info, e, morphs, toggles, boneIndex, settings);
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
                    for (int i = 0; i < mo.sourceMaterials.Count; i++) mo.standIns.Add(StandIn(rig, toggles, placeholderShader, e.renderer, mo.slots[i], mo.sourceMaterials[i]));
                    nsmr.sharedMaterials = mo.standIns.ToArray();
                    nsmr.updateWhenOffscreen = true;
                    rig.meshes.Add(mo);
                }
            }
            if (rig.topY == float.MinValue) rig.topY = 0;
            return rig;
        }

        /// <summary>
        /// Leaves each mesh with only the bones it hangs on, which halves a big avatar's file, and finds the bones no mesh
        /// hangs on. The first mesh keeps every bone, so that all of them are bones in the file. Call this last: from here on
        /// a mesh's bone numbers are its own, not those of <see cref="SboxRig.bones"/>.
        /// </summary>
        public static void KeepOwnBones(SboxRig rig)
        {
            int entries = 0;
            var used = new HashSet<int>();
            for (int m = 0; m < rig.meshes.Count; m++)
            {
                var mesh = rig.meshes[m].mesh;
                var smr = rig.meshes[m].go.GetComponent<SkinnedMeshRenderer>();
                var bones = smr.bones;
                var own = UsedBones(mesh, bones.Length).OrderBy(i => i).ToArray();
                used.UnionWith(own);
                entries += own.Length;
                if (m == 0) continue;
                if (own.Length == 0) own = new[] { 0 };
                var bindposes = mesh.bindposes;
                var to = new int[bones.Length];
                for (int i = 0; i < own.Length; i++) to[own[i]] = i;
                var perVertex = mesh.GetBonesPerVertex().ToArray();
                var weights = mesh.GetAllBoneWeights().ToArray();
                for (int i = 0; i < weights.Length; i++) weights[i].boneIndex = to[weights[i].boneIndex];
                using (var c = new Unity.Collections.NativeArray<byte>(perVertex, Unity.Collections.Allocator.Temp))
                using (var w = new Unity.Collections.NativeArray<BoneWeight1>(weights, Unity.Collections.Allocator.Temp))
                    mesh.SetBoneWeights(c, w);
                mesh.bindposes = own.Select(i => bindposes[i]).ToArray();
                smr.bones = own.Select(i => bones[i]).ToArray();
            }
            rig.looseBones.Clear();
            for (int i = 0; i < rig.bones.Count; i++) if (!used.Contains(i)) rig.looseBones.Add(rig.bones[i].name);

            // s&box keeps one table of the bones of all meshes, with room for 65,536 entries. With more, the last meshes move
            // with other meshes' bones and look torn apart. The bones no mesh hangs on count for every mesh, and each mesh with
            // blend shapes takes room for all of the model's, and for the mouth shapes of speech.
            entries += rig.meshes.Count * rig.looseBones.Count;
            var names = new HashSet<string>(rig.meshes.SelectMany(m => Enumerable.Range(0, m.mesh.blendShapeCount).Select(i => m.mesh.GetBlendShapeName(i))));
            entries += rig.meshes.Count(m => m.mesh.blendShapeCount > 0) * (names.Count + 20);
            if (entries > 65000)
                rig.log.Add(SboxAvatarExporter.Warn + "This avatar has more meshes and blend shapes than s&box can keep track of (" + rig.meshes.Count + " meshes, " +
                            names.Count + " blend shapes). Its last meshes may look torn apart there. Leave out meshes you don't need" +
                            (names.Count > 300 ? ", or blend shapes" : "") + ".");
        }

        /// <summary>The objects that become bones: those that carry a mesh or belong to the body, and everything above them.</summary>
        public static HashSet<Transform> Bones(SboxAvatarInfo info, SboxExportSettings settings, SboxToggles toggles)
        {
            var root = info.root.transform;
            var keep = new HashSet<Transform>();
            foreach (var e in settings.renderers.Where(e => e.include && e.renderer != null))
            {
                var smr = e.renderer as SkinnedMeshRenderer;
                // (Unity copies the whole list each time it's asked for the bones.)
                var bones = smr != null ? smr.bones : null;
                if (smr != null && smr.sharedMesh != null && bones.Length > 0 && smr.sharedMesh.bindposes.Length == bones.Length)
                {
                    var used = UsedBones(smr.sharedMesh, bones.Length);
                    foreach (var j in used) if (bones[j] != null) keep.Add(Carrier(bones[j], toggles));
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
            return keep;
        }

        /// <summary>The bone that carries what hangs on this one: itself, or the one above it for a bone that's only there to hide triangles.</summary>
        static Transform Carrier(Transform bone, SboxToggles toggles)
        {
            while (bone.parent != null && toggles.IsHelper(bone)) bone = bone.parent;
            return bone;
        }

        /// <summary>The material a slot has in the FBX. Slots with the same material share it, but one that can be given others has its own.</summary>
        static Material StandIn(SboxRig rig, SboxToggles toggles, Shader shader, Renderer renderer, int slot, Material source)
        {
            int output = toggles.SwapOutput(renderer, slot);
            if (output >= 0)
            {
                var swap = rig.swaps.FirstOrDefault(x => x.renderer == renderer && x.slot == slot);
                if (swap == null)
                {
                    swap = new SboxSwap { renderer = renderer, slot = slot, output = output, source = source, choices = toggles.Choices(renderer, slot) };
                    swap.standIn = new Material(shader) { name = rig.materialNames.Take(SboxNames.File(source.name + " on " + renderer.name, "material")) };
                    rig.swaps.Add(swap);
                }
                return swap.standIn;
            }
            if (!rig.placeholders.TryGetValue(source, out var ph))
            {
                ph = new Material(shader) { name = rig.materialNames.Take(SboxNames.File(source.name, "material")) };
                rig.placeholders[source] = ph;
            }
            return ph;
        }

        /// <summary>
        /// The mesh itself, or its pieces: when the avatar's menu hides some of its triangles on their own, or when it hangs
        /// on more bones than s&box can move in one mesh.
        /// </summary>
        static List<SboxMeshOut> Pieces(SboxRig rig, SboxMeshOut whole)
        {
            var list = new List<SboxMeshOut>();
            if (whole.cuts == null) list.Add(whole);
            else
            {
                var pieces = SboxMeshSplit.Make(whole.mesh, whole.cuts.Select(c => c.Value).ToList());
                for (int i = 0; i < pieces.Count; i++) list.Add(PieceOf(whole, pieces[i], whole.cuts[i].Key));
                UnityEngine.Object.DestroyImmediate(whole.mesh);
            }
            return list.SelectMany(part =>
            {
                var cut = SboxMeshSplit.Split(part.mesh);
                if (cut == null) return new List<SboxMeshOut> { part };
                rig.log.Add(part.entry.path + ": it hangs on " + SboxMeshSplit.CountBones(part.mesh) + " bones, and s&box moves at most 255 in one mesh, " +
                            "so it was cut into " + cut.Count + " meshes. They look and switch as one.");
                UnityEngine.Object.DestroyImmediate(part.mesh);
                return cut.Select(piece => PieceOf(part, piece, part.cutBy)).ToList();
            }).ToList();
        }

        static SboxMeshOut PieceOf(SboxMeshOut whole, SboxMeshSplit.Piece piece, List<int> cutBy)
        {
            var mo = new SboxMeshOut { entry = whole.entry, mesh = piece.mesh, morphCount = piece.morphCount, cutBy = cutBy };
            mo.sourceMaterials.AddRange(piece.subMeshes.Select(s => whole.sourceMaterials[s]));
            mo.slots.AddRange(piece.subMeshes.Select(s => whole.slots[s]));
            return mo;
        }

        /// <summary>
        /// Sorts a mesh's triangles by the outputs that hide them. Null when nothing does. Triangles that never show are
        /// left out.
        /// </summary>
        static List<KeyValuePair<List<int>, List<int>[]>> Cuts(List<int[]> triangles, HashSet<int>[] hidden)
        {
            var plain = new KeyValuePair<List<int>, List<int>[]>(new List<int>(), new List<int>[triangles.Count]);
            var all = new Dictionary<string, KeyValuePair<List<int>, List<int>[]>> { [""] = plain };
            var by = new HashSet<int>();
            for (int s = 0; s < triangles.Count; s++)
            {
                var tri = triangles[s];
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    by.Clear();
                    for (int c = 0; c < 3; c++) if (hidden[tri[i + c]] != null) by.UnionWith(hidden[tri[i + c]]);
                    if (by.Contains(-1)) continue;
                    var key = by.Count == 0 ? "" : string.Join(",", by.OrderBy(x => x));
                    if (!all.TryGetValue(key, out var group)) all[key] = group = new KeyValuePair<List<int>, List<int>[]>(by.OrderBy(x => x).ToList(), new List<int>[triangles.Count]);
                    var list = group.Value[s] ?? (group.Value[s] = new List<int>());
                    list.Add(tri[i]); list.Add(tri[i + 1]); list.Add(tri[i + 2]);
                }
            }
            return all.Values.Where(g => g.Value.Any(x => x != null)).ToList();
        }

        static int Depth(Transform t) { int d = 0; for (var p = t.parent; p != null; p = p.parent) d++; return d; }

        /// <summary>
        /// The object Unity places a mesh by: its own, or for a skinned one its root bone, if it has one. That's where a
        /// skinned mesh without bones (only blend shapes) sits. And when this object is mirrored, Unity turns the triangles.
        /// </summary>
        static Transform PlacedBy(Renderer r, Transform root) =>
            r is SkinnedMeshRenderer smr && smr.rootBone != null && smr.rootBone.IsChildOf(root) ? smr.rootBone : r.transform;

        static HashSet<int> UsedBones(Mesh mesh, int bones)
        {
            var used = new bool[bones];
            var weights = mesh.GetAllBoneWeights();
            for (int i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                if (w.weight > 0f && w.boneIndex < bones) used[w.boneIndex] = true;
            }
            return new HashSet<int>(Enumerable.Range(0, bones).Where(i => used[i]));
        }

        static SboxMeshOut BuildMesh(SboxRig rig, SboxAvatarInfo info, SboxRendererEntry e, SboxMorphs morphs, SboxToggles toggles,
            Dictionary<Transform, int> boneIndex, SboxExportSettings settings)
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
                mo.slots.Add(s);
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
                    if (morphs.Get(smr, name) != null && SboxFace.ShapeHasDeltas(src, s)) { kept.Add(s); continue; }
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
            // Bones that are only there to hide what hangs on them: for each, the output that shows it.
            int?[] cutter = null;
            HashSet<int>[] hidden = null;
            if (skinned)
            {
                var bones = smr.bones;
                var bp = src.bindposes;
                skin = new Matrix4x4[bones.Length];
                newIndex = new int[bones.Length];
                fallback = -1;
                for (int j = 0; j < bones.Length; j++)
                {
                    var cut = toggles.Cut(bones[j]);
                    if (cut != null && cut != -2)
                    {
                        if (cutter == null) { cutter = new int?[bones.Length]; hidden = new HashSet<int>[vc]; }
                        cutter[j] = cut;
                    }
                    if (bones[j] != null && rig.boneMap.TryGetValue(Carrier(bones[j], toggles), out var nb))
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
                        if (cutter != null && cutter[w.boneIndex] != null) (hidden[i] ?? (hidden[i] = new HashSet<int>())).Add(cutter[w.boneIndex].Value);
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
            if (hidden != null) mo.cuts = Cuts(triangles, hidden);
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
                var name = morphs.Get(smr, src.GetBlendShapeName(s)).name;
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
