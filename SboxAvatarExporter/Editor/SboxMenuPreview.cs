using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SboxExport
{
    /// <summary>An avatar's VRChat menu for the window to show: what of it can come along to s&box, and what it starts with.</summary>
    public sealed class SboxMenuPreview : IDisposable
    {
        public sealed class Entry
        {
            public string name = "";
            /// <summary>"Page/Entry", as in <see cref="SboxExportSettings.menuLeftOut"/>.</summary>
            public string path = "";
            public SboxMenu.Kind kind;
            /// <summary>The parameter it starts from, and what it sets it to. "" for a page.</summary>
            public string parameter = "";
            public float value;
            /// <summary>It changes something that s&box shows.</summary>
            public bool matters;
            public Texture2D icon;
            /// <summary>What's on the page it opens. Empty for one that's already shown elsewhere.</summary>
            public readonly List<Entry> below = new List<Entry>();
        }

        public readonly List<Entry> entries = new List<Entry>();
        /// <summary>What VRChat starts each parameter with.</summary>
        public readonly Dictionary<string, float> standard = new Dictionary<string, float>();
        /// <summary>The avatar's meshes that the menu shows and hides.</summary>
        public readonly HashSet<Renderer> switched = new HashSet<Renderer>();
        public readonly List<string> log = new List<string>();
        /// <summary>How many entries (without pages) do something in s&box, and how many don't.</summary>
        public int useful, useless;

        /// <summary>Reads the menu from a copy of the avatar that its build tools processed, as an export does.</summary>
        public static SboxMenuPreview Read(SboxExportSettings s)
        {
            var p = new SboxMenuPreview();
            SboxBuiltAvatar built = null;
            try
            {
                if (s.applyBuildTools)
                {
                    built = SboxBuildTools.Build(s.avatarRoot, s.renderers);
                    if (built.root == null) p.log.AddRange(built.log);
                }
                if (built == null || built.root == null)
                {
                    built = SboxBuildTools.Copy(s.avatarRoot, s.renderers);
                    foreach (var e in built.entries) if (e.mergedBy != "") e.include = false;
                }
                // As VRChat has it. What was left out or starts differently is for the window to show.
                var w = s.With(built.root, built.entries);
                w.exportMenu = true;
                w.menuLeftOut = new List<string>();
                w.menuStart = new List<SboxMenuStart>();
                var toggles = new SboxToggles(SboxAvatarInfo.Read(built.root), w);
                p.log.AddRange(toggles.log);
                foreach (var x in toggles.menu.parameters) p.standard[x.name] = x.standard;
                // (The copy's meshes come in the order of the avatar's, and the ones the tools made after them.)
                for (int i = 0; i < s.renderers.Count && i < built.entries.Count; i++)
                    if (s.renderers[i].renderer != null && built.entries[i].renderer != null && toggles.Switches(built.entries[i].renderer, out _).Count > 0)
                        p.switched.Add(s.renderers[i].renderer);

                var icons = new Dictionary<Texture2D, Texture2D>();
                var seen = new HashSet<int>();
                void Page(int number, string path, List<Entry> to)
                {
                    if (number < 0 || number >= toggles.menu.pages.Count || !seen.Add(number)) return;
                    foreach (var item in toggles.menu.pages[number].items)
                    {
                        var e = new Entry
                        {
                            name = SboxToggles.Clean(item.name), kind = item.kind, value = item.value, matters = toggles.Matters(item), icon = Icon(item.icon, icons),
                            parameter = item.kind == SboxMenu.Kind.Slider && item.axes.Length > 0 ? item.axes[0] : item.kind == SboxMenu.Kind.Page ? "" : item.parameter,
                        };
                        e.path = path + e.name;
                        to.Add(e);
                        if (e.kind == SboxMenu.Kind.Page) Page(item.page, e.path + "/", e.below);
                        else if (e.matters) p.useful++;
                        else if (e.name != "") p.useless++;
                    }
                }
                Page(0, "", p.entries);
            }
            finally
            {
                built?.Dispose();
            }
            return p;
        }

        /// <summary>A copy of an icon: the build tools' own ones go with the avatar's copy.</summary>
        static Texture2D Icon(Texture2D source, Dictionary<Texture2D, Texture2D> known)
        {
            if (source == null) return null;
            if (known.TryGetValue(source, out var t)) return t;
            t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.LoadImage(SboxToggles.Small(source));
            return known[source] = t;
        }

        public void Dispose()
        {
            void Clear(List<Entry> list)
            {
                foreach (var e in list)
                {
                    if (e.icon != null) Object.DestroyImmediate(e.icon);
                    Clear(e.below);
                }
            }
            Clear(entries);
        }
    }
}
