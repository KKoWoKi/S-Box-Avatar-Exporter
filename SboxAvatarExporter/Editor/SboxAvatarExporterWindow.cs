using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SboxExport
{
    public sealed class SboxAvatarExporterWindow : EditorWindow
    {
        const string PrefProject = "SboxAvatarExporter.Project";
        const string PrefFolder = "SboxAvatarExporter.Folder";
        const string PrefOrg = "SboxAvatarExporter.Org";
        const string PrefAddonParent = "SboxAvatarExporter.AddonParent";
        const string PrefListHeight = "SboxAvatarExporter.ListHeight";

        SboxExportSettings settings = new SboxExportSettings();
        Vector2 scroll;
        Vector2 windowScroll;
        /// <summary>Height of the mesh list, set by dragging the handle under it.</summary>
        float listHeight = 260f;
        /// <summary>Shows only meshes whose path, body group or note contains this.</summary>
        string meshFilter = "";
        /// <summary>Shown under the Export button when there's no export to show: what New avatar add-on... did.</summary>
        string message = "";
        SboxExportResult last;
        bool showNotes;
        bool showOptions = true;
        /// <summary>sbox.game organisation that new avatar add-on projects are published under.</summary>
        string org = "";
        // Whether the picked project is an avatar add-on, read again when the path changes.
        string addonCheckedFor;
        bool addonProject;
        bool foundationProject;
        bool plainProject;
        static readonly int[] TextureSizes = { 512, 1024, 2048, 4096 };

        [MenuItem("Tools/s&box Avatar Exporter")]
        public static void Open()
        {
            var w = GetWindow<SboxAvatarExporterWindow>("s&box Avatar Exporter");
            w.minSize = new Vector2(520, 420);
            if (Selection.activeGameObject != null) w.SetAvatar(Selection.activeGameObject);
        }

        void OnEnable()
        {
            settings.sboxProjectPath = EditorPrefs.GetString(PrefProject, settings.sboxProjectPath);
            settings.assetFolder = EditorPrefs.GetString(PrefFolder, settings.assetFolder);
            org = EditorPrefs.GetString(PrefOrg, org);
            listHeight = EditorPrefs.GetFloat(PrefListHeight, listHeight);
        }

        void SetAvatar(GameObject go)
        {
            settings.avatarRoot = go;
            settings.renderers.Clear();
            if (go == null) return;
            settings.modelName = SboxNames.File(go.name, "avatar");
            settings.title = go.name;
            settings.renderers = SboxAvatarInfo.Read(go).ScanRenderers();
        }

        void OnGUI()
        {
            // The whole window scrolls, so a tall mesh list never pushes the Export button out of reach.
            windowScroll = EditorGUILayout.BeginScrollView(windowScroll);
            DrawWindow();
            EditorGUILayout.EndScrollView();
        }

        void DrawWindow()
        {
            EditorGUILayout.HelpBox(
                "Exports a VRChat avatar to s&box: the model with its parts and face shapes, materials, and a .vrcav file " +
                "with the rest (expressions, PhysBones, height). Players wear it in s&box Sandbox with the VRC Avatar " +
                "Foundation add-on. To share it, make it a project of its own with New avatar add-on... and publish that.",
                MessageType.None);

            EditorGUI.BeginChangeCheck();
            var go = (GameObject)EditorGUILayout.ObjectField("Avatar", settings.avatarRoot, typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck()) SetAvatar(go);

            using (new EditorGUILayout.HorizontalScope())
            {
                settings.sboxProjectPath = EditorGUILayout.TextField("s&box project", settings.sboxProjectPath);
                if (GUILayout.Button("...", GUILayout.Width(28)))
                {
                    var p = EditorUtility.OpenFolderPanel("s&box project folder (contains the .sbproj)", settings.sboxProjectPath, "");
                    if (!string.IsNullOrEmpty(p)) settings.sboxProjectPath = p;
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                org = EditorGUILayout.TextField(new GUIContent("sbox.game org", "Your organisation's ident on sbox.game, which Steam Workshop uploads go under. Empty: pick it in s&box's Project Settings."), org);
                using (new EditorGUI.DisabledScope(settings.avatarRoot == null))
                {
                    if (GUILayout.Button(new GUIContent("New avatar add-on...", "Make an s&box add-on project that holds just this avatar, to upload to the Steam Workshop"), GUILayout.Width(150)))
                        NewAddon();
                }
            }
            if (addonCheckedFor != settings.sboxProjectPath)
            {
                addonCheckedFor = settings.sboxProjectPath;
                addonProject = SboxAddonProject.IsAvatarAddon(settings.sboxProjectPath);
                foundationProject = !addonProject && SboxAddonProject.IsFoundation(settings.sboxProjectPath);
                plainProject = !addonProject && !foundationProject && Directory.Exists(settings.sboxProjectPath ?? "") &&
                               Directory.GetFiles(settings.sboxProjectPath, "*.sbproj").Length > 0;
                settings.folderId = addonProject ? SboxAddonProject.FolderId(settings.sboxProjectPath) : "";
            }
            if (addonProject)
                EditorGUILayout.HelpBox("Avatar add-on project: it holds just this avatar, for the Steam Workshop. The VRC Avatar Foundation add-on brings the scripts, so none are copied here.", MessageType.None);
            if (foundationProject)
                EditorGUILayout.HelpBox("This is the VRC Avatar Foundation add-on. An avatar exported here goes into the foundation's Workshop upload. To share an avatar, give it a project of its own with New avatar add-on... (exporting here is fine for trying one out). The foundation has its scripts, so none are copied.", MessageType.Warning);
            if (plainProject)
                EditorGUILayout.HelpBox("Not an avatar add-on or the VRC Avatar Foundation: the avatar will be written here, but nothing in this project wears it. Avatars are worn in s&box Sandbox with the foundation add-on: use New avatar add-on... to give this one a project to publish.", MessageType.Info);
            settings.assetFolder = EditorGUILayout.TextField("Asset folder", settings.assetFolder);
            settings.modelName = EditorGUILayout.TextField("Model name", settings.modelName);
            settings.title = EditorGUILayout.TextField("Display name", settings.title);
            if (settings.avatarRoot != null)
                EditorGUILayout.LabelField(" ", "Assets/" + settings.AssetDir + "/" + SboxNames.File(settings.modelName ?? "", "avatar") + ".vmdl", EditorStyles.miniLabel);

            showOptions = EditorGUILayout.Foldout(showOptions, "Options", true);
            if (showOptions)
            {
                EditorGUI.indentLevel++;
                settings.exportExpressions = EditorGUILayout.Toggle(new GUIContent("Facial expressions", "Read expressions from the FX controller"), settings.exportExpressions);
                settings.exportPhysBones = EditorGUILayout.Toggle(new GUIContent("PhysBones", "Export PhysBones and their colliders for the s&box runtime to simulate"), settings.exportPhysBones);
                using (new EditorGUI.DisabledScope(!SboxBuildTools.Available))
                    settings.applyBuildTools = EditorGUILayout.Toggle(new GUIContent("Run build tools (outfits)",
                        "Export a copy of the avatar that its VRChat build tools (Modular Avatar, VRCFury and others) processed, as an upload does: " +
                        "outfits on their own armature are merged into the avatar's. Upload-only steps like material locking are left out. " +
                        "Needs the VRChat Avatars SDK."), settings.applyBuildTools && SboxBuildTools.Available);
                settings.keepAllBlendShapes = EditorGUILayout.Toggle(new GUIContent("Keep all blend shapes", "Export every blend shape as a morph instead of baking unused ones"), settings.keepAllBlendShapes);
                settings.blinkShapes = EditorGUILayout.TextField(new GUIContent("Blink shape(s)", "Comma separated. Empty = detect"), settings.blinkShapes);
                settings.unlit = EditorGUILayout.Toggle(new GUIContent("Unlit materials", "Flat colours, no lighting"), settings.unlit);
                settings.roughness = EditorGUILayout.Slider("Roughness", settings.roughness, 0f, 1f);
                int idx = System.Array.IndexOf(TextureSizes, settings.maxTextureSize);
                idx = EditorGUILayout.Popup("Max texture size", idx < 0 ? 2 : idx, TextureSizes.Select(x => x.ToString()).ToArray());
                settings.maxTextureSize = TextureSizes[idx];
                settings.translucentAsAlphaTest = EditorGUILayout.Toggle(new GUIContent("Transparent -> cutout", "Avoids sorting problems on hair"), settings.translucentAsAlphaTest);
                settings.flipNormalGreen = EditorGUILayout.Toggle("Flip normal map green", settings.flipNormalGreen);
                settings.recalculateNormals = EditorGUILayout.Toggle(new GUIContent("Recalculate normals",
                    "Work out how light falls on every mesh from its shape, instead of using the normals it came with. Try it if the " +
                    "avatar looks flat, or lit from the wrong side, in s&box. Missing normals are always worked out."), settings.recalculateNormals);
                settings.animGraph = EditorGUILayout.TextField(new GUIContent("Anim graph", "Named in the model so s&box builds its lip sync table. The avatar never runs it."), settings.animGraph);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space();
            // The body group column grows with the window, so longer outfit names stay readable.
            float groupWidth = Mathf.Clamp(position.width * 0.3f, 130f, 340f);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Meshes", EditorStyles.boldLabel, GUILayout.Width(60));
                meshFilter = EditorGUILayout.TextField(meshFilter ?? "", EditorStyles.toolbarSearchField);
                if (!string.IsNullOrEmpty(meshFilter) && GUILayout.Button(new GUIContent("x", "Clear the filter"), GUILayout.Width(22)))
                {
                    meshFilter = "";
                    GUI.FocusControl(null);
                }
                if (settings.avatarRoot != null && GUILayout.Button("Rescan", GUILayout.Width(70))) SetAvatar(settings.avatarRoot);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Export", EditorStyles.miniBoldLabel, GUILayout.Width(44));
                GUILayout.Label("Mesh", EditorStyles.miniBoldLabel);
                GUILayout.Label("Toggle", EditorStyles.miniBoldLabel, GUILayout.Width(44));
                GUILayout.Label("Body group", EditorStyles.miniBoldLabel, GUILayout.Width(groupWidth));
                GUILayout.Label("On", EditorStyles.miniBoldLabel, GUILayout.Width(24));
            }
            scroll = EditorGUILayout.BeginScrollView(scroll, EditorStyles.helpBox, GUILayout.Height(listHeight));
            foreach (var e in settings.renderers)
            {
                if (e.renderer == null || !MatchesFilter(e)) continue;
                using (new EditorGUILayout.HorizontalScope())
                {
                    e.include = EditorGUILayout.Toggle(e.include, GUILayout.Width(44));
                    using (new EditorGUI.DisabledScope(!e.include))
                    {
                        var label = new GUIContent(e.path, e.path + (string.IsNullOrEmpty(e.note) ? "" : "\n" + e.note));
                        if (GUILayout.Button(label, EditorStyles.label)) EditorGUIUtility.PingObject(e.renderer);
                        e.toggle = EditorGUILayout.Toggle(e.toggle, GUILayout.Width(44));
                        using (new EditorGUI.DisabledScope(!e.toggle))
                        {
                            e.group = EditorGUILayout.TextField(e.group, GUILayout.Width(groupWidth));
                            e.defaultOn = EditorGUILayout.Toggle(e.defaultOn, GUILayout.Width(24));
                        }
                    }
                }
                if (e.include && e.mergedBy != "" && !(settings.applyBuildTools && SboxBuildTools.Available))
                    EditorGUILayout.LabelField("      outfit: switch on Run build tools (Options) to export it", EditorStyles.miniLabel);
                else if (!string.IsNullOrEmpty(e.note) && (!e.include || e.mergedBy != ""))
                    EditorGUILayout.LabelField("      " + e.note, EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();
            ListResizeHandle();

            EditorGUILayout.Space();
            bool ready = settings.avatarRoot != null && Directory.Exists(settings.sboxProjectPath ?? "");
            using (new EditorGUI.DisabledScope(!ready))
            {
                if (GUILayout.Button("Export to s&box", GUILayout.Height(30))) DoExport();
            }
            if (!ready) EditorGUILayout.HelpBox("Pick an avatar and an existing s&box project folder.", MessageType.Info);
            if (!SboxFbx.Available) EditorGUILayout.HelpBox("Install Unity's FBX Exporter package (com.unity.formats.fbx) first.", MessageType.Warning);
            DrawResult();
        }

        void DrawResult()
        {
            if (last == null)
            {
                if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.None);
                return;
            }
            if (!last.success)
            {
                EditorGUILayout.HelpBox("Export failed: " + last.error, MessageType.Error);
                return;
            }
            EditorGUILayout.HelpBox("Exported.\n" + last.summary, MessageType.Info);
            if (last.warnings.Count > 0)
                EditorGUILayout.HelpBox("Check these:\n- " + string.Join("\n- ", last.warnings), MessageType.Warning);
            if (last.notes.Count > 0)
            {
                showNotes = EditorGUILayout.Foldout(showNotes, "Notes (" + last.notes.Count + ")", true);
                if (showNotes)
                    EditorGUILayout.HelpBox("- " + string.Join("\n- ", last.notes.Take(40)) +
                                            (last.notes.Count > 40 ? "\n... the rest is in the report" : ""), MessageType.None);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Open the full report")) EditorUtility.OpenWithDefaultApp(last.reportPath);
                if (GUILayout.Button("Show the files")) EditorUtility.RevealInFinder(last.reportPath);
            }
        }

        bool MatchesFilter(SboxRendererEntry e)
        {
            if (string.IsNullOrWhiteSpace(meshFilter)) return true;
            var f = meshFilter.Trim();
            bool Has(string s) => !string.IsNullOrEmpty(s) && s.IndexOf(f, System.StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(e.path) || Has(e.group) || Has(e.note);
        }

        /// <summary>A grip under the mesh list: drag it to make the list taller or shorter. Double-click resets it.</summary>
        void ListResizeHandle()
        {
            var handle = GUILayoutUtility.GetRect(0f, 10f, GUILayout.ExpandWidth(true));
            EditorGUIUtility.AddCursorRect(handle, MouseCursor.ResizeVertical);
            var grip = new Color(0.5f, 0.5f, 0.5f, 0.9f);
            EditorGUI.DrawRect(new Rect(handle.center.x - 24f, handle.y + 3f, 48f, 1f), grip);
            EditorGUI.DrawRect(new Rect(handle.center.x - 24f, handle.y + 6f, 48f, 1f), grip);

            int id = GUIUtility.GetControlID(FocusType.Passive);
            var ev = Event.current;
            switch (ev.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (ev.button != 0 || !handle.Contains(ev.mousePosition)) break;
                    if (ev.clickCount == 2) { listHeight = 260f; EditorPrefs.SetFloat(PrefListHeight, listHeight); }
                    else GUIUtility.hotControl = id;
                    ev.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    listHeight = Mathf.Clamp(listHeight + ev.delta.y, 80f, 3000f);
                    ev.Use();
                    Repaint();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id) break;
                    GUIUtility.hotControl = 0;
                    EditorPrefs.SetFloat(PrefListHeight, listHeight);
                    ev.Use();
                    break;
            }
        }

        /// <summary>
        /// Makes an add-on project for this avatar in a folder the user picks, and exports into it from then on. A folder
        /// that's already this avatar's add-on is used as it is.
        /// </summary>
        void NewAddon()
        {
            string start = EditorPrefs.GetString(PrefAddonParent, "");
            if (string.IsNullOrEmpty(start) && Directory.Exists(settings.sboxProjectPath ?? ""))
                start = Path.GetDirectoryName(settings.sboxProjectPath.TrimEnd('/', '\\'));
            var parent = EditorUtility.OpenFolderPanel("Folder to make the avatar's add-on project in", start, "");
            if (string.IsNullOrEmpty(parent)) return;
            EditorPrefs.SetString(PrefAddonParent, parent);
            EditorPrefs.SetString(PrefOrg, org);

            var ident = SboxAddonProject.Ident(settings.modelName);
            var folder = Path.Combine(parent, ident).Replace('\\', '/');
            try
            {
                if (SboxAddonProject.IsAvatarAddon(folder))
                {
                    if (!EditorUtility.DisplayDialog("s&box Avatar Exporter", folder + " is already this avatar's add-on project. Export into it?", "Use it", "Cancel"))
                        return;
                }
                else
                {
                    SboxAddonProject.Create(folder, ident, settings.title, org);
                }
            }
            catch (System.Exception e)
            {
                EditorUtility.DisplayDialog("s&box Avatar Exporter", e.Message, "OK");
                return;
            }

            settings.sboxProjectPath = folder;
            EditorPrefs.SetString(PrefProject, folder);
            addonCheckedFor = null;
            last = null;
            message = "Add-on project ready: " + folder + "\n" +
                      "Press Export to put the avatar in it. Then open " + ident + ".sbproj in the s&box editor and publish it to " +
                      "the Steam Workshop: README.txt in the project says how.";
        }

        void DoExport()
        {
            EditorPrefs.SetString(PrefProject, settings.sboxProjectPath);
            EditorPrefs.SetString(PrefFolder, settings.assetFolder);
            EditorPrefs.SetString(PrefOrg, org);
            try
            {
                var res = SboxAvatarExporter.Export(settings, (msg, p) => EditorUtility.DisplayProgressBar("s&box Avatar Exporter", msg, p));
                last = res;
                if (res.success) Debug.Log("[s&box exporter] Export finished.\n" + res.report);
                else Debug.LogError("[s&box exporter] " + res.error);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }
}
