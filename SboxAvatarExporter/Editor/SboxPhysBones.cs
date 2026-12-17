using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace SboxExport
{
    /// <summary>
    /// Reads the avatar's VRChat PhysBones and PhysBone colliders (through SerializedObject, so the VRChat SDK is not
    /// needed at compile time) and writes them for the s&box runtime. Each PhysBone becomes a chain of points in s&box
    /// model space with VRChat's curves already applied per point; each collider is written in model space too, with
    /// the bone it follows.
    /// </summary>
    public static class SboxPhysBones
    {
        public const float InchesPerMeter = 39.3701f;

        /// <summary>Export space (metres, Y up, avatar facing +Z) to s&box model space (inches, Z up, facing +X).</summary>
        public static Vector3 Point(Vector3 u) => new Vector3(u.z, -u.x, u.y) * InchesPerMeter;

        /// <summary>A direction in export space to s&box model space.</summary>
        public static Vector3 Dir(Vector3 u) => new Vector3(u.z, -u.x, u.y).normalized;

        public sealed class Output
        {
            public readonly List<string> chains = new List<string>();
            public readonly List<string> colliders = new List<string>();
            public int particles;
            public readonly List<string> log = new List<string>();
        }

        /// <summary>One point of a chain: an exported bone, or a tip that only sets the direction of the bone before it.</summary>
        sealed class Particle
        {
            public Transform t;
            public string bone;      // null for a tip
            public int parent = -1;
            public Vector3 world;    // Unity world position in the scene's current pose (the export's rest pose)
            public float dist;       // distance from the chain's root along the chain
        }

        /// <param name="partOfMesh">Exported mesh name -> the part (body group) that shows it. Meshes not in it are always shown.</param>
        /// <param name="partOfMesh">Mesh node name to the part (body group) it belongs to; meshes not in it are always shown.</param>
        /// <param name="partsShown">The parts that start shown.</param>
        public static Output Collect(SboxAvatarInfo info, SboxRig rig, Dictionary<string, string> partOfMesh = null,
            ICollection<string> partsShown = null)
        {
            var o = new Output();
            var root = info.root.transform;
            var partsBelow = PartsBelow(rig, partOfMesh);
            var components = root.GetComponentsInChildren<Component>(true).Where(c => c != null).ToList();
            var physBones = components.Where(c => c.GetType().Name == "VRCPhysBone").ToList();
            var colliderComponents = components.Where(c => c.GetType().Name == "VRCPhysBoneCollider").ToList();
            if (physBones.Count == 0) return o;

            // A PhysBone on a switched-off object counts when everything it moves is in parts that start hidden: in VRChat
            // it's then switched on with them (an outfit), and here it rests while they're hidden. Otherwise it stays off,
            // as it starts in VRChat. A switched-off PhysBone component, or an EditorOnly one, doesn't count.
            bool Usable(Component c) => (!(c is Behaviour b) || b.enabled) && !EditorOnly(c.transform, root);
            // The avatar itself may be switched off in the scene (several avatars in one scene), so only what's below it counts.
            bool Shown(Component c) => info.IsActiveUnderRoot(c.transform);
            var humanoid = new HashSet<Transform>(info.humanoid.Values.Where(t => t != null));

            // ---- colliders ----
            var colliderIndex = new Dictionary<Component, int>();
            foreach (var c in colliderComponents)
            {
                if (!Usable(c)) continue;
                var so = new SerializedObject(c);
                var ct = Obj<Transform>(so, "rootTransform") ?? c.transform;
                var boneTransform = ct;
                while (boneTransform != null && boneTransform != root && rig.BoneName(boneTransform) == null) boneTransform = boneTransform.parent;
                string bone = boneTransform != null && boneTransform != root ? rig.BoneName(boneTransform) : null;
                if (bone == null)
                {
                    o.log.Add("Collider " + PathOf(c.transform, root) + ": no exported bone above it, skipped.");
                    continue;
                }

                float scale = MaxAbs(ct.lossyScale) * InchesPerMeter;
                var center = ct.TransformPoint(Vec(so, "position"));
                var axis = ct.rotation * Quat(so, "rotation") * Vector3.up;
                colliderIndex[c] = o.colliders.Count;
                o.colliders.Add("    { \"Name\": " + SboxIO.Json(PathOf(c.transform, root)) +
                                ", \"Bone\": " + SboxIO.Json(bone) +
                                ", \"Shape\": " + Int(so, "shapeType") +
                                ", \"Inside\": " + (Bool(so, "insideBounds") ? "true" : "false") +
                                ", \"Radius\": " + SboxIO.JsonFloat(Float(so, "radius") * scale) +
                                ", \"Height\": " + SboxIO.JsonFloat(Float(so, "height") * scale) +
                                ", \"Position\": " + V3(Point(rig.rootInv.MultiplyPoint3x4(center))) +
                                ", \"Axis\": " + V3(Dir(rig.rootRotInv * axis)) + " }");
            }

            // ---- chains ----
            // Shown ones first, so of two PhysBones on the same bones the one in use in the scene wins.
            var entries = physBones.Where(Usable).Select(pb =>
            {
                var so = new SerializedObject(pb);
                return new { pb, so, root = Obj<Transform>(so, "rootTransform") ?? pb.transform };
            }).OrderBy(e => Shown(e.pb) ? 0 : 1).ThenBy(e => Depth(e.root)).ThenBy(e => PathOf(e.root, root)).ToList();
            foreach (var skipped in physBones.Where(pb => !Usable(pb)))
                o.log.Add("PhysBone " + PathOf(skipped.transform, root) + ": switched off or EditorOnly, skipped.");

            var roots = new HashSet<Transform>(entries.Select(e => e.root));
            var claimed = new HashSet<Transform>();
            var exported = new Dictionary<Transform, string>();   // chain root -> settings of the PhysBone used for it
            int duplicates = 0;
            foreach (var e in entries)
            {
                var so = e.so;
                string label = PathOf(e.pb.transform, root);
                if (rig.BoneName(e.root) == null) { o.log.Add("PhysBone " + label + ": its root bone isn't in the export, skipped."); continue; }
                if (humanoid.Contains(e.root)) { o.log.Add("PhysBone " + label + ": starts at a humanoid bone (the body animation moves those), skipped."); continue; }
                if (exported.TryGetValue(e.root, out var first))
                {
                    // Avatars often carry the same PhysBone twice on the same bones; the first one is used.
                    if (first == Settings(so)) duplicates++;
                    else o.log.Add("PhysBone " + label + ": a second PhysBone on the same bones with different settings; the first one is used.");
                    continue;
                }
                if (claimed.Contains(e.root)) { o.log.Add("PhysBone " + label + ": its bones are already simulated by another PhysBone, skipped."); continue; }

                var ignored = new HashSet<Transform>(Objs<Transform>(so, "ignoreTransforms").Where(t => t != null));
                bool ignoreOthers = Bool(so, "ignoreOtherPhysBones");
                var endpoint = Vec(so, "endpointPosition");
                var particles = new List<Particle>();
                var mine = new HashSet<Transform>();

                void Add(Transform t, int parent)
                {
                    if (ignored.Contains(t) || humanoid.Contains(t)) return;
                    if (parent >= 0 && roots.Contains(t) && !ignoreOthers) return;
                    if (claimed.Contains(t)) return;

                    string bone = rig.BoneName(t);
                    if (bone == null)
                    {
                        // Not exported (no skin weights, usually a chain's end bone): still sets the direction of its parent.
                        if (parent >= 0) particles.Add(new Particle { t = t, parent = parent, world = t.position });
                        return;
                    }

                    mine.Add(t);
                    int me = particles.Count;
                    particles.Add(new Particle { t = t, bone = bone, parent = parent, world = t.position });
                    foreach (Transform child in t) Add(child, me);
                    if (t.childCount == 0 && endpoint != Vector3.zero)
                        particles.Add(new Particle { t = t, parent = me, world = t.TransformPoint(endpoint) });
                }

                Add(e.root, -1);
                if (particles.Count < 2) { o.log.Add("PhysBone " + label + ": nothing below its root to move, skipped."); continue; }

                // The parts whose meshes this chain moves (its bones and everything below them), so the runtime can rest it
                // while they're all hidden (an outfit that's switched off). None when an always-shown mesh moves with it.
                var parts = new HashSet<string>();
                foreach (var p in particles)
                    if (p.bone != null && partsBelow.TryGetValue(p.bone, out var ps)) parts.UnionWith(ps);
                bool resting = parts.Count > 0 && !parts.Contains("");
                if (!Shown(e.pb) && !(resting && (partsShown == null || !parts.Any(partsShown.Contains))))
                {
                    o.log.Add("PhysBone " + label + ": switched off in the scene, and what it moves starts shown, skipped.");
                    continue;
                }
                claimed.UnionWith(mine);
                exported[e.root] = Settings(so);

                // Curves run from the root (0) to the farthest point of the chain (1).
                float longest = 0.0001f;
                for (int i = 1; i < particles.Count; i++)
                {
                    var p = particles[i];
                    p.dist = particles[p.parent].dist + Vector3.Distance(p.world, particles[p.parent].world);
                    longest = Mathf.Max(longest, p.dist);
                }

                float radiusScale = MaxAbs(e.pb.transform.lossyScale) * InchesPerMeter;
                var limitRotation = Vec(so, "limitRotation");
                var lines = new List<string>();
                for (int i = 0; i < particles.Count; i++)
                {
                    var p = particles[i];
                    float x = p.dist / longest;
                    var line = new StringBuilder();
                    line.Append("        { \"Bone\": ").Append(SboxIO.Json(p.bone ?? ""))
                        .Append(", \"Parent\": ").Append(p.parent)
                        .Append(", \"Position\": ").Append(V3(Point(rig.rootInv.MultiplyPoint3x4(p.world))));
                    if (i > 0)
                    {
                        line.Append(", \"Pull\": ").Append(Num(Curved(so, "pull", x)))
                            .Append(", \"Spring\": ").Append(Num(Curved(so, "spring", x)))
                            .Append(", \"Stiffness\": ").Append(Num(Curved(so, "stiffness", x)))
                            .Append(", \"Gravity\": ").Append(Num(Curved(so, "gravity", x)))
                            .Append(", \"GravityFalloff\": ").Append(Num(Curved(so, "gravityFalloff", x)))
                            .Append(", \"Immobile\": ").Append(Num(Curved(so, "immobile", x)))
                            .Append(", \"Radius\": ").Append(Num(Mathf.Max(0f, Curved(so, "radius", x)) * radiusScale))
                            .Append(", \"MaxAngle\": ").Append(Num(Curved(so, "maxAngleX", x)))
                            .Append(", \"MaxAngleZ\": ").Append(Num(Curved(so, "maxAngleZ", x)));

                        // The limit's frame, in the parent bone's space: Y along the bone at rest, turned by the limit's rotation.
                        var parent = particles[p.parent].t;
                        var rest = p.world - particles[p.parent].world;
                        var y = rest.sqrMagnitude > 1e-12f ? parent.InverseTransformDirection(rest).normalized : Vector3.up;
                        var xAxis = Vector3.right - y * Vector3.Dot(Vector3.right, y);
                        if (xAxis.sqrMagnitude < 1e-6f) xAxis = Vector3.forward - y * Vector3.Dot(Vector3.forward, y);
                        xAxis.Normalize();
                        var z = Vector3.Cross(xAxis, y);
                        var turn = Quaternion.Euler(limitRotation.x * CurveAt(so, "limitRotationXCurve", x),
                                                    limitRotation.y * CurveAt(so, "limitRotationYCurve", x),
                                                    limitRotation.z * CurveAt(so, "limitRotationZCurve", x));
                        Vector3 InFrame(Vector3 v) => xAxis * v.x + y * v.y + z * v.z;
                        var limitAxis = parent.TransformDirection(InFrame(turn * Vector3.up));
                        var limitRight = parent.TransformDirection(InFrame(turn * Vector3.right));
                        line.Append(", \"LimitAxis\": ").Append(V3(Dir(rig.rootRotInv * limitAxis)))
                            .Append(", \"LimitRight\": ").Append(V3(Dir(rig.rootRotInv * limitRight)));
                    }
                    line.Append(" }");
                    lines.Add(line.ToString());
                }

                var colliders = Objs<Component>(so, "colliders").Where(c => c != null && colliderIndex.ContainsKey(c)).Select(c => colliderIndex[c].ToString()).Distinct();
                o.particles += particles.Count;
                o.chains.Add("    {\n      \"Name\": " + SboxIO.Json(label) +
                             ",\n      \"Integration\": " + Int(so, "integrationType") +
                             ", \"MultiChild\": " + Int(so, "multiChildType") +
                             ", \"Limit\": " + Int(so, "limitType") +
                             ", \"ImmobileType\": " + Int(so, "immobileType") +
                             ", \"AllowCollision\": " + Int(so, "allowCollision", 1) +
                             ", \"AllowGrabbing\": " + Int(so, "allowGrabbing", 1) +
                             ",\n      \"Colliders\": [ " + string.Join(", ", colliders) + " ]" +
                             (resting ? ",\n      \"Parts\": [ " + string.Join(", ", parts.OrderBy(x => x).Select(SboxIO.Json)) + " ]" : "") +
                             ",\n      \"Particles\": [\n" + string.Join(",\n", lines) + "\n      ]\n    }");
            }
            if (duplicates > 0) o.log.Add(duplicates + " PhysBones were exact copies of another on the same bones; one of each is used.");
            return o;
        }

        // ---------------- helpers ----------------

        /// <summary>
        /// For each exported bone, the parts (body groups) of the meshes on it or on any bone below it; "" stands for a
        /// mesh that's always shown. The rig's bones are the rebuilt skeleton, named as in the export.
        /// </summary>
        static Dictionary<string, HashSet<string>> PartsBelow(SboxRig rig, Dictionary<string, string> partOfMesh)
        {
            var own = new Dictionary<Transform, HashSet<string>>();
            foreach (var mo in rig.meshes)
            {
                string part = partOfMesh != null && partOfMesh.TryGetValue(mo.nodeName, out var g) ? g : "";
                var weights = mo.mesh.GetAllBoneWeights();
                var used = new HashSet<int>();
                for (int i = 0; i < weights.Length; i++)
                    if (weights[i].weight > 0f) used.Add(weights[i].boneIndex);
                foreach (var b in used)
                {
                    if (b < 0 || b >= rig.bones.Count) continue;
                    if (!own.TryGetValue(rig.bones[b], out var set)) own[rig.bones[b]] = set = new HashSet<string>();
                    set.Add(part);
                }
            }
            var memo = new Dictionary<Transform, HashSet<string>>();
            HashSet<string> Below(Transform t)
            {
                if (memo.TryGetValue(t, out var set)) return set;
                set = own.TryGetValue(t, out var mine) ? new HashSet<string>(mine) : new HashSet<string>();
                foreach (Transform c in t) set.UnionWith(Below(c));
                memo[t] = set;
                return set;
            }
            var below = new Dictionary<string, HashSet<string>>();
            foreach (var b in rig.bones) below[b.name] = Below(b);
            return below;
        }

        /// <summary>Every setting of a PhysBone as text, to tell real duplicates from different PhysBones on the same bones.</summary>
        static string Settings(SerializedObject so)
        {
            var sb = new StringBuilder();
            var it = so.GetIterator();
            for (bool enter = true; it.NextVisible(enter); enter = false)
            {
                if (it.name == "m_Script") continue;
                sb.Append(it.propertyPath).Append('=');
                switch (it.propertyType)
                {
                    case SerializedPropertyType.Float: sb.Append(it.floatValue); break;
                    case SerializedPropertyType.Integer: case SerializedPropertyType.Enum: sb.Append(it.intValue); break;
                    case SerializedPropertyType.Boolean: sb.Append(it.boolValue); break;
                    case SerializedPropertyType.Vector3: sb.Append(it.vector3Value); break;
                    case SerializedPropertyType.ObjectReference: sb.Append(it.objectReferenceInstanceIDValue); break;
                    case SerializedPropertyType.AnimationCurve:
                        foreach (var k in it.animationCurveValue?.keys ?? new Keyframe[0]) sb.Append(k.time).Append(':').Append(k.value).Append(',');
                        break;
                    default: if (it.isArray) sb.Append(it.arraySize); break;
                }
                sb.Append(';');
            }
            return sb.ToString();
        }

        static float Curved(SerializedObject so, string name, float x) => Float(so, name) * CurveAt(so, name + "Curve", x);

        /// <summary>The curve's value at <paramref name="x"/>, or 1 when the curve is empty (VRChat's "no curve").</summary>
        static float CurveAt(SerializedObject so, string name, float x)
        {
            var p = so.FindProperty(name);
            if (p == null || p.propertyType != SerializedPropertyType.AnimationCurve) return 1f;
            var curve = p.animationCurveValue;
            return curve == null || curve.length == 0 ? 1f : curve.Evaluate(x);
        }

        static float Float(SerializedObject so, string name) { var p = so.FindProperty(name); return p != null ? p.floatValue : 0f; }

        static int Int(SerializedObject so, string name, int fallback = 0)
        {
            var p = so.FindProperty(name);
            if (p == null) return fallback;
            return p.propertyType == SerializedPropertyType.Boolean ? (p.boolValue ? 1 : 0) : p.intValue;
        }

        static bool Bool(SerializedObject so, string name) => Int(so, name) != 0;
        static Vector3 Vec(SerializedObject so, string name) { var p = so.FindProperty(name); return p != null ? p.vector3Value : Vector3.zero; }
        static Quaternion Quat(SerializedObject so, string name) { var p = so.FindProperty(name); return p != null ? p.quaternionValue : Quaternion.identity; }
        static T Obj<T>(SerializedObject so, string name) where T : UnityEngine.Object => so.FindProperty(name)?.objectReferenceValue as T;

        static List<T> Objs<T>(SerializedObject so, string name) where T : UnityEngine.Object
        {
            var list = new List<T>();
            var p = so.FindProperty(name);
            if (p == null || !p.isArray) return list;
            for (int i = 0; i < p.arraySize; i++) list.Add(p.GetArrayElementAtIndex(i).objectReferenceValue as T);
            return list;
        }

        static float MaxAbs(Vector3 v) => Mathf.Max(Mathf.Abs(v.x), Mathf.Max(Mathf.Abs(v.y), Mathf.Abs(v.z)));
        static int Depth(Transform t) { int d = 0; for (var p = t.parent; p != null; p = p.parent) d++; return d; }
        static string Num(float f) => SboxIO.JsonFloat((float)Math.Round(f, 4));
        static string V3(Vector3 v) => "[ " + Num(v.x) + ", " + Num(v.y) + ", " + Num(v.z) + " ]";

        static bool EditorOnly(Transform t, Transform root)
        {
            for (var p = t; p != null && p != root; p = p.parent)
                if (p.CompareTag("EditorOnly")) return true;
            return false;
        }

        static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var p = t; p != null && p != root; p = p.parent) parts.Add(SboxNames.Unmangle(p.name));
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
