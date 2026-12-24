using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SboxExport
{
    /// <summary>
    /// Command line entry:
    /// Unity.exe -batchmode -projectPath ... -executeMethod SboxExport.SboxAvatarExporterBatch.Run
    ///   -sboxScene Assets/My.unity -sboxAvatar "Avatar Name" -sboxProject "C:/path/to/sbox/project"
    ///   [-sboxName mayo] [-sboxTitle "Mayo"] [-sboxConfig overrides.json] [-sboxDiag report.txt] [-sboxDiagOnly]
    ///   [-sboxNewAddon "C:/folder/for/projects" [-sboxOrg myorg]] [-sboxNoBuildTools]
    /// -sboxNewAddon makes an avatar add-on project (for the Steam Workshop) in that folder, or uses the one already
    /// there, and exports into it instead of -sboxProject.
    /// -sboxNoBuildTools exports the avatar as it is in the scene, without running its build tools (Modular Avatar,
    /// VRCFury...) on a copy first; outfits on their own armature are then left out.
    /// </summary>
    public static class SboxAvatarExporterBatch
    {
        /// <summary>
        /// Starts on the editor's next update: some build tools finish setting up there (Modular Avatar edits the SDK's
        /// list of build steps from a delayed call), as they have in an open editor long before anyone exports.
        /// </summary>
        public static void Run()
        {
            if (Environment.GetCommandLineArgs().Contains("-quit"))
            {
                // Unity would close before that update comes, and look as if all went well.
                Debug.LogError("[s&box exporter] Nothing exported: leave out -quit. Unity closes by itself when the export is done.");
                EditorApplication.Exit(1);
                return;
            }
            EditorApplication.delayCall += RunNow;
        }

        static void RunNow()
        {
            int code = 0;
            try
            {
                var args = Environment.GetCommandLineArgs();
                string scene = Arg(args, "-sboxScene");
                string avatar = Arg(args, "-sboxAvatar");
                string project = Arg(args, "-sboxProject");
                string diagPath = Arg(args, "-sboxDiag");
                bool diagOnly = args.Contains("-sboxDiagOnly");

                if (!string.IsNullOrEmpty(scene)) EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
                var root = FindAvatar(avatar);
                if (root == null) throw new Exception("Avatar '" + avatar + "' not found in the open scene.");

                var s = new SboxExportSettings
                {
                    avatarRoot = root,
                    sboxProjectPath = project ?? "",
                    modelName = Arg(args, "-sboxName") ?? root.name,
                    title = Arg(args, "-sboxTitle") ?? "",
                    applyBuildTools = !args.Contains("-sboxNoBuildTools"),
                };
                var info = SboxAvatarInfo.Read(root);
                s.renderers = info.ScanRenderers();

                var cfgPath = Arg(args, "-sboxConfig");
                if (!string.IsNullOrEmpty(cfgPath)) ApplyConfig(s, JsonUtility.FromJson<SboxBatchConfig>(File.ReadAllText(cfgPath)));

                if (!string.IsNullOrEmpty(diagPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(diagPath)));
                    File.WriteAllText(diagPath, Diagnose(info, s), new UTF8Encoding(false));
                    Debug.Log("[s&box exporter] diagnostics written to " + diagPath);
                }
                if (diagOnly) { EditorApplication.Exit(0); return; }

                var addonParent = Arg(args, "-sboxNewAddon");
                if (!string.IsNullOrEmpty(addonParent))
                {
                    var ident = SboxAddonProject.Ident(SboxNames.File(s.modelName, "avatar"));
                    var folder = Path.Combine(addonParent, ident).Replace('\\', '/');
                    if (!SboxAddonProject.IsAvatarAddon(folder))
                        SboxAddonProject.Create(folder, ident, string.IsNullOrEmpty(s.title) ? root.name : s.title, Arg(args, "-sboxOrg"));
                    s.sboxProjectPath = folder;
                    Debug.Log("[s&box exporter] avatar add-on project: " + folder);
                }

                var res = SboxAvatarExporter.Export(s, (msg, p) => Debug.Log("[s&box exporter] " + msg));
                Debug.Log("[s&box exporter] " + (res.success ? "OK" : "FAILED: " + res.error) + "\n" + res.report);
                code = res.success ? 0 : 2;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                code = 1;
            }
            EditorApplication.Exit(code);
        }

        static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        public static GameObject FindAvatar(string nameOrPath)
        {
            if (string.IsNullOrEmpty(nameOrPath)) return null;
            var candidates = new List<GameObject>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (!sc.isLoaded) continue;
                foreach (var go in sc.GetRootGameObjects())
                    foreach (var t in go.GetComponentsInChildren<Transform>(true))
                        if (t.name == nameOrPath || SboxIO.RelativePath(null, t) == nameOrPath) candidates.Add(t.gameObject);
            }
            return candidates.OrderByDescending(g => g.activeInHierarchy)
                .ThenByDescending(g => g.GetComponents<Component>().Any(c => c != null && c.GetType().Name == "VRCAvatarDescriptor"))
                .FirstOrDefault();
        }

        static bool Match(SboxRendererEntry e, string[] patterns) =>
            patterns != null && patterns.Any(p => !string.IsNullOrEmpty(p) &&
                (e.path == p || e.renderer.name == p || (p.EndsWith("*") && e.path.StartsWith(p.TrimEnd('*')))));

        static void ApplyConfig(SboxExportSettings s, SboxBatchConfig c)
        {
            if (c == null) return;
            foreach (var e in s.renderers)
            {
                if (Match(e, c.include)) e.include = true;
                if (Match(e, c.exclude)) e.include = false;
                if (Match(e, c.alwaysOn)) { e.toggle = false; e.defaultOn = true; }
                if (Match(e, c.defaultOn)) { e.toggle = true; e.defaultOn = true; }
                if (Match(e, c.defaultOff)) { e.toggle = true; e.defaultOn = false; }
            }
            if (c.groups != null)
                foreach (var g in c.groups)
                    foreach (var e in s.renderers)
                        if (Match(e, g.paths)) { e.group = g.name; e.toggle = true; }
            s.keepAllBlendShapes = c.keepAllBlendShapes;
            s.unlit = c.unlit;
            s.recalculateNormals = c.recalculateNormals;
            if (c.noMenu) s.exportMenu = false;
            if (c.menuLeftOut != null) s.menuLeftOut.AddRange(c.menuLeftOut);
            if (c.menuStart != null) s.menuStart.AddRange(c.menuStart);
            if (c.roughness >= 0) s.roughness = c.roughness;
            if (c.maxTextureSize > 0) s.maxTextureSize = c.maxTextureSize;
            if (!string.IsNullOrEmpty(c.blinkShapes)) s.blinkShapes = c.blinkShapes;
            if (!string.IsNullOrEmpty(c.title)) s.title = c.title;
            // JsonUtility turns a missing string into "", so "" keeps the default and "none" removes the graph.
            if (!string.IsNullOrEmpty(c.animGraph)) s.animGraph = c.animGraph == "none" ? "" : c.animGraph;
        }

        /// <summary>Human readable dump of what the exporter sees. Handy before a first export.</summary>
        public static string Diagnose(SboxAvatarInfo info, SboxExportSettings s)
        {
            var sb = new StringBuilder();
            var root = info.root.transform;
            sb.AppendLine("Avatar: " + info.root.name + "  active=" + info.root.activeInHierarchy + "  pos=" + root.position + " rot=" + root.rotation.eulerAngles + " scale=" + root.lossyScale);
            sb.AppendLine("Armature root: " + (info.armatureRoot ? SboxIO.RelativePath(root, info.armatureRoot) : "(none)"));
            sb.AppendLine("Humanoid bones: " + info.humanoid.Count);
            foreach (var kv in info.humanoid.OrderBy(k => (int)k.Key))
                sb.AppendLine("  " + kv.Key + " = " + SboxIO.RelativePath(root, kv.Value) + "  scale=" + kv.Value.lossyScale.ToString("F3"));
            sb.AppendLine("Descriptor: " + (info.descriptor ? "yes" : "no") + "  lipSync=" + info.lipSync + "  visemeMesh=" +
                          (info.visemeMesh ? SboxIO.RelativePath(root, info.visemeMesh.transform) : "-") + "  mouthOpen='" + info.mouthOpenShape + "'");
            sb.AppendLine("  visemes: " + string.Join(", ", info.visemeShapes));
            sb.AppendLine("  view position: " + info.viewPosition.ToString("F3") + "  eyelidType=" + info.eyelidType + "  eyelidMesh=" +
                          (info.eyelidMesh ? info.eyelidMesh.name : "-") + "  eyelidShapes=" + string.Join(",", info.eyelidShapes));
            sb.AppendLine("  eyes: " + (info.leftEye ? info.leftEye.name : "-") + " / " + (info.rightEye ? info.rightEye.name : "-"));
            sb.AppendLine("FX controllers: " + info.fx.Count);
            foreach (var fx in info.fx)
            {
                var clips = fx.controller.animationClips.Where(c => c != null).Distinct().ToList();
                sb.AppendLine("  " + fx.origin + ": " + clips.Count + " clips");
                foreach (var c in clips)
                {
                    var b = AnimationUtility.GetCurveBindings(c);
                    int shapes = b.Count(x => x.propertyName.StartsWith("blendShape."));
                    int toggles = b.Count(x => x.propertyName == "m_IsActive");
                    sb.AppendLine("    " + c.name + "  (shapes " + shapes + ", toggles " + toggles + ", other " + (b.Length - shapes - toggles) + ")");
                }
            }
            foreach (var n in info.notes) sb.AppendLine("NOTE: " + n);

            sb.AppendLine();
            sb.AppendLine("Renderers: " + s.renderers.Count);
            foreach (var e in s.renderers)
            {
                var smr = e.renderer as SkinnedMeshRenderer;
                Mesh mesh = smr != null ? smr.sharedMesh : e.renderer.GetComponent<MeshFilter>() ? e.renderer.GetComponent<MeshFilter>().sharedMesh : null;
                sb.AppendLine((e.include ? "[x] " : "[ ] ") + e.path + "  " + (e.toggle ? "toggle '" + e.group + "' " + (e.defaultOn ? "on" : "off") : "always on") +
                              (string.IsNullOrEmpty(e.note) ? "" : "  (" + e.note + ")"));
                if (mesh != null)
                    sb.AppendLine("      mesh " + mesh.name + " verts " + mesh.vertexCount + " sub " + mesh.subMeshCount + " shapes " + mesh.blendShapeCount +
                                  (smr ? " bones " + smr.bones.Length + " root " + (smr.rootBone ? smr.rootBone.name : "-") : ""));
                foreach (var m in e.renderer.sharedMaterials)
                {
                    if (m == null) { sb.AppendLine("      material: (none)"); continue; }
                    var tex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                    sb.AppendLine("      material " + m.name + " [" + (m.shader ? m.shader.name : "?") + "] queue " + m.renderQueue +
                                  " main=" + (tex ? tex.name + " " + tex.width + "x" + tex.height + " " + tex.graphicsFormat : "-") +
                                  (m.HasProperty("_Color") ? " color=" + m.GetColor("_Color") : "") +
                                  (m.HasProperty("_Cull") ? " cull=" + m.GetFloat("_Cull") : "") +
                                  (m.HasProperty("_MainTexHSVG") ? " hsvg=" + m.GetVector("_MainTexHSVG") : "") +
                                  (m.HasProperty("_UseEmission") ? " emission=" + m.GetFloat("_UseEmission") : "") +
                                  (m.HasProperty("_UseBumpMap") ? " bump=" + m.GetFloat("_UseBumpMap") : ""));
                }
            }

            var face = SboxFace.Analyze(info, s, s.renderers.Where(e => e.include && e.renderer is SkinnedMeshRenderer).Select(e => (SkinnedMeshRenderer)e.renderer).ToList(), new SboxToggles(info, s));
            sb.AppendLine();
            sb.AppendLine("Face analysis:");
            foreach (var l in face.log) sb.AppendLine("  " + l);
            for (int i = 0; i < 15; i++)
                sb.AppendLine("  " + SboxFace.SboxVisemes[i] + " <- " + string.Join(", ", face.visemes[i].Select(kv => kv.Key + "*" + kv.Value)));
            foreach (var e in face.expressions)
                sb.AppendLine("  expression '" + e.name + "' (" + e.source + "): " + string.Join(", ", e.shapes.Select(kv => kv.Key + "=" + kv.Value.ToString("0.##"))));
            if (face.faceMesh != null)
            {
                var m = face.faceMesh.sharedMesh;
                sb.AppendLine("  face blend shapes (" + m.blendShapeCount + "):");
                for (int i = 0; i < m.blendShapeCount; i++)
                {
                    float w = face.faceMesh.GetBlendShapeWeight(i);
                    sb.AppendLine("    " + i + ": " + m.GetBlendShapeName(i) + (Mathf.Abs(w) > 0.001f ? "  = " + w.ToString("0.#") : ""));
                }
            }
            return sb.ToString();
        }
    }
}
