using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace SboxExport
{
    /// <summary>
    /// Everything we read from a VRChat avatar without needing the VRChat SDK at compile time
    /// (the descriptor is read through SerializedObject).
    /// </summary>
    public sealed class SboxAvatarInfo
    {
        public GameObject root;
        public Animator animator;
        public readonly Dictionary<HumanBodyBones, Transform> humanoid = new Dictionary<HumanBodyBones, Transform>();
        public Transform armatureRoot;

        public Component descriptor;
        public int lipSync = -1;                 // 0 Default, 1 JawFlapBone, 2 JawFlapBlendShape, 3 VisemeBlendShape, 4 ParameterOnly
        public SkinnedMeshRenderer visemeMesh;
        public string[] visemeShapes = new string[0];
        public string mouthOpenShape = "";
        public Vector3 viewPosition;
        public bool hasViewPosition;
        public int eyelidType;                   // 0 None, 1 Bones, 2 Blendshapes
        public SkinnedMeshRenderer eyelidMesh;
        public int[] eyelidShapes = new int[0];  // blink, lookUp, lookDown (blend shape indices)
        public Transform leftEye, rightEye;

        public readonly List<FxSource> fx = new List<FxSource>();
        /// <summary>The avatar's other animators (locomotion, gestures, actions...).</summary>
        public readonly List<RuntimeAnimatorController> others = new List<RuntimeAnimatorController>();
        public readonly List<string> notes = new List<string>();

        public sealed class FxSource
        {
            public RuntimeAnimatorController controller;
            public Transform pathRoot;
            public string origin;
        }

        public static SboxAvatarInfo Read(GameObject root)
        {
            var info = new SboxAvatarInfo { root = root };
            info.ReadHumanoid();
            info.ReadDescriptor();
            info.ReadModularAvatarAnimators();
            return info;
        }

        /// <summary>The avatar an object belongs to: the object itself, or the one above it with the avatar descriptor. Null for anything else.</summary>
        public static GameObject AvatarOf(GameObject go)
        {
            for (var t = go != null ? go.transform : null; t != null; t = t.parent)
                if (t.GetComponents<Component>().Any(c => c != null && c.GetType().Name == "VRCAvatarDescriptor")) return t.gameObject;
            var animator = go != null ? go.GetComponentInParent<Animator>(true) : null;
            return animator != null && animator.avatar != null && animator.avatar.isHuman ? animator.gameObject : null;
        }

        /// <summary>The avatars in the open scenes, the ones that are switched on first.</summary>
        public static List<GameObject> InOpenScenes()
        {
            var type = TypeCache.GetTypesDerivedFrom<MonoBehaviour>().FirstOrDefault(t => t.Name == "VRCAvatarDescriptor");
            var found = type != null
                ? UnityEngine.Object.FindObjectsOfType(type, true).OfType<Component>()
                : UnityEngine.Object.FindObjectsOfType<Animator>(true).Where(a => a.avatar != null && a.avatar.isHuman);
            return found.Select(c => c.gameObject).Where(g => (g.hideFlags & HideFlags.HideInHierarchy) == 0)
                .OrderBy(g => g.activeInHierarchy ? 0 : 1).ThenBy(g => g.name).ToList();
        }

        void ReadHumanoid()
        {
            animator = root.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
            {
                notes.Add("No humanoid Animator avatar on the root: the s&box side cannot animate this model.");
                return;
            }

            foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (b == HumanBodyBones.LastBone) continue;
                Transform t = null;
                try { t = animator.GetBoneTransform(b); } catch { }
                if (t != null) humanoid[b] = t;
            }

            if (humanoid.Count == 0)
            {
                // GetBoneTransform can fail on inactive objects; fall back to the human description.
                var all = root.GetComponentsInChildren<Transform>(true);
                foreach (var hb in animator.avatar.humanDescription.human)
                {
                    int idx = Array.IndexOf(HumanTrait.BoneName, hb.humanName);
                    if (idx < 0 || idx >= (int)HumanBodyBones.LastBone) continue;
                    var t = all.FirstOrDefault(x => x.name == hb.boneName);
                    if (t != null) humanoid[(HumanBodyBones)idx] = t;
                }
                if (humanoid.Count > 0) notes.Add("Humanoid bones resolved from the avatar's human description (Animator lookup failed).");
            }

            if (humanoid.TryGetValue(HumanBodyBones.Hips, out var hips))
            {
                var t = hips;
                while (t.parent != null && t.parent != root.transform) t = t.parent;
                armatureRoot = t.parent == root.transform ? t : null;
            }
            if (armatureRoot == null)
            {
                foreach (Transform c in root.transform)
                    if (c.name.IndexOf("armature", StringComparison.OrdinalIgnoreCase) >= 0) { armatureRoot = c; break; }
            }
        }

        void ReadDescriptor()
        {
            descriptor = root.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "VRCAvatarDescriptor");
            if (descriptor == null)
            {
                notes.Add("No VRCAvatarDescriptor found: visemes, eye height and FX expressions are guessed.");
                return;
            }

            var so = new SerializedObject(descriptor);
            lipSync = Int(so, "lipSync", -1);
            visemeMesh = Obj<SkinnedMeshRenderer>(so, "VisemeSkinnedMesh");
            visemeShapes = Strings(so, "VisemeBlendShapes");
            mouthOpenShape = Str(so, "MouthOpenBlendShapeName");
            var vp = so.FindProperty("ViewPosition");
            if (vp != null) { viewPosition = vp.vector3Value; hasViewPosition = true; }
            eyelidType = Int(so, "customEyeLookSettings.eyelidType", 0);
            eyelidMesh = Obj<SkinnedMeshRenderer>(so, "customEyeLookSettings.eyelidsSkinnedMesh");
            eyelidShapes = Ints(so, "customEyeLookSettings.eyelidsBlendshapes");
            leftEye = Obj<Transform>(so, "customEyeLookSettings.leftEye");
            rightEye = Obj<Transform>(so, "customEyeLookSettings.rightEye");

            bool customized = Bool(so, "customizeAnimationLayers", true);
            var layers = so.FindProperty("baseAnimationLayers");
            if (customized && layers != null && layers.isArray)
            {
                for (int i = 0; i < layers.arraySize; i++)
                {
                    var el = layers.GetArrayElementAtIndex(i);
                    int type = el.FindPropertyRelative("type")?.intValue ?? -1;
                    bool isDefault = el.FindPropertyRelative("isDefault")?.boolValue ?? true;
                    var ctrl = el.FindPropertyRelative("animatorController")?.objectReferenceValue as RuntimeAnimatorController;
                    if (isDefault || ctrl == null) continue;
                    if (type == 5) fx.Add(new FxSource { controller = ctrl, pathRoot = root.transform, origin = "Avatar Descriptor FX (" + ctrl.name + ")" });
                    else others.Add(ctrl);
                }
            }
        }

        void ReadModularAvatarAnimators()
        {
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null || c.GetType().Name != "ModularAvatarMergeAnimator") continue;
                var so = new SerializedObject(c);
                var ctrl = Obj<RuntimeAnimatorController>(so, "animator");
                if (ctrl == null) continue;
                int layerType = Int(so, "layerType", 5);
                if (layerType != 5) continue;
                int pathMode = Int(so, "pathMode", 0);
                Transform pathRoot = c.transform;
                var rel = so.FindProperty("relativePathRoot.referencePath");
                if (rel != null && !string.IsNullOrEmpty(rel.stringValue))
                    pathRoot = root.transform.Find(rel.stringValue) ?? pathRoot;
                if (pathMode == 1) pathRoot = root.transform;
                fx.Add(new FxSource
                {
                    controller = ctrl,
                    pathRoot = pathRoot,
                    origin = "MA Merge Animator on " + SboxIO.RelativePath(root.transform, c.transform) + " (" + ctrl.name + ")"
                });
            }
        }

        // ---- SerializedObject helpers ----

        static int Int(SerializedObject so, string path, int fallback)
        {
            var p = so.FindProperty(path);
            return p == null ? fallback : p.intValue;
        }

        static bool Bool(SerializedObject so, string path, bool fallback)
        {
            var p = so.FindProperty(path);
            return p == null ? fallback : p.boolValue;
        }

        static string Str(SerializedObject so, string path)
        {
            var p = so.FindProperty(path);
            return p == null || p.propertyType != SerializedPropertyType.String ? "" : p.stringValue ?? "";
        }

        static T Obj<T>(SerializedObject so, string path) where T : UnityEngine.Object
        {
            var p = so.FindProperty(path);
            return p == null || p.propertyType != SerializedPropertyType.ObjectReference ? null : p.objectReferenceValue as T;
        }

        static string[] Strings(SerializedObject so, string path)
        {
            var p = so.FindProperty(path);
            if (p == null || !p.isArray) return new string[0];
            var r = new string[p.arraySize];
            for (int i = 0; i < r.Length; i++) r[i] = p.GetArrayElementAtIndex(i).stringValue ?? "";
            return r;
        }

        static int[] Ints(SerializedObject so, string path)
        {
            var p = so.FindProperty(path);
            if (p == null || !p.isArray) return new int[0];
            var r = new int[p.arraySize];
            for (int i = 0; i < r.Length; i++) r[i] = p.GetArrayElementAtIndex(i).intValue;
            return r;
        }

        // ---- Renderer scanning ----

        public List<SboxRendererEntry> ScanRenderers()
        {
            var list = new List<SboxRendererEntry>();
            var rt = root.transform;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var smr = r as SkinnedMeshRenderer;
                Mesh mesh = null;
                if (smr != null) mesh = smr.sharedMesh;
                else if (r is MeshRenderer) { var mf = r.GetComponent<MeshFilter>(); mesh = mf != null ? mf.sharedMesh : null; }
                else continue;

                var e = new SboxRendererEntry
                {
                    renderer = r,
                    path = SboxIO.RelativePath(rt, r.transform),
                    // Relative to the avatar: the avatar itself is often disabled in the scene.
                    defaultOn = IsActiveUnderRoot(r.transform) && r.enabled,
                };

                if (mesh == null) { e.include = false; e.note = "no mesh"; }
                else if (IsEditorOnly(r.transform)) { e.include = false; e.note = "EditorOnly (stripped by VRChat)"; }
                else if (smr != null && !UsesMainArmature(smr))
                {
                    // An outfit: its armature follows the body only once a build tool merges it into the avatar's.
                    e.mergedBy = OutfitMerger(smr) ?? "";
                    e.include = e.mergedBy != "";
                    e.note = e.include ? "outfit, merged by " + e.mergedBy + " when exported"
                                       : "own armature that nothing merges into the avatar's (it wouldn't move with the body)";
                }
                else if (smr == null && (armatureRoot == null || !r.transform.IsChildOf(armatureRoot))) { e.include = false; e.note = "static mesh outside the armature"; }
                else if (IsScreenEffect(r)) { e.include = false; e.note = "an effect over the whole screen (s&box would show a plain solid object)"; }
                else e.include = true;

                bool core = e.mergedBy == "" && (r == visemeMesh || r == eyelidMesh || IsCoreName(r.name));
                e.toggle = !(core && e.defaultOn);
                // Same-named objects (e.g. copies of one accessory) share a body group and switch together.
                // An outfit is one body group, named after it: its meshes switch together. One switched off inside the
                // outfit (the other of two skirts) is a part of its own.
                e.group = e.mergedBy == "" ? SboxNames.Identifier(r.name, "Part")
                        : OnInsideOwner(r.transform) ? SboxNames.Identifier(Owner(e), "Outfit")
                        : OwnPart(r.transform);
                list.Add(e);
            }

            // An outfit named like one of the avatar's own parts gets a body group of its own.
            foreach (var g in list.GroupBy(x => x.group, StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (g.Select(Owner).Distinct().Count() < 2) continue;
                foreach (var x in g.Where(x => x.mergedBy != ""))
                    x.group = SboxNames.Identifier(Owner(x) + " outfit", "Outfit");
            }
            foreach (var x in list)
            {
                x.owner = Owner(x);
                x.scannedGroup = x.group;
                x.scannedOn = x.defaultOn;
                x.scannedInclude = x.include;
                x.scannedToggle = x.toggle;
            }
            return list;
        }

        /// <summary>
        /// Something like a sphere that blinds whoever is inside: not a thing to look at, but an effect over the whole
        /// screen. Its shader draws over everything, whatever is in front.
        /// </summary>
        static bool IsScreenEffect(Renderer r)
        {
            var shaders = r.sharedMaterials.Where(m => m != null && m.shader != null).Select(m => m.shader).Distinct().ToList();
            return shaders.Count > 0 && shaders.All(DrawsOverEverything);
        }

        static bool DrawsOverEverything(Shader shader)
        {
            var path = AssetDatabase.GetAssetPath(shader);
            if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return false;
            var text = Regex.Replace(File.ReadAllText(path), "/\\*.*?\\*/|//[^\n]*", "", RegexOptions.Singleline);
            var always = new Regex("\\bZTest\\s+Always\\b", RegexOptions.IgnoreCase);
            var parts = Regex.Split(text, "\\bPass\\s*\\{");
            // (Said before the first pass, it counts for all of them. Passes for shadows and the like don't show.)
            return always.IsMatch(parts[0]) ||
                   parts.Length > 1 && parts.Skip(1).Where(x => !Regex.IsMatch(x, "\"(ShadowCaster|Meta|DepthOnly|DepthNormals)\"")).DefaultIfEmpty("").All(x => always.IsMatch(x));
        }

        /// <summary>The object right under the avatar that holds an outfit's mesh ("" for the avatar's own meshes).</summary>
        string Owner(SboxRendererEntry e) => e.mergedBy == "" ? "" : TopUnderRoot(e.renderer.transform).name;

        /// <summary>The object right under the avatar that holds t (an outfit's own object, for an outfit's mesh).</summary>
        public Transform TopUnderRoot(Transform t)
        {
            while (t.parent != null && t.parent != root.transform) t = t.parent;
            return t;
        }

        /// <summary>Is t switched on inside the object right under the avatar that holds it? That object itself doesn't count.</summary>
        public bool OnInsideOwner(Transform t)
        {
            var top = TopUnderRoot(t);
            for (var p = t; p != null && p != top; p = p.parent)
                if (!p.gameObject.activeSelf) return false;
            return true;
        }

        /// <summary>The body group of an outfit's mesh that switches on its own: "outfit mesh".</summary>
        public string OwnPart(Transform t) => SboxNames.Identifier(TopUnderRoot(t).name + " " + t.name, "Part");

        /// <summary>
        /// For a mesh on its own armature: the build tool that merges that armature into the avatar's when the avatar is
        /// built, found on the armature, the mesh or anything above them: Modular Avatar's Merge Armature or a VRCFury
        /// Armature Link. Null when there's neither.
        /// </summary>
        string OutfitMerger(SkinnedMeshRenderer smr)
        {
            var starts = new List<Transform> { smr.transform };
            if (smr.rootBone != null) starts.Add(smr.rootBone);
            var bone = smr.bones.FirstOrDefault(b => b != null && (armatureRoot == null || !b.IsChildOf(armatureRoot)));
            if (bone != null) starts.Add(bone);
            foreach (var start in starts)
                for (var p = start; p != null && p != root.transform; p = p.parent)
                    foreach (var c in p.GetComponents<Component>())
                    {
                        if (c == null) continue;
                        var n = c.GetType().Name;
                        if (n == "ModularAvatarMergeArmature") return "Modular Avatar";
                        if (n == "VRCFury" && HasArmatureLink(c)) return "VRCFury";
                    }
            return null;
        }

        /// <summary>VRCFury keeps each feature as a serialized reference; an Armature Link is one of them.</summary>
        static bool HasArmatureLink(Component c)
        {
            var it = new SerializedObject(c).GetIterator();
            while (it.Next(true))
                if (it.propertyType == SerializedPropertyType.ManagedReference &&
                    (it.managedReferenceFullTypename ?? "").Contains("ArmatureLink")) return true;
            return false;
        }

        /// <summary>Active, ignoring whether the avatar root itself (or anything above it) is disabled.</summary>
        public bool IsActiveUnderRoot(Transform t)
        {
            for (var p = t; p != null && p != root.transform; p = p.parent)
                if (!p.gameObject.activeSelf) return false;
            return true;
        }

        bool IsEditorOnly(Transform t)
        {
            for (var p = t; p != null && p != root.transform; p = p.parent)
                if (p.CompareTag("EditorOnly")) return true;
            return false;
        }

        public bool UsesMainArmature(SkinnedMeshRenderer smr)
        {
            if (armatureRoot == null) return true;
            int inside = 0, outside = 0;
            foreach (var b in smr.bones)
            {
                if (b == null) continue;
                if (b.IsChildOf(armatureRoot)) inside++; else outside++;
            }
            if (inside + outside == 0) return smr.transform.IsChildOf(armatureRoot) || smr.transform.parent == root.transform;
            return outside == 0 || inside >= 9 * outside;
        }

        static bool IsCoreName(string n)
        {
            var s = new string(n.ToLowerInvariant().Where(char.IsLetter).ToArray());
            return s == "body" || s == "face" || s == "head" || s == "bodybase" || s == "facebase";
        }
    }
}
