using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SboxExport
{
    /// <summary>
    /// Reads an animator controller (an avatar's FX layers, as the build tools leave them) into the form the foundation
    /// plays in s&box. Everything it animates is read; <see cref="targets"/> says what each output is on the avatar.
    /// </summary>
    public sealed class SboxAnimatorReader
    {
        /// <summary>What an output is on the avatar.</summary>
        public sealed class Target
        {
            public EditorCurveBinding binding;
            /// <summary>The object or component. Null for a parameter, or when the avatar doesn't have it.</summary>
            public Object thing;
            /// <summary>For a material: the materials to choose from, in the order of the output's choices.</summary>
            public List<Object> choices;
            public string property => binding.propertyName;
        }

        public readonly VrcAnimator data = new VrcAnimator();
        public readonly List<Target> targets = new List<Target>();
        public readonly List<string> notes = new List<string>();

        readonly GameObject root;
        readonly Dictionary<string, int> values = new Dictionary<string, int>();
        readonly Dictionary<string, int> outputs = new Dictionary<string, int>();
        readonly Dictionary<Motion, int> motions = new Dictionary<Motion, int>();
        readonly SboxTimeLimit limit;

        SboxAnimatorReader(GameObject root, SboxTimeLimit limit) { this.root = root; this.limit = limit; }

        /// <param name="limit">When to give up. None: never.</param>
        public static SboxAnimatorReader Read(AnimatorController controller, GameObject root, SboxTimeLimit limit = null)
        {
            var r = new SboxAnimatorReader(root, limit);
            foreach (var p in controller.parameters)
            {
                if (r.values.ContainsKey(p.name)) continue;
                r.values[p.name] = r.data.Values.Count;
                r.data.Values.Add(new VrcAnimatorValue
                {
                    Name = p.name,
                    Kind = p.type == AnimatorControllerParameterType.Bool ? 0 : p.type == AnimatorControllerParameterType.Int ? 1 :
                           p.type == AnimatorControllerParameterType.Trigger ? 3 : 2,
                    Default = p.type == AnimatorControllerParameterType.Bool || p.type == AnimatorControllerParameterType.Trigger ? (p.defaultBool ? 1 : 0)
                            : p.type == AnimatorControllerParameterType.Int ? p.defaultInt : p.defaultFloat,
                });
            }
            var layers = controller.layers;
            for (int i = 0; i < layers.Length; i++) r.ReadLayer(layers, i);
            return r;
        }

        /// <summary>The number of a parameter, -1 for none. One the controller doesn't have is added (a driver can set those).</summary>
        int Value(string name, bool add = false)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            if (values.TryGetValue(name, out int i)) return i;
            if (!add) return -1;
            values[name] = data.Values.Count;
            data.Values.Add(new VrcAnimatorValue { Name = name, Kind = 2 });
            return data.Values.Count - 1;
        }

        // ---- layers ----

        void ReadLayer(AnimatorControllerLayer[] layers, int index)
        {
            var from = layers[index];
            var layer = new VrcAnimatorLayer { Name = from.name, Weight = index == 0 ? 1f : from.defaultWeight, First = index == 0 };
            data.Layers.Add(layer);
            var source = from.syncedLayerIndex >= 0 && from.syncedLayerIndex < layers.Length ? layers[from.syncedLayerIndex] : from;
            if (source.stateMachine == null) return;
            if (from.blendingMode == AnimatorLayerBlendingMode.Additive) notes.Add("Layer '" + from.name + "' adds to the ones below it; it's played as if it replaced them.");

            var machines = new List<AnimatorStateMachine>();
            var parents = new List<int>();
            var states = new Dictionary<AnimatorState, int>();
            var order = new List<KeyValuePair<AnimatorState, int>>();
            void Gather(AnimatorStateMachine m, int parent)
            {
                if (m == null || machines.Contains(m)) return;
                int me = machines.Count;
                machines.Add(m);
                parents.Add(parent);
                foreach (var s in m.states)
                    if (s.state != null && !states.ContainsKey(s.state)) { states[s.state] = states.Count; order.Add(new KeyValuePair<AnimatorState, int>(s.state, me)); }
                foreach (var c in m.stateMachines) Gather(c.stateMachine, me);
            }
            Gather(source.stateMachine, -1);

            VrcAnimatorStep Step(AnimatorTransitionBase t)
            {
                var s = new VrcAnimatorStep();
                if (t.isExit) s.To = -1;
                else if (t.destinationState != null && states.TryGetValue(t.destinationState, out int to)) s.To = to;
                else if (t.destinationStateMachine != null && machines.Contains(t.destinationStateMachine)) s.To = -2 - machines.IndexOf(t.destinationStateMachine);
                else return null;
                if (t.conditions.Length > 0)
                {
                    s.If = new List<float>();
                    foreach (var c in t.conditions)
                    {
                        int v = Value(c.parameter);
                        if (v < 0) return null;   // (Unity never takes a transition that asks for a parameter it doesn't have.)
                        s.If.Add(v);
                        s.If.Add(c.mode == AnimatorConditionMode.If ? 0 : c.mode == AnimatorConditionMode.IfNot ? 1 : c.mode == AnimatorConditionMode.Greater ? 2 :
                                 c.mode == AnimatorConditionMode.Less ? 3 : c.mode == AnimatorConditionMode.Equals ? 4 : 5);
                        s.If.Add(c.mode == AnimatorConditionMode.If || c.mode == AnimatorConditionMode.IfNot ? 0f : c.threshold);
                    }
                }
                if (t is AnimatorStateTransition st)
                {
                    if (st.hasExitTime) s.After = Mathf.Max(0f, st.exitTime);
                    else if (s.If == null) return null;   // (Neither a condition nor a time: Unity ignores it.)
                    s.Time = st.duration;
                    s.Relative = !st.hasFixedDuration;
                    s.From = st.offset;
                    s.Self = st.canTransitionToSelf;
                }
                return s;
            }
            List<VrcAnimatorStep> Steps(IEnumerable<AnimatorTransitionBase> list)
            {
                var all = list.Where(t => t != null && !t.mute).ToList();
                if (all.Any(t => t.solo)) all = all.Where(t => t.solo).ToList();
                var steps = all.Select(Step).Where(s => s != null).ToList();
                return steps.Count > 0 ? steps : null;
            }

            for (int i = 0; i < machines.Count; i++)
            {
                var m = machines[i];
                layer.Machines.Add(new VrcAnimatorMachine
                {
                    Parent = parents[i],
                    Start = m.defaultState != null && states.TryGetValue(m.defaultState, out int d) ? d : 0,
                    Enter = Steps(m.entryTransitions),
                    Leave = parents[i] < 0 ? null : Steps(machines[parents[i]].GetStateMachineTransitions(m)),
                });
            }
            foreach (var kv in order)
            {
                var s = kv.Key;
                var motion = source == from ? s.motion : from.GetOverrideMotion(s) ?? s.motion;
                layer.States.Add(new VrcAnimatorState
                {
                    Name = s.name,
                    Machine = kv.Value,
                    Motion = Motion(motion),
                    Speed = s.speed,
                    SpeedBy = s.speedParameterActive ? Value(s.speedParameter) : -1,
                    TimeBy = s.timeParameterActive ? Value(s.timeParameter) : -1,
                    Keeps = !s.writeDefaultValues,
                    Steps = Steps(s.transitions),
                    Sets = Drivers(s.behaviours),
                });
            }
            layer.Any = Steps(source.stateMachine.anyStateTransitions);
        }

        /// <summary>The parameters a layer copies into others, with where they go.</summary>
        public static List<(string from, string to)> Copies(AnimatorStateMachine machine)
        {
            var copies = new List<(string, string)>();
            var seen = new HashSet<AnimatorStateMachine>();
            void Gather(AnimatorStateMachine m)
            {
                if (m == null || !seen.Add(m)) return;
                foreach (var b in m.states.Where(s => s.state != null).SelectMany(s => s.state.behaviours))
                {
                    if (b == null || b.GetType().Name != "VRCAvatarParameterDriver") continue;
                    var list = new SerializedObject(b).FindProperty("parameters");
                    for (int i = 0; list != null && i < list.arraySize; i++)
                    {
                        var p = list.GetArrayElementAtIndex(i);
                        if (p.FindPropertyRelative("type")?.intValue == 3)
                            copies.Add((p.FindPropertyRelative("source")?.stringValue ?? "", p.FindPropertyRelative("name")?.stringValue ?? ""));
                    }
                }
                foreach (var c in m.stateMachines) Gather(c.stateMachine);
            }
            Gather(machine);
            return copies;
        }

        List<VrcAnimatorDrive> Drivers(StateMachineBehaviour[] behaviours)
        {
            List<VrcAnimatorDrive> all = null;
            foreach (var b in behaviours)
            {
                if (b == null || b.GetType().Name != "VRCAvatarParameterDriver") continue;
                var so = new SerializedObject(b);
                bool local = so.FindProperty("localOnly")?.boolValue ?? false;
                var list = so.FindProperty("parameters");
                if (list == null || !list.isArray) continue;
                for (int i = 0; i < list.arraySize; i++)
                {
                    var p = list.GetArrayElementAtIndex(i);
                    float F(string n, float fallback) { var x = p.FindPropertyRelative(n); return x == null ? fallback : x.floatValue; }
                    int value = Value(p.FindPropertyRelative("name")?.stringValue, true);
                    if (value < 0) continue;
                    int kind = p.FindPropertyRelative("type")?.intValue ?? 0;
                    var d = new VrcAnimatorDrive { Kind = kind, Value = value, Local = local, Amount = F("value", 0f) };
                    if (kind == 2) { d.Amount = F("valueMin", 0f); d.Most = F("valueMax", 1f); d.Chance = F("chance", 1f); }
                    if (kind == 3)
                    {
                        d.From = Value(p.FindPropertyRelative("source")?.stringValue, true);
                        if (p.FindPropertyRelative("convertRange")?.boolValue ?? false)
                            d.Range = new List<float> { F("sourceMin", 0f), F("sourceMax", 1f), F("destMin", 0f), F("destMax", 1f) };
                    }
                    (all ?? (all = new List<VrcAnimatorDrive>())).Add(d);
                }
            }
            return all;
        }

        // ---- animations ----

        int Motion(Motion motion)
        {
            if (motion == null) return -1;
            if (motions.TryGetValue(motion, out int known)) return known;
            var m = new VrcAnimatorMotion();
            int index = motions[motion] = data.Motions.Count;
            data.Motions.Add(m);
            if (motion is BlendTree tree)
            {
                m.Tree = tree.blendType == BlendTreeType.Simple1D ? 1 : tree.blendType == BlendTreeType.SimpleDirectional2D ? 2 :
                         tree.blendType == BlendTreeType.FreeformDirectional2D ? 3 : tree.blendType == BlendTreeType.FreeformCartesian2D ? 4 : 5;
                m.X = m.Tree == 5 ? -1 : Value(tree.blendParameter);
                m.Y = m.Tree == 5 || m.Tree == 1 ? -1 : Value(tree.blendParameterY);
                if (m.Tree == 5) m.Shared = new SerializedObject(tree).FindProperty("m_NormalizedBlendValues")?.boolValue ?? false;
                m.Children = new List<VrcAnimatorChild>();
                // (Unity leaves out children without an animation, and only lets the speed count for animations.)
                foreach (var c in tree.children)
                    if (c.motion != null) m.Children.Add(new VrcAnimatorChild
                    {
                        Motion = Motion(c.motion),
                        X = m.Tree == 1 ? c.threshold : c.position.x,
                        Y = m.Tree == 1 ? 0f : c.position.y,
                        By = m.Tree == 5 ? Value(c.directBlendParameter) : -1,
                        Speed = c.motion is BlendTree ? 1f : c.timeScale,
                    });
            }
            else if (motion is AnimationClip clip) ReadClip(clip, m);
            return index;
        }

        void ReadClip(AnimationClip clip, VrcAnimatorMotion m)
        {
            m.Length = clip.empty ? 0f : clip.length;
            m.Loop = AnimationUtility.GetAnimationClipSettings(clip).loopTime;
            m.Curves = new List<VrcAnimatorCurve>();
            var turns = new Dictionary<string, AnimationCurve[]>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                limit?.Check();
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null || curve.length == 0) continue;
                if (b.type == typeof(Transform) && b.propertyName.StartsWith("localEulerAngles"))
                {
                    if (!turns.TryGetValue(b.path, out var xyz)) turns[b.path] = xyz = new AnimationCurve[3];
                    xyz["xyz".IndexOf(b.propertyName[b.propertyName.Length - 1])] = curve;
                    continue;
                }
                int output = Output(b);
                if (output < 0) continue;
                m.Curves.Add(new VrcAnimatorCurve { Out = output, Keys = SboxCurves.Straight(curve, m.Length, Tolerance(b)) });
            }
            foreach (var kv in turns)
            {
                var start = root != null ? (string.IsNullOrEmpty(kv.Key) ? root.transform : root.transform.Find(kv.Key)) : null;
                var rest = start != null ? start.localRotation : Quaternion.identity;
                var keys = SboxCurves.Turning(kv.Value, rest, m.Length);
                for (int i = 0; i < 4; i++)
                {
                    int output = Output(EditorCurveBinding.FloatCurve(kv.Key, typeof(Transform), "m_LocalRotation." + "xyzw"[i]));
                    if (output >= 0) m.Curves.Add(new VrcAnimatorCurve { Out = output, Keys = keys[i] });
                }
            }
            foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                var keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                if (keys == null || keys.Length == 0) continue;
                int output = Output(b);
                if (output < 0) continue;
                var list = new List<float>();
                for (int i = 0; i < keys.Length; i++)
                {
                    int choice = Choice(output, keys[i].value);
                    if (i > 0)
                    {
                        if (list[list.Count - 1] == choice) continue;
                        list.Add(keys[i].time);
                        list.Add(list[list.Count - 2]);
                    }
                    list.Add(keys[i].time);
                    list.Add(choice);
                }
                m.Curves.Add(new VrcAnimatorCurve { Out = output, Keys = list.Count == 2 ? new List<float> { list[1] } : list });
            }
        }

        int Choice(int output, Object thing)
        {
            var t = targets[output];
            int i = t.choices.IndexOf(thing);
            if (i >= 0) return i;
            t.choices.Add(thing);
            data.Outputs[output].Choices.Add(thing != null ? thing.name : "");
            return t.choices.Count - 1;
        }

        static float Tolerance(EditorCurveBinding b) =>
            b.propertyName.StartsWith("blendShape.") ? 0.25f : b.type == typeof(Transform) ? 0.001f : 0.002f;

        /// <summary>The number of the output for a binding, -1 for one that's nothing on an avatar (a muscle).</summary>
        int Output(EditorCurveBinding b)
        {
            var key = b.path + "\n" + b.type.Name + "\n" + b.propertyName;
            if (outputs.TryGetValue(key, out int known)) return known;
            var target = new Target { binding = b };
            var output = new VrcAnimatorOutput { Name = b.propertyName };
            if (b.type == typeof(Animator))
            {
                int value = string.IsNullOrEmpty(b.path) ? Value(b.propertyName) : -1;
                if (value < 0) return outputs[key] = -1;
                output.Kind = 0;
                output.Part = value;
                output.Default = data.Values[value].Default;
            }
            else
            {
                target.thing = root != null ? AnimationUtility.GetAnimatedObject(root, b) : null;
                if (b.isPPtrCurve)
                {
                    output.Kind = 3;
                    output.Choices = new List<string>();
                    target.choices = new List<Object>();
                }
                else if (b.propertyName.StartsWith("blendShape.")) output.Kind = 2;
                else if (b.type == typeof(Transform))
                {
                    output.Kind = b.propertyName.StartsWith("m_LocalPosition") ? 4 : b.propertyName.StartsWith("m_LocalRotation") ? 5 : 6;
                    output.Part = Mathf.Max(0, "xyzw".IndexOf(b.propertyName[b.propertyName.Length - 1]));
                }
                else output.Kind = 1;
                if (root != null && !b.isPPtrCurve && AnimationUtility.GetFloatValue(root, b, out float now)) output.Default = now;
            }
            int index = outputs[key] = data.Outputs.Count;
            data.Outputs.Add(output);
            targets.Add(target);
            if (b.isPPtrCurve)
            {
                Object now = null;
                if (root != null) AnimationUtility.GetObjectReferenceValue(root, b, out now);
                output.Default = Choice(index, now);
            }
            return index;
        }
    }

    /// <summary>Turns Unity's curves into points with straight lines between them.</summary>
    static class SboxCurves
    {
        /// <summary>Time, value, time, value... or a single value for a curve that doesn't move.</summary>
        public static List<float> Straight(AnimationCurve curve, float length, float tolerance)
        {
            var keys = curve.keys;
            if (keys.Length == 1 || keys.All(k => Mathf.Abs(k.value - keys[0].value) < 1e-5f) && !Bulges(curve, keys, tolerance)) return new List<float> { keys[0].value };
            var list = new List<float> { keys[0].time, keys[0].value };
            for (int i = 0; i + 1 < keys.Length; i++)
            {
                var a = keys[i];
                var b = keys[i + 1];
                if (float.IsInfinity(a.outTangent) || float.IsInfinity(b.inTangent))
                {
                    // It holds its value, then jumps.
                    list.Add(b.time);
                    list.Add(a.value);
                }
                else Split(curve.Evaluate, a.time, a.value, b.time, b.value, tolerance, Mathf.Min(1f / 240f, length / 256f), list, 0);
                list.Add(b.time);
                list.Add(b.value);
            }
            return list;
        }

        static bool Bulges(AnimationCurve c, Keyframe[] keys, float tolerance)
        {
            for (int i = 0; i + 1 < keys.Length; i++)
                for (int k = 1; k < 4; k++)
                    if (Mathf.Abs(c.Evaluate(Mathf.Lerp(keys[i].time, keys[i + 1].time, k / 4f)) - keys[0].value) > tolerance) return true;
            return false;
        }

        static void Split(Func<float, float> f, float t0, float v0, float t1, float v1, float tolerance, float shortest, List<float> list, int depth)
        {
            if (depth >= 8 || t1 - t0 < shortest) return;
            float off = 0f;
            for (int k = 1; k < 4; k++) off = Mathf.Max(off, Mathf.Abs(f(Mathf.Lerp(t0, t1, k / 4f)) - Mathf.Lerp(v0, v1, k / 4f)));
            if (off <= tolerance) return;
            float middle = (t0 + t1) / 2f, v = f(middle);
            Split(f, t0, v0, middle, v, tolerance, shortest, list, depth + 1);
            list.Add(middle);
            list.Add(v);
            Split(f, middle, v, t1, v1, tolerance, shortest, list, depth + 1);
        }

        /// <summary>Three curves of angles (a missing one stays at the object's own) as the four numbers of a rotation.</summary>
        public static List<float>[] Turning(AnimationCurve[] xyz, Quaternion restTurn, float length)
        {
            var rest = restTurn.eulerAngles;
            Quaternion At(float t) => Quaternion.Euler(xyz[0]?.Evaluate(t) ?? rest.x, xyz[1]?.Evaluate(t) ?? rest.y, xyz[2]?.Evaluate(t) ?? rest.z);
            var times = xyz.Where(c => c != null).SelectMany(c => c.keys.Select(k => k.time)).Distinct().OrderBy(t => t).ToList();
            var points = new List<KeyValuePair<float, Quaternion>>();
            void Between(float t0, Quaternion q0, float t1, Quaternion q1, int depth)
            {
                if (depth >= 8 || t1 - t0 < 1f / 240f) return;
                float middle = (t0 + t1) / 2f;
                var q = At(middle);
                bool off = false;
                for (int k = 1; k < 4; k++) off |= Quaternion.Angle(At(Mathf.Lerp(t0, t1, k / 4f)), Quaternion.Lerp(q0, q1, k / 4f)) > 0.3f;
                // (Two ends can look alike with a turn between them.)
                if (!off && depth >= 2) return;
                if (!off && Quaternion.Angle(q0, q1) < 0.01f && Quaternion.Angle(q0, q) < 0.01f && depth >= 1) return;
                Between(t0, q0, middle, q, depth + 1);
                points.Add(new KeyValuePair<float, Quaternion>(middle, q));
                Between(middle, q, t1, q1, depth + 1);
            }
            for (int i = 0; i < times.Count; i++)
            {
                if (i > 0) Between(times[i - 1], At(times[i - 1]), times[i], At(times[i]), 0);
                points.Add(new KeyValuePair<float, Quaternion>(times[i], At(times[i])));
            }
            var last = restTurn;
            bool moves = points.Any(p => Quaternion.Angle(p.Value, points[0].Value) > 0.01f);
            if (!moves) points.RemoveRange(1, points.Count - 1);
            var r = new[] { new List<float>(), new List<float>(), new List<float>(), new List<float>() };
            foreach (var p in points)
            {
                var q = p.Value;
                if (Quaternion.Dot(q, last) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                last = q;
                for (int i = 0; i < 4; i++) { if (moves) r[i].Add(p.Key); r[i].Add(q[i]); }
            }
            return r;
        }
    }
}
