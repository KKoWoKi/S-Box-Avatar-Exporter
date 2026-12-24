using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace SboxExport
{
    /// <summary>A copy of an avatar that its VRChat build tools processed, and the export's meshes on that copy.</summary>
    public sealed class SboxBuiltAvatar : IDisposable
    {
        /// <summary>The processed copy. Null when the build tools didn't run or failed.</summary>
        public GameObject root;
        /// <summary>The export's meshes, pointing at the copy's renderers (null when <see cref="root"/> is).</summary>
        public List<SboxRendererEntry> entries;
        public readonly List<string> log = new List<string>();
        internal Dictionary<string, HashSet<string>> tempBefore;

        /// <summary>Removes the copy and what the tools made for it.</summary>
        public void Dispose()
        {
            if (root != null) Object.DestroyImmediate(root);
            root = null;
            if (tempBefore != null) SboxBuildTools.CleanTemp(tempBefore);
            tempBefore = null;
        }
    }

    /// <summary>
    /// Runs an avatar's VRChat build tools on a copy of it, as an upload does: Modular Avatar and the other NDMF
    /// plugins, VRCFury and the SDK's own steps. Outfits on their own armature come out merged into the avatar's, and
    /// the tools' settings (shape changes, removed objects and so on) are applied. The SDK is reached by reflection,
    /// through the same entry point VRCFury's test copies and the Av3 Emulator use. Steps only a real upload needs
    /// (Poiyomi's and lilToon's material locking) are left out while it runs, as VRCFury and the Av3 Emulator do.
    /// </summary>
    public static class SboxBuildTools
    {
        const string CallbacksName = "VRC.SDKBase.Editor.BuildPipeline.VRCBuildPipelineCallbacks";
        const string PreprocessName = "VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback";

        /// <summary>Upload-only steps: Poiyomi's material locking and lilToon's shader setup.</summary>
        static readonly HashSet<string> UploadOnly = new HashSet<string> { "LockMaterialsOnUpload", "VRChatModule" };

        /// <summary>Where NDMF (Modular Avatar) and VRCFury keep what they make during a build.</summary>
        static readonly string[] TempFolders =
        {
            "Packages/nadena.dev.ndmf/__Generated", "Packages/com.vrcfury.temp", "Packages/com.vrcfury.temp/Builds",
        };

        /// <summary>Components marking a copy the build tools already processed (VRCFury test copies, NDMF bakes).</summary>
        static readonly HashSet<string> BuiltMarkers = new HashSet<string> { "VRCFuryTest", "AlreadyProcessedTag" };

        static Type callbacks;
        static bool searched;

        static Type Callbacks
        {
            get
            {
                if (!searched) { searched = true; callbacks = FindType(CallbacksName); }
                return callbacks;
            }
        }

        static MethodInfo Preprocess => Callbacks?.GetMethod("OnPreprocessAvatar", BindingFlags.Public | BindingFlags.Static,
            null, new[] { typeof(GameObject) }, null);

        /// <summary>True when the VRChat Avatars SDK is in the project, so the build steps can run.</summary>
        public static bool Available => Preprocess != null;

        /// <summary>
        /// Copies the avatar, runs the build steps on the copy and points the export's meshes at the copy's renderers.
        /// Doesn't throw: when the tools can't run or fail, the result has no root and its log says why.
        /// Dispose the result once the export is written.
        /// </summary>
        public static SboxBuiltAvatar Build(GameObject avatar, List<SboxRendererEntry> entries)
        {
            var b = new SboxBuiltAvatar();
            if (!Available)
            {
                b.log.Add("Build tools: the VRChat Avatars SDK isn't in this project, so they didn't run.");
                return b;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                b.log.Add("Build tools: Unity is in Play mode, so they didn't run.");
                return b;
            }
            if (avatar.GetComponents<Component>().Any(c => c != null && BuiltMarkers.Contains(c.GetType().Name)))
            {
                b.log.Add("Build tools: this avatar is a copy they already processed (a test copy), so it was exported as it is.");
                return b;
            }

            var clock = Stopwatch.StartNew();
            b.tempBefore = TempSnapshot();
            try
            {
                var copy = b.root = CopyOf(avatar);

                // Pair the renderers and objects up before the tools move, merge or remove anything.
                var pair = Pairs(avatar, copy);
                var myObjects = avatar.GetComponentsInChildren<Transform>(true);
                var theirObjects = copy.GetComponentsInChildren<Transform>(true);
                var twin = new Dictionary<Transform, Transform>();
                for (int i = 0; i < myObjects.Length && i < theirObjects.Length; i++) twin[myObjects[i]] = theirObjects[i];

                var steps = StepList();
                if (steps == null && UploadOnlyStepsExist())
                    b.log.Add("Build tools: the SDK's list of build steps wasn't found, so upload-only steps (material locking) may have run too.");
                var left = LeaveOutUploadOnly(steps);
                var ran = steps == null ? new List<string>() : steps.Cast<object>().Where(x => x != null)
                    .Select(x => x.GetType().Assembly.GetName().Name).Distinct().OrderBy(x => x).ToList();
                bool ok;
                try
                {
                    ok = (bool)Preprocess.Invoke(null, new object[] { copy });
                }
                finally
                {
                    PutBack(steps, left);
                }

                if (!ok || copy == null)
                {
                    b.log.Add("Build tools: a build step failed (the Console says which), so the avatar was exported as it is " +
                              "and outfits on their own armature were left out.");
                    b.Dispose();
                    return b;
                }

                b.entries = new List<SboxRendererEntry>();
                var source = new Dictionary<SboxRendererEntry, Renderer>();
                foreach (var e in entries)
                {
                    var c = e.Copy();
                    source[c] = e.renderer;
                    c.renderer = e.renderer != null && pair.TryGetValue(e.renderer, out var r) && r != null ? r : null;
                    if (c.renderer == null && e.renderer != null && e.include)
                    {
                        c.include = false;
                        c.note = "removed by the avatar's build tools";
                    }
                    b.entries.Add(c);
                }
                StartAsBuilt(avatar, b, source, twin);
                // Meshes the tools made (merged meshes and the like) come out like any other.
                var known = new HashSet<Renderer>(pair.Values.Where(r => r != null));
                foreach (var e in SboxAvatarInfo.Read(copy).ScanRenderers())
                {
                    if (e.renderer == null || known.Contains(e.renderer)) continue;
                    e.note = "made by the build tools" + (string.IsNullOrEmpty(e.note) ? "" : "; " + e.note);
                    b.entries.Add(e);
                }

                b.log.Add("Build tools: ran on a copy of the avatar, as an upload does" +
                          (ran.Count > 0 ? " (" + string.Join(", ", ran) + ")" : "") + ", in " +
                          (clock.ElapsedMilliseconds / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " s.");
                if (left.Count > 0)
                    b.log.Add("Build tools: left out the upload-only steps " + string.Join(", ", left.Select(x => x.Value.GetType().Name).Distinct()) + ".");
            }
            catch (Exception e)
            {
                var inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                Debug.LogException(inner);
                b.log.Add("Build tools: failed (" + inner.Message + "), so the avatar was exported as it is and outfits on " +
                          "their own armature were left out.");
                b.Dispose();
            }
            return b;
        }

        /// <summary>A plain copy of the avatar, for when the build tools don't run: the export changes things on it, and never on the avatar itself.</summary>
        public static SboxBuiltAvatar Copy(GameObject avatar, List<SboxRendererEntry> entries)
        {
            var b = new SboxBuiltAvatar { root = CopyOf(avatar), entries = new List<SboxRendererEntry>() };
            var pair = Pairs(avatar, b.root);
            foreach (var e in entries)
            {
                var c = e.Copy();
                c.renderer = e.renderer != null && pair.TryGetValue(e.renderer, out var r) ? r : null;
                b.entries.Add(c);
            }
            return b;
        }

        static GameObject CopyOf(GameObject avatar)
        {
            // Next to the avatar, so the copy has the same place and scale in the world.
            var copy = Object.Instantiate(avatar, avatar.transform.parent, true);
            if (avatar.transform.parent == null && copy.scene != avatar.scene) SceneManager.MoveGameObjectToScene(copy, avatar.scene);
            copy.name = avatar.name;
            copy.SetActive(true);
            return copy;
        }

        static Dictionary<Renderer, Renderer> Pairs(GameObject avatar, GameObject copy)
        {
            var mine = avatar.GetComponentsInChildren<Renderer>(true);
            var theirs = copy.GetComponentsInChildren<Renderer>(true);
            var pair = new Dictionary<Renderer, Renderer>();
            for (int i = 0; i < mine.Length && i < theirs.Length; i++) pair[mine[i]] = theirs[i];
            return pair;
        }

        /// <summary>
        /// The tools set each toggle's starting state (Modular Avatar's Object Toggles apply their menu defaults), so the
        /// copy starts as VRChat shows the avatar. Parts still as the scan made them follow it, and an outfit's mesh the
        /// outfit's own toggles switch off at the start becomes a part of its own. Objects are followed up the avatar's
        /// own hierarchy, with the copy's on/off states, as the tools may have moved them.
        /// </summary>
        static void StartAsBuilt(GameObject avatar, SboxBuiltAvatar b, Dictionary<SboxRendererEntry, Renderer> source,
            Dictionary<Transform, Transform> twin)
        {
            var info = SboxAvatarInfo.Read(avatar);
            bool On(Transform t, Transform stop)
            {
                for (var p = t; p != null && p != stop; p = p.parent)
                    if (twin.TryGetValue(p, out var built) && built != null && !built.gameObject.activeSelf) return false;
                return true;
            }
            var turned = new List<string>();
            var split = new List<string>();
            foreach (var c in b.entries)
            {
                if (c.renderer == null || !c.include || string.IsNullOrEmpty(c.scannedGroup)) continue;
                var mesh = source.TryGetValue(c, out var original) && original != null ? original.transform : null;
                if (mesh == null || !mesh.IsChildOf(avatar.transform)) continue;
                var top = info.TopUnderRoot(mesh);
                if (c.mergedBy != "" && c.group == c.scannedGroup && c.group != info.OwnPart(mesh) && !On(mesh, top))
                {
                    c.group = info.OwnPart(mesh);
                    split.Add(SboxIO.RelativePath(avatar.transform, mesh));
                }
                bool on = On(mesh, avatar.transform) && c.renderer.enabled;
                if (c.toggle && c.defaultOn == c.scannedOn && on != c.defaultOn)
                {
                    c.defaultOn = c.scannedOn = on;
                    turned.Add(c.group + (on ? " on" : " off"));
                }
            }
            if (split.Count > 0)
                b.log.Add("Build tools: switched off inside their outfit at the start, so parts of their own: " + string.Join(", ", split) + ".");
            if (turned.Count > 0)
                b.log.Add("Build tools: parts that start as the avatar's menu defaults say, not as in the scene: " +
                          string.Join(", ", turned.Distinct()) + ".");
        }

        /// <summary>The SDK's list of build steps: the same private list Modular Avatar, VRCFury and the Av3 Emulator edit.</summary>
        static IList StepList() =>
            Callbacks?.GetField("_preprocessAvatarCallbacks", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as IList;

        static List<KeyValuePair<int, object>> LeaveOutUploadOnly(IList steps)
        {
            var left = new List<KeyValuePair<int, object>>();
            if (steps == null) return left;
            for (int i = 0; i < steps.Count; i++)
                if (steps[i] != null && UploadOnly.Contains(steps[i].GetType().Name)) left.Add(new KeyValuePair<int, object>(i, steps[i]));
            for (int k = left.Count - 1; k >= 0; k--) steps.RemoveAt(left[k].Key);
            return left;
        }

        static void PutBack(IList steps, List<KeyValuePair<int, object>> left)
        {
            if (steps == null) return;
            foreach (var kv in left) steps.Insert(Math.Min(kv.Key, steps.Count), kv.Value);
        }

        static bool UploadOnlyStepsExist()
        {
            var step = FindType(PreprocessName);
            return step != null && TypeCache.GetTypesDerivedFrom(step).Any(t => UploadOnly.Contains(t.Name));
        }

        static Dictionary<string, HashSet<string>> TempSnapshot()
        {
            var d = new Dictionary<string, HashSet<string>>();
            foreach (var f in TempFolders)
                d[f] = Directory.Exists(f) ? new HashSet<string>(Directory.GetFileSystemEntries(f).Select(Slash)) : null;
            return d;
        }

        /// <summary>Deletes what the tools added to their temporary folders since the snapshot; what was there stays.</summary>
        internal static void CleanTemp(Dictionary<string, HashSet<string>> before)
        {
            foreach (var kv in before)
            {
                var folder = kv.Key;
                if (!Directory.Exists(folder)) continue;
                if (kv.Value == null && folder.EndsWith("__Generated"))
                {
                    // NDMF made the folder for this build (it deletes it after an upload too).
                    AssetDatabase.DeleteAsset(folder);
                    continue;
                }
                var had = kv.Value ?? new HashSet<string>();
                foreach (var p in Directory.GetFileSystemEntries(folder).Select(Slash))
                {
                    var name = Path.GetFileName(p);
                    if (had.Contains(p) || name.EndsWith(".meta") || name == "package.json") continue;
                    AssetDatabase.DeleteAsset(p);
                }
            }
        }

        static string Slash(string p) => p.Replace('\\', '/');

        static Type FindType(string fullName)
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try { t = a.GetType(fullName, false); } catch { }
                if (t != null) return t;
            }
            return null;
        }
    }
}
