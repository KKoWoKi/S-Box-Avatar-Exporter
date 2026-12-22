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
        public const string Version = "0.4.1";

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
                SboxExportSettings w = null;
                if (s.applyBuildTools)
                {
                    progress?.Invoke("Running the avatar's build tools (Modular Avatar, VRCFury...)", 0.04f);
                    built = SboxBuildTools.Build(s.avatarRoot, s.renderers);
                    if (built.root != null) w = s.With(built.root, built.entries);
                }
                if (w == null)
                {
                    w = s.With(s.avatarRoot, s.renderers.Select(e => e.Copy()).ToList());
                    // An outfit's own armature follows the body only once a build tool merges it.
                    foreach (var e in w.renderers.Where(e => e.include && e.mergedBy != ""))
                    {
                        e.include = false;
                        e.note = "outfit: " + e.mergedBy + " merges it only when the build tools run";
                    }
                }
                if (!w.renderers.Any(e => e.include && e.renderer != null)) throw new Exception("No meshes left to export.");

                var info = SboxAvatarInfo.Read(w.avatarRoot);
                if (!info.humanoid.ContainsKey(HumanBodyBones.Hips))
                    log.Add(Warn + "The avatar has no humanoid rig, so it can't walk or hold anything in s&box. Set its model's Rig to Humanoid in Unity's import settings.");
                foreach (var e in w.renderers)
                    if (e.include && e.renderer is SkinnedMeshRenderer own && !info.UsesMainArmature(own))
                        log.Add(Warn + e.path + " is on an armature of its own that nothing merged into the avatar's, so it won't move with the body.");

                progress?.Invoke("Reading face data", 0.08f);
                var exportedSmrs = w.renderers.Where(e => e.include && e.renderer is SkinnedMeshRenderer)
                    .Select(e => (SkinnedMeshRenderer)e.renderer).ToList();
                var face = SboxFace.Analyze(info, w, exportedSmrs);

                // Morph names are global per original blend shape name (s&box morphs are per model).
                var morphMap = new Dictionary<string, string>();
                var morphTable = new SboxNameTable(false);
                int anonymous = 0;
                Func<string, string> morphName = orig =>
                {
                    if (string.IsNullOrEmpty(orig)) return null;
                    if (morphMap.TryGetValue(orig, out var n)) return n;
                    n = morphTable.Take(SboxNames.Morph(orig) ?? "Morph" + (++anonymous));
                    morphMap[orig] = n;
                    return n;
                };
                foreach (var v in face.visemes) foreach (var kv in v) morphName(kv.Key);
                foreach (var b in face.blinkShapes) morphName(b);
                foreach (var e in face.expressions) foreach (var kv in e.shapes) morphName(kv.Key);

                progress?.Invoke("Rebuilding skeleton and meshes", 0.15f);
                preview = EditorSceneManager.NewPreviewScene();
                previewOpen = true;
                rig = SboxRigBuilder.Build(info, w, face, morphName, preview, s.modelName);
                if (rig.meshes.Count == 0) throw new Exception("Nothing to export (no mesh had a usable material).");
                var groups = BuildBodyGroups(rig);
                // The model's body groups are switched with one 64-bit mask, one bit for each on/off part.
                if (groups.Count > 64)
                    log.Add(Warn + groups.Count + " parts (body groups), but s&box can switch only 64. Give meshes that " +
                            "switch together the same Body group name, or leave some out.");
                var partOfMesh = new Dictionary<string, string>();
                foreach (var g in groups) foreach (var m in g.meshes) partOfMesh[m] = g.name;
                var partsShown = new HashSet<string>(groups.Where(g => g.defaultOn).Select(g => g.name));
                var phys = s.exportPhysBones ? SboxPhysBones.Collect(info, rig, partOfMesh, partsShown) : new SboxPhysBones.Output();

                string assetsAbs = Path.Combine(s.sboxProjectPath, "Assets");
                string dir = s.AssetDir;
                string matDir = dir + "/materials";
                string fbxRel = dir + "/" + s.modelName + ".fbx";
                string vmdlRel = dir + "/" + s.modelName + ".vmdl";
                string dataRel = dir + "/" + s.modelName + ".vrcav";

                progress?.Invoke("Writing FBX", 0.4f);
                var fbxAbs = Path.Combine(assetsAbs, fbxRel);
                Directory.CreateDirectory(Path.GetDirectoryName(fbxAbs));
                if (!SboxFbx.Export(fbxAbs, rig.exportRoot, out var fbxError, out var binary)) throw new Exception(fbxError);

                progress?.Invoke("Converting materials and textures", 0.55f);
                var cache = new Dictionary<string, string>();
                var mats = new Dictionary<Material, SboxMaterialOut>();
                foreach (var kv in rig.placeholders)
                    mats[kv.Key] = SboxMaterialExporter.Export(kv.Key, kv.Value.name, s, assetsAbs, matDir, cache);
                foreach (var g in mats.Values.Where(m => m.unknownShader != null).GroupBy(m => m.unknownShader))
                    log.Add("Shader '" + g.Key + "' isn't one the exporter knows. Only the main texture, colour, normal map and emission came along for " + Names(g) + ".");
                var white = mats.Values.Where(m => m.washesOut).ToList();
                if (white.Count > 0)
                    log.Add(Warn + "Glowing white all over, so the texture may not show in s&box: " + Names(white) +
                            ". If it doesn't look like that in Unity, switch the material's emission off there and export again.");
                // The material that hides the player's own body is used by the foundation's scripts.
                if (foundation) SboxMaterialExporter.WriteInvisibleMaterial(assetsAbs, s.SharedDir);

                progress?.Invoke("Writing model and avatar data", 0.85f);
                SboxIO.WriteText(Path.Combine(assetsAbs, vmdlRel), BuildVmdl(fbxRel, rig, mats, groups, face, morphName, s));

                // Heights (metres, export space: the avatar root is the floor).
                float height = Mathf.Max(0.1f, rig.topY);
                float eye;
                var root = info.root.transform;
                eye = EyeHeight(info, rig, root, height);

                SboxIO.WriteText(Path.Combine(assetsAbs, dataRel),
                    BuildAvatarData(w, vmdlRel, info, rig, face, morphName, morphMap, groups, height, eye, phys));

                string runtimeNote = "";
                if (addon)
                    runtimeNote = "Avatar add-on project: only the avatar was written. The VRC Avatar Foundation add-on brings the scripts.\n" +
                                  "Next: open the project in s&box and publish it to the Steam Workshop (README.txt in the project says how).";
                else if (foundation)
                    runtimeNote = "VRC Avatar Foundation project: its scripts were left as they are, and no code was copied.\n" +
                                  "This avatar is now part of the foundation's Workshop upload. To share it on its own, use New avatar add-on... and export there.";
                else
                    runtimeNote = "Not an avatar add-on or the VRC Avatar Foundation: only the avatar was written, and nothing in this project wears it.\n" +
                                  "Avatars are worn in s&box Sandbox with the VRC Avatar Foundation add-on. To share this one, use New avatar add-on... and export there.";

                // ---- report ----
                var buildLog = built != null ? built.log : new List<string>();
                foreach (var l in buildLog.Concat(info.notes).Concat(rig.log).Concat(log).Concat(phys.log).Distinct())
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
                                      string.Join("/", mo.sourceMaterials.Select(m => rig.placeholders[m].name)) +
                                      (g != null ? "  [body group '" + g.name + "', default " + (g.defaultOn ? "on" : "off") + "]" : "  [always on]"));
                }
                var skipped = w.renderers.Where(e => !e.include).ToList();
                if (skipped.Count > 0)
                {
                    report.AppendLine("Not exported:");
                    foreach (var e in skipped) report.AppendLine("  " + e.path + (string.IsNullOrEmpty(e.note) ? "" : "  (" + e.note + ")"));
                }
                report.AppendLine();
                report.AppendLine("Materials:");
                foreach (var m in mats.Values) report.AppendLine("  " + m.name + ": " + m.summary);
                report.AppendLine();
                report.AppendLine("Face:");
                foreach (var l in face.log) report.AppendLine("  " + l);
                report.AppendLine("  Morphs exported: " + morphMap.Count);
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
                    foreach (var ph in rig.placeholders.Values) if (ph != null) UnityEngine.Object.DestroyImmediate(ph);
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

        static List<BodyGroupDef> BuildBodyGroups(SboxRig rig)
        {
            var list = new List<BodyGroupDef>();
            var names = new SboxNameTable();
            var byKey = new Dictionary<string, BodyGroupDef>(StringComparer.OrdinalIgnoreCase);
            foreach (var mo in rig.meshes)
            {
                if (!mo.entry.toggle) continue;
                var key = string.IsNullOrWhiteSpace(mo.entry.group) ? mo.wholeName : mo.entry.group.Trim();
                if (!byKey.TryGetValue(key, out var g))
                {
                    g = new BodyGroupDef { name = names.Take(SboxNames.Identifier(key, "Group")), defaultOn = mo.entry.defaultOn };
                    byKey[key] = g;
                    list.Add(g);
                }
                else g.defaultOn |= mo.entry.defaultOn;
                g.meshes.Add(mo.nodeName);
            }
            return list;
        }

        // ---------------- .vmdl ----------------

        static List<object> L(params object[] items) => new List<object>(items);

        static string BuildVmdl(string fbxRel, SboxRig rig, Dictionary<Material, SboxMaterialOut> mats, List<BodyGroupDef> groups,
            SboxFace face, Func<string, string> morphName, SboxExportSettings settings)
        {
            var children = new List<object>();

            var remaps = mats.Values.OrderBy(m => m.name)
                .Select(m => (object)new Kv3Object().Set("from", m.name + ".vmat").Set("to", m.vmatPath)).ToList();
            children.Add(new Kv3Object()
                .Set("_class", "MaterialGroupList")
                .Set("children", L(new Kv3Object()
                    .Set("_class", "DefaultMaterialGroup")
                    .Set("remaps", remaps)
                    .Set("use_global_default", false)
                    .Set("global_default_material", ""))));

            var meshes = rig.meshes.Select(mo => (object)new Kv3Object()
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
                {
                    // ModelDoc names choices after their first mesh ("" when empty): the runtime finds "on" by its mesh mask.
                    var on = new Kv3Object().Set("_class", "BodyGroupChoice").Set("meshes", g.meshes.Cast<object>().ToList());
                    var off = new Kv3Object().Set("_class", "BodyGroupChoice").Set("meshes", new List<object>());
                    // Choice 0 is the model's default, so put the avatar's starting state first.
                    bg.Add(new Kv3Object()
                        .Set("_class", "BodyGroup")
                        .Set("name", g.name)
                        .Set("children", g.defaultOn ? L(on, off) : L(off, on))
                        .Set("hidden_in_tools", false));
                }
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
                    .Select(kv => new { m = morphName(kv.Key), w = kv.Value })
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
            // bones have weights), and those are the bones the player's animation moves. s&box's own bodies keep all too.
            children.Add(new Kv3Object()
                .Set("_class", "BoneMarkupList")
                .Set("children", new List<object>())
                .Set("bone_cull_type", "None"));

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
            Func<string, string> morphName, Dictionary<string, string> morphMap, List<BodyGroupDef> groups, float height, float eye,
            SboxPhysBones.Output phys)
        {
            var exportedMorphs = new HashSet<string>(rig.meshes.SelectMany(mo =>
                Enumerable.Range(0, mo.mesh.blendShapeCount).Select(i => mo.mesh.GetBlendShapeName(i))));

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

            var blink = face.blinkShapes.Select(morphName).Where(m => m != null && exportedMorphs.Contains(m)).Distinct()
                .Select(SboxIO.Json);
            sb.Append("  \"BlinkMorphs\": [ ").Append(string.Join(", ", blink)).Append(" ],\n");

            // Kept shapes that were not at zero in the editor start at that weight in s&box too.
            var defaults = new List<string>();
            foreach (var kv in morphMap.OrderBy(k => k.Value))
            {
                if (!exportedMorphs.Contains(kv.Value)) continue;
                float w = CurrentWeight(face.faceMesh, kv.Key);
                if (float.IsNaN(w))
                    foreach (var e in s.renderers.Where(x => x.include && x.renderer is SkinnedMeshRenderer))
                    {
                        w = CurrentWeight((SkinnedMeshRenderer)e.renderer, kv.Key);
                        if (!float.IsNaN(w)) break;
                    }
                if (!float.IsNaN(w) && Mathf.Abs(w) > 0.001f)
                    defaults.Add("    { \"Name\": " + SboxIO.Json(kv.Value) + ", \"Weight\": " + SboxIO.JsonFloat(w) + " }");
            }
            sb.Append("  \"DefaultMorphs\": [").Append(defaults.Count > 0 ? "\n" + string.Join(",\n", defaults) + "\n  " : " ").Append("],\n");

            var exprs = new List<string>();
            foreach (var e in face.expressions)
            {
                var morphs = e.shapes
                    .Select(kv => new { m = morphName(kv.Key), w = kv.Value })
                    .Where(x => x.m != null && exportedMorphs.Contains(x.m))
                    .Select(x => "{ \"Name\": " + SboxIO.Json(x.m) + ", \"Weight\": " + SboxIO.JsonFloat(x.w) + " }").ToList();
                if (morphs.Count == 0) continue;
                exprs.Add("    {\n      \"Name\": " + SboxIO.Json(e.name) + ",\n      \"AllowBlink\": " + (e.allowBlink ? "true" : "false") +
                         ",\n      \"Morphs\": [ " + string.Join(", ", morphs) + " ]\n    }");
            }
            sb.Append("  \"Expressions\": [").Append(exprs.Count > 0 ? "\n" + string.Join(",\n", exprs) + "\n  " : " ").Append("],\n");

            var bg = groups.Select(g => "    { \"Name\": " + SboxIO.Json(g.name) + ", \"DefaultOn\": " + (g.defaultOn ? "true" : "false") + " }");
            sb.Append("  \"BodyGroups\": [").Append(groups.Count > 0 ? "\n" + string.Join(",\n", bg) + "\n  " : " ").Append("],\n");

            var names = morphMap.Where(kv => exportedMorphs.Contains(kv.Value)).OrderBy(kv => kv.Value)
                .Select(kv => "    { \"Morph\": " + SboxIO.Json(kv.Value) + ", \"Original\": " + SboxIO.Json(kv.Key) + " }").ToList();
            sb.Append("  \"MorphNames\": [").Append(names.Count > 0 ? "\n" + string.Join(",\n", names) + "\n  " : " ").Append("],\n");

            // PhysBones: chains of points in model space (inches) and colliders, read by the runtime's simulation.
            sb.Append("  \"PhysBones\": [").Append(phys.chains.Count > 0 ? "\n" + string.Join(",\n", phys.chains) + "\n  " : " ").Append("],\n");
            sb.Append("  \"PhysBoneColliders\": [").Append(phys.colliders.Count > 0 ? "\n" + string.Join(",\n", phys.colliders) + "\n  " : " ").Append("],\n");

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
