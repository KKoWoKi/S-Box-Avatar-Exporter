using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace SboxExport
{
    /// <summary>
    /// Remembers what was chosen for each avatar (its s&box project, its name, what comes along), so exporting it again
    /// takes one click. Kept in the Unity project's UserSettings folder, one small file per avatar.
    /// </summary>
    public static class SboxExportMemory
    {
        const string Folder = "UserSettings/SboxAvatarExporter";

        static string FileOf(GameObject avatar)
        {
            // An object in a scene that was never saved has no id yet: its name has to do.
            var id = GlobalObjectId.GetGlobalObjectIdSlow(avatar);
            return Folder + "/" + Hash128.Compute(id.assetGUID.Empty() ? avatar.name : id.ToString()) + ".json";
        }

        public static void Keep(SboxExportSettings s)
        {
            if (s.avatarRoot == null) return;
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(FileOf(s.avatarRoot), JsonUtility.ToJson(s, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[s&box exporter] The settings for " + s.avatarRoot.name + " couldn't be saved: " + e.Message);
            }
        }

        /// <summary>
        /// Puts back what was chosen for this avatar. <paramref name="s"/> has the avatar and its meshes as they are now: only
        /// what was changed by hand is put back on those, so changes in Unity still count.
        /// </summary>
        public static bool Recall(SboxExportSettings s)
        {
            var file = FileOf(s.avatarRoot);
            if (!File.Exists(file)) return false;
            var avatar = s.avatarRoot;
            var meshes = s.renderers;
            s.renderers = new List<SboxRendererEntry>();
            try
            {
                JsonUtility.FromJsonOverwrite(File.ReadAllText(file), s);
                PutBack(s.renderers, meshes);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[s&box exporter] " + file + " couldn't be read: " + e.Message);
                return false;
            }
            finally
            {
                s.avatarRoot = avatar;
                s.renderers = meshes;
            }
        }

        /// <summary>Carries over what was changed by hand from one reading of the avatar's meshes to a newer one.</summary>
        public static void PutBack(List<SboxRendererEntry> kept, List<SboxRendererEntry> meshes)
        {
            var byPath = new Dictionary<string, SboxRendererEntry>();
            foreach (var kv in Numbered(kept)) byPath[kv.Key] = kv.Value;
            foreach (var kv in Numbered(meshes))
            {
                if (!byPath.TryGetValue(kv.Key, out var was)) continue;
                var e = kv.Value;
                if (was.include != was.scannedInclude) e.include = was.include;
                if (was.toggle != was.scannedToggle) e.toggle = was.toggle;
                if (was.group != was.scannedGroup) e.group = was.group;
                if (was.defaultOn != was.scannedOn) e.defaultOn = was.defaultOn;
            }
        }

        /// <summary>The meshes by path. (Objects next to each other can have the same name.)</summary>
        static IEnumerable<KeyValuePair<string, SboxRendererEntry>> Numbered(List<SboxRendererEntry> list)
        {
            var times = new Dictionary<string, int>();
            foreach (var e in list)
            {
                times.TryGetValue(e.path, out int n);
                times[e.path] = n + 1;
                yield return new KeyValuePair<string, SboxRendererEntry>(e.path + "#" + n, e);
            }
        }

        [Serializable]
        sealed class Titled { public string Title = ""; }

        /// <summary>
        /// Looks for the avatar add-on this avatar was exported to before, by the reports exports leave next to the model, and
        /// takes over its project, names and which meshes were left out. <paramref name="near"/>: a folder with s&box projects.
        /// </summary>
        public static bool Find(SboxExportSettings s, string near)
        {
            if (string.IsNullOrEmpty(near) || !Directory.Exists(near)) return false;
            try
            {
                var start = "Avatar: " + s.avatarRoot.name + "  ->  ";
                var inside = "Assets/" + s.assetFolder.Trim().Trim('/', '\\');
                foreach (var report in Directory.GetDirectories(near).Select(p => Path.Combine(p, inside)).Where(Directory.Exists)
                             .SelectMany(Directory.GetDirectories).SelectMany(d => Directory.GetFiles(d, "*_export_report.txt"))
                             .OrderByDescending(File.GetLastWriteTimeUtc))
                {
                    var lines = File.ReadAllLines(report);
                    var project = report.Replace('\\', '/');
                    project = project.Substring(0, project.LastIndexOf("/" + inside + "/", StringComparison.OrdinalIgnoreCase));
                    if (lines.Length < 3 || !lines[1].StartsWith(start) || !SboxAddonProject.IsAvatarAddon(project)) continue;
                    var model = Regex.Match(lines[2], @"([^/\s]+)\.vmdl");
                    if (!model.Success) continue;

                    s.sboxProjectPath = project;
                    s.modelName = model.Groups[1].Value;
                    var data = Path.Combine(Path.GetDirectoryName(report), s.modelName + ".vrcav");
                    var title = File.Exists(data) ? JsonUtility.FromJson<Titled>(File.ReadAllText(data))?.Title : "";
                    if (!string.IsNullOrWhiteSpace(title)) s.title = title;
                    // (Meshes that were left out for a reason have it behind their path.)
                    var left = new HashSet<string>(lines.SkipWhile(l => l != "Not exported:").Skip(1).TakeWhile(l => l.StartsWith("  ")).Select(l => l.Substring(2)));
                    foreach (var e in s.renderers) if (left.Contains(e.path)) e.include = false;
                    return true;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[s&box exporter] Looking for earlier exports in " + near + " failed: " + e.Message);
            }
            return false;
        }
    }
}
