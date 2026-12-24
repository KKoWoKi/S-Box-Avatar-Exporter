using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SboxExport
{
    public sealed class SboxExpression
    {
        public string name;
        public string source;
        /// <summary>Automatic blinking may continue while this expression is shown.</summary>
        public bool allowBlink;
        /// <summary>Original blend shape name -> weight (0..1).</summary>
        public readonly Dictionary<string, float> shapes = new Dictionary<string, float>();
        /// <summary>And the meshes it changes that blend shape of.</summary>
        public readonly Dictionary<string, List<SkinnedMeshRenderer>> meshes = new Dictionary<string, List<SkinnedMeshRenderer>>();
        /// <summary>The hand sign that shows it in VRChat (1 fist ... 7 thumbs up), and the hand: 1 left, 2 right. 0 for none.</summary>
        public int gesture, side;
    }

    /// <summary>
    /// Works out which blend shapes the s&box model needs as morphs: visemes, blinking and the
    /// facial expressions found in the avatar's FX animator.
    /// </summary>
    public sealed class SboxFace
    {
        /// <summary>OVR / VRChat viseme order.</summary>
        public static readonly string[] VrcVisemes = { "sil", "PP", "FF", "TH", "DD", "kk", "CH", "SS", "nn", "RR", "aa", "E", "ih", "oh", "ou" };
        /// <summary>The MorphFrame names s&box's lip sync looks for, same order.</summary>
        public static readonly string[] SboxVisemes =
            { "viseme_sil", "viseme_PP", "viseme_FF", "viseme_TH", "viseme_DD", "viseme_KK", "viseme_CH", "viseme_SS", "viseme_NN", "viseme_RR", "viseme_AA", "viseme_E", "viseme_I", "viseme_O", "viseme_U" };
        static readonly float[] JawFlapWeights = { 0f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.4f, 0.3f, 0.3f, 0.4f, 1f, 0.6f, 0.5f, 0.8f, 0.6f };

        public SkinnedMeshRenderer faceMesh;
        /// <summary>Per viseme: (original shape name, weight).</summary>
        public readonly List<KeyValuePair<string, float>>[] visemes = new List<KeyValuePair<string, float>>[15];
        public readonly List<string> blinkShapes = new List<string>();
        public readonly List<SboxExpression> expressions = new List<SboxExpression>();
        /// <summary>Original blend shape names exported as morphs.</summary>
        public readonly HashSet<string> keep = new HashSet<string>();
        public readonly List<string> log = new List<string>();

        public static SboxFace Analyze(SboxAvatarInfo info, SboxExportSettings settings, List<SkinnedMeshRenderer> exported, SboxToggles toggles)
        {
            var f = new SboxFace();
            for (int i = 0; i < 15; i++) f.visemes[i] = new List<KeyValuePair<string, float>>();

            f.faceMesh = info.visemeMesh != null && exported.Contains(info.visemeMesh) ? info.visemeMesh
                : info.eyelidMesh != null && exported.Contains(info.eyelidMesh) ? info.eyelidMesh
                : exported.Where(s => s.sharedMesh != null).OrderByDescending(s => s.sharedMesh.blendShapeCount).FirstOrDefault();

            if (f.faceMesh == null || f.faceMesh.sharedMesh == null)
            {
                f.log.Add("No face mesh with blend shapes found: no lip sync, blinking or expressions.");
                return f;
            }
            var mesh = f.faceMesh.sharedMesh;
            f.log.Add("Face mesh: " + SboxIO.RelativePath(info.root.transform, f.faceMesh.transform) + " (" + mesh.blendShapeCount + " blend shapes)");

            f.FindVisemes(info, mesh);
            f.FindBlink(info, settings, mesh);
            if (settings.exportExpressions) f.FindExpressions(info, exported, toggles);

            foreach (var v in f.visemes) foreach (var kv in v) f.keep.Add(kv.Key);
            foreach (var b in f.blinkShapes) f.keep.Add(b);
            foreach (var e in f.expressions) foreach (var kv in e.shapes) f.keep.Add(kv.Key);
            return f;
        }

        void FindVisemes(SboxAvatarInfo info, Mesh mesh)
        {
            bool fromDescriptor = false;
            if (info.lipSync == 3 && info.visemeShapes.Length >= 15)
            {
                for (int i = 0; i < 15; i++)
                {
                    var n = info.visemeShapes[i];
                    if (!string.IsNullOrEmpty(n) && mesh.GetBlendShapeIndex(n) >= 0)
                    {
                        visemes[i].Add(new KeyValuePair<string, float>(n, 1f));
                        fromDescriptor = true;
                    }
                }
                if (fromDescriptor) log.Add("Visemes: from the avatar descriptor (VisemeBlendShape mode).");
            }
            if (fromDescriptor) return;

            if (info.lipSync == 2 && !string.IsNullOrEmpty(info.mouthOpenShape) && mesh.GetBlendShapeIndex(info.mouthOpenShape) >= 0)
            {
                for (int i = 1; i < 15; i++) visemes[i].Add(new KeyValuePair<string, float>(info.mouthOpenShape, JawFlapWeights[i]));
                log.Add("Visemes: jaw flap using '" + info.mouthOpenShape + "'.");
                return;
            }

            // Guess from names like vrc.v_aa / v_aa.
            int found = 0;
            for (int i = 0; i < 15; i++)
            {
                string want = "v" + VrcVisemes[i].ToLowerInvariant();
                for (int s = 0; s < mesh.blendShapeCount; s++)
                {
                    var key = Normalize(mesh.GetBlendShapeName(s));
                    if (key == want || key == "vrc" + want)
                    {
                        visemes[i].Add(new KeyValuePair<string, float>(mesh.GetBlendShapeName(s), 1f));
                        found++;
                        break;
                    }
                }
            }
            log.Add(found > 0 ? "Visemes: matched " + found + " blend shapes by name." : "Visemes: none found (no lip sync).");
        }

        void FindBlink(SboxAvatarInfo info, SboxExportSettings settings, Mesh mesh)
        {
            if (!string.IsNullOrWhiteSpace(settings.blinkShapes))
            {
                foreach (var n in settings.blinkShapes.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                {
                    if (mesh.GetBlendShapeIndex(n) >= 0) blinkShapes.Add(n);
                    else log.Add("Blink override '" + n + "' is not a blend shape on the face mesh.");
                }
                if (blinkShapes.Count > 0) { log.Add("Blink: " + string.Join(", ", blinkShapes) + " (override)."); return; }
            }

            if (info.eyelidType == 2 && info.eyelidMesh == faceMesh && info.eyelidShapes.Length > 0
                && info.eyelidShapes[0] >= 0 && info.eyelidShapes[0] < mesh.blendShapeCount)
            {
                blinkShapes.Add(mesh.GetBlendShapeName(info.eyelidShapes[0]));
                log.Add("Blink: '" + blinkShapes[0] + "' (avatar descriptor eyelids).");
                return;
            }

            // A blink animation in the FX controller: a clip named *blink*, or a looping idle clip, that
            // briefly closes the eyes with a blink-like shape (open at the start and end, closed in between).
            foreach (var fx in info.fx)
            {
                var clips = fx.controller.animationClips.Where(c => c != null).Distinct()
                    .Where(c => c.name.IndexOf("blink", StringComparison.OrdinalIgnoreCase) >= 0 || c.isLooping)
                    .OrderBy(c => c.name.IndexOf("blink", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1);
                foreach (var clip in clips)
                {
                    foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (b.type != typeof(SkinnedMeshRenderer) || !b.propertyName.StartsWith("blendShape.")) continue;
                        var shape = b.propertyName.Substring("blendShape.".Length);
                        if (!LooksLikeBlink(shape) || mesh.GetBlendShapeIndex(shape) < 0) continue;
                        if (Resolve(info, fx, b.path) != faceMesh) continue;
                        var curve = AnimationUtility.GetEditorCurve(clip, b);
                        if (curve == null || curve.length < 2) continue;
                        bool opensAndCloses = Mathf.Abs(curve.keys[0].value) < 10f && Mathf.Abs(curve.keys[curve.length - 1].value) < 10f
                                              && curve.keys.Any(k => k.value >= 50f);
                        if (opensAndCloses && !blinkShapes.Contains(shape)) blinkShapes.Add(shape);
                    }
                    if (blinkShapes.Count > 0) { log.Add("Blink: " + string.Join(", ", blinkShapes) + " (from FX clip '" + clip.name + "')."); return; }
                }
            }

            // Name based guess.
            var names = Enumerable.Range(0, mesh.blendShapeCount).Select(i => mesh.GetBlendShapeName(i)).ToList();
            string[] both = { "blink", "eyeblink", "blinkboth", "eyesblink", "blinkeyes", "eyesclosed", "eyeclose", "eyesclose", "closeeyes", "まばたき", "目閉じ", "めとじ" };
            foreach (var want in both)
            {
                var hit = names.FirstOrDefault(n => Normalize(AfterDot(n)) == want || Normalize(n) == want);
                if (hit != null) { blinkShapes.Add(hit); log.Add("Blink: '" + hit + "' (guessed from name)."); return; }
            }
            var left = names.FirstOrDefault(n => IsSide(n, "blink", true));
            var right = names.FirstOrDefault(n => IsSide(n, "blink", false));
            if (left != null && right != null)
            {
                blinkShapes.Add(left); blinkShapes.Add(right);
                log.Add("Blink: '" + left + "' + '" + right + "' (guessed from names).");
                return;
            }
            var any = names.FirstOrDefault(n => Normalize(n).Contains("blink") && !Normalize(n).Contains("half"));
            if (any != null) { blinkShapes.Add(any); log.Add("Blink: '" + any + "' (guessed, contains 'blink')."); return; }
            log.Add("Blink: no blink blend shape found (set one in the exporter to enable blinking).");
        }

        static readonly string[] BlinkWords = { "blink", "まばたき", "目閉じ", "めとじ", "eyeclose", "eyesclose", "eyelidclose", "closeeye" };
        static readonly string[] EyeWords = { "eye", "lid", "blink", "wink", "lash", "pupil", "目", "瞳", "まぶた", "まばたき", "ウィンク", "笑い", "なごみ", "はぅ" };

        static bool LooksLikeBlink(string shape)
        {
            var n = Normalize(shape);
            return !n.Contains("half") && BlinkWords.Any(w => n.Contains(w));
        }

        static bool IsEyeShape(string shape)
        {
            var n = Normalize(shape);
            return EyeWords.Any(w => n.Contains(w));
        }

        /// <summary>VRChat's hand signs, by number.</summary>
        static readonly string[] Signs = { "", "Fist", "Open Hand", "Point", "Peace", "Rock", "Finger Gun", "Thumbs Up" };

        void FindExpressions(SboxAvatarInfo info, List<SkinnedMeshRenderer> exported, SboxToggles toggles)
        {
            var exportedSet = new HashSet<SkinnedMeshRenderer>(exported);
            var visemeNames = new HashSet<string>(visemes.SelectMany(v => v.Select(kv => kv.Key)));
            var seenClips = new HashSet<AnimationClip>();
            var byName = new Dictionary<string, SboxExpression>(StringComparer.OrdinalIgnoreCase);

            // The faces that hand signs show, as the avatar's own animator makes them.
            var signs = toggles.Signs(exported).Where(e => e.shapes.Any(kv => !visemeNames.Contains(kv.Key) && e.meshes[kv.Key].Contains(faceMesh)
                && ShapeHasDeltas(faceMesh.sharedMesh, faceMesh.sharedMesh.GetBlendShapeIndex(kv.Key)))).ToList();

            // And the clips they're made of. Hand gesture layers have them, with names, and more faces that a menu setting
            // swaps in. Without such layers or signs, every clip a state plays directly has to do (blend trees are face
            // tracking or toggles, not expressions).
            var candidates = new List<KeyValuePair<SboxFxScan.StateClip, SboxAvatarInfo.FxSource>>();
            foreach (var fx in info.fx)
                foreach (var sc in SboxFxScan.Scan(fx.controller).states)
                    candidates.Add(new KeyValuePair<SboxFxScan.StateClip, SboxAvatarInfo.FxSource>(sc, fx));
            bool fromGestures = candidates.Any(c => c.Key.gestureLayer && c.Key.gesture > 0);
            var picked = fromGestures
                ? candidates.Where(c => c.Key.gestureLayer && c.Key.gesture > 0).OrderBy(c => c.Key.gesture).ThenBy(c => c.Key.side).ToList()
                : candidates.Where(c => !c.Key.inBlendTree).ToList();
            if (signs.Count == 0)
                log.Add(fromGestures ? "Expressions: taken from the hand gesture layers (GestureLeft / GestureRight)."
                                     : "Expressions: no hand sign changes the face, using every FX state that does.");
            var found = new List<SboxExpression>();

            foreach (var pair in picked)
            {
                var fx = pair.Value;
                var clip = pair.Key.clip;
                {
                    if (clip == null || !seenClips.Add(clip)) continue;
                    if (!fromGestures && clip.name.IndexOf("blink", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var e = new SboxExpression { name = clip.name, source = fx.origin };
                    if (fromGestures) { e.gesture = pair.Key.gesture; e.side = pair.Key.side; }
                    int faceHits = 0;
                    foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (b.type != typeof(SkinnedMeshRenderer) || !b.propertyName.StartsWith("blendShape.")) continue;
                        var smr = Resolve(info, fx, b.path);
                        if (smr == null || !exportedSet.Contains(smr) || smr.sharedMesh == null) continue;
                        var shape = b.propertyName.Substring("blendShape.".Length);
                        if (smr.sharedMesh.GetBlendShapeIndex(shape) < 0) continue;
                        var curve = AnimationUtility.GetEditorCurve(clip, b);
                        if (curve == null || curve.length == 0) continue;
                        int idx = smr.sharedMesh.GetBlendShapeIndex(shape);
                        float v = Shown(smr.sharedMesh, idx, curve.keys[curve.length - 1].value);
                        float current = Shown(smr.sharedMesh, idx, smr.GetBlendShapeWeight(idx));
                        // Only shapes that actually change something are worth a morph.
                        if (Mathf.Abs(v) < 0.005f && Mathf.Abs(current) < 0.005f) continue;
                        if (!e.meshes.TryGetValue(shape, out var on)) e.meshes[shape] = on = new List<SkinnedMeshRenderer>();
                        if (!on.Contains(smr)) on.Add(smr);
                        if (e.shapes.ContainsKey(shape) && smr != faceMesh) continue;
                        e.shapes[shape] = v;
                        if (smr == faceMesh && Mathf.Abs(v) > 0.01f && !visemeNames.Contains(shape)) faceHits++;
                    }
                    if (faceHits == 0) continue;
                    // Like VRChat's tracking control: no automatic blinking while the expression moves the eyes.
                    e.allowBlink = !e.shapes.Any(kv => Mathf.Abs(kv.Value) > 0.3f && IsEyeShape(kv.Key));

                    found.Add(e);
                }
            }

            void Take(SboxExpression e)
            {
                if (expressions.Any(x => Look(x) == Look(e))) return;
                var name = e.name;
                for (int i = 2; byName.ContainsKey(e.name); i++) e.name = name + " " + i;
                byName[e.name] = e;
                expressions.Add(e);
            }
            foreach (var e in signs)
            {
                // Named after the clip that has the same face, or else after the hand sign.
                var clip = found.FirstOrDefault(x => !x.name.StartsWith("New ") && toggles.Shows(x, faceMesh, e.side, e.gesture));
                bool other = signs.Any(x => x.gesture == e.gesture && x.side != e.side && Look(x) != Look(e));
                e.name = clip != null ? clip.name : Signs[e.gesture] + (other ? e.side == 1 ? " (left)" : " (right)" : "");
                e.allowBlink = !e.shapes.Any(kv => Mathf.Abs(kv.Value) > 0.3f && IsEyeShape(kv.Key));
                Take(e);
                found.RemoveAll(x => toggles.Shows(x, faceMesh, e.side, e.gesture));
            }
            if (signs.Count == 0 || fromGestures) foreach (var e in found) Take(e);
            log.Add("Expressions: " + expressions.Count + " found in " + info.fx.Count + " FX controller(s)" +
                    (expressions.Count > 0 ? ": " + string.Join(", ", expressions.Select(x => x.name)) : "."));
        }

        /// <summary>What a face looks like, as text to compare.</summary>
        static string Look(SboxExpression e) => string.Join("|", e.shapes.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value.ToString("0.00")));

        static SkinnedMeshRenderer Resolve(SboxAvatarInfo info, SboxAvatarInfo.FxSource fx, string path)
        {
            Transform t = null;
            if (fx.pathRoot != null) t = string.IsNullOrEmpty(path) ? fx.pathRoot : fx.pathRoot.Find(path);
            if (t == null) t = string.IsNullOrEmpty(path) ? info.root.transform : info.root.transform.Find(path);
            return t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
        }

        static string Normalize(string n) => new string((n ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        /// <summary>Part after the last '.', e.g. "Facial_Blends.Blink" -> "Blink".</summary>
        static string AfterDot(string raw)
        {
            int i = (raw ?? "").LastIndexOf('.');
            return i >= 0 ? raw.Substring(i + 1) : raw ?? "";
        }

        static bool IsSide(string raw, string word, bool left)
        {
            var n = raw.ToLowerInvariant();
            if (!Normalize(n).Contains(word)) return false;
            if (n.Contains("half")) return false;
            string[] l = { "_l", ".l", " l", "left", "_l_", "l_" };
            string[] r = { "_r", ".r", " r", "right", "_r_", "r_" };
            var marks = left ? l : r;
            var other = left ? r : l;
            bool has = marks.Any(m => n.EndsWith(m) || n.Contains(m + "_") || n.Contains(m + ".")) || n.Contains(left ? "left" : "right");
            bool hasOther = other.Any(m => n.EndsWith(m)) || n.Contains(left ? "right" : "left");
            return has && !hasOther;
        }

        /// <summary>
        /// A blend shape's weight as VRChat shows it: held between 0 and the shape's last frame (100, nearly always). The
        /// VRChat SDK switches Unity's "Clamp BlendShapes" on, so a slider set to 5000 looks like 100 there. Unclamped, it
        /// would throw the mesh all over the place.
        /// </summary>
        public static float Held(Mesh mesh, int shape, float weight)
        {
            int frames = mesh.GetBlendShapeFrameCount(shape);
            if (frames == 0 || float.IsNaN(weight)) return 0f;
            return Mathf.Clamp(weight, 0f, Mathf.Max(0f, mesh.GetBlendShapeFrameWeight(shape, frames - 1)));
        }

        /// <summary>The weight that shows a blend shape in full: its last frame's.</summary>
        public static float Full(Mesh mesh, int shape)
        {
            int frames = mesh.GetBlendShapeFrameCount(shape);
            float last = frames > 0 ? mesh.GetBlendShapeFrameWeight(shape, frames - 1) : 100f;
            return last > 0f ? last : 100f;
        }

        /// <summary>A blend shape's weight as s&box counts it: 0 for off, 1 for all of it.</summary>
        public static float Shown(Mesh mesh, int shape, float weight) => Held(mesh, shape, weight) / Full(mesh, shape);

        public static bool ShapeHasDeltas(Mesh mesh, int shape)
        {
            int frames = mesh.GetBlendShapeFrameCount(shape);
            var dv = new Vector3[mesh.vertexCount];
            var dn = new Vector3[mesh.vertexCount];
            var dt = new Vector3[mesh.vertexCount];
            for (int f = 0; f < frames; f++)
            {
                mesh.GetBlendShapeFrameVertices(shape, f, dv, dn, dt);
                for (int i = 0; i < dv.Length; i++)
                    if (dv[i].sqrMagnitude > 1e-12f) return true;
            }
            return false;
        }
    }
}
