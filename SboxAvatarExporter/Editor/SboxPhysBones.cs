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
            /// <summary>PhysBones on the avatar, and how many of them move nothing in s&box.</summary>
            public int found, left;
            public readonly List<string> log = new List<string>();
        }

        /// <summary>One point of a chain: an exported bone, or a tip that only sets the direction of the bone before it.</summary>
        sealed class Particle
        {
            public Transform t;
            public string bone;      // null for a tip
            public int parent = -1;
            public Vector3 world;    // Unity world position in the scene's current pose (the export's rest pose)
            public int depth;        // how many bones it is from the PhysBone's root
        }

        /// <param name="partOfMesh">Mesh node name to the part (body group) it belongs to; meshes not in it are always shown.</param>
        /// <param name="partsShown">The parts that start shown.</param>
        /// <param name="toggles">What the avatar's menu switches.</param>
        public static Output Collect(SboxAvatarInfo info, SboxRig rig, Dictionary<string, string> partOfMesh,
            ICollection<string> partsShown, SboxToggles toggles)
        {
            var o = new Output();
            var root = info.root.transform;
            var partsBelow = PartsBelow(rig, partOfMesh);
            var components = root.GetComponentsInChildren<Component>(true).Where(c => c != null).ToList();
            var physBones = components.Where(c => c.GetType().Name == "VRCPhysBone").ToList();
            var colliderComponents = components.Where(c => c.GetType().Name == "VRCPhysBoneCollider").ToList();
            o.found = physBones.Count;
            NoteOldPhysics(o, root, components);
            if (physBones.Count == 0) return o;

            // A PhysBone on a switched-off object counts when everything it moves is in parts that start hidden: in VRChat
            // it's then switched on with them (an outfit), and here it rests while they're hidden. Otherwise it stays off,
            // as it starts in VRChat. A switched-off PhysBone component, or an EditorOnly one, doesn't count.
            // The avatar's menu may switch either: then it's in use, and "On" says when.
            List<int> Switches(Component c, out bool never)
            {
                never = false;
                return c is Behaviour b ? toggles.Switches(b, out never) : new List<int>();
            }
            bool Switched(Component c) => Switches(c, out bool never).Count > 0 && !never;
            bool Usable(Component c) => (!(c is Behaviour b) || b.enabled || Switched(c)) && !EditorOnly(c.transform, root);
            // The avatar itself may be switched off in the scene (several avatars in one scene), so only what's below it counts.
            bool Shown(Component c) => info.IsActiveUnderRoot(c.transform) || Switched(c);
            // The bones the player's animation moves in s&box, and with everything above them, the bones that carry the body.
            // (The jaw and eyes are humanoid bones too, but nothing moves those there.)
            var body = new HashSet<Transform>(info.humanoid.Where(kv => kv.Value != null && kv.Key != HumanBodyBones.Jaw &&
                kv.Key != HumanBodyBones.LeftEye && kv.Key != HumanBodyBones.RightEye).Select(kv => kv.Value));
            var carriesBody = new HashSet<Transform>();
            foreach (var b in body)
                for (var p = b; p != null && carriesBody.Add(p); p = p.parent) { }

            // ---- colliders ----
            var leftColliders = new LeftOut();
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
                    leftColliders.Add("on objects outside the exported skeleton", PathOf(c.transform, root));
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
                                ", \"TipsOnly\": " + (Bool(so, "bonesAsSpheres") ? "true" : "false") +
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
            var left = new LeftOut();
            foreach (var skipped in physBones.Where(pb => !Usable(pb))) left.Add("switched off or EditorOnly", PathOf(skipped.transform, root));

            var roots = new HashSet<Transform>(entries.Select(e => e.root));
            // Which PhysBones have a bone, by the switches each needs. Outfits often bring their own for the same bones (a chest
            // or a tail), each for while it's worn.
            var claimed = new Dictionary<Transform, List<List<int>>>();
            var exported = new Dictionary<Transform, List<KeyValuePair<string, List<int>>>>();   // chain root -> settings of the PhysBones used for it, and their switches
            foreach (var e in entries)
            {
                var so = e.so;
                string label = PathOf(e.pb.transform, root);
                if (rig.BoneName(e.root) == null) { left.Add("on bones no exported mesh uses", label); continue; }
                var on = Switched(e.pb) ? Switches(e.pb, out _) : new List<int>();
                // One that's always on when this one is comes before it.
                bool Before(List<int> other) => other.All(on.Contains);
                bool Taken(Transform t) => claimed.TryGetValue(t, out var by) && by.Any(Before);
                if (!exported.TryGetValue(e.root, out var same)) exported[e.root] = same = new List<KeyValuePair<string, List<int>>>();
                bool second = same.Any(x => Before(x.Value));
                // Avatars often carry the same PhysBone twice on the same bones; the first one is used.
                if (same.Any(x => Before(x.Value) && x.Key == Settings(so))) { left.Add("exact copies of another on the same bones", label); continue; }

                var ignored = new HashSet<Transform>(Objs<Transform>(so, "ignoreTransforms").Where(t => t != null));
                var endpoint = Vec(so, "endpointPosition");

                // Where another PhysBone starts, this one stops (VRChat's "Ignore Other Phys Bones", on by default there).
                bool Stops(Transform t) => ignored.Contains(t) || body.Contains(t) || (t != e.root && roots.Contains(t));

                // A bone that carries the body can't sway: the player's animation moves it. Neither can one another PhysBone
                // has. What hangs below such a root does, as a chain for each branch (hair from a PhysBone on the head, a
                // skirt from one on the hips).
                var starts = new List<Transform>();
                void Branches(Transform t)
                {
                    foreach (Transform child in t)
                    {
                        if (Stops(child) || rig.BoneName(child) == null) continue;
                        if (carriesBody.Contains(child) || Taken(child)) Branches(child);
                        else starts.Add(child);
                    }
                }
                bool split = second || carriesBody.Contains(e.root);
                if (split) Branches(e.root); else starts.Add(e.root);

                List<Particle> particles = null;
                HashSet<Transform> mine = null;
                void Add(Transform t, int parent, int depth)
                {
                    string bone = rig.BoneName(t);
                    if (bone == null)
                    {
                        // Not exported (no skin weights, usually a chain's end bone): still sets the direction of its parent.
                        if (parent >= 0) particles.Add(new Particle { t = t, parent = parent, world = t.position, depth = depth });
                        return;
                    }

                    mine.Add(t);
                    int me = particles.Count;
                    particles.Add(new Particle { t = t, bone = bone, parent = parent, world = t.position, depth = depth });
                    bool last = true;
                    foreach (Transform child in t)
                    {
                        if (Stops(child) || Taken(child) || toggles.IsHelper(child)) continue;
                        last = false;
                        Add(child, me, depth + 1);
                    }
                    if (last && endpoint != Vector3.zero)
                    {
                        particles.Add(new Particle { t = t, parent = me, world = t.TransformPoint(endpoint), depth = depth + 1 });
                    }
                }

                // Curves run from the PhysBone's root (0) to its deepest bone (1), whichever chain that's in. VRChat counts bones for
                // that, however long they are.
                var chains = new List<List<Particle>>();
                var bones = new List<HashSet<Transform>>();
                int deepest = 1;
                foreach (var start in starts)
                {
                    int from = 0;
                    for (var t = start; t != e.root; t = t.parent) from++;
                    particles = new List<Particle>();
                    mine = new HashSet<Transform>();
                    Add(start, -1, from);
                    if (particles.Count < 2) continue;
                    foreach (var p in particles) deepest = Mathf.Max(deepest, p.depth);
                    chains.Add(particles);
                    bones.Add(mine);
                }
                if (chains.Count == 0)
                {
                    left.Add(second ? "on bones another PhysBone already moves" : split ? "with nothing to move but the body itself" : "with nothing below the root bone to move", label);
                    continue;
                }

                int written = 0;
                for (int i = 0; i < chains.Count; i++)
                {
                    // The parts whose meshes this chain moves (its bones and everything below them), so the runtime can rest
                    // it while they're all hidden (an outfit that's switched off). None when an always-shown mesh moves too.
                    var parts = new HashSet<string>();
                    foreach (var p in chains[i])
                        if (p.bone != null && partsBelow.TryGetValue(p.bone, out var ps)) parts.UnionWith(ps);
                    bool resting = parts.Count > 0 && !parts.Contains("");
                    if (!Shown(e.pb) && !(resting && (partsShown == null || !parts.Any(partsShown.Contains)))) continue;
                    foreach (var b in bones[i])
                    {
                        if (!claimed.TryGetValue(b, out var by)) claimed[b] = by = new List<List<int>>();
                        by.Add(on);
                    }
                    Write(e.pb, so, split ? label + " (" + SboxNames.Unmangle(chains[i][0].t.name) + ")" : label, chains[i], deepest, resting ? parts : null, on);
                    written++;
                }
                if (written == 0) { left.Add("switched off in the scene while the part they move is shown", label); continue; }
                if (!second) same.Add(new KeyValuePair<string, List<int>>(Settings(so), on));
                if (split && !second)
                    o.log.Add("PhysBone " + label + ": starts at " + SboxNames.Unmangle(e.root.name) + ", which moves with the body, so " +
                              (written == 1 ? "the branch below it sways" : "each of the " + written + " branches below it sways") + " on its own.");
            }
            o.left = left.Count;
            left.WriteTo(o.log, "PhysBone");
            leftColliders.WriteTo(o.log, "PhysBone collider");
            return o;

            void Write(Component pb, SerializedObject so, string name, List<Particle> particles, int deepest, HashSet<string> parts, List<int> on)
            {
                float radiusScale = MaxAbs(pb.transform.lossyScale) * InchesPerMeter;
                var limitRotation = Vec(so, "limitRotation");
                var lines = new List<string>();
                for (int i = 0; i < particles.Count; i++)
                {
                    var p = particles[i];
                    // Where on the curves: the thickness is that of the point, everything else belongs to the bone that turns, which
                    // starts at the point above. The last ones to turn are at the end.
                    float at = p.depth / (float)deepest;
                    float x = i > 0 && deepest > 1 ? particles[p.parent].depth / (float)(deepest - 1) : 0f;
                    var line = new StringBuilder();
                    line.Append("        { \"Bone\": ").Append(SboxIO.Json(p.bone ?? ""))
                        .Append(", \"Parent\": ").Append(p.parent)
                        .Append(", \"Position\": ").Append(V3(Point(rig.rootInv.MultiplyPoint3x4(p.world))))
                        // The root has one too: the bone below it gets thicker or thinner from there.
                        .Append(", \"Radius\": ").Append(Num(Mathf.Max(0f, Curved(so, "radius", at)) * radiusScale));
                    if (i > 0)
                    {
                        line.Append(", \"Pull\": ").Append(Num(Curved(so, "pull", x)))
                            .Append(", \"Spring\": ").Append(Num(Curved(so, "spring", x)))
                            .Append(", \"Stiffness\": ").Append(Num(Curved(so, "stiffness", x)))
                            .Append(", \"Gravity\": ").Append(Num(Curved(so, "gravity", x)))
                            .Append(", \"GravityFalloff\": ").Append(Num(Curved(so, "gravityFalloff", x)))
                            .Append(", \"Immobile\": ").Append(Num(Curved(so, "immobile", x)))
                            .Append(", \"MaxAngle\": ").Append(Num(Curved(so, "maxAngleX", x)))
                            .Append(", \"MaxAngleZ\": ").Append(Num(Curved(so, "maxAngleZ", x)));

                        // The limit's frame, in the parent bone's space: up, turned the shortest way to point along the
                        // bone, then the limit's rotation (around X, then Y, then Z, as VRChat takes it).
                        var parent = particles[p.parent].t;
                        var rest = p.world - particles[p.parent].world;
                        var along = rest.sqrMagnitude > 1e-12f ? parent.InverseTransformDirection(rest).normalized : Vector3.up;
                        var frame = (along.y < -0.99999f ? Quaternion.AngleAxis(180f, Vector3.right) : Quaternion.FromToRotation(Vector3.up, along)) *
                                    Quaternion.AngleAxis(limitRotation.z * CurveAt(so, "limitRotationZCurve", x), Vector3.forward) *
                                    Quaternion.AngleAxis(limitRotation.y * CurveAt(so, "limitRotationYCurve", x), Vector3.up) *
                                    Quaternion.AngleAxis(limitRotation.x * CurveAt(so, "limitRotationXCurve", x), Vector3.right);
                        var limitAxis = parent.TransformDirection(frame * Vector3.up);
                        var limitRight = parent.TransformDirection(frame * Vector3.right);
                        line.Append(", \"LimitAxis\": ").Append(V3(Dir(rig.rootRotInv * limitAxis)))
                            .Append(", \"LimitRight\": ").Append(V3(Dir(rig.rootRotInv * limitRight)));
                    }
                    line.Append(" }");
                    lines.Add(line.ToString());
                }

                var colliders = Objs<Component>(so, "colliders").Where(c => c != null && colliderIndex.ContainsKey(c)).Select(c => colliderIndex[c].ToString()).Distinct();
                o.particles += particles.Count;
                o.chains.Add("    {\n      \"Name\": " + SboxIO.Json(name) +
                             ",\n      \"Version\": " + Int(so, "version", 1) +
                             ", \"Integration\": " + Int(so, "integrationType") +
                             ", \"MultiChild\": " + Int(so, "multiChildType") +
                             ", \"Limit\": " + Int(so, "limitType") +
                             ", \"ImmobileType\": " + Int(so, "immobileType") +
                             ", \"AllowCollision\": " + Int(so, "allowCollision", 1) +
                             ", \"AllowGrabbing\": " + Int(so, "allowGrabbing", 1) +
                             (Bool(so, "isAnimated") && particles.Any(p => p.bone != null && toggles.Turns(p.t)) ? ", \"Animated\": true" : "") +
                             ",\n      \"Colliders\": [ " + string.Join(", ", colliders) + " ]" +
                             (parts != null ? ",\n      \"Parts\": [ " + string.Join(", ", parts.OrderBy(x => x).Select(SboxIO.Json)) + " ]" : "") +
                             (on.Count > 0 ? ",\n      \"On\": [ " + string.Join(", ", on) + " ]" : "") +
                             ",\n      \"Particles\": [\n" + string.Join(",\n", lines) + "\n      ]\n    }");
            }
        }

        /// <summary>
        /// The bones that only their PhysBones turn, whatever an animation does to them: VRChat puts a PhysBone's bones back
        /// to where they rest in every frame, unless it's marked "Is Animated". (Their size still counts.) PhysBones that are
        /// switched off, or that an animation can switch off (<paramref name="switched"/>), leave their bones to it.
        /// </summary>
        public static HashSet<Transform> Still(Transform root, HashSet<UnityEngine.Object> switched)
        {
            var still = new HashSet<Transform>();
            var physBones = root.GetComponentsInChildren<Component>(true).Where(c => c != null && c.GetType().Name == "VRCPhysBone")
                .Select(c => new { c, so = new SerializedObject(c) }).Select(x => new { x.c, x.so, start = Obj<Transform>(x.so, "rootTransform") ?? x.c.transform }).ToList();
            var starts = new HashSet<Transform>(physBones.Select(x => x.start));
            foreach (var x in physBones)
            {
                if (Bool(x.so, "isAnimated") || !(x.c is Behaviour b) || !b.enabled || switched.Contains(x.c)) continue;
                bool off = false;
                for (var t = x.c.transform; t != null && t != root; t = t.parent) off |= !t.gameObject.activeSelf || switched.Contains(t.gameObject);
                if (off) continue;
                var ignored = new HashSet<Transform>(Objs<Transform>(x.so, "ignoreTransforms").Where(t => t != null));
                void Below(Transform t)
                {
                    if (ignored.Contains(t) || t != x.start && starts.Contains(t) || !still.Add(t)) return;
                    foreach (Transform child in t) Below(child);
                }
                Below(x.start);
            }
            return still;
        }

        /// <summary>
        /// DynamicBones are what PhysBones replaced: VRChat converts them when it loads an avatar, and nothing does here.
        /// Their scripts are often missing from the project altogether.
        /// </summary>
        static void NoteOldPhysics(Output o, Transform root, List<Component> components)
        {
            int dynamic = components.Count(c => c.GetType().Name == "DynamicBone");
            int missing = root.GetComponentsInChildren<Transform>(true)
                .Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
            string none = o.found == 0 ? SboxAvatarExporter.Warn + "No PhysBones on this avatar, so its hair, ears and tail won't sway. " : "";
            if (dynamic > 0)
                o.log.Add(none + dynamic + " DynamicBones aren't exported. Turn them into PhysBones with VRChat SDK > Utilities > Convert " +
                          "DynamicBones To PhysBones, then export again.");
            else if (missing > 0 && o.found == 0)
                o.log.Add(none + missing + " components have a missing script. If those were DynamicBones, import Dynamic Bone and turn them " +
                          "into PhysBones with VRChat SDK > Utilities > Convert DynamicBones To PhysBones.");
            else if (o.found == 0) o.log.Add("No PhysBones on this avatar.");
        }

        // ---------------- helpers ----------------

        /// <summary>What's left out, by reason: one line for each reason, however many there are (outfits bring hundreds).</summary>
        sealed class LeftOut
        {
            readonly List<string> reasons = new List<string>();
            readonly Dictionary<string, List<string>> which = new Dictionary<string, List<string>>();

            public int Count => which.Values.Sum(x => x.Count);

            public void Add(string reason, string name)
            {
                if (!which.TryGetValue(reason, out var list)) { which[reason] = list = new List<string>(); reasons.Add(reason); }
                list.Add(name);
            }

            public void WriteTo(List<string> log, string what)
            {
                foreach (var reason in reasons)
                {
                    // Outfits often bring their own copies, so one name can come many times.
                    int all = which[reason].Count;
                    var names = which[reason].GroupBy(n => n).Take(5).ToList();
                    int more = all - names.Sum(n => n.Count());
                    log.Add(all + " " + what + (all == 1 ? "" : "s") + " left out, " + reason + ": " +
                            string.Join(", ", names.Select(n => n.Count() == 1 ? n.Key : n.Key + " (" + n.Count() + " times)")) +
                            (more > 0 ? " and " + more + " more." : "."));
                }
            }
        }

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
                if (it.name == "m_Script" || it.name == "parameter") continue;   // the parameter doesn't change how it moves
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
                    default:
                        for (int i = 0; it.isArray && i < it.arraySize; i++)
                        {
                            var x = it.GetArrayElementAtIndex(i);
                            sb.Append(x.propertyType == SerializedPropertyType.ObjectReference ? x.objectReferenceInstanceIDValue : i).Append(',');
                        }
                        break;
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
