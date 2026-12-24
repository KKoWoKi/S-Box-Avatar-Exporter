using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SboxExport
{
    /// <summary>Text styles and small helpers of the exporter window.</summary>
    static class SboxWindowGui
    {
        static GUIStyle wrapped, wrappedGrey, grey, greyRight, name, title;

        /// <summary>Small text that explains something.</summary>
        public static GUIStyle Wrapped => wrapped ??= new GUIStyle(EditorStyles.wordWrappedMiniLabel) { fontSize = 11 };
        public static GUIStyle WrappedGrey => wrappedGrey ??= Faded(new GUIStyle(Wrapped));
        public static GUIStyle Grey => grey ??= Faded(new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip });
        public static GUIStyle GreyRight => greyRight ??= new GUIStyle(Grey) { alignment = TextAnchor.MiddleRight };
        public static GUIStyle Name => name ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
        public static GUIStyle Title => title ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };

        static GUIStyle Faded(GUIStyle s)
        {
            s.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.62f, 0.62f, 0.62f) : new Color(0.36f, 0.36f, 0.36f);
            return s;
        }

        /// <summary>A line of a list, with every other one a little darker.</summary>
        public static Rect Line(ref int count, float height = 21f)
        {
            var r = EditorGUILayout.GetControlRect(false, height);
            r.yMax += EditorGUIUtility.standardVerticalSpacing;
            if (count++ % 2 == 1 && Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(r, EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.03f) : new Color(0f, 0f, 0f, 0.04f));
            r.yMax -= EditorGUIUtility.standardVerticalSpacing;
            return r;
        }

        public static void Separator()
        {
            var r = EditorGUILayout.GetControlRect(false, 1f);
            r.xMin = 0f;
            r.xMax += 4f;
            EditorGUI.DrawRect(r, new Color(0.5f, 0.5f, 0.5f, 0.4f));
        }

        /// <summary>A search field with an x to clear it.</summary>
        public static string Filter(string text)
        {
            text = EditorGUILayout.TextField(text ?? "", EditorStyles.toolbarSearchField);
            if (text != "" && GUILayout.Button(new GUIContent("x", "Clear the search"), EditorStyles.toolbarButton, GUILayout.Width(20f)))
            {
                text = "";
                GUI.FocusControl(null);
            }
            return text;
        }

        public static bool Has(string text, string search) => !string.IsNullOrEmpty(text) && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>The Parts tab: the avatar's meshes, which of them come along, and which the player can switch on and off.</summary>
    [Serializable]
    sealed class SboxPartsView
    {
        static readonly string[] Ways = { "Always shown", "Starts on", "Starts off" };
        const string Own = "", Left = "\n";   // groups that aren't an outfit

        [SerializeField] string search = "";
        /// <summary>Groups that are folded in, by name. The meshes that were left out are at first.</summary>
        [SerializeField] List<string> closed = new List<string> { Left };

        public void Draw(SboxExportSettings s, SboxMenuPreview menu, bool buildTools, Action rescan)
        {
            EditorGUILayout.LabelField("What's ticked comes along. Anything that isn't always shown is a part players can switch on and off in the game; meshes " +
                                       "with the same part name switch together. What the avatar's VRChat menu switches is switched there.", SboxWindowGui.Wrapped);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                search = SboxWindowGui.Filter(search);
                if (GUILayout.Button(new GUIContent("Look again", "Read the avatar's meshes again. What you changed here stays."), EditorStyles.toolbarButton, GUILayout.Width(80f))) rescan();
                if (GUILayout.Button(new GUIContent("Undo changes", "Back to how the exporter found them"), EditorStyles.toolbarButton, GUILayout.Width(92f)))
                    foreach (var e in s.renderers) { e.include = e.scannedInclude; e.toggle = e.scannedToggle; e.group = e.scannedGroup; e.defaultOn = e.scannedOn; }
            }

            int line = 0;
            var all = s.renderers.Where(e => e.renderer != null).ToList();
            foreach (var g in all.GroupBy(e => e.scannedInclude ? e.owner : Left).OrderBy(g => g.Key == Own ? 0 : g.Key == Left ? 2 : 1))
            {
                var meshes = g.Where(Matches).ToList();
                if (meshes.Count == 0) continue;
                bool open = search.Trim() != "" || !closed.Contains(g.Key);
                Head(g.Key, g.ToList(), meshes, open);
                if (!open) continue;
                var twice = new HashSet<string>(meshes.GroupBy(e => e.renderer.name).Where(x => x.Count() > 1).Select(x => x.Key));
                foreach (var e in meshes) Row(e, twice.Contains(e.renderer.name), menu, buildTools, ref line);
            }
            if (all.Count == 0) EditorGUILayout.HelpBox("This object has no meshes. Pick the avatar itself: the object with the VRC Avatar Descriptor.", MessageType.Warning);
        }

        void Head(string key, List<SboxRendererEntry> all, List<SboxRendererEntry> shown, bool open)
        {
            EditorGUILayout.Space(3f);
            var r = EditorGUILayout.GetControlRect(false, 21f);
            if (Event.current.type == EventType.Repaint) EditorStyles.toolbar.Draw(new Rect(r.x, r.y, r.width, 20f), false, false, false, false);
            int on = shown.Count(e => e.include);
            var tick = new Rect(r.x + 18f, r.y, 18f, 20f);
            EditorGUI.showMixedValue = on > 0 && on < shown.Count;
            EditorGUI.BeginChangeCheck();
            bool to = EditorGUI.Toggle(tick, on == shown.Count);
            if (EditorGUI.EndChangeCheck()) foreach (var e in shown) e.include = to;
            EditorGUI.showMixedValue = false;

            var text = key == Own ? "The avatar itself" : key == Left ? "Left out: not part of the body, or not meant to be seen" : key;
            bool now = EditorGUI.Foldout(new Rect(r.x + 2f, r.y + 1f, 14f, 18f), open, GUIContent.none);
            if (GUI.Button(new Rect(tick.xMax, r.y, r.width - 140f, 20f), text, EditorStyles.boldLabel)) now = !open;
            GUI.Label(new Rect(r.xMax - 104f, r.y, 100f, 20f), all.Count(e => e.include) + " of " + all.Count, SboxWindowGui.GreyRight);
            if (now == open || search.Trim() != "") return;
            if (now) closed.Remove(key);
            else closed.Add(key);
        }

        static void Row(SboxRendererEntry e, bool sayWhere, SboxMenuPreview menu, bool buildTools, ref int count)
        {
            var r = SboxWindowGui.Line(ref count);
            var tick = new Rect(r.x + 18f, r.y, 18f, r.height);
            float width = Mathf.Clamp(r.width * 0.3f, 110f, 320f);
            var part = new Rect(r.xMax - width, r.y + 1f, width, 18f);
            var way = new Rect(part.x - 108f, r.y + 1f, 104f, 18f);
            var name = new Rect(tick.xMax, r.y, way.x - tick.xMax - 6f, r.height);
            var right = new Rect(way.x, r.y, r.xMax - way.x, r.height);

            e.include = EditorGUI.Toggle(tick, e.include);
            var parent = e.renderer.transform.parent;
            var label = new GUIContent(e.renderer.name + (sayWhere && parent != null ? "  (" + parent.name + ")" : ""), e.path + (string.IsNullOrEmpty(e.note) ? "" : "\n" + e.note) + "\nClick to show it in the Hierarchy.");
            using (new EditorGUI.DisabledScope(!e.include))
                if (GUI.Button(name, label, SboxWindowGui.Name)) EditorGUIUtility.PingObject(e.renderer);
            if (!e.include)
            {
                GUI.Label(right, new GUIContent(e.note, e.note), SboxWindowGui.Grey);
                return;
            }
            if (e.mergedBy != "" && !buildTools)
            {
                GUI.Label(right, new GUIContent("needs the build tools", "This outfit follows the body once " + e.mergedBy + " has merged it: switch on \"Run the avatar's build tools\" in the Options tab."), SboxWindowGui.Grey);
                return;
            }
            if (menu != null && menuCounts && menu.switched.Contains(e.renderer))
            {
                GUI.Label(right, new GUIContent("the avatar's menu switches it", "It's shown and hidden with the avatar's VRChat menu. What it starts as is in the Menu tab."), SboxWindowGui.Grey);
                return;
            }
            int was = !e.toggle ? 0 : e.defaultOn ? 1 : 2;
            int now = EditorGUI.Popup(way, was, Ways);
            if (now != was)
            {
                e.toggle = now != 0;
                if (now != 0) e.defaultOn = now == 1;
            }
            if (e.toggle) e.group = EditorGUI.TextField(part, e.group);
        }

        /// <summary>Whether the menu comes along, so its switches count.</summary>
        internal static bool menuCounts = true;

        bool Matches(SboxRendererEntry e)
        {
            var f = search.Trim();
            return f == "" || SboxWindowGui.Has(e.path, f) || SboxWindowGui.Has(e.group, f) || SboxWindowGui.Has(e.note, f);
        }
    }

    /// <summary>The Menu tab: the avatar's VRChat menu, what of it comes along and what it starts with.</summary>
    [Serializable]
    sealed class SboxMenuView
    {
        [SerializeField] string search = "";
        [SerializeField] bool showUseless;
        [SerializeField] List<string> open = new List<string>();

        public void Draw(SboxExportSettings s, SboxMenuPreview menu, Action read)
        {
            s.exportMenu = EditorGUILayout.ToggleLeft("Bring the avatar's VRChat menu along", s.exportMenu, EditorStyles.boldLabel);
            if (!s.exportMenu)
            {
                EditorGUILayout.LabelField("The avatar keeps the look it starts with. Its parts can still be switched one by one in the game (see Parts), and " +
                                           "animations that run by themselves, like a blink of its own, are left out.", SboxWindowGui.Wrapped);
                return;
            }
            EditorGUILayout.LabelField("Toggles, outfit switches, sliders and buttons work in s&box like in VRChat, whether VRCFury, Modular Avatar or you made them. " +
                                       "Animations that run by themselves, like a blink or moving ears, come along too. In the game, M opens the menu.", SboxWindowGui.Wrapped);
            EditorGUILayout.Space(4f);
            int changes = s.menuLeftOut.Count + s.menuStart.Count;
            if (menu == null)
            {
                EditorGUILayout.LabelField("You don't have to do anything here. To leave something out, or to change what the avatar starts with, look at the menu first.", SboxWindowGui.Wrapped);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Show the menu", GUILayout.Width(130f), GUILayout.Height(24f))) read();
                    GUILayout.Label("Takes a few seconds: the avatar's build tools run on a copy.", SboxWindowGui.Grey, GUILayout.Height(24f));
                }
                if (changes > 0) Changes(s);
                return;
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                search = SboxWindowGui.Filter(search);
                if (menu.useless > 0)
                    showUseless = GUILayout.Toggle(showUseless, new GUIContent("Show the " + menu.useless + " without use in s&box", "Entries for things s&box doesn't have or can't show: face tracking, sounds, locomotion, shader settings..."),
                        EditorStyles.toolbarButton, GUILayout.ExpandWidth(false));
                if (GUILayout.Button(new GUIContent("Read it again", "After changing the avatar"), EditorStyles.toolbarButton, GUILayout.Width(88f))) read();
            }
            if (changes > 0) Changes(s);
            foreach (var l in menu.log.Where(l => l.StartsWith(SboxAvatarExporter.Warn))) EditorGUILayout.HelpBox(l.Substring(SboxAvatarExporter.Warn.Length), MessageType.Warning);
            if (menu.useful == 0)
            {
                EditorGUILayout.HelpBox(menu.entries.Count == 0 ? "This avatar has no VRChat menu." : "Nothing in this avatar's menu changes anything that s&box can show.", MessageType.Info);
                if (!showUseless) return;
            }

            int line = 0;
            foreach (var e in menu.entries) Row(s, menu, e, 0, false, ref line);
        }

        static void Changes(SboxExportSettings s)
        {
            var parts = new List<string>();
            if (s.menuLeftOut.Count > 0) parts.Add(s.menuLeftOut.Count + (s.menuLeftOut.Count == 1 ? " entry is" : " entries are") + " left out");
            if (s.menuStart.Count > 0) parts.Add(s.menuStart.Count + (s.menuStart.Count == 1 ? " value starts" : " values start") + " differently than in VRChat");
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Your changes: " + string.Join(", ", parts) + ".", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("Undo them", "Everything comes along and starts as in VRChat"), EditorStyles.miniButton, GUILayout.Width(80f)))
                {
                    s.menuLeftOut.Clear();
                    s.menuStart.Clear();
                }
            }
        }

        bool Shows(SboxMenuPreview.Entry e)
        {
            if (!e.matters && !showUseless || e.name == "" && e.below.Count == 0) return false;
            var f = search.Trim();
            return f == "" || SboxWindowGui.Has(e.path, f) || e.below.Any(Shows);
        }

        void Row(SboxExportSettings s, SboxMenuPreview menu, SboxMenuPreview.Entry e, int depth, bool gone, ref int count)
        {
            if (!Shows(e)) return;
            bool page = e.kind == SboxMenu.Kind.Page;
            var r = SboxWindowGui.Line(ref count);
            float x = r.x + 2f + depth * 18f;
            bool isOpen = page && e.below.Count > 0 && (search.Trim() != "" || open.Contains(e.path));
            if (page && e.below.Count > 0)
            {
                bool to = EditorGUI.Foldout(new Rect(x, r.y + 1f, 14f, r.height), isOpen, GUIContent.none);
                if (to != isOpen) Fold(e.path, to);
            }
            x += 16f;

            bool mine = s.menuLeftOut.Contains(e.path);
            bool left = gone || mine;
            if (e.matters)
                using (new EditorGUI.DisabledScope(gone))
                {
                    EditorGUI.BeginChangeCheck();
                    bool to = EditorGUI.Toggle(new Rect(x, r.y, 16f, r.height), !left);
                    if (EditorGUI.EndChangeCheck())
                    {
                        if (to) s.menuLeftOut.Remove(e.path);
                        else if (!mine) s.menuLeftOut.Add(e.path);
                    }
                }
            x += 20f;
            var icon = new Rect(x, r.y + 1f, 19f, 19f);
            if (e.icon != null) GUI.DrawTexture(icon, e.icon, ScaleMode.ScaleToFit);
            x += 23f;

            const float Right = 190f;
            var right = new Rect(r.xMax - Right, r.y, Right, r.height);
            using (new EditorGUI.DisabledScope(left || !e.matters))
            {
                // Bold: it starts differently than in VRChat.
                float now = Start(s, menu, e.parameter), usual = Usual(menu, e.parameter);
                bool changed = e.parameter != "" && (e.kind == SboxMenu.Kind.Toggle ? Mathf.Approximately(now, e.value) != Mathf.Approximately(usual, e.value)
                                                                                    : e.kind == SboxMenu.Kind.Slider && !Mathf.Approximately(now, usual));
                if (GUI.Button(new Rect(x, r.y, right.x - x - 6f, r.height), new GUIContent(e.name, e.path), changed ? EditorStyles.boldLabel : SboxWindowGui.Name) && page) Fold(e.path, !isOpen);
                if (!e.matters) GUI.Label(right, page ? "" : "no use in s&box", SboxWindowGui.Grey);
                else if (e.kind == SboxMenu.Kind.Toggle && e.parameter != "")
                {
                    bool on = Mathf.Approximately(now, e.value);
                    bool to = EditorGUI.ToggleLeft(right, "on at the start", on);
                    // (Switched off, a toggle sets 0 in VRChat. One that stands for 0 is only left by switching on another.)
                    if (to != on && (to || e.value != 0f)) SetStart(s, menu, e.parameter, to ? e.value : 0f);
                }
                else if (e.kind == SboxMenu.Kind.Slider && e.parameter != "")
                {
                    float to = GUI.HorizontalSlider(new Rect(right.x, r.y + 3f, Right - 80f, r.height), now, 0f, 1f);
                    GUI.Label(new Rect(right.xMax - 74f, r.y, 74f, r.height), "starts at " + Mathf.RoundToInt(now * 100f) + "%", SboxWindowGui.Grey);
                    if (!Mathf.Approximately(to, now)) SetStart(s, menu, e.parameter, Mathf.Round(to * 100f) / 100f);
                }
                else GUI.Label(right, page ? e.below.Count == 0 ? "shown above" : "" : e.kind == SboxMenu.Kind.Button ? "button" : "stick", SboxWindowGui.Grey);
            }
            if (isOpen) foreach (var below in e.below) Row(s, menu, below, depth + 1, left, ref count);
        }

        void Fold(string path, bool to)
        {
            if (to) open.Add(path);
            else open.Remove(path);
        }

        static float Usual(SboxMenuPreview menu, string parameter) => menu.standard.TryGetValue(parameter, out var v) ? v : 0f;

        static float Start(SboxExportSettings s, SboxMenuPreview menu, string parameter)
        {
            var own = s.menuStart.FirstOrDefault(m => m.parameter == parameter);
            return own != null ? own.value : Usual(menu, parameter);
        }

        static void SetStart(SboxExportSettings s, SboxMenuPreview menu, string parameter, float to)
        {
            s.menuStart.RemoveAll(m => m.parameter == parameter);
            if (!Mathf.Approximately(to, Usual(menu, parameter))) s.menuStart.Add(new SboxMenuStart { parameter = parameter, value = to });
        }
    }
}
