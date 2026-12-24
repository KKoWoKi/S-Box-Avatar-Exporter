using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SboxExport
{
    /// <summary>For work that takes a moment on every avatar known, and shouldn't hold up an export on any other.</summary>
    public sealed class SboxTimeLimit
    {
        /// <summary>Thrown when the time is up.</summary>
        public sealed class Over : Exception { }

        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        readonly long most;

        public SboxTimeLimit(float seconds) { most = (long)(seconds * 1000f); }

        public void Check() { if (clock.ElapsedMilliseconds > most) throw new Over(); }
    }

    /// <summary>The numbers a parameter can have: some single ones, and at most one stretch.</summary>
    public sealed class SboxPossible
    {
        readonly SortedSet<float> points = new SortedSet<float>();
        float low = float.MaxValue, high = float.MinValue;

        public bool IsStretch => low <= high;
        public bool Single => points.Count == 1 && !IsStretch;
        public int Count => points.Count;
        public IEnumerable<float> Points => points;
        public float Low => points.Count > 0 ? Math.Min(low, points.Min) : low;
        public float High => points.Count > 0 ? Math.Max(high, points.Max) : high;

        /// <summary>Adds one number. True if it wasn't possible before.</summary>
        public bool Add(float value)
        {
            if (value >= low && value <= high || !points.Add(value)) return false;
            // (Too many to look at one by one.)
            if (points.Count > 260) AddStretch(points.Min, points.Max);
            return true;
        }

        /// <summary>Adds every number between two. True if some weren't possible before.</summary>
        public bool AddStretch(float from, float to)
        {
            if (from == to) return Add(from);
            if (from >= low && to <= high) return false;
            low = Math.Min(low, from);
            high = Math.Max(high, to);
            points.RemoveWhere(p => p >= low && p <= high);
            return true;
        }

        static bool Holds(float value, int comparison, float with) =>
            comparison == 0 ? value != 0f : comparison == 1 ? value == 0f : comparison == 2 ? value > with :
            comparison == 3 ? value < with : comparison == 4 ? value == with : value != with;

        /// <summary>The numbers that matter to some conditions: every single one, and one from each part of the stretch.</summary>
        IEnumerable<float> Candidates(List<float> conditions, int parameter)
        {
            foreach (var p in points) yield return p;
            if (!IsStretch) yield break;
            var marks = new SortedSet<float> { low, high };
            for (int i = 0; i + 2 < conditions.Count; i += 3)
            {
                if ((int)conditions[i] != parameter) continue;
                float mark = conditions[i + 1] < 2f ? 0f : conditions[i + 2];
                if (mark > low && mark < high) marks.Add(mark);
            }
            float before = float.NaN;
            foreach (var m in marks)
            {
                if (!float.IsNaN(before)) yield return (before + m) * 0.5f;
                yield return m;
                before = m;
            }
        }

        /// <summary>Whether one condition can hold.</summary>
        public bool Can(int comparison, float with)
        {
            if (points.Count == 0 && !IsStretch) return false;
            switch (comparison)
            {
                case 0: return Low != 0f || High != 0f;
                case 1: return Has(0f);
                case 2: return High > with;
                case 3: return Low < with;
                case 4: return Has(with);
                default: return Low != with || High != with;
            }
        }

        bool Has(float value) => value >= low && value <= high || points.Contains(value);

        /// <summary>Whether all the conditions on this parameter can hold at once.</summary>
        public bool Can(List<float> conditions, int parameter)
        {
            foreach (var value in Candidates(conditions, parameter))
            {
                bool all = true;
                for (int i = 0; all && i + 2 < conditions.Count; i += 3)
                    all = (int)conditions[i] != parameter || Holds(value, (int)conditions[i + 1], conditions[i + 2]);
                if (all) return true;
            }
            return false;
        }

        /// <summary>Whether a condition always holds.</summary>
        public bool Must(int comparison, float with)
        {
            switch (comparison)
            {
                case 0: return !Can(1, 0f);
                case 1: return !Can(0, 0f);
                case 2: return !(Low <= with);
                case 3: return !(High >= with);
                case 4: return !Can(5, with);
                default: return !Can(4, with);
            }
        }

        /// <summary>Whether it's always this number.</summary>
        public bool Is(float value) => Single && points.Min == value;
    }

    /// <summary>
    /// Cuts an avatar's animator down to what can happen in s&box: what its menu can change there, directly or through
    /// other layers, and what moves by itself. The rest of a VRChat animator (face tracking, contacts, walking, things
    /// s&box has no counterpart for) never changes there, so it's worked out once and left out.
    /// </summary>
    public sealed class SboxAnimatorTrim
    {
        readonly VrcAnimator a;
        readonly bool[] wanted;

        /// <summary>What each parameter can be.</summary>
        public readonly SboxPossible[] possible;

        /// <summary>For each output: whether it can change, and if not, what it always is (NaN if nothing sets it).</summary>
        public readonly bool[] varies;
        public readonly float[] always;

        /// <summary>What's left, and the old numbers of its outputs and values.</summary>
        public VrcAnimator result;
        public readonly List<int> outputs = new List<int>();
        public readonly List<int> values = new List<int>();

        /// <summary>What each parameter is once an avatar has been worn for a moment.</summary>
        public readonly float[] settled;

        readonly HashSet<int>[] reached;      // per layer, the states that can be reached
        readonly HashSet<int>[] machines;     // and the machines passed on the way
        readonly int[] from;                  // per output, the lowest layer that matters: those above always hide the ones below it
        readonly Dictionary<int, bool[]> alive = new Dictionary<int, bool[]>();
        readonly Dictionary<int, Dictionary<int, Doing>> does = new Dictionary<int, Dictionary<int, Doing>>();
        readonly Dictionary<int, HashSet<int>> steers = new Dictionary<int, HashSet<int>>();
        readonly HashSet<int> animated = new HashSet<int>();
        readonly HashSet<int> grown = new HashSet<int>();      // the parameters that can be more than a round ago
        readonly List<int>[] writers;         // per output, the layers with something that sets it, bottom to top
        readonly bool?[] fades;
        readonly SboxTimeLimit limit;
        bool coarse;
        bool[] neededOutput, neededValue, neededLayer;

        /// <summary>As far as anything is followed. (Nothing on an avatar asks for more.)</summary>
        const float Anything = 1e9f;

        /// <param name="wanted">For each output, whether s&box can show it.</param>
        /// <param name="possible">For each parameter, what the menu and the game can make it. The animator's own doings are added.</param>
        /// <param name="limit">When to give up. None: never.</param>
        public SboxAnimatorTrim(VrcAnimator animator, bool[] wanted, SboxPossible[] possible, SboxTimeLimit limit = null)
        {
            a = animator;
            this.wanted = wanted;
            this.possible = possible;
            this.limit = limit;
            varies = new bool[a.Outputs.Count];
            always = new float[a.Outputs.Count];
            from = new int[a.Outputs.Count];
            settled = a.Values.Select(v => v.Default).ToArray();
            reached = a.Layers.Select(_ => new HashSet<int>()).ToArray();
            machines = a.Layers.Select(_ => new HashSet<int>()).ToArray();
            fades = new bool?[a.Layers.Count];
            writers = Writers();
            Start();
            Reach();
            FindConstants();
            FindNeeded();
            Rebuild();
        }

        // ---- what can happen ----

        /// <summary>
        /// What parameters start with. Those that animations work out from others get there within moments, so it's
        /// where they end up that counts.
        /// </summary>
        void Start()
        {
            foreach (var o in a.Outputs) if (o.Kind == 0) animated.Add(o.Part);
            int local = a.Values.FindIndex(v => v.Name == "IsLocal");
            for (int i = 0; i < possible.Length; i++) if (!animated.Contains(i)) possible[i].Add(a.Values[i].Default);
            foreach (bool mine in new[] { false, true })
            {
                var player = IsPlayable() ? new VrcAnimatorPlayer(a) { Local = mine } : null;
                player?.Set(local, mine ? 1f : 0f);
                // (As VrcAnimatorPlayer.Settle does, but with an eye on the time.)
                for (int i = 0; player != null && i < 240 && !(player.Settled && i > 3); i++)
                {
                    player.Step(i < 60 ? 1f / 30f : 0.1f);
                    limit?.Check();
                }
                foreach (var i in animated)
                {
                    float at = player != null ? player.Values[i] : settled[i];
                    if (!(Math.Abs(at) <= Anything)) at = a.Values[i].Default;
                    possible[i].Add(settled[i] = at);
                }
            }
        }

        /// <summary>Whether playing it is worth the wait.</summary>
        bool IsPlayable() => Size(a) < 1e6;

        /// <summary>How much there is to play at once: the largest state of each layer, with all that its blend trees are made of.</summary>
        public static double Size(VrcAnimator a)
        {
            var sizes = new Dictionary<int, double>();
            double Of(int motion)
            {
                if (motion < 0) return 0;
                if (sizes.TryGetValue(motion, out double known)) return known;
                sizes[motion] = double.PositiveInfinity;     // (For one that's made of itself.)
                var m = a.Motions[motion];
                double parts = m.Children?.Count ?? 0;
                // (A freeform tree holds each of its motions against all the others.)
                double size = 1 + (m.Curves?.Count ?? 0) + (m.Tree == 3 || m.Tree == 4 ? parts * parts : 0);
                foreach (var c in m.Children ?? noChildren) size += Of(c.Motion);
                return sizes[motion] = size;
            }
            return a.Layers.Sum(l => l.States.Count == 0 ? 0 : l.States.Max(s => Of(s.Motion)));
        }

        /// <summary>Which layers have something that sets an output, whether it's ever played or not.</summary>
        List<int>[] Writers()
        {
            var by = a.Outputs.Select(_ => new List<int>()).ToArray();
            for (int l = 0; l < a.Layers.Count; l++)
            {
                var seen = new HashSet<int>();
                var todo = new Stack<int>(a.Layers[l].States.Select(s => s.Motion));
                while (todo.Count > 0)
                {
                    int motion = todo.Pop();
                    if (motion < 0 || !seen.Add(motion)) continue;
                    foreach (var c in a.Motions[motion].Curves ?? noCurves) if (by[c.Out].Count == 0 || by[c.Out][by[c.Out].Count - 1] != l) by[c.Out].Add(l);
                    foreach (var c in a.Motions[motion].Children ?? noChildren) todo.Push(c.Motion);
                }
            }
            return by;
        }

        bool Can(List<float> conditions)
        {
            if (conditions == null) return true;
            for (int i = 0; i + 2 < conditions.Count; i += 3)
            {
                int value = (int)conditions[i], asked = 0;
                for (int k = 0; k + 2 < conditions.Count; k += 3) if ((int)conditions[k] == value) asked++;
                if (asked == 1 ? !possible[value].Can((int)conditions[i + 1], conditions[i + 2]) : !possible[value].Can(conditions, value)) return false;
            }
            return true;
        }

        bool Must(List<float> conditions)
        {
            if (conditions == null) return true;
            for (int i = 0; i + 2 < conditions.Count; i += 3)
                if (!possible[(int)conditions[i]].Must((int)conditions[i + 1], conditions[i + 2])) return false;
            return true;
        }

        /// <summary>Follows every step that can be taken, and what states do on the way, until nothing new turns up.</summary>
        void Reach()
        {
            var asks = a.Layers.Select(Asks).ToArray();
            var own = Enumerable.Range(0, a.Outputs.Count).Where(o => a.Outputs[o].Kind == 0).ToList();
            var before = new HashSet<int>();     // what grew in the last round, and what in this one
            bool changed = true;
            for (int round = 0; changed; round++)
            {
                changed = false;
                before.Clear();
                before.UnionWith(grown);
                grown.Clear();
                // (Values that creep toward something, as smoothed ones do, are given all the room they could need.)
                bool was = coarse;
                coarse = round > Patient;
                Forget(before, coarse != was);
                for (int l = 0; l < a.Layers.Count; l++)
                {
                    limit?.Check();
                    var layer = a.Layers[l];
                    if (layer.States.Count == 0) continue;
                    var states = reached[l];
                    if (round == 0 || asks[l].Overlaps(before) || asks[l].Overlaps(grown))
                    {
                        var todo = new Stack<int>(states);
                        void Go(int state) { if (state >= 0 && state < layer.States.Count && states.Add(state)) { todo.Push(state); changed = true; } }
                        machines[l].Add(0);
                        Go(layer.Machines[0].Start);
                        // Steps from any state lead to the same place from everywhere, unless they only leave the machine.
                        bool leaves = false;
                        foreach (var step in layer.Any ?? noSteps)
                            if (Can(step.If)) { if (step.To == -1) leaves = true; else Follow(layer, l, step.To, 0, Go, 0); }
                        while (todo.Count > 0)
                        {
                            var s = layer.States[todo.Pop()];
                            machines[l].Add(s.Machine);
                            if (leaves) Follow(layer, l, -1, s.Machine, Go, 0);
                            foreach (var step in s.Steps ?? noSteps)
                                if (Can(step.If)) Follow(layer, l, step.To, s.Machine, Go, 0);
                        }
                    }
                    foreach (var i in states)
                        foreach (var d in layer.States[i].Sets ?? noDrives)
                            if (Drive(d)) { Grew(d.Value, round); changed = true; }
                }
                foreach (var o in own)
                {
                    int value = a.Outputs[o].Part;
                    foreach (var r in Shows(o, out _))
                        if (Grow(possible[value], r, round)) { Grew(value, round); changed = true; }
                }
            }
        }

        /// <summary>
        /// How many rounds values may take to get where they're going. Some never do: a timer counts up for ever, and so does
        /// anything an animation adds to. From then on they take larger and larger steps, and much later they can be anything.
        /// </summary>
        const int Patient = 12, Late = 60;

        void Grew(int value, int round)
        {
            if (round > Late) possible[value].AddStretch(-Anything, Anything);
            grown.Add(value);
        }

        static bool Grow(SboxPossible p, Range r, int round)
        {
            if (round <= Patient) return p.AddStretch(r.low, r.high);
            float low = p.Low, high = p.High;
            // (What's off by a rounding is no news.)
            if (low - r.low > 1e-5f * Math.Max(1f, Math.Abs(low))) low = Further(r.low);
            if (r.high - high > 1e-5f * Math.Max(1f, Math.Abs(high))) high = Further(r.high);
            return (low < p.Low || high > p.High) && p.AddStretch(low, high);
        }

        /// <summary>The next round number, away from zero: 1, 10, 100...</summary>
        static float Further(float x)
        {
            if (x == 0f) return 0f;
            float to = 1f;
            while (to < Math.Abs(x) && to < Anything) to *= 10f;
            return x < 0f ? -to : to;
        }

        /// <summary>The parameters that a layer's steps ask for.</summary>
        static HashSet<int> Asks(VrcAnimatorLayer layer)
        {
            var asks = new HashSet<int>();
            void Of(List<VrcAnimatorStep> steps)
            {
                foreach (var s in steps ?? noSteps)
                    if (s.If != null) for (int i = 0; i + 2 < s.If.Count; i += 3) asks.Add((int)s.If[i]);
            }
            Of(layer.Any);
            foreach (var m in layer.Machines) { Of(m.Enter); Of(m.Leave); }
            foreach (var s in layer.States) Of(s.Steps);
            return asks;
        }

        /// <summary>What was worked out about motions stays, but for those that something steers which can be more now.</summary>
        void Forget(HashSet<int> grew, bool all)
        {
            Array.Clear(fades, 0, fades.Length);
            foreach (var motion in does.Keys.Concat(alive.Keys).Distinct().ToList())
            {
                if (a.Motions[motion].Tree == 0 || !all && !Steers(motion, 0).Overlaps(grew)) continue;
                does.Remove(motion);
                alive.Remove(motion);
            }
        }

        /// <summary>The parameters that steer a tree and those in it.</summary>
        HashSet<int> Steers(int motion, int depth)
        {
            if (motion < 0 || depth > 16 || a.Motions[motion].Tree == 0) return none;
            if (steers.TryGetValue(motion, out var known)) return known;
            var m = a.Motions[motion];
            var all = new HashSet<int> { m.X, m.Y };
            foreach (var c in m.Children ?? noChildren) { all.Add(c.By); all.UnionWith(Steers(c.Motion, depth + 1)); }
            all.Remove(-1);
            return steers[motion] = all;
        }

        static readonly List<VrcAnimatorStep> noSteps = new List<VrcAnimatorStep>();
        static readonly List<VrcAnimatorDrive> noDrives = new List<VrcAnimatorDrive>();
        static readonly List<VrcAnimatorCurve> noCurves = new List<VrcAnimatorCurve>();
        static readonly List<VrcAnimatorChild> noChildren = new List<VrcAnimatorChild>();
        static readonly HashSet<int> none = new HashSet<int>();
        static readonly Dictionary<int, Doing> nothing = new Dictionary<int, Doing>();

        /// <summary>Every state a step can end up in.</summary>
        void Follow(VrcAnimatorLayer layer, int l, int to, int machine, Action<int> go, int depth)
        {
            if (depth > 16) return;
            if (to >= 0) { go(to); return; }
            if (to <= -2) { Arrive(layer, l, -2 - to, go, depth + 1); return; }
            var left = layer.Machines[machine];
            if (left.Parent < 0) { Arrive(layer, l, machine, go, depth + 1); return; }
            machines[l].Add(left.Parent);
            foreach (var step in left.Leave ?? noSteps)
            {
                if (!Can(step.If)) continue;
                Follow(layer, l, step.To, left.Parent, go, depth + 1);
                if (Must(step.If)) return;
            }
            go(layer.Machines[left.Parent].Start);
        }

        void Arrive(VrcAnimatorLayer layer, int l, int machine, Action<int> go, int depth)
        {
            if (depth > 16) return;
            machines[l].Add(machine);
            foreach (var step in layer.Machines[machine].Enter ?? noSteps)
            {
                if (!Can(step.If)) continue;
                if (step.To == -1) go(layer.Machines[machine].Start); else Follow(layer, l, step.To, machine, go, depth + 1);
                if (Must(step.If)) return;
            }
            go(layer.Machines[machine].Start);
        }

        bool Drive(VrcAnimatorDrive d)
        {
            if (d.Value < 0) return false;
            var p = possible[d.Value];
            int kind = a.Values[d.Value].Kind;
            bool onOff = kind == 0 || kind == 3;
            float As(float x) => onOff ? (x != 0f ? 1f : 0f) : kind == 1 ? (float)Math.Truncate(x) : x;
            switch (d.Kind)
            {
                case 0: return p.Add(As(d.Amount));
                case 1: return onOff ? p.Add(0f) | p.Add(1f) : p.AddStretch(-Anything, Anything);
                case 2: return onOff ? p.Add(0f) | p.Add(1f) : p.AddStretch(Math.Min(d.Amount, d.Most), Math.Max(d.Amount, d.Most));
            }
            if (d.From < 0) return false;
            var source = possible[d.From];
            float To(float x)
            {
                if (d.Range == null || d.Range.Count < 4) return As(x);
                float at = d.Range[1] == d.Range[0] ? 0f : Math.Max(0f, Math.Min(1f, (x - d.Range[0]) / (d.Range[1] - d.Range[0])));
                return As(d.Range[2] + at * (d.Range[3] - d.Range[2]));
            }
            bool changed = false;
            foreach (var x in source.Points.ToList()) changed |= p.Add(To(x));
            if (source.IsStretch)
                changed |= onOff ? p.Add(0f) | p.Add(1f) : p.AddStretch(Math.Min(To(source.Low), To(source.High)), Math.Max(To(source.Low), To(source.High)));
            return changed;
        }

        // ---- what motions do ----

        struct Range { public float low, high; }

        /// <summary>What a motion does to an output: what it animates it to, how much of that there is, and both together.</summary>
        struct Doing { public Range value, part, sum; }

        static Range Hull(Range x, Range y) => new Range { low = Math.Min(x.low, y.low), high = Math.Max(x.high, y.high) };
        static Range Times(Range x, Range w) => new Range { low = Within(x.low >= 0f ? w.low * x.low : w.high * x.low), high = Within(x.high >= 0f ? w.high * x.high : w.low * x.high) };
        static float Within(float x) => x > Anything ? Anything : x < -Anything ? -Anything : x;

        /// <summary>Which children of a tree can be seen at all.</summary>
        bool[] Alive(int motion)
        {
            if (alive.TryGetValue(motion, out var known)) return known;
            var m = a.Motions[motion];
            int count = m.Children?.Count ?? 0;
            var live = new bool[count];
            if (m.Tree == 5) for (int i = 0; i < count; i++) live[i] = m.Children[i].By >= 0 && possible[m.Children[i].By].High > 0f;
            else if (count > 0)
            {
                foreach (var w in Points(m)) for (int i = 0; i < count; i++) live[i] |= w[i] > 0f;
                if (IsStretch(m)) for (int i = 0; i < count; i++) live[i] |= InStretch(m, i);
            }
            return alive[motion] = live;
        }

        bool IsStretch(VrcAnimatorMotion m) => m.X >= 0 && possible[m.X].IsStretch || m.Tree != 1 && m.Y >= 0 && possible[m.Y].IsStretch || Combinations(m) > 400;

        int Combinations(VrcAnimatorMotion m) => (m.X >= 0 ? possible[m.X].Count : 1) * (m.Tree != 1 && m.Y >= 0 ? possible[m.Y].Count : 1);

        /// <summary>Whether a child shows somewhere in a stretch. In two dimensions, any might.</summary>
        bool InStretch(VrcAnimatorMotion m, int child)
        {
            if (m.Tree != 1) return true;
            var x = possible[m.X];
            float before = child == 0 ? float.MinValue : m.Children[child - 1].X, after = child == m.Children.Count - 1 ? float.MaxValue : m.Children[child + 1].X;
            return x.High >= before && x.Low <= after;
        }

        static readonly float[] zero = { 0f };

        /// <summary>The amounts of a tree's children at every point that can come up, as far as those can be counted.</summary>
        List<float[]> Points(VrcAnimatorMotion m)
        {
            var list = new List<float[]>();
            if (m.Children == null || m.Children.Count == 0) return list;
            IEnumerable<float> xs = zero, ys = zero;
            if (m.X >= 0) xs = possible[m.X].Points;
            if (m.Tree != 1 && m.Y >= 0) ys = possible[m.Y].Points;
            if (m.Tree == 1 && m.X >= 0 && possible[m.X].IsStretch)
            {
                // On a line, all there is lies between what's shown at the ends and at the children in between.
                var x = possible[m.X];
                xs = xs.Concat(new[] { x.Low, x.High }).Concat(m.Children.Select(c => c.X).Where(at => at > x.Low && at < x.High)).Distinct();
            }
            else if (IsStretch(m)) return list;
            foreach (var x in xs)
                foreach (var y in ys)
                {
                    var w = new float[m.Children.Count];
                    VrcAnimatorPlayer.Weigh(m, x, y, w);
                    list.Add(w);
                }
            return list;
        }

        /// <summary>What a motion does to each output it touches.</summary>
        Dictionary<int, Doing> Does(int motion, int depth = 0)
        {
            if (motion < 0 || depth > 16) return nothing;
            if (does.TryGetValue(motion, out var known)) return known;
            var all = new Dictionary<int, Doing>();
            var m = a.Motions[motion];
            if (m.Tree == 0)
            {
                foreach (var c in m.Curves ?? noCurves)
                {
                    var v = Values(c);
                    all[c.Out] = new Doing { value = v, sum = v, part = new Range { low = 1f, high = 1f } };
                }
                return does[motion] = all;
            }
            var live = Alive(motion);
            var children = new Dictionary<int, Doing>[live.Length];
            for (int i = 0; i < live.Length; i++) children[i] = live[i] ? Does(m.Children[i].Motion, depth + 1) : nothing;

            if (live.Length == 0) return does[motion] = all;
            if (m.Tree == 5)
            {
                var amounts = m.Children.Select(c => c.By < 0 ? new Range() : new Range { low = Math.Max(0f, possible[c.By].Low), high = Math.Max(0f, possible[c.By].High) }).ToArray();
                if (m.Shared && amounts.Sum(x => x.high) > 1f)
                {
                    // Shared out if there's more than one in all.
                    float least = amounts.Sum(x => x.low), most = amounts.Sum(x => x.high);
                    for (int i = 0; i < amounts.Length; i++) amounts[i] = new Range { low = amounts[i].low / Math.Max(1f, most), high = Math.Min(1f, least > 1f ? amounts[i].high / least : amounts[i].high) };
                }
                Join(all, children, amounts);
            }
            else
            {
                var parts = new List<Dictionary<int, Doing>>();
                foreach (var w in Points(m))
                {
                    var one = new Dictionary<int, Doing>();
                    Join(one, children, w.Select(x => new Range { low = x, high = x }).ToArray());
                    parts.Add(one);
                }
                // What's between single points, or somewhere on a plane, is a mix of the children.
                if (IsStretch(m) && (m.Tree != 1 || coarse || HasTwins(m)))
                    for (int i = 0; i < live.Length; i++) if (live[i]) parts.Add(children[i]);
                foreach (var o in parts.SelectMany(p => p.Keys).Distinct().ToList())
                {
                    var d = new Doing();
                    bool first = true, missing = false;
                    foreach (var p in parts)
                    {
                        if (!p.TryGetValue(o, out var x)) { missing = true; continue; }
                        d = first ? x : new Doing { value = Hull(d.value, x.value), sum = Hull(d.sum, x.sum), part = Hull(d.part, x.part) };
                        first = false;
                    }
                    if (missing) { d.part.low = 0f; d.sum = Hull(d.sum, new Range()); }
                    all[o] = d;
                }
            }
            return does[motion] = all;
        }

        /// <summary>Whether a tree has two children in one place.</summary>
        static bool HasTwins(VrcAnimatorMotion m)
        {
            for (int i = 1; i < m.Children.Count; i++) if (m.Children[i].X == m.Children[i - 1].X) return true;
            return false;
        }

        /// <summary>Adds children up, each with its amount.</summary>
        void Join(Dictionary<int, Doing> all, Dictionary<int, Doing>[] children, Range[] amounts)
        {
            for (int i = 0; i < children.Length; i++)
            {
                if (amounts[i].high <= 0f) continue;
                foreach (var kv in children[i])
                {
                    var x = kv.Value;
                    var part = Times(x.part, amounts[i]);
                    var sum = Times(x.sum, amounts[i]);
                    if (all.TryGetValue(kv.Key, out var d))
                    {
                        x.value = Hull(d.value, x.value);
                        part = new Range { low = d.part.low + part.low, high = d.part.high + part.high };
                        sum = new Range { low = d.sum.low + sum.low, high = d.sum.high + sum.high };
                    }
                    all[kv.Key] = new Doing { value = x.value, part = part, sum = sum };
                }
            }
            foreach (var o in all.Keys.ToList())
            {
                var d = all[o];
                // (Amounts that add up to one, give or take a rounding.)
                if (Math.Abs(d.part.low - 1f) < 1e-5f) d.part.low = 1f;
                if (Math.Abs(d.part.high - 1f) < 1e-5f) d.part.high = 1f;
                if (d.part.low == 1f && d.part.high == 1f)
                    d.sum = Mixes(o) ? new Range { low = Math.Max(d.sum.low, d.value.low), high = Math.Max(Math.Max(d.sum.low, d.value.low), Math.Min(d.sum.high, d.value.high)) } : d.value;
                all[o] = d;
            }
        }

        /// <summary>Whether an output's numbers are simply added up. (Materials aren't mixed, and turns mix along the shorter way.)</summary>
        bool Mixes(int o) => a.Outputs[o].Kind != 3 && a.Outputs[o].Kind != 5;

        static Range Values(VrcAnimatorCurve c)
        {
            var r = new Range { low = float.MaxValue, high = float.MinValue };
            for (int i = c.Keys.Count <= 2 ? c.Keys.Count - 1 : 1; i < c.Keys.Count; i += 2) { r.low = Math.Min(r.low, c.Keys[i]); r.high = Math.Max(r.high, c.Keys[i]); }
            return r;
        }

        /// <summary>What a state shows of an output it animates: with "Write Defaults", what's missing is the default.</summary>
        Range Shown(int o, Doing d)
        {
            float standard = a.Outputs[o].Default;
            var plain = new Range { low = standard, high = standard };
            if (a.Outputs[o].Kind == 3) return d.value;
            if (!Mixes(o)) return d.part.low >= 1f ? d.value : Hull(d.value, plain);
            if (d.part.low >= 1f) return d.sum;
            var missing = Times(plain, new Range { low = Math.Max(0f, 1f - d.part.high), high = 1f - d.part.low });
            var sum = new Range { low = d.sum.low + missing.low, high = d.sum.high + missing.high };
            if (d.part.high > 1f) return sum;
            var mix = Hull(d.value, plain);
            return new Range { low = Math.Max(sum.low, mix.low), high = Math.Max(Math.Max(sum.low, mix.low), Math.Min(sum.high, mix.high)) };
        }

        /// <summary>
        /// Everything an output can be made by the layers. From the top down: once a layer always sets it, what the
        /// ones below do doesn't matter.
        /// </summary>
        List<Range> Shows(int o, out int lowest)
        {
            var list = new List<Range>();
            float standard = a.Outputs[o].Default;
            for (int k = writers[o].Count - 1; k >= 0; k--)
            {
                int l = writers[o][k];
                var layer = a.Layers[l];
                if (layer.Weight <= 0f || reached[l].Count == 0) continue;
                bool solid = layer.Weight >= 1f, any = false;
                var all = new Range();
                var here = new List<Range>();
                foreach (var i in reached[l])
                {
                    var s = layer.States[i];
                    if (!Does(s.Motion).TryGetValue(o, out var d) || d.part.high <= 0f) { solid = false; continue; }
                    if (d.part.low <= 0f || s.Keeps && d.part.low < 1f) solid = false;
                    var r = Shown(o, d);
                    all = any ? Hull(all, r) : r;
                    any = true;
                    here.Add(r);
                }
                if (!any) continue;
                // (Between two states it can be anything between what they show.)
                if (here.Count > 1 && Mixes(o) && Fades(l)) list.Add(solid ? all : Hull(all, new Range { low = standard, high = standard })); else list.AddRange(here);
                if (!solid) continue;
                lowest = l;
                return list;
            }
            lowest = 0;
            list.Add(new Range { low = standard, high = standard });
            return list;
        }

        bool Fades(int l) => fades[l] ?? (fades[l] = CanFade(l)).Value;

        bool CanFade(int l) => (a.Layers[l].Any ?? noSteps).Any(s => s.Time > 0f && Can(s.If)) || reached[l].Any(i => (a.Layers[l].States[i].Steps ?? noSteps).Any(s => s.Time > 0f && Can(s.If)));

        // ---- what stays the same ----

        void FindConstants()
        {
            int count = a.Outputs.Count;
            var set = new bool[count];
            for (int l = 0; l < a.Layers.Count; l++)
                foreach (var i in reached[l]) foreach (var o in Does(a.Layers[l].States[i].Motion).Keys) set[o] = true;
            Array.Clear(fades, 0, fades.Length);
            for (int o = 0; o < count; o++)
            {
                always[o] = float.NaN;
                if (!set[o]) continue;
                limit?.Check();
                var shows = Shows(o, out from[o]);
                float low = shows.Min(r => r.low), high = shows.Max(r => r.high);
                if (high - low <= 1e-5f * Math.Max(1f, Math.Abs(high))) always[o] = shows[0].low; else varies[o] = true;
            }
            // The four numbers of a turn go together.
            for (int o = 0; o + 3 < count; o++)
            {
                if (a.Outputs[o].Kind != 5 || a.Outputs[o].Part != 0) continue;
                bool any = varies[o] || varies[o + 1] || varies[o + 2] || varies[o + 3];
                int lowest = Math.Min(Math.Min(from[o], from[o + 1]), Math.Min(from[o + 2], from[o + 3]));
                for (int k = 0; k < 4; k++) { varies[o + k] = any; from[o + k] = lowest; }
            }
        }

        // ---- what's needed for it ----

        bool Needed(int o, int layer) => neededOutput[o] && layer >= from[o];

        void FindNeeded()
        {
            neededOutput = new bool[a.Outputs.Count];
            neededValue = new bool[a.Values.Count];
            neededLayer = new bool[a.Layers.Count];
            for (int o = 0; o < neededOutput.Length; o++) neededOutput[o] = wanted[o] && varies[o];
            for (bool changed = true; changed;)
            {
                changed = false;
                read.Clear();
                moves.Clear();
                void Need(int value) { if (value >= 0 && !possible[value].Single && !neededValue[value]) { neededValue[value] = true; changed = true; } }
                for (int o = 0; o < neededOutput.Length; o++)
                    if (!neededOutput[o] && a.Outputs[o].Kind == 0 && varies[o] && neededValue[a.Outputs[o].Part]) { neededOutput[o] = true; changed = true; }
                for (int l = 0; l < neededLayer.Length; l++)
                {
                    limit?.Check();
                    var layer = a.Layers[l];
                    if (!neededLayer[l])
                    {
                        if (!reached[l].Any(i => Does(layer.States[i].Motion).Keys.Any(o => Needed(o, l)) || (layer.States[i].Sets ?? noDrives).Any(d => d.Value >= 0 && neededValue[d.Value]))) continue;
                        neededLayer[l] = true;
                        changed = true;
                    }
                    void Steps(List<VrcAnimatorStep> steps)
                    {
                        foreach (var s in steps ?? noSteps)
                            if (s.If != null && Can(s.If))
                                for (int i = 0; i + 2 < s.If.Count; i += 3)
                                    if (!possible[(int)s.If[i]].Must((int)s.If[i + 1], s.If[i + 2])) Need((int)s.If[i]);
                    }
                    Steps(layer.Any);
                    foreach (var m in machines[l]) { Steps(layer.Machines[m].Enter); Steps(layer.Machines[m].Leave); }
                    foreach (var i in reached[l])
                    {
                        var s = layer.States[i];
                        Steps(s.Steps);
                        Need(s.SpeedBy);
                        Need(s.TimeBy);
                        Reads(s.Motion, l, IsTimed(l, i), Need, 0);
                        foreach (var d in s.Sets ?? noDrives) if (d.Value >= 0 && neededValue[d.Value] && d.Kind == 3) Need(d.From);
                    }
                }
            }
        }

        /// <summary>
        /// Whether it matters how long a state's motion is: something in it moves, or a step waits for a point in it.
        /// (A blend tree is as long as all it shows together, so then even its parts that show nothing count.)
        /// </summary>
        bool IsTimed(int l, int state)
        {
            var s = a.Layers[l].States[state];
            if ((a.Layers[l].Any ?? noSteps).Concat(s.Steps ?? noSteps).Any(x => (x.After >= 0f || x.Relative) && Can(x.If))) return true;
            return s.TimeBy < 0 && Moves(s.Motion, l, 0);
        }

        readonly Dictionary<(int, int), bool> moves = new Dictionary<(int, int), bool>();
        readonly HashSet<(int, int, bool)> read = new HashSet<(int, int, bool)>();

        bool Moves(int motion, int l, int depth)
        {
            if (motion < 0 || depth > 16) return false;
            if (moves.TryGetValue((motion, l), out bool known)) return known;
            var m = a.Motions[motion];
            if (m.Tree == 0) return moves[(motion, l)] = (m.Curves ?? noCurves).Any(c => c.Keys.Count > 2 && Needed(c.Out, l));
            var live = Alive(motion);
            bool any = false;
            for (int i = 0; i < live.Length && !any; i++) any = live[i] && Moves(m.Children[i].Motion, l, depth + 1);
            return moves[(motion, l)] = any;
        }

        /// <summary>The values that steer the parts of a motion that matter.</summary>
        void Reads(int motion, int l, bool timed, Action<int> need, int depth)
        {
            if (motion < 0 || depth > 16) return;
            var m = a.Motions[motion];
            if (m.Tree == 0 || !read.Add((motion, l, timed))) return;
            if (!Does(motion).Keys.Any(o => Needed(o, l)) && (!timed || Lasts(motion, 1f, 0, out _, out _))) return;
            need(m.X);
            if (m.Tree != 1) need(m.Y);
            var live = Alive(motion);
            for (int i = 0; i < live.Length; i++)
            {
                if (!live[i]) continue;
                need(m.Children[i].By);
                Reads(m.Children[i].Motion, l, timed, need, depth + 1);
            }
        }

        /// <summary>A motion's part in how long the tree around it is, if that's always the same: the amount it counts for, and the time.</summary>
        bool Lasts(int motion, float speed, int depth, out float amount, out float time)
        {
            amount = time = 0f;
            if (motion < 0 || depth > 16) return true;
            var m = a.Motions[motion];
            if (m.Tree == 0) { amount = 1f; time = m.Length / Math.Max(1e-4f, Math.Abs(speed)); return true; }
            if (!lasts.TryGetValue(motion, out var known)) lasts[motion] = known = (LastsTree(motion, depth, out float a1, out float t1), a1, t1);
            amount = known.amount;
            time = known.time;
            return known.same;
        }

        readonly Dictionary<int, (bool same, float amount, float time)> lasts = new Dictionary<int, (bool, float, float)>();

        bool LastsTree(int motion, int depth, out float amount, out float time)
        {
            amount = time = 0f;
            var m = a.Motions[motion];
            if (m.Children == null) return true;
            var live = Alive(motion);
            float[] w = null;
            if (m.Tree == 5)
            {
                if (m.Children.Any(c => c.By >= 0 && !possible[c.By].Single)) return false;
                w = m.Children.Select(c => c.By < 0 ? 0f : Math.Max(0f, possible[c.By].Low)).ToArray();
                float all = w.Sum();
                if (m.Shared && all > 1f) for (int i = 0; i < w.Length; i++) w[i] /= all;
            }
            else if (live.Length > 0 && !IsStretch(m) && Combinations(m) == 1) w = Points(m)[0];
            bool first = true;
            for (int i = 0; i < live.Length; i++)
            {
                if (!live[i]) continue;
                if (!Lasts(m.Children[i].Motion, m.Children[i].Speed, depth + 1, out float amount1, out float time1)) return false;
                if (w != null) { amount += w[i] * amount1; time += w[i] * time1; continue; }
                if (HasTwins(m) || !first && (amount != amount1 || time != time1)) return false;
                amount = amount1;
                time = time1;
                first = false;
            }
            return true;
        }

        // ---- the rest ----

        readonly Dictionary<string, int> made = new Dictionary<string, int>();
        readonly Dictionary<(int, int, int), int> newMotion = new Dictionary<(int, int, int), int>();
        int[] newOutput, newValue;

        void Rebuild()
        {
            newOutput = Enumerable.Repeat(-1, a.Outputs.Count).ToArray();
            newValue = Enumerable.Repeat(-1, a.Values.Count).ToArray();
            moves.Clear();
            result = new VrcAnimator();
            for (int l = 0; l < a.Layers.Count; l++)
            {
                var layer = a.Layers[l];
                if (neededLayer[l]) result.Layers.Add(Layer(layer, l));
                // (Unity asks whether any layer holds on to what it animated last.)
                else if (reached[l].Count > 0 && reached[l].All(i => layer.States[i].Keeps && layer.States[i].Motion >= 0)) result.Keeps = true;
            }
            foreach (var o in outputs)
            {
                var x = a.Outputs[o];
                result.Outputs.Add(new VrcAnimatorOutput { Kind = x.Kind, Name = x.Name, Default = x.Default, Choices = x.Choices, Part = x.Kind == 0 ? Value(x.Part) : x.Part });
            }
            foreach (var v in values) result.Values.Add(new VrcAnimatorValue { Name = a.Values[v].Name, Kind = a.Values[v].Kind, Default = possible[v].Single ? possible[v].Low : settled[v] });
        }

        int Value(int value)
        {
            if (value < 0) return -1;
            if (newValue[value] < 0) { newValue[value] = values.Count; values.Add(value); }
            return newValue[value];
        }

        int Output(int o)
        {
            if (newOutput[o] >= 0) return newOutput[o];
            // (The four numbers of a turn stay next to each other.)
            int first = a.Outputs[o].Kind == 5 ? o - a.Outputs[o].Part : o, count = a.Outputs[o].Kind == 5 ? 4 : 1;
            for (int k = 0; k < count; k++) { newOutput[first + k] = outputs.Count; outputs.Add(first + k); }
            return newOutput[o];
        }

        VrcAnimatorLayer Layer(VrcAnimatorLayer old, int l)
        {
            var states = reached[l].OrderBy(i => i).ToList();
            var inside = machines[l].OrderBy(i => i).ToList();
            var state = new Dictionary<int, int>();
            var machine = new Dictionary<int, int>();
            foreach (var i in states) state[i] = state.Count;
            foreach (var i in inside) machine[i] = machine.Count;

            // The machine around another one. It's left out if nothing ever leaves the inner one: then it's the next one
            // further out. (The layer's own is always there.)
            int Around(int m)
            {
                for (m = old.Machines[m].Parent; m > 0 && !machine.ContainsKey(m);) m = old.Machines[m].Parent;
                return m >= 0 && machine.TryGetValue(m, out int kept) ? kept : -1;
            }

            List<VrcAnimatorStep> Steps(List<VrcAnimatorStep> steps, bool transitions)
            {
                var list = new List<VrcAnimatorStep>();
                foreach (var s in steps ?? noSteps)
                {
                    if (!Can(s.If)) continue;
                    if (s.To >= 0 && !state.ContainsKey(s.To) || s.To <= -2 && !machine.ContainsKey(-2 - s.To)) continue;
                    var n = new VrcAnimatorStep { To = s.To >= 0 ? state[s.To] : s.To <= -2 ? -2 - machine[-2 - s.To] : -1, After = s.After, Time = s.Time, Relative = s.Relative, From = s.From, Self = s.Self };
                    for (int i = 0; s.If != null && i + 2 < s.If.Count; i += 3)
                    {
                        // (Triggers are used up by asking for them.)
                        if (a.Values[(int)s.If[i]].Kind != 3 && possible[(int)s.If[i]].Must((int)s.If[i + 1], s.If[i + 2])) continue;
                        (n.If ?? (n.If = new List<float>())).AddRange(new[] { Value((int)s.If[i]), s.If[i + 1], s.If[i + 2] });
                    }
                    list.Add(n);
                    // (What comes after a step that's always taken never gets its turn.)
                    if (n.If == null && (!transitions || n.After < 0f && n.Self)) break;
                }
                return list.Count > 0 ? list : null;
            }

            var to = new VrcAnimatorLayer { Name = old.Name, Weight = old.Weight, First = old.First, Any = Steps(old.Any, true) };
            foreach (var i in inside)
            {
                var m = old.Machines[i];
                to.Machines.Add(new VrcAnimatorMachine
                {
                    Start = state.TryGetValue(m.Start, out int start) ? start : 0,
                    Parent = Around(i),
                    Enter = Steps(m.Enter, false),
                    Leave = Steps(m.Leave, false),
                });
            }
            foreach (var i in states)
            {
                var s = old.States[i];
                var sets = (s.Sets ?? noDrives).Where(d => d.Value >= 0 && neededValue[d.Value]).Select(d => new VrcAnimatorDrive
                {
                    Kind = d.Kind, Value = Value(d.Value), Amount = d.Amount, Most = d.Most, Chance = d.Chance, From = d.Kind == 3 ? Value(d.From) : -1, Range = d.Range, Local = d.Local,
                }).ToList();
                to.States.Add(new VrcAnimatorState
                {
                    Name = s.Name, Motion = Motion(s.Motion, l, IsTimed(l, i), s.Keeps, 0), Speed = s.Speed, SpeedBy = Value(s.SpeedBy), TimeBy = Value(s.TimeBy),
                    Keeps = s.Keeps, Machine = machine[s.Machine], Steps = Steps(s.Steps, true), Sets = sets.Count > 0 ? sets : null,
                });
            }
            return to;
        }

        int Empty(float length) => Make(new VrcAnimatorMotion { Length = length, Curves = new List<VrcAnimatorCurve>() });

        /// <summary>A motion with only what's needed. One that shows nothing of it stays for its length alone, if that matters.</summary>
        int Motion(int motion, int l, bool timed, bool keeps, int depth)
        {
            if (motion < 0 || depth > 16) return -1;
            var key = (motion, l, (timed ? 1 : 0) + (keeps ? 2 : 0));
            if (newMotion.TryGetValue(key, out int known)) return known;
            limit?.Check();
            var old = a.Motions[motion];
            var m = new VrcAnimatorMotion { Length = old.Length, Loop = old.Loop, Tree = old.Tree };
            if (old.Tree == 0)
            {
                m.Curves = new List<VrcAnimatorCurve>();
                foreach (var c in old.Curves ?? noCurves)
                    if (Needed(a.Outputs[c.Out].Kind == 5 ? c.Out - a.Outputs[c.Out].Part : c.Out, l))
                        m.Curves.Add(new VrcAnimatorCurve { Out = Output(c.Out), Keys = c.Keys });
                // (If nothing in it moves, how long it is only matters to steps that wait for its end, and to trees around it.)
                if (m.Curves.All(c => c.Keys.Count <= 2)) { m.Loop = false; if (!timed) m.Length = 1f; }
                return newMotion[key] = Make(m);
            }

            var live = Alive(motion);
            bool Shows(int child) => Does(child).Keys.Any(o => Needed(o, l));
            bool Always(VrcAnimatorChild c) => c.By >= 0 && possible[c.By].Is(1f);
            if (!Shows(motion) && !keeps)
            {
                if (!timed && (old.Tree != 5 || live.Where((x, i) => x && possible[old.Children[i].By].Low > 0f).Any())) return newMotion[key] = Empty(1f);
                if (timed && Lasts(motion, 1f, 0, out float amount, out float time) && Math.Abs(amount - 1f) < 1e-5f) return newMotion[key] = Empty(time);
            }

            m.Length = 0f;
            m.Loop = false;
            m.Shared = old.Shared;
            m.Children = new List<VrcAnimatorChild>();
            int solid = -1;          // an empty child that's always there stands for all the others without anything to show
            float idle = 0f;         // and is as long as they are together
            for (int i = 0; i < live.Length; i++)
            {
                var c = old.Children[i];
                if (!live[i])
                {
                    // (In two dimensions, a child nobody ever sees still takes part in sharing out the amounts.)
                    if (old.Tree >= 2 && old.Tree <= 4) m.Children.Add(new VrcAnimatorChild { Motion = -1, X = c.X, Y = c.Y });
                    continue;
                }
                if (old.Tree == 5 && !keeps && !old.Shared && !Shows(c.Motion))
                {
                    // (Nothing at all, not even time.)
                    if (Lasts(c.Motion, c.Speed, 0, out float nothing, out float never) && nothing == 0f && never == 0f) continue;
                    if (!timed && !Always(c) && (solid >= 0 || possible[c.By].Low <= 0f)) continue;
                    if (Always(c) && Lasts(c.Motion, c.Speed, 0, out float amount, out float time) && (amount >= 1f - 1e-5f || !timed && amount > 0f))
                    {
                        idle += time;
                        if (solid >= 0) continue;
                        solid = m.Children.Count;
                        m.Children.Add(new VrcAnimatorChild { By = Value(c.By) });
                        continue;
                    }
                }
                int child = Motion(c.Motion, l, timed, keeps, depth + 1);
                if (old.Tree == 5 && !old.Shared && child >= 0 && c.Speed == 1f && Always(c) && result.Motions[child].Tree == 5 && !result.Motions[child].Shared)
                {
                    // A direct tree in a direct tree, always in full: its children can as well be here.
                    m.Children.AddRange(result.Motions[child].Children);
                    continue;
                }
                m.Children.Add(new VrcAnimatorChild { Motion = child, X = c.X, Y = c.Y, By = old.Tree == 5 ? Value(c.By) : -1, Speed = c.Speed });
            }
            if (solid >= 0)
            {
                var c = m.Children[solid];
                if (!timed && m.Children.Count > 1 && m.Children.Where((x, i) => i != solid && possible[values[x.By]].Low > 0f).Any()) m.Children.RemoveAt(solid);
                else c.Motion = Empty(timed ? idle : 1f);
            }
            // Whatever steers a tree of one and the same thing doesn't matter.
            if (old.Tree != 5 && m.Children.Count > 0 && m.Children.All(c => c.Motion == m.Children[0].Motion && c.Speed == 1f)) return newMotion[key] = m.Children[0].Motion;
            // One child that's always there in full is all there is to the tree.
            if (m.Children.Count == 1 && m.Children[0].Speed == 1f && m.Children[0].Motion >= 0 && (old.Tree != 5 || possible[values[m.Children[0].By]].Is(1f)))
                return newMotion[key] = m.Children[0].Motion;
            if (old.Tree != 5) { m.X = Value(old.X); m.Y = old.Tree == 1 ? -1 : Value(old.Y); }
            return newMotion[key] = Make(m);
        }

        /// <summary>The same motion is only written once.</summary>
        int Make(VrcAnimatorMotion m)
        {
            var sb = new StringBuilder().Append(m.Length.ToString("R")).Append('|').Append(m.Loop).Append('|').Append(m.Tree).Append('|').Append(m.X).Append('|').Append(m.Y).Append('|').Append(m.Shared);
            foreach (var c in m.Curves ?? noCurves) { sb.Append('|').Append(c.Out); foreach (var k in c.Keys) sb.Append(',').Append(k.ToString("R")); }
            foreach (var c in m.Children ?? new List<VrcAnimatorChild>()) sb.Append('|').Append(c.Motion).Append(',').Append(c.X.ToString("R")).Append(',').Append(c.Y.ToString("R")).Append(',').Append(c.By).Append(',').Append(c.Speed.ToString("R"));
            var key = sb.ToString();
            if (made.TryGetValue(key, out int known)) return known;
            result.Motions.Add(m);
            return made[key] = result.Motions.Count - 1;
        }
    }
}
