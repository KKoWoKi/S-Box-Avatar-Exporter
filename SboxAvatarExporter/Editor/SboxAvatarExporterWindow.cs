using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace SboxExport
{
    /// <summary>Tools > s&box Avatar Exporter: picks an avatar and its s&box project, shows what comes along, and exports.</summary>
    public sealed class SboxAvatarExporterWindow : EditorWindow
    {
        const string Title = "s&box Avatar Exporter";
        const string PrefProject = "SboxAvatarExporter.Project";
        const string PrefOrg = "SboxAvatarExporter.Org";
        const string PrefAddonParent = "SboxAvatarExporter.AddonParent";

        enum Tab { Project, Parts, Menu, Options, Result }
        enum Kind { None, Missing, NotOne, Addon, Foundation, Plain }

        [SerializeField] SboxExportSettings settings = new SboxExportSettings();
        [SerializeField] SboxPartsView parts = new SboxPartsView();
        [SerializeField] SboxMenuView menu = new SboxMenuView();
        [SerializeField] Tab tab;
        [SerializeField] Vector2[] scrolls = new Vector2[5];
        /// <summary>What was found or done, for the Project tab to say.</summary>
        [SerializeField] string message = "";
        /// <summary>The fields for a new add-on project are open, though the avatar has a project.</summary>
        [SerializeField] bool makingNew;
        /// <summary>The settings as they were when the avatar was picked: only changed ones are kept.</summary>
        [SerializeField] string asPicked = "";

        SboxMenuPreview preview;
        SboxExportResult last;
        DateTime lastAt;
        bool showNotes, showSummary = true;
        /// <summary>Something in the scene changed, so the avatar's meshes have to be read again.</summary>
        bool stale;
        List<GameObject> avatars;
        static AddRequest fbxPackage;

        // New add-on projects: the folder they're made in, and the sbox.game organisation they're published under.
        string addonParent = "", org = "";

        // What the picked project folder is, looked up again when the path or the avatar's name changes.
        string lookedAt;
        Kind kind;
        /// <summary>Other avatars this add-on already holds.</summary>
        List<string> others = new List<string>();

        static readonly int[] TextureSizes = { 512, 1024, 2048, 4096 };
        static readonly string[] TextureNames = TextureSizes.Select(x => x.ToString()).ToArray();

        [MenuItem("Tools/s&box Avatar Exporter")]
        public static void Open() => Open(Selection.activeGameObject);

        [MenuItem("GameObject/Export to s&box...", false, 49)]
        static void OpenFor(MenuCommand command) => Open(command.context as GameObject);

        static void Open(GameObject selected)
        {
            var w = GetWindow<SboxAvatarExporterWindow>(Title);
            w.minSize = new Vector2(520, 420);
            var avatar = SboxAvatarInfo.AvatarOf(selected);
            if (avatar == null && w.settings.avatarRoot == null)
            {
                var all = SboxAvatarInfo.InOpenScenes();
                if (all.Count == 1) avatar = all[0];
            }
            if (avatar != null && avatar != w.settings.avatarRoot) w.Pick(avatar);
        }

        void OnEnable()
        {
            addonParent = EditorPrefs.GetString(PrefAddonParent, "");
            org = EditorPrefs.GetString(PrefOrg, "");
            var project = EditorPrefs.GetString(PrefProject, "");
            if (addonParent == "" && project != "") addonParent = Path.GetDirectoryName(project.TrimEnd('/', '\\')) ?? "";
        }

        void OnDisable()
        {
            Keep();
            Forget();
        }

        void OnHierarchyChange()
        {
            stale = true;
            avatars = null;
            Repaint();
        }

        void OnFocus()
        {
            lookedAt = null;
            avatars = null;
            if (stale && settings.avatarRoot != null) LookAgain();
        }

        // ---- the avatar ----

        void Pick(GameObject go)
        {
            Keep();
            Forget();
            settings = new SboxExportSettings();
            message = "";
            makingNew = false;
            lookedAt = null;
            stale = false;
            last = null;
            if (tab == Tab.Result) tab = Tab.Project;
            if (go == null) return;

            settings.avatarRoot = go;
            settings.modelName = SboxNames.File(go.name, "avatar");
            settings.title = go.name;
            settings.renderers = SboxAvatarInfo.Read(go).ScanRenderers();
            if (!SboxExportMemory.Recall(settings))
            {
                var project = EditorPrefs.GetString(PrefProject, "");
                var near = project == "" ? "" : Path.GetDirectoryName(project.TrimEnd('/', '\\')) ?? "";
                if (SboxExportMemory.Find(settings, near) || addonParent != near && SboxExportMemory.Find(settings, addonParent))
                    message = "This is the project the avatar was exported to before. Its names and the meshes you left out were taken over too.";
                // A project that isn't an avatar's own is where someone puts all of theirs.
                else if (project != "" && !SboxAddonProject.IsAvatarAddon(project)) settings.sboxProjectPath = project;
            }
            asPicked = Mark();
        }

        string Mark() => Hash128.Compute(JsonUtility.ToJson(settings)).ToString();

        /// <summary>Remembers this avatar's settings, if anything was changed.</summary>
        void Keep()
        {
            if (settings.avatarRoot != null && asPicked != Mark()) SboxExportMemory.Keep(settings);
        }

        void Forget()
        {
            preview?.Dispose();
            preview = null;
        }

        /// <summary>Reads the avatar's meshes again. What was changed by hand stays.</summary>
        void LookAgain()
        {
            stale = false;
            if (settings.avatarRoot == null) return;
            var was = settings.renderers;
            settings.renderers = SboxAvatarInfo.Read(settings.avatarRoot).ScanRenderers();
            SboxExportMemory.PutBack(was, settings.renderers);
        }

        void ReadMenu()
        {
            Forget();
            if (settings.avatarRoot == null) return;
            if (stale) LookAgain();
            try
            {
                EditorUtility.DisplayProgressBar(Title, "Reading the avatar's menu (its build tools run on a copy)", 0.4f);
                preview = SboxMenuPreview.Read(settings);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorUtility.ClearProgressBar();
                EditorUtility.DisplayDialog(Title, "The avatar's menu couldn't be read: " + e.Message, "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                stale = false;
                Repaint();
            }
        }

        // ---- drawing ----

        void OnGUI()
        {
            EditorGUILayout.Space(4f);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                var go = (GameObject)EditorGUILayout.ObjectField("Avatar", settings.avatarRoot, typeof(GameObject), true);
                if (EditorGUI.EndChangeCheck()) Pick(SboxAvatarInfo.AvatarOf(go) ?? go);
                if (GUILayout.Button(new GUIContent("Guide", "Opens GUIDE.md: from here to the Steam Workshop, step by step"), GUILayout.Width(54f))) OpenGuide();
            }
            if (settings.avatarRoot == null)
            {
                DrawAvatars();
                return;
            }

            LookAtProject();
            EditorGUILayout.Space(2f);
            var names = new List<string> { "Project", "Parts (" + settings.renderers.Count(e => e.include) + ")", settings.exportMenu ? "Menu" : "Menu (off)", "Options" };
            if (last != null) names.Add(last.success ? last.warnings.Count > 0 ? "Result (" + last.warnings.Count + " to check)" : "Result" : "Failed");
            int now = GUILayout.Toolbar(Mathf.Min((int)tab, names.Count - 1), names.ToArray(), GUILayout.Height(24f));
            if (now != (int)tab)
            {
                tab = (Tab)now;
                GUI.FocusControl(null);
            }
            EditorGUILayout.Space(2f);

            using (var view = new EditorGUILayout.ScrollViewScope(scrolls[now]))
            {
                scrolls[now] = view.scrollPosition;
                switch (tab)
                {
                    case Tab.Project: DrawProject(); break;
                    case Tab.Parts:
                        SboxPartsView.menuCounts = settings.exportMenu;
                        parts.Draw(settings, preview, settings.applyBuildTools && SboxBuildTools.Available, LookAgain);
                        break;
                    case Tab.Menu: menu.Draw(settings, preview, () => EditorApplication.delayCall += ReadMenu); break;
                    case Tab.Options: DrawOptions(); break;
                    case Tab.Result: DrawResult(); break;
                }
                EditorGUILayout.Space(8f);
            }
            DrawFooter();
        }

        /// <summary>Nothing picked yet: the avatars in the open scenes, one click each.</summary>
        void DrawAvatars()
        {
            avatars ??= SboxAvatarInfo.InOpenScenes();
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Brings a VRChat avatar to s&box, for players to wear in the game: its look, faces, PhysBones, outfits and menu.", SboxWindowGui.Wrapped);
            EditorGUILayout.Space(6f);
            if (avatars.Count == 0)
            {
                EditorGUILayout.HelpBox("There's no avatar in the open scene. Open the scene your avatar is in, or drag the avatar into the field above.", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField("Which one?", SboxWindowGui.Title);
            using (var view = new EditorGUILayout.ScrollViewScope(scrolls[0]))
            {
                scrolls[0] = view.scrollPosition;
                foreach (var a in avatars)
                    if (a != null && GUILayout.Button(new GUIContent(a.name + (a.activeInHierarchy ? "" : "   (switched off in the scene)")), GUILayout.Height(26f)))
                    {
                        Pick(a);
                        GUIUtility.ExitGUI();
                    }
            }
        }

        void LookAtProject()
        {
            var path = (settings.sboxProjectPath ?? "").Trim();
            var key = path + "|" + settings.modelName;
            if (lookedAt == key) return;
            lookedAt = key;
            others.Clear();
            settings.folderId = "";
            kind = path == "" ? Kind.None : !Directory.Exists(path) ? Kind.Missing : SboxAddonProject.ProjectFile(path) == null ? Kind.NotOne :
                   SboxAddonProject.IsAvatarAddon(path) ? Kind.Addon : SboxAddonProject.IsFoundation(path) ? Kind.Foundation : Kind.Plain;
            if (kind != Kind.Addon) return;
            settings.folderId = SboxAddonProject.FolderId(path);
            var own = SboxNames.File(settings.modelName ?? "", "avatar");
            others = SboxAddonProject.Avatars(path).Where(n => !string.Equals(n, own, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        bool HasProject => kind == Kind.Addon || kind == Kind.Foundation || kind == Kind.Plain;

        void DrawProject()
        {
            settings.title = EditorGUILayout.TextField(new GUIContent("Name in the game", "What players see in the list of avatars"), settings.title);
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Its s&box project", SboxWindowGui.Title);
            bool asking = !HasProject || makingNew;
            if (asking)
            {
                DrawNewAddon();
                EditorGUILayout.Space(6f);
                EditorGUILayout.LabelField("Or pick a project you already have:", SboxWindowGui.Wrapped);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                settings.sboxProjectPath = EditorGUILayout.TextField(new GUIContent("Project folder", "The folder with the .sbproj file"), settings.sboxProjectPath);
                if (GUILayout.Button(new GUIContent("...", "Pick a project you already have"), GUILayout.Width(28f)))
                {
                    var p = EditorUtility.OpenFolderPanel("s&box project folder (the one with the .sbproj file)", Directory.Exists(settings.sboxProjectPath) ? settings.sboxProjectPath : addonParent, "");
                    if (!string.IsNullOrEmpty(p))
                    {
                        settings.sboxProjectPath = p;
                        message = "";
                        makingNew = false;
                    }
                    GUIUtility.ExitGUI();
                }
            }
            if (message != "") EditorGUILayout.HelpBox(message, MessageType.Info);
            switch (kind)
            {
                case Kind.Missing: EditorGUILayout.HelpBox("This folder doesn't exist.", MessageType.Warning); break;
                case Kind.NotOne: EditorGUILayout.HelpBox("This folder isn't an s&box project: there's no .sbproj file in it.", MessageType.Warning); break;
                case Kind.Addon when others.Count > 0:
                    EditorGUILayout.HelpBox("This add-on already holds another avatar (" + string.Join(", ", others) + "). Exported here, both go to the Workshop as one item. " +
                                            "To keep them apart, make a new add-on for this one.", MessageType.Warning);
                    break;
                case Kind.Addon:
                    EditorGUILayout.LabelField("An avatar add-on: it holds just this avatar, and that's what you publish on the Steam Workshop. Players wear it with the " +
                                               "VRC Avatar Foundation add-on, which has the scripts.", SboxWindowGui.Wrapped);
                    break;
                case Kind.Foundation:
                    EditorGUILayout.HelpBox("This is the VRC Avatar Foundation itself. Fine for trying an avatar out, but it'd go into the foundation's own upload. " +
                                            "To share the avatar, make a new add-on for it.", MessageType.Warning);
                    break;
                case Kind.Plain:
                    EditorGUILayout.HelpBox("This project isn't an avatar add-on, so nothing in it wears the avatar. To play as it in s&box Sandbox, make a new add-on for it.", MessageType.Warning);
                    break;
            }

            if (asking) return;
            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Open in s&box", "Opens the project in the s&box editor. If it's open there already, just switch to it."), GUILayout.Width(120f)))
                    EditorUtility.OpenWithDefaultApp(SboxAddonProject.ProjectFile(settings.sboxProjectPath));
                if (GUILayout.Button("Show the folder", GUILayout.Width(120f))) EditorUtility.RevealInFinder(SboxAddonProject.ProjectFile(settings.sboxProjectPath));
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Make a new add-on...", GUILayout.Width(150f))) makingNew = true;
            }
        }

        /// <summary>The fields for an add-on project of the avatar's own.</summary>
        void DrawNewAddon()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("A new add-on for this avatar", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Each avatar gets an s&box project of its own. You wear it from there, and publish it on the Steam Workshop when you want to share it.", SboxWindowGui.Wrapped);
                EditorGUILayout.Space(2f);
                var ident = SboxAddonProject.Ident(settings.modelName);
                settings.modelName = EditorGUILayout.TextField(new GUIContent("Short name", "Lowercase letters, digits and underscores. It names the project and its files. Keep it once the avatar is on the Workshop."), settings.modelName);
                using (new EditorGUILayout.HorizontalScope())
                {
                    addonParent = EditorGUILayout.TextField(new GUIContent("Make it in", "A folder for your s&box projects"), addonParent);
                    if (GUILayout.Button("...", GUILayout.Width(28f)))
                    {
                        var p = EditorUtility.OpenFolderPanel("Folder for your s&box projects", addonParent, "");
                        if (!string.IsNullOrEmpty(p)) addonParent = p;
                        GUIUtility.ExitGUI();
                    }
                }
                org = EditorGUILayout.TextField(new GUIContent("Organisation", "Your organisation's ident on sbox.game, which Workshop uploads go under. You can leave it empty and pick it later, in s&box's Project Settings."), org);
                bool folder = !string.IsNullOrWhiteSpace(addonParent) && Directory.Exists(addonParent);
                EditorGUILayout.LabelField(" ", folder ? Path.Combine(addonParent, ident).Replace('\\', '/') : "Pick a folder to make it in.", SboxWindowGui.Wrapped);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (makingNew && HasProject && GUILayout.Button("Cancel", GUILayout.Width(80f), GUILayout.Height(24f))) makingNew = false;
                    using (new EditorGUI.DisabledScope(!folder))
                        if (GUILayout.Button("Make the add-on", GUILayout.Width(150f), GUILayout.Height(24f)))
                        {
                            NewAddon(Path.Combine(addonParent, ident).Replace('\\', '/'), ident);
                            GUIUtility.ExitGUI();
                        }
                }
            }
        }

        /// <summary>Makes the add-on project and exports into it from then on. One that's this avatar's already is used as it is.</summary>
        void NewAddon(string folder, string ident)
        {
            EditorPrefs.SetString(PrefAddonParent, addonParent);
            EditorPrefs.SetString(PrefOrg, org);
            try
            {
                if (!SboxAddonProject.IsAvatarAddon(folder))
                {
                    SboxAddonProject.Create(folder, ident, settings.title, org);
                    message = "The add-on is ready. Now press Export to s&box.";
                }
                else if (EditorUtility.DisplayDialog(Title, folder + " is an avatar add-on already. Export into it?", "Use it", "Cancel")) message = "";
                else return;
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog(Title, e.Message, "OK");
                return;
            }
            settings.sboxProjectPath = folder;
            makingNew = false;
            lookedAt = null;
            GUI.FocusControl(null);
        }

        void DrawOptions()
        {
            EditorGUILayout.LabelField("What comes along", SboxWindowGui.Title);
            settings.exportExpressions = Option("Facial expressions", "The faces of your hand signs, to pick in the game.", settings.exportExpressions);
            settings.exportPhysBones = Option("PhysBones", "Hair, ears, tails and skirts that swing.", settings.exportPhysBones);
            using (new EditorGUI.DisabledScope(!SboxBuildTools.Available))
            {
                bool run = Option("Run the avatar's build tools", SboxBuildTools.Available
                    ? "Modular Avatar, VRCFury and others work on a copy first, as they do for an upload: that merges outfits and makes their toggles."
                    : "Needs the VRChat Avatars SDK in this Unity project.", settings.applyBuildTools && SboxBuildTools.Available);
                if (SboxBuildTools.Available) settings.applyBuildTools = run;
            }
            settings.keepAllBlendShapes = Option("Keep all blend shapes", "Normally only the ones something uses stay changeable. Makes bigger files.", settings.keepAllBlendShapes);

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("How it looks", SboxWindowGui.Title);
            int size = Array.IndexOf(TextureSizes, settings.maxTextureSize);
            settings.maxTextureSize = TextureSizes[EditorGUILayout.Popup(new GUIContent("Largest texture size", "Bigger textures are scaled down to this"), size < 0 ? 2 : size, TextureNames)];
            settings.roughness = EditorGUILayout.Slider(new GUIContent("Roughness", "0 is shiny, 1 is matte"), settings.roughness, 0f, 1f);
            settings.unlit = Option("Unlit materials", "Flat colours that light and shadow don't change.", settings.unlit);
            settings.translucentAsAlphaTest = Option("Cut out what's transparent", "Try it if see-through hair or lace shows in the wrong order.", settings.translucentAsAlphaTest);
            settings.recalculateNormals = Option("Recalculate normals", "Try it if the avatar looks flat, or lit from the wrong side. Missing ones are always worked out.", settings.recalculateNormals);
            settings.flipNormalGreen = Option("Flip the normal maps' green", "Try it if folds and seams look pushed in instead of out.", settings.flipNormalGreen);

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("Special cases", SboxWindowGui.Title);
            settings.blinkShapes = EditorGUILayout.TextField(new GUIContent("Blink shapes", "Blend shapes that close the eyes, with commas between them. Empty: the exporter finds them."), settings.blinkShapes);
            settings.modelName = EditorGUILayout.TextField(new GUIContent("Short name", "Names the avatar's files. Changing it after an export makes a second avatar in the project."), settings.modelName);
            settings.assetFolder = EditorGUILayout.TextField(new GUIContent("Folder in the project", "Inside the s&box project's Assets folder"), settings.assetFolder);
            settings.animGraph = EditorGUILayout.TextField(new GUIContent("Anim graph", "Named in the model so s&box builds its lip sync table. The avatar never runs it."), settings.animGraph);
            EditorGUILayout.LabelField(" ", "Assets/" + settings.AssetDir + "/" + SboxNames.File(settings.modelName ?? "", "avatar") + ".vmdl", EditorStyles.miniLabel);

            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("Back to the usual options", "Everything in this tab except the names"), GUILayout.Width(180f))) UsualOptions();
            }
        }

        static bool Option(string name, string what, bool on)
        {
            on = EditorGUILayout.ToggleLeft(name, on);
            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField(what, SboxWindowGui.WrappedGrey);
            EditorGUI.indentLevel--;
            return on;
        }

        void UsualOptions()
        {
            var u = new SboxExportSettings();
            settings.exportExpressions = u.exportExpressions;
            settings.exportPhysBones = u.exportPhysBones;
            settings.applyBuildTools = u.applyBuildTools;
            settings.keepAllBlendShapes = u.keepAllBlendShapes;
            settings.maxTextureSize = u.maxTextureSize;
            settings.roughness = u.roughness;
            settings.unlit = u.unlit;
            settings.translucentAsAlphaTest = u.translucentAsAlphaTest;
            settings.recalculateNormals = u.recalculateNormals;
            settings.flipNormalGreen = u.flipNormalGreen;
            settings.blinkShapes = u.blinkShapes;
            settings.animGraph = u.animGraph;
            GUI.FocusControl(null);
        }

        void DrawResult()
        {
            if (last == null) return;
            if (!last.success)
            {
                EditorGUILayout.HelpBox("The export failed: " + last.error, MessageType.Error);
                EditorGUILayout.LabelField("Unity's Console has the details.", SboxWindowGui.Wrapped);
                return;
            }
            EditorGUILayout.LabelField("Exported at " + lastAt.ToString("HH:mm"), SboxWindowGui.Title);
            if (last.warnings.Count > 0) EditorGUILayout.HelpBox("Check these:\n- " + string.Join("\n- ", last.warnings), MessageType.Warning);

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField(kind == Kind.Addon
                ? "To wear it, open the project in the s&box editor and press Play. To share it, click the project's name in the editor's title bar, then Publish.. The Guide has every step. " +
                  "The editor takes a few minutes to open a project and freezes now and then meanwhile: it usually comes back by itself."
                : "The avatar is in the project now.", SboxWindowGui.Wrapped);
            EditorGUILayout.Space(2f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Open in s&box", "Opens the project in the s&box editor. If it's open there already, just switch to it: it picks up the new files by itself."), GUILayout.Height(24f)))
                    EditorUtility.OpenWithDefaultApp(SboxAddonProject.ProjectFile(settings.sboxProjectPath));
                if (GUILayout.Button("Show the files", GUILayout.Height(24f))) EditorUtility.RevealInFinder(last.reportPath);
                if (GUILayout.Button("Open the full report", GUILayout.Height(24f))) EditorUtility.OpenWithDefaultApp(last.reportPath);
            }

            EditorGUILayout.Space(6f);
            showSummary = EditorGUILayout.Foldout(showSummary, "What was exported", true);
            if (showSummary) EditorGUILayout.HelpBox(last.summary, MessageType.None);
            if (last.notes.Count == 0) return;
            showNotes = EditorGUILayout.Foldout(showNotes, "Notes (" + last.notes.Count + ")", true);
            if (showNotes)
                EditorGUILayout.HelpBox("- " + string.Join("\n- ", last.notes.Take(40)) + (last.notes.Count > 40 ? "\n... the rest is in the report" : ""), MessageType.None);
        }

        /// <summary>The Export button, always in reach, and what's still missing.</summary>
        void DrawFooter()
        {
            SboxWindowGui.Separator();
            var why = !SboxFbx.Available ? "Unity's FBX Exporter package is missing. It writes the model." :
                      !HasProject ? "Next: give the avatar an s&box project (Project tab)." :
                      !settings.renderers.Any(e => e.include && e.renderer != null) ? "Nothing is ticked in the Parts tab." : null;
            using (new EditorGUILayout.HorizontalScope())
            {
                var text = why ?? (EditorApplication.isPlayingOrWillChangePlaymode
                    ? "Unity is in Play mode, so the avatar's build tools can't run: outfits and their toggles would be missing. Stop it first."
                    : "Goes to " + Path.GetFileName(settings.sboxProjectPath.Trim().TrimEnd('/', '\\')) + ".");
                GUILayout.Label(text, SboxWindowGui.Wrapped, GUILayout.MinHeight(34f), GUILayout.ExpandWidth(true));
                if (!SboxFbx.Available)
                {
                    bool busy = fbxPackage != null && !fbxPackage.IsCompleted;
                    using (new EditorGUI.DisabledScope(busy))
                        if (GUILayout.Button(new GUIContent(busy ? "Installing..." : "Install it", "Adds Unity's own package com.unity.formats.fbx to this project"), GUILayout.Width(160f), GUILayout.Height(32f)))
                            fbxPackage = Client.Add("com.unity.formats.fbx");
                    if (busy) Repaint();
                }
                else
                    using (new EditorGUI.DisabledScope(why != null))
                        if (GUILayout.Button("Export to s&box", GUILayout.Width(160f), GUILayout.Height(32f))) EditorApplication.delayCall += Export;
            }
            EditorGUILayout.Space(4f);
        }

        void Export()
        {
            if (settings.avatarRoot == null) return;
            if (stale) LookAgain();
            EditorPrefs.SetString(PrefProject, settings.sboxProjectPath);
            try
            {
                last = SboxAvatarExporter.Export(settings, (text, p) => EditorUtility.DisplayProgressBar(Title, text, p));
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            lastAt = DateTime.Now;
            SboxExportMemory.Keep(settings);
            asPicked = Mark();
            message = "";
            stale = false;
            lookedAt = null;
            tab = Tab.Result;
            scrolls[(int)Tab.Result] = Vector2.zero;
            if (last.success) Debug.Log("[s&box exporter] Export finished.\n" + last.report);
            else Debug.LogError("[s&box exporter] " + last.error);
            Repaint();
        }

        void OpenGuide()
        {
            var folder = Path.GetDirectoryName(Path.GetDirectoryName(AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this))));
            var guide = Path.GetFullPath(Path.Combine(folder ?? "", "GUIDE.md"));
            if (File.Exists(guide)) EditorUtility.OpenWithDefaultApp(guide);
            else Application.OpenURL("https://github.com/KKoWoKi/S-Box-Avatar-Exporter/blob/main/GUIDE.md");
        }
    }
}
