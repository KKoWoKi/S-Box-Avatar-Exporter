using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SboxExport
{
    /// <summary>An avatar's VRChat menu and its parameters, read without needing the VRChat SDK at compile time.</summary>
    public sealed class SboxMenu
    {
        public sealed class Parameter
        {
            public string name = "";
            /// <summary>0 on/off, 1 whole number, 2 number.</summary>
            public int kind;
            public float standard;
            /// <summary>VRChat remembers it for the avatar.</summary>
            public bool saved;
            /// <summary>Other players see it.</summary>
            public bool synced = true;
        }

        public enum Kind { Button, Toggle, Page, Slider, TwoAxis, FourAxis }

        public sealed class Item
        {
            public string name = "";
            public Kind kind;
            /// <summary>What it sets, and to what. "" for nothing.</summary>
            public string parameter = "";
            public float value;
            /// <summary>For a submenu, its number in <see cref="pages"/>.</summary>
            public int page = -1;
            /// <summary>The parameters a slider or a puppet moves.</summary>
            public string[] axes = new string[0];
            /// <summary>A puppet's directions: up, right, down, left.</summary>
            public string[] labels = new string[0];
            public Texture2D icon;
        }

        public sealed class Page
        {
            public string name = "";
            public readonly List<Item> items = new List<Item>();
        }

        public readonly List<Parameter> parameters = new List<Parameter>();
        /// <summary>The first is the menu's start. A page can have more than eight entries here: s&box shows them on several.</summary>
        public readonly List<Page> pages = new List<Page>();

        /// <summary>The menu and the parameters of an avatar's descriptor. Both lists are empty when it has none.</summary>
        public static SboxMenu Read(Component descriptor)
        {
            var menu = new SboxMenu();
            if (descriptor == null) return menu;
            var so = new SerializedObject(descriptor);
            if (!(so.FindProperty("customExpressions")?.boolValue ?? true)) return menu;

            var list = so.FindProperty("expressionParameters")?.objectReferenceValue;
            if (list != null)
            {
                var all = new SerializedObject(list).FindProperty("parameters");
                for (int i = 0; all != null && i < all.arraySize; i++)
                {
                    var p = all.GetArrayElementAtIndex(i);
                    var name = Text(p, "name");
                    if (name == "" || menu.parameters.Any(x => x.name == name)) continue;
                    int type = p.FindPropertyRelative("valueType")?.intValue ?? 0;   // 0 int, 1 float, 2 bool
                    menu.parameters.Add(new Parameter
                    {
                        name = name,
                        kind = type == 2 ? 0 : type == 0 ? 1 : 2,
                        standard = p.FindPropertyRelative("defaultValue")?.floatValue ?? 0f,
                        saved = p.FindPropertyRelative("saved")?.boolValue ?? false,
                        synced = p.FindPropertyRelative("networkSynced")?.boolValue ?? true,
                    });
                }
            }

            var start = so.FindProperty("expressionsMenu")?.objectReferenceValue;
            if (start != null) menu.ReadPage(start, "", new Dictionary<Object, int>());

            // An entry for an on/off parameter turns it on, whatever number it carries. Unless another entry does that:
            // then 0 is meant ("Preset 1" and "Preset 2" for one parameter).
            foreach (var p in menu.parameters.Where(p => p.kind == 0))
            {
                var set = menu.pages.SelectMany(page => page.items).Where(i => i.parameter == p.name).ToList();
                bool pair = set.Any(i => i.value != 0f);
                foreach (var i in set) i.value = i.value != 0f || !pair ? 1f : 0f;
            }
            return menu;
        }

        static readonly string[] Onward = { "next", "next page", "more", "more...", "...", "\u2026", ">", ">>", "\u2192" };

        /// <summary>
        /// Whether a submenu only carries on the page it's on. VRChat fits eight entries on a page, so build tools (and
        /// people) put the rest behind a "Next" or "More" at its end.
        /// </summary>
        static bool CarriesOn(SerializedProperty control, Object below) =>
            Text(control, "parameter.name") == "" &&
            (Array.IndexOf(Onward, Regex.Replace(Text(control, "name"), "<[^<>]*>", "").Trim().ToLowerInvariant()) >= 0 || Regex.IsMatch(below.name, " \\(Page \\d+\\)$"));

        /// <summary>Reads a menu and the ones below it. One that leads back to itself is read once.</summary>
        int ReadPage(Object source, string name, Dictionary<Object, int> known)
        {
            if (known.TryGetValue(source, out int number)) return number;
            number = known[source] = pages.Count;
            var page = new Page { name = name };
            pages.Add(page);
            ReadItems(source, page, number, known);
            return number;
        }

        void ReadItems(Object source, Page page, int number, Dictionary<Object, int> known)
        {
            var controls = new SerializedObject(source).FindProperty("controls");
            for (int i = 0; controls != null && i < controls.arraySize; i++)
            {
                var c = controls.GetArrayElementAtIndex(i);
                int type = c.FindPropertyRelative("type")?.intValue ?? 0;
                var item = new Item
                {
                    name = Text(c, "name"),
                    kind = type == 101 ? Kind.Button : type == 102 ? Kind.Toggle : type == 103 ? Kind.Page : type == 201 ? Kind.TwoAxis :
                           type == 202 ? Kind.FourAxis : type == 203 ? Kind.Slider : Kind.Button,
                    parameter = Text(c, "parameter.name"),
                    value = c.FindPropertyRelative("value")?.floatValue ?? 1f,
                    icon = c.FindPropertyRelative("icon")?.objectReferenceValue as Texture2D,
                };
                var axes = c.FindPropertyRelative("subParameters");
                if (axes != null && axes.isArray && item.kind >= Kind.Slider)
                    item.axes = Enumerable.Range(0, axes.arraySize).Select(k => Text(axes.GetArrayElementAtIndex(k), "name")).ToArray();
                var labels = c.FindPropertyRelative("labels");
                if (labels != null && labels.isArray && item.kind >= Kind.TwoAxis)
                    item.labels = Enumerable.Range(0, labels.arraySize).Select(k => Text(labels.GetArrayElementAtIndex(k), "name")).ToArray();
                if (item.kind == Kind.Page)
                {
                    var below = c.FindPropertyRelative("subMenu")?.objectReferenceValue;
                    if (below == null) continue;
                    if (!known.ContainsKey(below) && CarriesOn(c, below))
                    {
                        known[below] = number;
                        ReadItems(below, page, number, known);
                        continue;
                    }
                    item.page = ReadPage(below, item.name, known);
                }
                page.items.Add(item);
            }
        }

        static string Text(SerializedProperty p, string name) => p.FindPropertyRelative(name)?.stringValue ?? "";
    }
}
