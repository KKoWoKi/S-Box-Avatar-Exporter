using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SboxExport
{
    public sealed class SboxExportResult
    {
        public bool success;
        public string error;
        /// <summary>The whole report, as written next to the model.</summary>
        public string report = "";
        /// <summary>Its first lines: where the avatar went, its height, bones and PhysBones.</summary>
        public string summary = "";
        /// <summary>What the user should look at, most of it something to change in Unity.</summary>
        public readonly List<string> warnings = new List<string>();
        /// <summary>What was guessed, worked out or left out.</summary>
        public readonly List<string> notes = new List<string>();
        public string modelAssetPath;
        public string dataAssetPath;
        public string reportPath;
    }

    /// <summary>
    /// Exports a VRChat avatar into an s&box project: FBX + ModelDoc .vmdl (body groups, viseme morph frames),
    /// standard.vfx materials, a .vrcav avatar description (bone map, expressions, blink) and the runtime
    /// components that animate it with the citizen/human animation graph.
    /// </summary>
    public static class SboxAvatarExporter
    {
        public const string Version = "0.5.1";

        /// <summary>Notes that start with this go at the top of the report and in the exporter window.</summary>
        public const string Warn = "WARNING: ";

        public static SboxExportResult Export(SboxExportSettings s, Action<string, float> progress = null)
        {
            var res = new SboxExportResult();
            var report = new StringBuilder();
            var log = new List<string>();
            Scene preview = default;
            bool previewOpen = false;
            SboxRig rig = null;
            SboxBuiltAvatar built = null;
            try
            {
                progress?.Invoke("Checking settings", 0.02f);
                if (s.avatarRoot == null) throw new Exception("No avatar selected.");
                // Textures are read back through the graphics card; without one they'd all come out blank.
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new Exception("Unity is running without a graphics device (-nographics), so textures can't be read. " +
                                        "Start it without -nographics.");
                if (string.IsNullOrWhiteSpace(s.sboxProjectPath) || !Directory.Exists(s.sboxProjectPath))
                    throw new Exception("s&box project folder not found: " + s.sboxProjectPath);
                if (!Directory.GetFiles(s.sboxProjectPath, "*.sbproj").Any())
                    throw new Exception("No .sbproj file in " + s.sboxProjectPath + " (pick the folder that contains your s&box project file).");
                s.modelName = SboxNames.File(string.IsNullOrWhiteSpace(s.modelName) ? s.avatarRoot.name : s.modelName, "avatar");
                if (string.IsNullOrWhiteSpace(s.title)) s.title = s.avatarRoot.name;
                if (string.IsNullOrWhiteSpace(s.assetFolder)) s.assetFolder = "models/vrc_avatars";

                if (s.renderers == null || s.renderers.Count == 0) s.renderers = SboxAvatarInfo.Read(s.avatarRoot).ScanRenderers();
                if (!s.renderers.Any(e => e.include && e.renderer != null)) throw new Exception("No meshes selected for export.");
                // An avatar add-on holds only the avatar: the VRC Avatar Foundation add-on has the scripts and shared files.
                bool addon = SboxAddonProject.IsAvatarAddon(s.sboxProjectPath);
                // The foundation add-on has its scripts already (copied C# classes would clash with them by name).
                bool foundation = !addon && SboxAddonProject.IsFoundation(s.sboxProjectPath);
                s.folderId = addon ? SboxAddonProject.FolderId(s.sboxProjectPath) : "";

                // The avatar as an upload has it: a copy its build tools (Modular Avatar, VRCFury...) processed, with
                // outfits merged. w is the settings for that copy; s and the scene stay as they are.
                if (s.applyBuildTools)
                {
                    progress?.Invoke("Running the avatar's build tools (Modular Avatar, VRCFury...)", 0.04f);
                    built = SboxBuildTools.Build(s.avatarRoot, s.renderers);
                }
                if (built == null || built.root == null)
                {
                    var why = built != null ? built.log : new List<string>();
                    built = SboxBuildTools.Copy(s.avatarRoot, s.renderers);
                    built.log.AddRange(why);
                    // An outfit's own armature follows the body only once a build tool merges it.
                    foreach (var e in built.entries.Where(e => e.include && e.mergedBy != ""))
                    {
                        e.include = false;
                        e.note = "outfit: " + e.mergedBy + " merges it only when the build tools run";
                    }
                }
                var w = s.With(built.root, built.entries);
                if (!w.renderers.Any(e => e.include && e.renderer != null)) throw new Exception("No meshes left to export.");

                var info = SboxAvatarInfo.Read(w.avatarRoot);
                if (!info.humanoid.ContainsKey(HumanBodyBones.Hips))
                    log.Add(Warn + "The avatar has no humanoid rig, so it can't walk or hold anything in s&box. Set its model's Rig to Humanoid in Unity's import settings.");
                foreach (var e in w.renderers)
                    if (e.include && e.renderer is SkinnedMeshRenderer own && !info.UsesMainArmature(own))
                        log.Add(Warn + e.path + " is on an armature of its own that nothing merged into the avatar's, so it won't move with the body.");

                progress?.Invoke("Reading the avatar's menu and animations", 0.07f);
                var toggles = new SboxToggles(info, w);
                toggles.ApplyStart();
                // Parts nothing in the menu switches start as the avatar shows them, unless they were changed in the window.
                foreach (var e in w.renderers)
                {
                    if (!e.include || e.renderer == null || !e.toggle || e.scannedGroup == "" || e.defaultOn != e.scannedOn) continue;
                    if (toggles.Switches(e.renderer, out bool never).Count == 0 || never) e.defaultOn = e.scannedOn = !never;
                }

                progress?.Invoke("Reading face data", 0.08f);
                var exportedSmrs = w.renderers.Where(e => e.include && e.renderer is SkinnedMeshRenderer)
                    .Select(e => (SkinnedMeshRenderer)e.renderer).ToList();
                var face = SboxFace.Analyze(info, w, exportedSmrs, toggles);

                var morphs = new SboxMorphs(face, toggles, w.keepAllBlendShapes);

                progress?.Invoke("Rebuilding skeleton and meshes", 0.15f);
                preview = EditorSceneManager.NewPreviewScene();
                previewOpen = true;
                rig = SboxRigBuilder.Build(info, w, morphs, toggles, preview, s.modelName);
                if (rig.meshes.Count == 0) throw new Exception("Nothing to export (no mesh had a usable material).");
                var groups = BuildBodyGroups(rig, toggles);
                var leftOut = new HashSet<string>();
                var modelGroups = Arrange(groups, rig, leftOut, log);
                var partOfMesh = new Dictionary<string, string>();
                foreach (var g in groups) foreach (var m in g.meshes) partOfMesh[m] = g.name;
                var partsShown = new HashSet<string>(groups.Where(g => g.defaultOn).Select(g => g.name));
                var phys = s.exportPhysBones ? SboxPhysBones.Collect(info, rig, partOfMesh, partsShown, toggles) : new SboxPhysBones.Output();

                string assetsAbs = Path.Combine(s.sboxProjectPath, "Assets");
                string dir = s.AssetDir;
                string matDir = dir + "/materials";
                string fbxRel = dir + "/" + s.modelName + ".fbx";
                string vmdlRel = dir + "/" + s.modelName + ".vmdl";
                string dataRel = dir + "/" + s.modelName + ".vrcav";

                progress?.Invoke("Writing FBX", 0.4f);
                var fbxAbs = Path.Combine(assetsAbs, fbxRel);
                Directory.CreateDirectory(Path.GetDirectoryName(fbxAbs));
                SboxRigBuilder.KeepOwnBones(rig);
                if (!SboxFbx.Export(fbxAbs, rig.exportRoot, out var fbxError, out var binary)) throw new Exception(fbxError);

                progress?.Invoke("Converting materials and textures", 0.55f);
                var cache = new Dictionary<string, string>();
                var mats = new Dictionary<Material, SboxMaterialOut>();
                foreach (var kv in rig.placeholders)
                    mats[kv.Key] = SboxMaterialExporter.Export(kv.Key, kv.Value.name, s, assetsAbs, matDir, cache);
                // A slot the menu gives other materials has a copy of its material to itself, so the others stay as they are.
                var inModel = mats.Values.ToList();
                int marks = 0;
                foreach (var swap in rig.swaps)
                {
                    var mark = "vrc_swap_" + marks++;
                    inModel.Add(SboxMaterialExporter.Export(swap.source, swap.standIn.name, s, assetsAbs, matDir, cache, mark));
                    foreach (var c in swap.choices)
                        if (c != null && !mats.ContainsKey(c))
                            mats[c] = SboxMaterialExporter.Export(c, rig.materialNames.Take(SboxNames.File(c.name, "material")), s, assetsAbs, matDir, cache);
                    toggles.animator.Outputs[swap.output].Name = mark;
                    toggles.animator.Outputs[swap.output].Choices = swap.choices.Select(c => c != null ? mats[c].vmatPath : "").ToList();
                }
                foreach (var g in mats.Values.Where(m => m.unknownShader != null).GroupBy(m => m.unknownShader))
                    log.Add("Shader '" + g.Key + "' isn't one the exporter knows. Only the main texture, colour, normal map and emission came along for " + Names(g) + ".");
                var white = mats.Values.Where(m => m.washesOut).ToList();
                if (white.Count > 0)
                    log.Add(Warn + "Glowing white all over, so the texture may not show in s&box: " + Names(white) +
                            ". If it doesn't look like that in Unity, switch the material's emission off there and export again.");
                // The material that hides the player's own body is used by the foundation's scripts.
                if (foundation) SboxMaterialExporter.WriteInvisibleMaterial(assetsAbs, s.SharedDir);

                progress?.Invoke("Writing model and avatar data", 0.85f);
                SboxIO.WriteText(Path.Combine(assetsAbs, vmdlRel), BuildVmdl(fbxRel, rig, inModel, toggles, modelGroups, leftOut, face, morphs, s));

                // Heights (metres, export space: the avatar root is the floor).
                float height = Mathf.Max(0.1f, rig.topY);
                float eye;
                var root = info.root.transform;
                eye = EyeHeight(info, rig, root, height);

                SboxIO.WriteText(Path.Combine(assetsAbs, dataRel),
                    BuildAvatarData(w, vmdlRel, info, rig, face, morphs, toggles, groups, height, eye, phys));
                toggles.Report();

                string runtimeNote = "";
                if (addon)
                    runtimeNote = "Avatar add-on project: only the avatar was written. The VRC Avatar Foundation add-on brings the scripts.\n" +
                                  "Next: open the project in s&box and publish it to the Steam Workshop (README.txt in the project says how).\n" +
                                  "The s&box editor takes a few minutes to open a project and freezes now and then meanwhile: leave it alone, it usually comes back.";
                else if (foundation)
                    runtimeNote = "VRC Avatar Foundation project: its scripts were left as they are, and no code was copied.\n" +
                                  "This avatar is now part of the foundation's Workshop upload. To share it on its own, make a new add-on for it (Project tab) and export there.";
                else
                    runtimeNote = "Not an avatar add-on or the VRC Avatar Foundation: only the avatar was written, and nothing in this project wears it.\n" +
                                  "Avatars are worn in s&box Sandbox with the VRC Avatar Foundation add-on. To share this one, make a new add-on for it (Project tab) and export there.";

                // ---- report ----
                foreach (var l in built.log.Concat(info.notes).Concat(rig.log).Concat(toggles.log).Concat(log).Concat(phys.log).Distinct())
                    if (l.StartsWith(Warn)) res.warnings.Add(l.Substring(Warn.Length)); else res.notes.Add(l);

                report.AppendLine("s&box Avatar Exporter " + Version + " - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                report.AppendLine("Avatar: " + s.avatarRoot.name + "  ->  " + s.sboxProjectPath);
                report.AppendLine("Model:  " + vmdlRel + "   (FBX " + (binary ? "binary" : "ASCII") + ")");
                report.AppendLine("Data:   " + dataRel);
                report.AppendLine("Height: " + height.ToString("0.00", CultureInfo.InvariantCulture) + " m, eyes at " +
                                  eye.ToString("0.00", CultureInfo.InvariantCulture) + " m");
                report.AppendLine("Bones:  " + rig.bones.Count + "  (humanoid mapped: " + info.humanoid.Count + ")");
                report.AppendLine("PhysBones: " + (s.exportPhysBones
                    ? phys.chains.Count + " chains, " + phys.particles + " points, " + phys.colliders.Count + " colliders" +
                      (phys.left > 0 ? "  (" + phys.left + " of the avatar's " + phys.found + " PhysBones left out, see Notes)" : "")
                    : "switched off in the options"));
                report.AppendLine("Face:   " + (face.faceMesh == null ? "no mesh with blend shapes" : (face.visemes.Any(v => v.Count > 0) ? "lip sync, " : "no lip sync, ") +
                    (face.blinkShapes.Count > 0 ? "blinking, " : "no blinking, ") + (s.exportExpressions ? face.expressions.Count + (face.expressions.Count == 1 ? " expression" : " expressions") : "expressions switched off in the options")));
                report.AppendLine("Menu:   " + toggles.Summary());
                res.summary = report.ToString().TrimEnd();
                if (res.warnings.Count > 0)
                {
                    report.AppendLine();
                    report.AppendLine("Check these:");
                    foreach (var l in res.warnings) report.AppendLine("  " + l);
                }
                report.AppendLine();
                report.AppendLine("Meshes:");
                foreach (var mo in rig.meshes)
                {
                    var g = groups.FirstOrDefault(x => x.meshes.Contains(mo.nodeName));
                    report.AppendLine("  " + mo.nodeName + "  verts " + mo.mesh.vertexCount + ", morphs " + mo.morphCount + ", materials " +
                                      string.Join("/", mo.standIns.Select(m => m.name)) +
                                      (g != null ? "  [body group '" + g.name + "', default " + (g.defaultOn ? "on" : "off") + (g.by.Count > 0 ? ", switched by the menu" : "") + "]" : "  [always on]"));
                }
                var skipped = w.renderers.Where(e => !e.include).ToList();
                if (skipped.Count > 0)
                {
                    report.AppendLine("Not exported:");
                    foreach (var e in skipped) report.AppendLine("  " + e.path + (string.IsNullOrEmpty(e.note) ? "" : "  (" + e.note + ")"));
                }
                report.AppendLine();
                report.AppendLine("Materials:");
                foreach (var m in mats.Values.Union(inModel)) report.AppendLine("  " + m.name + ": " + m.summary);
                report.AppendLine();
                report.AppendLine("Face:");
                foreach (var l in face.log) report.AppendLine("  " + l);
                report.AppendLine("  Morphs exported: " + morphs.all.Count);
                if (res.notes.Count > 0)
                {
                    report.AppendLine();
                    report.AppendLine("Notes:");
                    foreach (var l in res.notes) report.AppendLine("  " + l);
                }
                if (!string.IsNullOrEmpty(runtimeNote)) { report.AppendLine(); report.AppendLine(runtimeNote); }

                res.report = report.ToString();
                res.reportPath = Path.Combine(assetsAbs, dir, s.modelName + "_export_report.txt");
                SboxIO.WriteText(res.reportPath, res.report);
                res.modelAssetPath = vmdlRel;
                res.dataAssetPath = dataRel;
                res.success = true;
                progress?.Invoke("Done", 1f);
            }
            catch (Exception e)
            {
                res.success = false;
                res.error = e.Message;
                res.report = report + "\nFAILED: " + e;
                Debug.LogException(e);
            }
            finally
            {
                if (rig != null)
                {
                    foreach (var mo in rig.meshes) if (mo.mesh != null) UnityEngine.Object.DestroyImmediate(mo.mesh);
                    foreach (var ph in rig.placeholders.Values.Concat(rig.swaps.Select(x => x.standIn))) if (ph != null) UnityEngine.Object.DestroyImmediate(ph);
                }
                if (previewOpen) EditorSceneManager.ClosePreviewScene(preview);
                built?.Dispose();
            }
            return res;
        }

        /// <summary>"a, b, c and 4 more"</summary>
        static string Names(IEnumerable<SboxMaterialOut> materials)
        {
            var names = materials.Select(m => m.name).ToList();
            return string.Join(", ", names.Take(8)) + (names.Count > 8 ? " and " + (names.Count - 8) + " more" : "");
        }

        // ---------------- body groups ----------------

        public sealed class BodyGroupDef
        {
            public string name;
            public bool defaultOn;
            public readonly List<string> meshes = new List<string>();
            /// <summary>Outputs of the avatar's animator that all have to be on for it to show. Empty for a part that's switched by hand.</summary>
            public List<int> by = new List<int>();
            /// <summary>And the part that has to be shown too: a piece of a mesh goes with the rest of it.</summary>
            public BodyGroupDef with;
            /// <summary>The model's body group it's in, and which of that group's choices shows it.</summary>
            public string group;
            public int choice;
        }

        /// <summary>A body group as the model has it: its choices, null for one that shows nothing. The first is how it starts.</summary>
        sealed class ModelGroup
        {
            public string name;
            public readonly List<BodyGroupDef> choices = new List<BodyGroupDef>();
        }

        /// <summary>
        /// Puts the parts into the model's body groups. s&box switches those with one number of 64 bits, one for every choice
        /// of every body group, so an on/off body group for each part is good for 32 parts at most (with more, two parts would
        /// share a bit). Then parts that start hidden share one body group, where each takes a single bit, and parts that start
        /// shown go without the choice that hides them: the foundation switches the bits themselves. That's done to the parts
        /// the menu switches first, as other tools can't switch such parts one by one anymore.
        /// </summary>
        static List<ModelGroup> Arrange(List<BodyGroupDef> parts, SboxRig rig, HashSet<string> leftOut, List<string> log)
        {
            const int Bits = 64;
            int Needed() => parts.Count + (parts.Any(p => !p.defaultOn) ? 1 : 0);
            if (Needed() > Bits)
            {
                // Too many even so. What the avatar's menu switches matters most, then what's big.
                int all = parts.Count;
                var size = rig.meshes.ToDictionary(m => m.nodeName, m => m.mesh.vertexCount);
                List<string> shown = new List<string>(), gone = new List<string>();
                foreach (var p in parts.OrderBy(p => p.by.Count == 0 ? 0 : p.with != null ? 1 : 2).ThenBy(p => p.meshes.Sum(m => size[m])).ToList())
                {
                    if (Needed() <= Bits) break;
                    parts.Remove(p);
                    foreach (var piece in parts.Where(x => x.with == p)) piece.with = null;
                    (p.defaultOn ? shown : gone).Add(p.name);
                    if (!p.defaultOn) leftOut.UnionWith(p.meshes);
                }
                log.Add(Warn + all + " parts can be switched, but s&box has room for about " + (Bits - 1) + " on one model." +
                        (shown.Count > 0 ? " These always show: " + string.Join(", ", shown) + "." : "") +
                        (gone.Count > 0 ? " These were left out: " + string.Join(", ", gone) + "." : "") +
                        " In the Parts tab, untick meshes you don't need, or give ones that belong together the same part name.");
            }
            for (int saving = 0; ; saving++)
            {
                var groups = new List<ModelGroup>();
                ModelGroup shared = null;
                foreach (var p in parts)
                {
                    bool save = saving == 2 || saving == 1 && p.by.Count > 0;
                    if (save && !p.defaultOn)
                    {
                        if (shared == null)
                        {
                            shared = new ModelGroup { name = "More" };
                            while (parts.Any(x => string.Equals(x.name, shared.name, StringComparison.OrdinalIgnoreCase))) shared.name += "_";
                            shared.choices.Add(null);
                            groups.Add(shared);
                        }
                        p.group = shared.name;
                        p.choice = shared.choices.Count;
                        shared.choices.Add(p);
                        continue;
                    }
                    var g = new ModelGroup { name = p.name };
                    p.group = p.name;
                    p.choice = p.defaultOn ? 0 : 1;
                    if (!p.defaultOn) g.choices.Add(null);
                    g.choices.Add(p);
                    if (p.defaultOn && !save) g.choices.Add(null);
                    groups.Add(g);
                }
                if (saving == 2 || groups.Sum(g => g.choices.Count) <= Bits) return groups;
            }
        }

        /// <summary>
        /// Eye height in export space. VRChat's view position is relative to the avatar root, but whether the
        /// root's scale applies differs between avatars in practice, so use the reading closest to the eyes.
        /// </summary>
        static float EyeHeight(SboxAvatarInfo info, SboxRig rig, Transform root, float height)
        {
            float? reference = null;
            var eyes = new[] { info.leftEye, info.rightEye,
                    info.humanoid.TryGetValue(HumanBodyBones.LeftEye, out var le) ? le : null,
                    info.humanoid.TryGetValue(HumanBodyBones.RightEye, out var re) ? re : null }
                .Where(t => t != null).Distinct().ToList();
            if (eyes.Count > 0) reference = eyes.Average(t => rig.rootInv.MultiplyPoint3x4(t.position).y);
            else if (info.humanoid.TryGetValue(HumanBodyBones.Head, out var head))
                reference = rig.rootInv.MultiplyPoint3x4(head.position).y + 0.07f * height / 1.6f;

            if (info.hasViewPosition)
            {
                var vp = info.viewPosition;
                float unscaled = rig.rootInv.MultiplyPoint3x4(root.position + root.rotation * vp).y;
                float scaled = rig.rootInv.MultiplyPoint3x4(root.TransformPoint(vp)).y;
                float pick = reference.HasValue && Mathf.Abs(scaled - reference.Value) < Mathf.Abs(unscaled - reference.Value) ? scaled : unscaled;
                if (pick > 0.2f * height && pick <= height * 1.02f) return pick;
            }
            return reference.HasValue ? Mathf.Min(reference.Value, height) : height * 0.92f;
        }

        /// <summary>
        /// The model's parts. What the avatar's menu switches follows the animator, and meshes it always switches together
        /// are one part; the others are switched by hand, by their body group names.
        /// </summary>
        static List<BodyGroupDef> BuildBodyGroups(SboxRig rig, SboxToggles toggles)
        {
            var list = new List<BodyGroupDef>();
            var names = new SboxNameTable();
            var byKey = new Dictionary<string, BodyGroupDef>(StringComparer.OrdinalIgnoreCase);
            string Wanted(SboxMeshOut mo) => string.IsNullOrWhiteSpace(mo.entry.group) ? mo.wholeName : mo.entry.group.Trim();
            var switched = new List<KeyValuePair<SboxMeshOut, List<int>>>();
            foreach (var mo in rig.meshes)
            {
                var by = toggles.Switches(mo.entry.renderer, out bool never);
                // (What stays hidden whatever the menu does can still be shown by hand.)
                if (never) by.Clear();
                bool byHand = mo.entry.toggle && by.Count == 0;
                by = by.Union(mo.cutBy).OrderBy(x => x).ToList();
                if (by.Count > 0) switched.Add(new KeyValuePair<SboxMeshOut, List<int>>(mo, by));
                if (!byHand) continue;
                var key = Wanted(mo);
                if (!byKey.TryGetValue(key, out var g))
                {
                    g = new BodyGroupDef { name = names.Take(SboxNames.Identifier(key, "Group")), defaultOn = mo.entry.defaultOn };
                    byKey[key] = g;
                    list.Add(g);
                }
                else g.defaultOn |= mo.entry.defaultOn;
                if (by.Count == 0) g.meshes.Add(mo.nodeName);
            }
            list.RemoveAll(g => g.meshes.Count == 0);

            var sets = switched.GroupBy(x =>
                string.Join(",", x.Value) + "|" + (x.Key.cutBy.Count > 0 && x.Key.entry.toggle && byKey.TryGetValue(Wanted(x.Key), out var p) && list.Contains(p) ? p.name : "")).ToList();
            // An outfit whose pieces have switches of their own is several parts, called after what switches them.
            string Called(IGrouping<string, KeyValuePair<SboxMeshOut, List<int>>> set, List<string> wanted)
            {
                var by = set.First().Value;
                if (wanted.Count > 1) return string.Join(" ", by.Select(toggles.Name));
                var others = sets.Where(x => x != set && x.Any(y => string.Equals(Wanted(y.Key), wanted[0], StringComparison.OrdinalIgnoreCase))).ToList();
                if (others.Count == 0 || set.Any(x => x.Key.cutBy.Count > 0)) return wanted[0];
                var own = by.Where(o => !others.All(x => x.First().Value.Contains(o))).ToList();
                return own.Count > 0 ? string.Join(" ", own.Select(toggles.Name)) : wanted[0];
            }
            foreach (var same in sets)
            {
                var by = same.First().Value;
                var part = list.FirstOrDefault(g => g.by.Count == 0 && g.name == same.Key.Substring(same.Key.IndexOf('|') + 1));
                var called = same.Select(x => Wanted(x.Key)).Distinct().ToList();
                var g2 = new BodyGroupDef
                {
                    name = names.Take(SboxNames.Identifier(Called(same, called), "Part")),
                    by = by,
                    with = part,
                    defaultOn = toggles.StartOn(by) && (part == null || part.defaultOn),
                };
                g2.meshes.AddRange(same.Select(x => x.Key.nodeName));
                list.Add(g2);
            }
            return list;
        }

        // ---------------- .vmdl ----------------

        static List<object> L(params object[] items) => new List<object>(items);

        static string BuildVmdl(string fbxRel, SboxRig rig, List<SboxMaterialOut> mats, SboxToggles toggles, List<ModelGroup> groups, HashSet<string> leftOut,
            SboxFace face, SboxMorphs morphs, SboxExportSettings settings)
        {
            var children = new List<object>();

            var remaps = mats.OrderBy(m => m.name)
                .Select(m => (object)new Kv3Object().Set("from", m.name + ".vmat").Set("to", m.vmatPath)).ToList();
            var materialGroups = L(new Kv3Object()
                .Set("_class", "DefaultMaterialGroup")
                .Set("remaps", remaps)
                .Set("use_global_default", false)
                .Set("global_default_material", ""));
            // The materials the menu can choose are skins of the model, so they're compiled, published and loaded with it.
            var chosen = rig.swaps.Select(x => toggles.animator.Outputs[x.output]).ToList();
            for (int i = 0; chosen.Any(o => i < o.Choices.Count); i++)
                materialGroups.Add(new Kv3Object()
                    .Set("_class", "MaterialGroup")
                    .Set("name", "menu_" + i)
                    .Set("remaps", chosen.Where(o => i < o.Choices.Count && o.Choices[i] != "")
                        .Select(o => (object)new Kv3Object().Set("from", o.Name).Set("to", o.Choices[i])).ToList()));
            children.Add(new Kv3Object().Set("_class", "MaterialGroupList").Set("children", materialGroups));

            var meshes = rig.meshes.Where(mo => !leftOut.Contains(mo.nodeName)).Select(mo => (object)new Kv3Object()
                .Set("_class", "RenderMeshFile")
                .Set("name", mo.nodeName)
                .Set("filename", fbxRel)
                .Set("import_translation", L(0f, 0f, 0f))
                .Set("import_rotation", L(0f, 0f, 0f))
                .Set("import_scale", 1f)
                .Set("align_origin_x_type", "None")
                .Set("align_origin_y_type", "None")
                .Set("align_origin_z_type", "None")
                .Set("parent_bone", "")
                .Set("import_filter", new Kv3Object()
                    .Set("exclude_by_default", true)
                    .Set("exception_list", L(mo.nodeName)))).ToList();
            children.Add(new Kv3Object().Set("_class", "RenderMeshList").Set("children", meshes));

            if (groups.Count > 0)
            {
                var bg = new List<object>();
                foreach (var g in groups)
                    bg.Add(new Kv3Object()
                        .Set("_class", "BodyGroup")
                        .Set("name", g.name)
                        // (ModelDoc calls a choice what its first mesh is called, so the .vrcav says which one a part is by its number.)
                        .Set("children", g.choices.Select(c => (object)new Kv3Object().Set("_class", "BodyGroupChoice")
                            .Set("meshes", c != null ? c.meshes.Cast<object>().ToList() : new List<object>())).ToList())
                        .Set("hidden_in_tools", false));
                children.Add(new Kv3Object().Set("_class", "BodyGroupList").Set("children", bg));
            }

            var anims = new List<object>
            {
                new Kv3Object()
                    .Set("_class", "AnimBindPose")
                    .Set("name", "bindPose_internal")
                    .Set("activity_name", "")
                    .Set("activity_weight", 1)
                    .Set("weight_list_name", "")
                    .Set("fade_in_time", 0.2f)
                    .Set("fade_out_time", 0.2f)
                    .Set("looping", false)
                    .Set("delta", false)
                    .Set("worldSpace", false)
                    .Set("hidden", false)
                    .Set("anim_markup_ordered", false)
                    .Set("disable_compression", false)
                    .Set("disable_interpolation", false)
                    .Set("enable_scale", false)
                    .Set("frame_count", 1)
                    .Set("frame_rate", 30)
            };
            for (int i = 0; i < 15; i++)
            {
                var weights = face.visemes[i]
                    .Select(kv => new { m = morphs.Get(face.faceMesh, kv.Key)?.name, w = kv.Value })
                    .Where(x => x.m != null && rig.meshes.Any(mo => mo.mesh.GetBlendShapeIndex(x.m) >= 0))
                    .Select(x => (object)new Kv3Object().Set("morph", x.m).Set("weight", x.w)).ToList();
                anims.Add(new Kv3Object()
                    .Set("_class", "MorphFrame")
                    .Set("name", SboxFace.SboxVisemes[i])
                    .Set("note", "VRChat viseme " + SboxFace.VrcVisemes[i])
                    .Set("activity_name", "")
                    .Set("activity_weight", 1)
                    .Set("weight_list_name", "")
                    .Set("fade_in_time", 0.2f)
                    .Set("fade_out_time", 0.2f)
                    .Set("looping", false)
                    .Set("delta", false)
                    .Set("worldSpace", false)
                    .Set("hidden", false)
                    .Set("anim_markup_ordered", false)
                    .Set("disable_compression", false)
                    .Set("enable_scale", false)
                    .Set("morph_weights", weights));
            }
            children.Add(new Kv3Object().Set("_class", "AnimationList").Set("children", anims).Set("default_root_bone_name", ""));

            // ModelDoc leaves out bones no mesh is weighted to. Some avatars' arms and legs are like that (only their twist
            // bones have weights), and those are the bones the player's animation moves. So these are marked to stay. (The list
            // could also keep all bones at once, as s&box's own bodies do, but then every bone counts for every mesh, and there's
            // only room for 65,536 of those: see SboxRigBuilder.KeepOwnBones.)
            children.Add(new Kv3Object()
                .Set("_class", "BoneMarkupList")
                .Set("children", rig.looseBones.Select(b => (object)new Kv3Object()
                    .Set("_class", "BoneMarkup")
                    .Set("target_bone", b)
                    .Set("ignore_Translation", false)
                    .Set("ignore_rotation", false)
                    .Set("do_not_discard", true)).ToList())
                .Set("bone_cull_type", "All"));

            children.Add(new Kv3Object()
                .Set("_class", "ModelModifierList")
                .Set("children", L(new Kv3Object()
                    .Set("_class", "ModelModifier_ScaleAndMirror")
                    .Set("note", "Unity's FBX exporter writes centimetres; 0.3937 converts to inches like the citizen human.")
                    .Set("scale", 0.3937f)
                    .Set("mirror_x", false)
                    .Set("mirror_y", false)
                    .Set("mirror_z", false)
                    .Set("flip_bone_forward", false)
                    .Set("swap_left_and_right_bones", false))));

            var rootNode = new Kv3Object()
                .Set("_class", "RootNode")
                .Set("children", children)
                .Set("model_archetype", "")
                .Set("primary_associated_entity", "")
                // s&box only builds a model's viseme table (lip sync) when the model has an anim graph. The avatar
                // renderer never runs it (the pose is retargeted), so any graph will do.
                .Set("anim_graph_name", settings.animGraph ?? "")
                .Set("base_model_name", "");
            return new Kv3Object().Set("rootNode", rootNode).ToDocument();
        }

        // ---------------- .vrcav ----------------

        static string BuildAvatarData(SboxExportSettings s, string vmdlRel, SboxAvatarInfo info, SboxRig rig, SboxFace face,
            SboxMorphs morphs, SboxToggles toggles, List<BodyGroupDef> groups, float height, float eye, SboxPhysBones.Output phys)
        {
            var exportedMorphs = new HashSet<string>(rig.meshes.SelectMany(mo =>
                Enumerable.Range(0, mo.mesh.blendShapeCount).Select(i => mo.mesh.GetBlendShapeName(i))));
            var used = morphs.all.Where(m => exportedMorphs.Contains(m.name)).OrderBy(m => m.name).ToList();

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"Model\": ").Append(SboxIO.Json(vmdlRel)).Append(",\n");
            sb.Append("  \"Title\": ").Append(SboxIO.Json(s.title)).Append(",\n");
            sb.Append("  \"HeightMeters\": ").Append(SboxIO.JsonFloat(height)).Append(",\n");
            sb.Append("  \"EyeHeightMeters\": ").Append(SboxIO.JsonFloat(eye)).Append(",\n");

            var bones = info.humanoid
                .Where(kv => rig.BoneName(kv.Value) != null)
                .OrderBy(kv => (int)kv.Key)
                .Select(kv => "    { \"Humanoid\": " + SboxIO.Json(kv.Key.ToString()) + ", \"Bone\": " + SboxIO.Json(rig.BoneName(kv.Value)) + " }");
            sb.Append("  \"Bones\": [\n").Append(string.Join(",\n", bones)).Append("\n  ],\n");

            var blink = face.blinkShapes.Select(x => morphs.Get(face.faceMesh, x)?.name).Where(m => m != null && exportedMorphs.Contains(m)).Distinct()
                .Select(SboxIO.Json);
            sb.Append("  \"BlinkMorphs\": [ ").Append(string.Join(", ", blink)).Append(" ],\n");

            // Kept shapes that were not at zero in the editor start at that weight in s&box too.
            var defaults = new List<string>();
            foreach (var m in used)
            {
                float w = CurrentWeight(m.mesh, m.shape);
                if (!float.IsNaN(w) && Mathf.Abs(w) > 0.001f)
                    defaults.Add("    { \"Name\": " + SboxIO.Json(m.name) + ", \"Weight\": " + SboxIO.JsonFloat(w) + " }");
            }
            sb.Append("  \"DefaultMorphs\": [").Append(defaults.Count > 0 ? "\n" + string.Join(",\n", defaults) + "\n  " : " ").Append("],\n");

            var exprs = new List<string>();
            foreach (var e in face.expressions)
            {
                var shown = morphs.Of(e).Where(x => exportedMorphs.Contains(x.Key.name))
                    .Select(x => "{ \"Name\": " + SboxIO.Json(x.Key.name) + ", \"Weight\": " + SboxIO.JsonFloat(x.Value) + " }").ToList();
                if (shown.Count == 0) continue;
                // One that a hand sign shows in VRChat is left to the avatar's animator, if that shows the same face.
                int sign = toggles.Gesture(e, face.faceMesh, out int hand, out int press);
                exprs.Add("    {\n      \"Name\": " + SboxIO.Json(e.name) + ",\n      \"AllowBlink\": " + (e.allowBlink ? "true" : "false") +
                         (sign > 0 ? ",\n      \"Gesture\": [ " + hand + ", " + sign + ", " + press + " ]" : "") +
                         ",\n      \"Morphs\": [ " + string.Join(", ", shown) + " ]\n    }");
            }
            sb.Append("  \"Expressions\": [").Append(exprs.Count > 0 ? "\n" + string.Join(",\n", exprs) + "\n  " : " ").Append("],\n");

            var bg = groups.Select(g => "    { \"Name\": " + SboxIO.Json(g.name) + ", \"DefaultOn\": " + (g.defaultOn ? "true" : "false") +
                                        (g.by.Count > 0 ? ", \"By\": [ " + string.Join(", ", g.by) + " ]" : "") + (g.with != null ? ", \"With\": " + SboxIO.Json(g.with.name) : "") +
                                        (g.group != g.name ? ", \"Group\": " + SboxIO.Json(g.group) + ", \"Choice\": " + g.choice : "") + " }");
            sb.Append("  \"BodyGroups\": [").Append(groups.Count > 0 ? "\n" + string.Join(",\n", bg) + "\n  " : " ").Append("],\n");

            var names = used.Select(m => "    { \"Morph\": " + SboxIO.Json(m.name) + ", \"Original\": " + SboxIO.Json(m.shape) + " }").ToList();
            sb.Append("  \"MorphNames\": [").Append(names.Count > 0 ? "\n" + string.Join(",\n", names) + "\n  " : " ").Append("],\n");

            // PhysBones: chains of points in model space (inches) and colliders, read by the runtime's simulation.
            sb.Append("  \"PhysBones\": [").Append(phys.chains.Count > 0 ? "\n" + string.Join(",\n", phys.chains) + "\n  " : " ").Append("],\n");
            sb.Append("  \"PhysBoneColliders\": [").Append(phys.colliders.Count > 0 ? "\n" + string.Join(",\n", phys.colliders) + "\n  " : " ").Append("],\n");

            // The avatar's menu and what it switches, and the animations that run by themselves, for the foundation to play.
            if (toggles.animator != null)
            {
                var moved = used.Where(m => m.output >= 0).Select(m => "    { \"Name\": " + SboxIO.Json(m.name) + ", \"Out\": " + m.output + ", \"Scale\": " +
                    SboxAnimatorJson.Number(1f / SboxFace.Full(m.mesh.sharedMesh, m.mesh.sharedMesh.GetBlendShapeIndex(m.shape))) + " }").ToList();
                sb.Append("  \"AnimatedMorphs\": [").Append(moved.Count > 0 ? "\n" + string.Join(",\n", moved) + "\n  " : " ").Append("],\n");
                var turned = toggles.WriteBones(rig);
                sb.Append("  \"AnimatedBones\": [").Append(turned.Count > 0 ? "\n" + string.Join(",\n", turned) + "\n  " : " ").Append("],\n");
                sb.Append("  \"Menu\": ").Append(toggles.WriteMenu(toggles.OwnBlink(face.faceMesh, face.blinkShapes))).Append(",\n");
                sb.Append("  \"Animator\": ").Append(SboxAnimatorJson.Write(toggles.animator, "  ")).Append(",\n");
            }

            sb.Append("  \"ExporterVersion\": ").Append(SboxIO.Json(Version)).Append(",\n");
            sb.Append("  \"__references\": [],\n");
            sb.Append("  \"__version\": 0\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        static float CurrentWeight(SkinnedMeshRenderer smr, string shape)
        {
            if (smr == null || smr.sharedMesh == null) return float.NaN;
            int i = smr.sharedMesh.GetBlendShapeIndex(shape);
            return i < 0 ? float.NaN : SboxFace.Shown(smr.sharedMesh, i, smr.GetBlendShapeWeight(i));
        }
    }
}
