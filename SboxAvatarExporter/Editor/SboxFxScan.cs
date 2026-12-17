using System.Collections.Generic;
using System.Linq;
using UnityEditor.Animations;
using UnityEngine;

namespace SboxExport
{
    /// <summary>
    /// Reads an FX animator controller: which clip every state plays and whether a hand gesture
    /// (GestureLeft / GestureRight) selects it. Face tracking, toggles and blink loops live in other
    /// layers, so the hand gesture layers are what VRChat users think of as "expressions".
    /// </summary>
    public sealed class SboxFxScan
    {
        public sealed class StateClip
        {
            public AnimationClip clip;
            public string layer;
            public string state;
            /// <summary>The clip is the strongest child of a blend tree.</summary>
            public bool inBlendTree;
            /// <summary>GestureLeft/GestureRight value that selects the state, -1 if none.</summary>
            public int gesture = -1;
            /// <summary>0 none, 1 left hand, 2 right hand.</summary>
            public int side;
            /// <summary>The state's layer selects at least three states by hand gesture.</summary>
            public bool gestureLayer;
        }

        public readonly List<StateClip> states = new List<StateClip>();

        public static SboxFxScan Scan(RuntimeAnimatorController rac)
        {
            var scan = new SboxFxScan();
            var overrides = new Dictionary<AnimationClip, AnimationClip>();
            var ac = rac as AnimatorController;
            if (ac == null && rac is AnimatorOverrideController aoc)
            {
                ac = aoc.runtimeAnimatorController as AnimatorController;
                var list = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                aoc.GetOverrides(list);
                foreach (var kv in list)
                    if (kv.Key != null && kv.Value != null) overrides[kv.Key] = kv.Value;
            }
            if (ac == null) return scan;

            foreach (var layer in ac.layers)
            {
                if (layer.stateMachine == null) continue;
                var all = new List<AnimatorState>();
                var incoming = new Dictionary<AnimatorState, List<AnimatorCondition[]>>();
                Collect(layer.stateMachine, all, incoming);

                var layerStates = new List<StateClip>();
                foreach (var st in all)
                {
                    int gesture = -1, side = 0;
                    if (incoming.TryGetValue(st, out var lists))
                    {
                        foreach (var conds in lists)
                        foreach (var c in conds)
                        {
                            if (c.mode != AnimatorConditionMode.Equals) continue;
                            if (c.parameter == "GestureLeft") { gesture = Mathf.RoundToInt(c.threshold); side = 1; }
                            else if (c.parameter == "GestureRight") { gesture = Mathf.RoundToInt(c.threshold); side = 2; }
                        }
                    }

                    AnimationClip clip = null;
                    bool inTree = false;
                    if (st.motion is AnimationClip mc) clip = mc;
                    else if (st.motion is BlendTree bt) { clip = StrongestClip(bt); inTree = true; }
                    if (clip != null && overrides.TryGetValue(clip, out var oc)) clip = oc;
                    if (clip == null) continue;

                    layerStates.Add(new StateClip
                    {
                        clip = clip, layer = layer.name, state = st.name, inBlendTree = inTree, gesture = gesture, side = side,
                    });
                }

                bool gestureLayer = layerStates.Count(s => s.gesture > 0) >= 3;
                foreach (var s in layerStates) s.gestureLayer = gestureLayer;
                scan.states.AddRange(layerStates);
            }
            return scan;
        }

        static void Collect(AnimatorStateMachine sm, List<AnimatorState> states, Dictionary<AnimatorState, List<AnimatorCondition[]>> incoming)
        {
            void Add(AnimatorTransitionBase t)
            {
                if (t == null || t.destinationState == null) return;
                if (!incoming.TryGetValue(t.destinationState, out var l)) incoming[t.destinationState] = l = new List<AnimatorCondition[]>();
                l.Add(t.conditions ?? new AnimatorCondition[0]);
            }

            foreach (var t in sm.anyStateTransitions) Add(t);
            foreach (var t in sm.entryTransitions) Add(t);
            foreach (var cs in sm.states)
            {
                if (cs.state == null) continue;
                states.Add(cs.state);
                foreach (var t in cs.state.transitions) Add(t);
            }
            foreach (var csm in sm.stateMachines)
            {
                if (csm.stateMachine == null) continue;
                foreach (var t in sm.GetStateMachineTransitions(csm.stateMachine)) Add(t);
                Collect(csm.stateMachine, states, incoming);
            }
        }

        /// <summary>The fully weighted end of a gesture-weight blend tree.</summary>
        static AnimationClip StrongestClip(BlendTree bt)
        {
            AnimationClip best = null;
            float bestT = float.MinValue;
            foreach (var ch in bt.children)
            {
                var c = ch.motion as AnimationClip;
                if (c == null && ch.motion is BlendTree sub) c = StrongestClip(sub);
                if (c == null) continue;
                float t = bt.blendType == BlendTreeType.Simple1D ? ch.threshold : ch.position.magnitude;
                if (t >= bestT) { bestT = t; best = c; }
            }
            return best;
        }
    }
}
