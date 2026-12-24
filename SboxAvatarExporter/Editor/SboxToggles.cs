using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SboxExport
{
    /// <summary>
    /// Carries an avatar's VRChat menu over to s&box, with everything it changes: parts, blend shapes, materials, moved
    /// bones and PhysBones. It doesn't matter how a toggle was made (VRCFury, Modular Avatar or by hand): it reads the
    /// avatar's FX animator once the build tools have put it together, cuts it down to what can happen in s&box and
    /// writes that into the .vrcav, where the foundation plays it. Animations that run by themselves, like a blink of
    /// the avatar's own, come along the same way.
    /// </summary>
    public sealed class SboxToggles
    {
        /// <summary>What VRChat tells an avatar's animator, as it is in s&box. Everything it isn't told is 0.</summary>
        static readonly Dictionary<string, float> Game = new Dictionary<string, float>
        {
            ["Grounded"] = 1f, ["Upright"] = 1f, ["TrackingType"] = 3f, ["AvatarVersion"] = 3f, ["IsAnimatorEnabled"] = 1f, ["IsLocal"] = 1f,
            ["ScaleFactor"] = 1f, ["ScaleFactorInverse"] = 1f, ["EyeHeightAsPercent"] = 1f,
        };

        /// <summary>Parameters that say face tracking is running. There's none in s&box, so they stay off, whatever the avatar starts with.</summary>
        static readonly string[] FaceTracking = { "EyeTrackingActive", "LipTrackingActive", "ExpressionTrackingActive", "FacialExpressionsDisabled" };

        /// <summary>The menu as the avatar has it.</summary>
        public readonly SboxMenu menu;
        /// <summary>What's left of the animator. Null when nothing in it can change in s&box.</summary>
        public VrcAnimator animator;
        public readonly List<string> log = new List<string>();

        readonly SboxAvatarInfo info;
        readonly SboxExportSettings settings;
        readonly Transform root;
        readonly SboxAnimatorReader reader;
        readonly SboxAnimatorTrim trim;
        readonly Dictionary<(Object, string), int> found = new Dictionary<(Object, string), int>();   // an object's property -> the reader's output
        readonly Dictionary<Transform, int> cuts = new Dictionary<Transform, int>();                  // a bone that hides its triangles -> the output
        readonly HashSet<string> useful = new HashSet<string>();   // parameters that change something
        readonly HashSet<int> usefulPages = new HashSet<int>();
        readonly int[] number;   // the reader's outputs -> the animator's; -1 for those that never change
        readonly float[] always; // and what those always are (NaN if nothing sets them)
        float[] usual;           // what each of the animator's outputs shows most of the time, with everything as it starts
        readonly string without; // why the menu and the animations were left behind, if they were

        /// <summary>Seconds. An avatar with everything on it takes a few.</summary>
        const float Longest = 120f;

        /// <summary>More to play at once than this is too much. (The largest avatars known have a few thousand.)</summary>
        const double Largest = 100000;

        static bool IsOn(float value) => Mathf.Abs(value) > 0.001f;

        /// <param name="info">The avatar's copy, as the build tools left it.</param>
        public SboxToggles(SboxAvatarInfo info, SboxExportSettings settings)
        {
            this.info = info;
            this.settings = settings;
            root = info.root.transform;
            menu = SboxMenu.Read(info.descriptor);
            var source = info.fx.FirstOrDefault(f => f.origin.StartsWith("Avatar Descriptor"));
            var controller = source?.controller as AnimatorController;
            if (source != null && controller == null)
                log.Add("The avatar's FX animator overrides another one, which the exporter can't read, so its menu and animations weren't carried over.");
            var limit = new SboxTimeLimit(Longest);
            try
            {
                if (controller != null)
                {
                    reader = SboxAnimatorReader.Read(controller, info.root, limit);
                    for (int i = 0; i < reader.targets.Count; i++)
                        if (reader.targets[i].thing != null) found[(reader.targets[i].thing, reader.targets[i].property)] = i;
                    LeaveOutPacking();
                    FindCuts();
                }
            }
            catch (SboxTimeLimit.Over)
            {
                reader = null;
                without = TookTooLong();
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (float.IsNaN(t.localScale.x) || float.IsNaN(t.localScale.y) || float.IsNaN(t.localScale.z))
                {
                    t.localScale = Vector3.one;
                    if (!cuts.ContainsKey(t)) cuts[t] = -1;
                }
            if (reader == null) return;

            var hides = cuts.Where(kv => kv.Value >= 0).ToList();
            try
            {
                trim = new SboxAnimatorTrim(reader.data, Wanted(SboxRigBuilder.Bones(info, settings, this)), Possible(), limit);
            }
            catch (SboxTimeLimit.Over)
            {
                foreach (var kv in hides) cuts[kv.Key] = IsOn(reader.data.Outputs[kv.Value].Default) ? -2 : -1;
                reader = null;
                without = TookTooLong();
                return;
            }
            animator = trim.result;
            always = trim.always.ToArray();
            number = Enumerable.Repeat(-1, always.Length).ToArray();
            Merge();
            // (The foundation looks the same way before it plays one, and leaves the menu out if something is wrong.)
            var fault = VrcAnimatorCheck.Fault(animator) ?? (SboxAnimatorTrim.Size(animator) > Largest ? "it's too large" : null);
            if (fault == null) FindUsual();
            else
            {
                log.Add(SboxAvatarExporter.Warn + "The menu couldn't be carried over: the avatar's animator came out wrong (" + fault + "). Everything else is exported as usual.");
                without = "left out, as the avatar's animator came out wrong (" + fault + ")";
                usual = animator.Outputs.Select(o => o.Default).ToArray();
            }
            if (animator.Outputs.All(o => o.Kind == 0)) animator = null;
            else if (fault != null) Freeze();
            else if (!settings.exportMenu) Freeze();
            foreach (var kv in hides) cuts[kv.Key] = number[kv.Value] >= 0 ? number[kv.Value] : IsOn(always[kv.Value]) || float.IsNaN(always[kv.Value]) ? -2 : -1;
            if (animator == null) return;
            foreach (var v in animator.Values) useful.Add(v.Name);
            for (bool more = true; more;)
            {
                more = false;
                for (int i = 0; i < menu.pages.Count; i++)
                    if (!usefulPages.Contains(i) && menu.pages[i].items.Any(Matters)) more = usefulPages.Add(i);
            }
        }

        string TookTooLong()
        {
            log.Add(SboxAvatarExporter.Warn + "Reading the avatar's menu and animations took too long, so they weren't carried over. Everything else is exported as usual.");
            return "left out, as reading it took too long";
        }

        /// <summary>Without the menu: everything stays as the avatar starts.</summary>
        void Freeze()
        {
            for (int o = 0; o < number.Length; o++)
            {
                if (number[o] < 0) continue;
                int kind = reader.data.Outputs[o].Kind;
                always[o] = kind >= 4 && kind <= 6 ? float.NaN : usual[number[o]];
                number[o] = -1;
            }
            animator = null;
        }

        // ---- what to read ----

        /// <summary>
        /// VRCFury squeezes parameters past VRChat's limit through a few shared ones, some at a time, with a layer that
        /// packs and unpacks them (in the FX animator or in another one). s&box has no such limit, so what it carries
        /// simply counts as shared, and the layer goes.
        /// </summary>
        void LeaveOutPacking()
        {
            var data = reader.data;
            foreach (var layer in data.Layers.ToList())
            {
                var copies = layer.States.Where(s => s.Sets != null).SelectMany(s => s.Sets).Where(d => d.Kind == 3 && d.From >= 0)
                    .Select(d => (data.Values[d.From].Name, data.Values[d.Value].Name)).ToList();
                if (Unpack(copies)) data.Layers.Remove(layer);
            }
            foreach (var controller in info.others.OfType<AnimatorController>().Distinct())
                foreach (var layer in controller.layers)
                    if (layer.stateMachine != null) Unpack(SboxAnimatorReader.Copies(layer.stateMachine));
        }

        /// <summary>Marks what a layer packs as shared, if it is one that does: it copies the same parameters into shared ones and back.</summary>
        bool Unpack(List<(string from, string to)> copies)
        {
            if (copies.Count == 0) return false;
            var known = menu.parameters.ToDictionary(p => p.name);
            bool shared = copies.Any(c => known.TryGetValue(c.from, out var p) && p.synced || known.TryGetValue(c.to, out p) && p.synced);
            var carried = copies.Select(c => c.from).Intersect(copies.Select(c => c.to)).Where(n => known.TryGetValue(n, out var p) && !p.synced).ToList();
            if (!shared || carried.Count == 0) return false;
            foreach (var n in carried) known[n].synced = true;
            return true;
        }

        /// <summary>
        /// Modular Avatar hides triangles by giving a bone of theirs an impossible size (not a number). That becomes a
        /// plain switch here, and the triangles a piece of their own.
        /// </summary>
        void FindCuts()
        {
            var data = reader.data;
            var cut = new HashSet<int>();
            foreach (var m in data.Motions)
                foreach (var c in m.Curves ?? new List<VrcAnimatorCurve>())
                    if (data.Outputs[c.Out].Kind == 6 && c.Keys.Any(float.IsNaN)) cut.Add(c.Out);
            for (int o = 0; o < data.Outputs.Count; o++)
                if (reader.targets[o].thing is Transform t && data.Outputs[o].Kind == 6 && (cut.Contains(o) || float.IsNaN(data.Outputs[o].Default)))
                {
                    cut.Add(o);
                    data.Outputs[o].Kind = 1;
                    data.Outputs[o].Default = float.IsNaN(data.Outputs[o].Default) ? 0f : 1f;
                    // (Its other two numbers say the same.)
                    if (data.Outputs[o].Part == 0) cuts[t] = o;
                }
            foreach (var m in data.Motions)
                foreach (var c in m.Curves ?? new List<VrcAnimatorCurve>())
                {
                    if (!cut.Contains(c.Out)) continue;
                    var keys = new List<float>();
                    if (c.Keys.Count <= 2) keys.Add(float.IsNaN(c.Keys[c.Keys.Count - 1]) ? 0f : 1f);
                    else
                        for (int i = 0; i < c.Keys.Count; i += 2)
                        {
                            float on = float.IsNaN(c.Keys[i + 1]) ? 0f : 1f;
                            if (i > 0 && keys[keys.Count - 1] != on) { keys.Add(c.Keys[i]); keys.Add(keys[keys.Count - 2]); }
                            keys.Add(c.Keys[i]);
                            keys.Add(on);
                        }
                    c.Keys = keys;
                }
        }

        /// <summary>Which outputs s&box can show.</summary>
        bool[] Wanted(HashSet<Transform> bones)
        {
            var data = reader.data;
            var meshes = new HashSet<Renderer>(settings.renderers.Where(e => e.include && e.renderer != null).Select(e => e.renderer));
            var body = new HashSet<Transform>(info.humanoid.Values.Where(t => t != null));
            // Everything above a mesh, or above a PhysBone, switches it.
            var above = new HashSet<Transform>();
            void Climb(Transform t) { for (var p = t; p != null && p != root && above.Add(p); p = p.parent) { } }
            foreach (var r in meshes) Climb(r.transform);
            if (settings.exportPhysBones)
                foreach (var c in root.GetComponentsInChildren<Component>(true)) if (c != null && c.GetType().Name == "VRCPhysBone") Climb(c.transform);
            var still = settings.exportPhysBones ? SboxPhysBones.Still(root, new HashSet<Object>(reader.targets.Where(t => t.property == "m_IsActive" || t.property == "m_Enabled").Select(t => t.thing))) : new HashSet<Transform>();
            var wanted = new bool[data.Outputs.Count];
            for (int o = 0; o < wanted.Length; o++)
            {
                var t = reader.targets[o];
                var property = t.property;
                int kind = data.Outputs[o].Kind;
                switch (t.thing)
                {
                    case GameObject g: wanted[o] = property == "m_IsActive" && above.Contains(g.transform); break;
                    case Renderer r when meshes.Contains(r):
                        if (kind == 2) wanted[o] = r is SkinnedMeshRenderer s && s.sharedMesh != null && s.sharedMesh.GetBlendShapeIndex(Shape(property)) >= 0;
                        else wanted[o] = property == "m_Enabled" || kind == 3 && Slot(property) >= 0 && Slot(property) < r.sharedMaterials.Length;
                        break;
                    // (The player's animation moves the body's own bones, and PhysBones theirs.)
                    case Transform b: wanted[o] = cuts.TryGetValue(b, out int cut) ? cut == o : bones.Contains(b) && (kind == 6 || !body.Contains(b) && !still.Contains(b)); break;
                    case Component c: wanted[o] = property == "m_Enabled" && settings.exportPhysBones && c.GetType().Name == "VRCPhysBone"; break;
                }
                // Whether a PhysBone is on is a switch like any other.
                if (wanted[o] && kind == 7) data.Outputs[o].Kind = 1;
            }
            return wanted;
        }

        static string Shape(string property) => property.Substring("blendShape.".Length);

        /// <summary>The material slot a property stands for, or -1.</summary>
        static int Slot(string property)
        {
            const string Start = "m_Materials.Array.data[";
            return property.StartsWith(Start) && int.TryParse(property.Substring(Start.Length).TrimEnd(']'), out int slot) ? slot : -1;
        }

        /// <summary>What each parameter can be, from what the menu can set it to. The rest stay as they start.</summary>
        SboxPossible[] Possible()
        {
            var data = reader.data;
            var possible = data.Values.Select(_ => new SboxPossible()).ToArray();
            var by = new Dictionary<string, int>();
            for (int i = 0; i < data.Values.Count; i++) by[data.Values[i].Name] = i;

            void Start(string name, float value)
            {
                if (by.TryGetValue(name, out int i)) data.Values[i].Default = data.Values[i].Kind == 0 || data.Values[i].Kind == 3 ? (value != 0f ? 1f : 0f) : value;
            }
            foreach (var p in menu.parameters) Start(p.name, p.standard);
            foreach (var kv in Game) Start(kv.Key, kv.Value);
            foreach (var s in settings.menuStart) Start(s.parameter, s.value);

            var off = new HashSet<int>(by.Where(kv => IsFaceTracking(kv.Key)).Select(kv => kv.Value));
            foreach (var i in off) data.Values[i].Default = 0f;
            foreach (var state in data.Layers.SelectMany(l => l.States)) state.Sets?.RemoveAll(d => off.Contains(d.Value));

            if (by.TryGetValue("IsLocal", out int local)) { possible[local].Add(0f); possible[local].Add(1f); }
            EachItem((item, path) =>
            {
                if (by.TryGetValue(item.parameter, out int i) && !off.Contains(i))
                {
                    possible[i].Add(0f);
                    possible[i].Add(data.Values[i].Kind == 0 || data.Values[i].Kind == 3 ? (item.value != 0f ? 1f : 0f) : item.value);
                }
                foreach (var axis in item.axes)
                    if (by.TryGetValue(axis, out int k) && !off.Contains(k)) possible[k].AddStretch(item.kind == SboxMenu.Kind.TwoAxis ? -1f : 0f, 1f);
            });
            if (settings.exportExpressions)
                foreach (var hand in new[] { "GestureLeft", "GestureRight" })
                {
                    if (by.TryGetValue(hand, out int g)) for (int k = 0; k < 8; k++) possible[g].Add(k);
                    if (by.TryGetValue(hand + "Weight", out int w)) possible[w].AddStretch(0f, 1f);
                }
            return possible;
        }

        static bool IsFaceTracking(string name) => FaceTracking.Any(n => name.EndsWith(n, StringComparison.OrdinalIgnoreCase));

        // ---- the menu ----

        /// <summary>Every entry that isn't left out, with its path ("Outfits/Dress").</summary>
        void EachItem(Action<SboxMenu.Item, string> what)
        {
            var seen = new HashSet<int>();
            void Page(int number, string path)
            {
                if (number < 0 || number >= menu.pages.Count || !seen.Add(number)) return;
                foreach (var item in menu.pages[number].items)
                {
                    var mine = path + Clean(item.name);
                    if (settings.menuLeftOut.Contains(mine)) continue;
                    what(item, mine);
                    if (item.kind == SboxMenu.Kind.Page) Page(item.page, mine + "/");
                }
            }
            Page(0, "");
        }

        /// <summary>Whether an entry (or something on the page it opens) changes anything in s&box.</summary>
        public bool Matters(SboxMenu.Item item) => Sets(item).Any(useful.Contains) || item.kind == SboxMenu.Kind.Page && usefulPages.Contains(item.page);

        static IEnumerable<string> Sets(SboxMenu.Item item) => item.axes.Append(item.parameter).Where(n => n != "");

        static readonly Regex Tags = new Regex("<[^<>]*>");

        /// <summary>A menu entry's name without the formatting VRChat understands ("&lt;b&gt;Dress").</summary>
        public static string Clean(string name) => Regex.Replace(Tags.Replace(name ?? "", ""), "\\s+", " ").Trim();

        // ---- the animator ----

        /// <summary>Outputs that always do the same become one: a body shape is often animated on twenty meshes at once.</summary>
        void Merge()
        {
            int count = animator.Outputs.Count;
            var does = Enumerable.Range(0, count).Select(_ => new StringBuilder()).ToArray();
            for (int m = 0; m < animator.Motions.Count; m++)
                foreach (var c in animator.Motions[m].Curves ?? new List<VrcAnimatorCurve>())
                    does[c.Out].Append(m).Append(':').Append(string.Join(",", c.Keys.Select(k => k.ToString("R", CultureInfo.InvariantCulture)))).Append(';');
            var first = new Dictionary<string, int>();
            var to = new int[count];
            var kept = new List<int>();
            for (int o = 0; o < count; o++)
            {
                var x = animator.Outputs[o];
                if (x.Kind == 1 || x.Kind == 2)
                {
                    var key = x.Kind + "|" + x.Default.ToString("R", CultureInfo.InvariantCulture) + "|" + does[o];
                    if (first.TryGetValue(key, out int same)) { to[o] = same; continue; }
                    first[key] = kept.Count;
                }
                to[o] = kept.Count;
                kept.Add(o);
            }
            foreach (var m in animator.Motions)
            {
                if (m.Curves == null) continue;
                var curves = new List<VrcAnimatorCurve>();
                foreach (var c in m.Curves)
                    if (kept[to[c.Out]] == c.Out) curves.Add(new VrcAnimatorCurve { Out = to[c.Out], Keys = c.Keys });
                m.Curves = curves;
            }
            animator.Outputs = kept.Select(o => animator.Outputs[o]).ToList();
            for (int i = 0; i < trim.outputs.Count; i++) number[trim.outputs[i]] = to[i];
            // (Names are only there for people who look into the file.)
            for (int i = 0; i < kept.Count; i++)
            {
                var t = reader.targets[trim.outputs[kept[i]]];
                if (t.thing != null) animator.Outputs[i].Name = animator.Outputs[i].Kind == 2 ? Shape(t.property) : SboxNames.Unmangle(t.thing.name);
            }
        }

        VrcAnimatorPlayer Player()
        {
            var p = new VrcAnimatorPlayer(animator);
            p.Settle();
            return p;
        }

        /// <summary>
        /// What the avatar looks like with nothing touched. Blinking eyes and flicking ears are taken as they are most of
        /// the time.
        /// </summary>
        void FindUsual()
        {
            var player = Player();
            var times = player.Shown.Select(_ => new Dictionary<float, int>()).ToArray();
            for (int i = 0; i < 400; i++)
            {
                player.Step(0.05f);
                for (int o = 0; o < times.Length; o++)
                {
                    float at = Mathf.Round(player.Shown[o] * 100f) / 100f;
                    times[o].TryGetValue(at, out int n);
                    times[o][at] = n + 1;
                }
            }
            usual = times.Select((t, o) => t.OrderByDescending(kv => kv.Value).ThenBy(kv => Mathf.Abs(kv.Key - animator.Outputs[o].Default)).First().Key).ToArray();
        }

        /// <summary>Whether an animation turns or moves a bone (rather than only changing its size).</summary>
        public bool Turns(Transform bone) => new[] { "m_LocalRotation.x", "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z" }.Any(p => Live(bone, p) >= 0);

        /// <summary>The animator's output for an object's property, or -1 when nothing in s&box changes it.</summary>
        int Live(Object thing, string property) => animator != null && thing != null && found.TryGetValue((thing, property), out int o) ? number[o] : -1;

        /// <summary>
        /// The avatar's own bones as they are, or a bone a build tool added to hide the triangles on it (or what holds such
        /// a bone): those don't come along.
        /// </summary>
        public bool IsHelper(Transform bone) => cuts.ContainsKey(bone) || bone.name.StartsWith("NaNimation buffer");

        /// <summary>Puts the avatar's copy in the state it starts in: what the animator always shows, and what it shows with nothing touched.</summary>
        public void ApplyStart()
        {
            if (reader == null) return;
            for (int o = 0; o < reader.targets.Count; o++)
            {
                var t = reader.targets[o];
                if (t.thing == null || cuts.ContainsKey(t.thing as Transform ?? root)) continue;
                int live = number[o];
                float v = live >= 0 ? usual[live] : always[o];
                if (float.IsNaN(v)) continue;
                int kind = reader.data.Outputs[o].Kind;
                switch (t.thing)
                {
                    case GameObject g when t.property == "m_IsActive" && g != info.root: g.SetActive(IsOn(v)); break;
                    case SkinnedMeshRenderer s when kind == 2 && s.sharedMesh != null:
                        int shape = s.sharedMesh.GetBlendShapeIndex(Shape(t.property));
                        if (shape >= 0) s.SetBlendShapeWeight(shape, v);
                        break;
                    case Renderer r when t.property == "m_Enabled": r.enabled = IsOn(v); break;
                    case Renderer r when kind == 3 && Slot(t.property) >= 0:
                        var all = r.sharedMaterials;
                        if (Slot(t.property) < all.Length && t.choices[(int)v] is Material m) { all[Slot(t.property)] = m; r.sharedMaterials = all; }
                        break;
                    case Transform b when live < 0 && kind >= 4 && kind <= 6 && b != root:
                        // (Bones that move start as they are in the scene: how far they move is counted from there.)
                        int part = reader.data.Outputs[o].Part;
                        if (kind == 4) { var p = b.localPosition; p[part] = v; b.localPosition = p; }
                        else if (kind == 6) { var p = b.localScale; p[part] = v; b.localScale = p; }
                        else if (part == 0 && !float.IsNaN(always[o + 3])) b.localRotation = new Quaternion(v, always[o + 1], always[o + 2], always[o + 3]).normalized;
                        break;
                    case Behaviour b when t.property == "m_Enabled" && b.GetType().Name == "VRCPhysBone": b.enabled = IsOn(v); break;
                }
            }
        }

        // ---- what drives what ----

        /// <summary>
        /// The outputs that all have to be on for an object to be there. never is true when something that nothing
        /// switches hides it for good.
        /// </summary>
        public List<int> Switches(Transform t, out bool never)
        {
            var list = new List<int>();
            never = false;
            for (var p = t; p != null && p != root; p = p.parent)
            {
                int o = Live(p.gameObject, "m_IsActive");
                if (o < 0) never |= !p.gameObject.activeSelf;
                else if (!list.Contains(o)) list.Add(o);
            }
            return list;
        }

        public List<int> Switches(Renderer r, out bool never)
        {
            var list = Switches(r.transform, out never);
            int o = Live(r, "m_Enabled");
            if (o < 0) never |= !r.enabled;
            else if (!list.Contains(o)) list.Add(o);
            list.Sort();
            return list;
        }

        public List<int> Switches(Behaviour b, out bool never)
        {
            var list = Switches(b.transform, out never);
            int o = Live(b, "m_Enabled");
            if (o < 0) never |= !b.enabled;
            else if (!list.Contains(o)) list.Add(o);
            list.Sort();
            return list;
        }

        /// <summary>Whether all of these start switched on.</summary>
        public bool StartOn(IEnumerable<int> outputs) => outputs.All(o => IsOn(usual[o]));

        public int MorphOutput(SkinnedMeshRenderer r, string shape) => Live(r, "blendShape." + shape);

        /// <summary>The output that picks the material of a slot, or -1.</summary>
        public int SwapOutput(Renderer r, int slot) => Live(r, "m_Materials.Array.data[" + slot + "]");

        /// <summary>The materials such an output picks from.</summary>
        public List<Material> Choices(Renderer r, int slot) =>
            reader.targets[found[(r, "m_Materials.Array.data[" + slot + "]")]].choices.Select(c => c as Material).ToList();

        /// <summary>
        /// For a bone that only exists to hide triangles: the output that shows them, -1 when they're always hidden, -2 when
        /// they always show. Null for any other bone.
        /// </summary>
        public int? Cut(Transform bone) => bone != null && cuts.TryGetValue(bone, out int o) ? o : (int?)null;

        public string Name(int output) => animator.Outputs[output].Name;

        // ---- expressions and blinking ----

        static string Hand(int side) => side == 1 ? "GestureLeft" : "GestureRight";

        readonly Dictionary<int, float[]> held = new Dictionary<int, float[]>();

        /// <summary>
        /// What the avatar looks like while a hand (1 left, 2 right) makes a sign: the middle of what it looks like over a
        /// few seconds, so that a blink doesn't count. Sign 0 is no sign.
        /// </summary>
        float[] Holding(int side, int sign)
        {
            int key = sign == 0 ? 0 : side * 8 + sign;
            if (held.TryGetValue(key, out var known)) return known;
            var player = Player();
            if (sign > 0)
            {
                player.Set(animator.Values.FindIndex(v => v.Name == Hand(side)), sign);
                player.Set(animator.Values.FindIndex(v => v.Name == Hand(side) + "Weight"), 1f);
            }
            for (int i = 0; i < 40; i++) player.Step(0.05f);
            var seen = player.Shown.Select(_ => new List<float>()).ToArray();
            for (int i = 0; i < 61; i++)
            {
                player.Step(0.05f);
                for (int o = 0; o < seen.Length; o++) seen[o].Add(player.Shown[o]);
            }
            foreach (var list in seen) list.Sort();
            return held[key] = seen.Select(list => list[list.Count / 2]).ToArray();
        }

        /// <summary>
        /// The faces the avatar makes with hand signs, as its animator shows them. Many avatars work those out in several
        /// steps, or by hand signs and the menu together: looking for states that ask for a sign wouldn't find them.
        /// </summary>
        public List<SboxExpression> Signs(List<SkinnedMeshRenderer> meshes)
        {
            var found = new List<SboxExpression>();
            if (animator == null) return found;
            var rest = Holding(0, 0);
            for (int sign = 1; sign < 8; sign++)
                for (int side = 1; side < 3; side++)
                {
                    if (!animator.Values.Any(v => v.Name == Hand(side))) continue;
                    var shown = Holding(side, sign);
                    var e = new SboxExpression { gesture = sign, side = side };
                    foreach (var mesh in meshes)
                        for (int s = 0; mesh.sharedMesh != null && s < mesh.sharedMesh.blendShapeCount; s++)
                        {
                            var shape = mesh.sharedMesh.GetBlendShapeName(s);
                            int o = MorphOutput(mesh, shape);
                            if (o < 0 || shown[o] == rest[o]) continue;
                            float now = SboxFace.Shown(mesh.sharedMesh, s, shown[o]);
                            if (Mathf.Abs(now - SboxFace.Shown(mesh.sharedMesh, s, rest[o])) < 0.01f) continue;
                            if (!e.meshes.TryGetValue(shape, out var on)) e.meshes[shape] = on = new List<SkinnedMeshRenderer>();
                            on.Add(mesh);
                            e.shapes[shape] = now;
                        }
                    if (e.shapes.Count > 0) found.Add(e);
                }
            return found;
        }

        /// <summary>
        /// The hand sign an expression belongs to, if making that sign shows the same face: then the animator can show it,
        /// with all that goes with it (ears, a pause for the blinking...). -1 if not.
        /// </summary>
        public int Gesture(SboxExpression e, SkinnedMeshRenderer face, out int value, out int weight)
        {
            value = weight = -1;
            if (animator == null || face == null || e.gesture <= 0 || e.side == 0) return -1;
            value = animator.Values.FindIndex(v => v.Name == Hand(e.side));
            weight = animator.Values.FindIndex(v => v.Name == Hand(e.side) + "Weight");
            return value >= 0 && Shows(e, face, e.side, e.gesture) ? e.gesture : -1;
        }

        /// <summary>Whether a hand sign (0 for none) shows the same face as an expression.</summary>
        public bool Shows(SboxExpression e, SkinnedMeshRenderer face, int side, int sign)
        {
            if (animator == null) return false;
            var shown = Holding(side, sign);
            var rest = Holding(0, 0);
            for (int s = 0; s < face.sharedMesh.blendShapeCount; s++)
            {
                var shape = face.sharedMesh.GetBlendShapeName(s);
                int o = MorphOutput(face, shape);
                float now = SboxFace.Shown(face.sharedMesh, s, o >= 0 ? shown[o] : face.GetBlendShapeWeight(s));
                float want = e.shapes.TryGetValue(shape, out float w) ? w : SboxFace.Shown(face.sharedMesh, s, o >= 0 ? rest[o] : face.GetBlendShapeWeight(s));
                if (Mathf.Abs(now - want) > 0.03f) return false;
            }
            return true;
        }

        /// <summary>
        /// The outputs of a blink the avatar has itself: animations that run without anything being touched and move what
        /// its blink blend shapes move. The foundation's own blinking waits while they do.
        /// </summary>
        public List<int> OwnBlink(SkinnedMeshRenderer face, List<string> blinkShapes)
        {
            var own = new List<int>();
            if (animator == null || face == null || face.sharedMesh == null || blinkShapes.Count == 0) return own;
            var player = Player();
            var low = player.Shown.ToArray();
            var high = player.Shown.ToArray();
            for (int i = 0; i < 1200; i++)
            {
                player.Step(0.05f);
                for (int o = 0; o < low.Length; o++) { low[o] = Mathf.Min(low[o], player.Shown[o]); high[o] = Mathf.Max(high[o], player.Shown[o]); }
            }
            var mesh = face.sharedMesh;
            var eyes = Moved(mesh, blinkShapes);
            var moved = new HashSet<int>();
            for (int s = 0; s < mesh.blendShapeCount; s++)
            {
                int o = MorphOutput(face, mesh.GetBlendShapeName(s));
                if (o < 0 || high[o] - low[o] < 0.3f * SboxFace.Full(mesh, s)) continue;
                var here = Moved(mesh, new List<string> { mesh.GetBlendShapeName(s) });
                here.IntersectWith(eyes);
                if (here.Count == 0) continue;
                moved.UnionWith(here);
                if (!own.Contains(o)) own.Add(o);
            }
            if (moved.Count * 2 < eyes.Count) own.Clear();
            return own;
        }

        static HashSet<int> Moved(Mesh mesh, List<string> shapes)
        {
            var moved = new HashSet<int>();
            var dv = new Vector3[mesh.vertexCount];
            foreach (var name in shapes)
            {
                int s = mesh.GetBlendShapeIndex(name), frames = s < 0 ? 0 : mesh.GetBlendShapeFrameCount(s);
                if (frames == 0) continue;
                mesh.GetBlendShapeFrameVertices(s, frames - 1, dv, null, null);
                float most = dv.Max(v => v.magnitude);
                for (int i = 0; i < dv.Length; i++) if (dv[i].magnitude > most * 0.1f) moved.Add(i);
            }
            return moved;
        }

        // ---- bones ----

        /// <summary>
        /// The bones the animator moves, turns or sizes, as text for the .vrcav. The animations' numbers are changed to say
        /// how far a bone is from where it rests, in s&box's directions, so all the foundation has to do is add it.
        /// </summary>
        public List<string> WriteBones(SboxRig rig)
        {
            var lines = new List<string>();
            if (animator == null) return lines;
            var parts = new[] { "x", "y", "z", "w" };
            var bones = reader.targets.Select((t, i) => new { bone = t.thing as Transform, i }).Where(x => x.bone != null && number[x.i] >= 0 && !cuts.ContainsKey(x.bone))
                .Select(x => x.bone).Distinct().Where(b => rig.BoneName(b) != null).ToList();
            foreach (var bone in bones)
            {
                var parent = bone.parent;
                var line = new StringBuilder("    { \"Bone\": ").Append(SboxIO.Json(rig.BoneName(bone)));

                var place = parts.Take(3).Select(p => Live(bone, "m_LocalPosition." + p)).ToArray();
                if (place.Any(o => o >= 0))
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float rest = bone.localPosition[i];
                        if (place[i] >= 0) Change(place[i], v => v - rest);
                    }
                    var axes = Enumerable.Range(0, 3).Select(i => V3(SboxPhysBones.Point(rig.rootInv.MultiplyVector(parent.TransformVector(Axis(i))))));
                    line.Append(", \"Place\": [ ").Append(string.Join(", ", place)).Append(" ], \"PlaceAxes\": [ ").Append(string.Join(", ", axes)).Append(" ]");
                }

                int turn = Live(bone, "m_LocalRotation.x");
                if (turn >= 0)
                {
                    // Turned from rest, as seen from outside: parent * local * (local at rest)^-1 * parent^-1.
                    var before = rig.rootRotInv * parent.rotation;
                    var after = Quaternion.Inverse(before * bone.localRotation);
                    ChangeTurn(turn, q =>
                    {
                        var t = Times(Times(new Vector4(before.x, before.y, before.z, before.w), q), new Vector4(after.x, after.y, after.z, after.w));
                        return new Vector4(-t.z, t.x, -t.y, t.w);
                    });
                    line.Append(", \"Turn\": ").Append(turn);
                }

                var size = parts.Take(3).Select(p => Live(bone, "m_LocalScale." + p)).ToArray();
                if (size.Any(o => o >= 0))
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float rest = bone.localScale[i];
                        if (size[i] >= 0) Change(size[i], v => Mathf.Abs(rest) > 1e-5f ? v / rest : 1f);
                    }
                    line.Append(", \"Size\": [ ").Append(string.Join(", ", size)).Append(" ]");
                }
                lines.Add(line.Append(" }").ToString());
            }
            moved = lines.Count;
            return lines;
        }

        static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

        /// <summary>One turn after another, without the rounding to a length of one that Unity's own does.</summary>
        static Vector4 Times(Vector4 a, Vector4 b) => new Vector4(
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
            a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);

        void Change(int output, Func<float, float> to)
        {
            animator.Outputs[output].Default = to(animator.Outputs[output].Default);
            foreach (var m in animator.Motions)
                foreach (var c in m.Curves ?? new List<VrcAnimatorCurve>())
                {
                    if (c.Out != output) continue;
                    c.Keys = c.Keys.Count <= 2 ? new List<float> { to(c.Keys[c.Keys.Count - 1]) } : c.Keys.Select((k, i) => i % 2 == 1 ? to(k) : k).ToList();
                }
        }

        void ChangeTurn(int first, Func<Vector4, Vector4> to)
        {
            Vector4 standard = Vector4.zero;
            for (int k = 0; k < 4; k++) standard[k] = animator.Outputs[first + k].Default;
            standard = to(standard);
            for (int k = 0; k < 4; k++) animator.Outputs[first + k].Default = standard[k];
            foreach (var m in animator.Motions)
            {
                int at = m.Curves == null ? -1 : m.Curves.FindIndex(c => c.Out == first);
                if (at < 0) continue;
                // The four numbers can have their points at different times: they need them at the same ones to be mixed.
                var four = m.Curves.GetRange(at, 4);
                var times = four.Where(c => c.Keys.Count > 2).SelectMany(c => c.Keys.Where((_, i) => i % 2 == 0)).ToList();
                if (times.Count == 0)
                {
                    var q = to(new Vector4(Last(four[0]), Last(four[1]), Last(four[2]), Last(four[3])));
                    for (int k = 0; k < 4; k++) four[k].Keys = new List<float> { q[k] };
                    continue;
                }
                var keys = Enumerable.Range(0, 4).Select(_ => new List<float>()).ToArray();
                foreach (var t in times.Distinct().OrderBy(t => t))
                {
                    // (Two points at one time are a jump: both sides of it stay.)
                    bool jump = four.Any(c => c.Keys.Count > 2 && c.Keys.Where((x, i) => i % 2 == 0 && x == t).Count() > 1);
                    for (int side = jump ? 0 : 1; side < 2; side++)
                    {
                        var q = to(new Vector4(At(four[0], t, side == 1), At(four[1], t, side == 1), At(four[2], t, side == 1), At(four[3], t, side == 1)));
                        for (int k = 0; k < 4; k++) { keys[k].Add(t); keys[k].Add(q[k]); }
                    }
                }
                for (int k = 0; k < 4; k++) four[k].Keys = keys[k];
            }
        }

        static float Last(VrcAnimatorCurve c) => c.Keys[c.Keys.Count - 1];

        /// <summary>A curve at a time; at a jump, what it's before or after it.</summary>
        static float At(VrcAnimatorCurve c, float time, bool after)
        {
            var k = c.Keys;
            if (k.Count <= 2) return Last(c);
            int low = 0, last = k.Count / 2 - 1;
            if (after) { while (low < last && k[low * 2 + 2] <= time) low++; }
            else while (low < last && k[low * 2 + 2] < time) low++;
            if (low == last) return k[last * 2 + 1];
            if (time <= k[low * 2]) return k[low * 2 + 1];
            float from = k[low * 2], to = k[low * 2 + 2];
            return to <= from ? k[low * 2 + 3] : Mathf.LerpUnclamped(k[low * 2 + 1], k[low * 2 + 3], (time - from) / (to - from));
        }

        static string V3(Vector3 v) => "[ " + SboxAnimatorJson.Number(v.x) + ", " + SboxAnimatorJson.Number(v.y) + ", " + SboxAnimatorJson.Number(v.z) + " ]";

        // ---- writing the menu ----

        public int entries, pages;
        /// <summary>Bones that animations move.</summary>
        int moved;

        /// <summary>The menu with what matters in s&box, as text for the .vrcav.</summary>
        public string WriteMenu(List<int> ownBlink)
        {
            var icons = new List<string>();
            var iconOf = new Dictionary<Texture2D, int>();
            var numbers = new Dictionary<int, int>();
            var written = new List<string>();
            int Icon(Texture2D t)
            {
                if (t == null) return -1;
                if (iconOf.TryGetValue(t, out int i)) return i;
                var png = Small(t);
                if (png == null) return iconOf[t] = -1;
                icons.Add(Convert.ToBase64String(png));
                return iconOf[t] = icons.Count - 1;
            }
            int Page(int number, string path)
            {
                if (numbers.TryGetValue(number, out int known)) return known;
                int me = numbers[number] = written.Count;
                written.Add(null);
                var items = new List<string>();
                foreach (var item in menu.pages[number].items)
                {
                    var name = Clean(item.name);
                    if (settings.menuLeftOut.Contains(path + name) || !Matters(item)) continue;
                    var line = new StringBuilder("{ \"Name\": ").Append(SboxIO.Json(name)).Append(", \"Kind\": ").Append((int)item.kind);
                    int value = animator.Values.FindIndex(v => v.Name == item.parameter);
                    if (value >= 0) line.Append(", \"Value\": ").Append(value).Append(", \"To\": ").Append(SboxAnimatorJson.Number(item.value));
                    if (item.kind == SboxMenu.Kind.Page) line.Append(", \"Page\": ").Append(Page(item.page, path + name + "/"));
                    else entries++;
                    if (item.axes.Length > 0) line.Append(", \"Axes\": [ ").Append(string.Join(", ", item.axes.Select(a => animator.Values.FindIndex(v => v.Name == a)))).Append(" ]");
                    if (item.labels.Any(l => Clean(l) != "")) line.Append(", \"Labels\": [ ").Append(string.Join(", ", item.labels.Select(l => SboxIO.Json(Clean(l))))).Append(" ]");
                    int icon = Icon(item.icon);
                    if (icon >= 0) line.Append(", \"Icon\": ").Append(icon);
                    items.Add(line.Append(" }").ToString());
                }
                written[me] = "      { \"Name\": " + SboxIO.Json(Clean(menu.pages[number].name)) + ", \"Items\": [" + (items.Count > 0 ? "\n        " + string.Join(",\n        ", items) + "\n      " : " ") + "] }";
                return me;
            }
            if (menu.pages.Count > 0) Page(0, "");
            pages = written.Count;

            var known = menu.parameters.ToDictionary(p => p.name);
            string Those(Func<SboxMenu.Parameter, bool> which) => string.Join(", ", Enumerable.Range(0, animator.Values.Count).Where(i => known.TryGetValue(animator.Values[i].Name, out var p) && which(p)));
            return "{\n    \"Pages\": [" + (written.Count > 0 ? "\n" + string.Join(",\n", written) + "\n    " : " ") + "],\n" +
                   "    \"Saved\": [ " + Those(p => p.saved) + " ],\n" +
                   "    \"Synced\": [ " + Those(p => p.synced) + " ],\n" +
                   "    \"OwnBlink\": [ " + string.Join(", ", ownBlink) + " ],\n" +
                   "    \"Icons\": [" + (icons.Count > 0 ? "\n      " + string.Join(",\n      ", icons.Select(SboxIO.Json)) + "\n    " : " ") + "]\n  }";
        }

        /// <summary>An icon as a small PNG.</summary>
        internal static byte[] Small(Texture2D icon)
        {
            const int Size = 80;
            float scale = Mathf.Min(1f, Size / (float)Mathf.Max(icon.width, icon.height));
            int w = Mathf.Max(1, Mathf.RoundToInt(icon.width * scale)), h = Mathf.Max(1, Mathf.RoundToInt(icon.height * scale));
            var before = RenderTexture.active;
            // (Halved step by step, so thin lines don't break up.)
            var from = RenderTexture.GetTemporary(icon.width, icon.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(icon, from);
            while (from.width > w * 2 && from.height > h * 2)
            {
                var half = RenderTexture.GetTemporary(from.width / 2, from.height / 2, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(from, half);
                RenderTexture.ReleaseTemporary(from);
                from = half;
            }
            var small = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(from, small);
            RenderTexture.ReleaseTemporary(from);
            RenderTexture.active = small;
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            copy.Apply();
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(small);
            var png = copy.EncodeToPNG();
            Object.DestroyImmediate(copy);
            return png;
        }

        /// <summary>For the report: what came along and what didn't.</summary>
        public void Report()
        {
            if (menu.pages.Count == 0 || !settings.exportMenu || without != null) return;
            var gone = new List<string>();
            var seen = new HashSet<int>();
            void Page(int number, string path)
            {
                if (!seen.Add(number)) return;
                foreach (var item in menu.pages[number].items)
                {
                    var mine = path + Clean(item.name);
                    if (settings.menuLeftOut.Contains(mine) || Clean(item.name) == "" && item.kind != SboxMenu.Kind.Page) continue;
                    if (!Matters(item)) gone.Add(mine);
                    else if (item.kind == SboxMenu.Kind.Page) Page(item.page, mine + "/");
                }
            }
            Page(0, "");
            if (gone.Count > 0) log.Add("Menu entries left out, as nothing they change is there in s&box: " + string.Join(", ", gone.Take(20)) + (gone.Count > 20 ? " and " + (gone.Count - 20) + " more." : "."));
            if (reader != null) foreach (var n in reader.notes) log.Add(n);
        }

        /// <summary>One line on what came along.</summary>
        public string Summary() => !settings.exportMenu ? "switched off in the options"
            : without != null ? without
            : animator == null ? (menu.pages.Count == 0 ? "the avatar has none" : "nothing in it changes anything in s&box")
            : Many(entries, "entry", "entries") + " on " + Many(pages, "page", "pages") + ". It and the avatar's own animations change " + Many(Changed(1), "part", "parts") + ", " +
              Many(Changed(2), "blend shape", "blend shapes") + ", " + Many(Changed(3), "material", "materials") + " and " + Many(moved, "bone", "bones");

        int Changed(int kind) => animator.Outputs.Count(o => o.Kind == kind);

        static string Many(int n, string one, string more) => n + " " + (n == 1 ? one : more);
    }
}
