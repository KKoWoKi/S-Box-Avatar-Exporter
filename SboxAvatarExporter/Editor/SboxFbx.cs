using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace SboxExport
{
    /// <summary>
    /// Calls Unity's FBX Exporter package (com.unity.formats.fbx) by reflection, so this tool compiles even
    /// when the package is missing. Uses binary FBX, model only, world-absolute positions, no Maya renaming.
    /// </summary>
    public static class SboxFbx
    {
        public static bool Available => FindAssembly() != null;

        static Assembly FindAssembly() =>
            AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Unity.Formats.Fbx.Editor");

        public static bool Export(string path, GameObject root, out string error, out bool binary)
        {
            using (new NoCleanUp()) return Write(path, root, out error, out binary);
        }

        /// <summary>
        /// Unity's FBX package keeps a list of its objects that isn't made for two threads at once: while an export adds to
        /// it, C#'s clean-up thread takes out what's no longer used. Now and then that breaks the list, and Unity crashes
        /// at the start of one of the next exports. So the clean-up waits while this writes a file.
        /// </summary>
        sealed class NoCleanUp : IDisposable
        {
            readonly ManualResetEvent waiting = new ManualResetEvent(false), done = new ManualResetEvent(false);

            /// <summary>The clean-up thread gets stuck at the first of these it takes away, until the file is written.</summary>
            sealed class Stop
            {
                readonly NoCleanUp owner;
                public Stop(NoCleanUp owner) { this.owner = owner; }
                ~Stop()
                {
                    owner.waiting.Set();
                    owner.done.WaitOne(TimeSpan.FromMinutes(3));
                }
            }

            public NoCleanUp()
            {
                // First what earlier exports have left.
                GC.Collect();
                GC.WaitForPendingFinalizers();
                for (int i = 0; i < 5 && !waiting.WaitOne(0); i++)
                {
                    // (Made on a thread of its own: this one's memory could hold on to them.)
                    var maker = new Thread(() => { for (int k = 0; k < 20; k++) new Stop(this); });
                    maker.Start();
                    maker.Join();
                    GC.Collect();
                    waiting.WaitOne(500);
                }
            }

            public void Dispose()
            {
                done.Set();
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        static bool Write(string path, GameObject root, out string error, out bool binary)
        {
            error = null;
            binary = false;
            var asm = FindAssembly();
            if (asm == null)
            {
                error = "Unity's FBX Exporter package is not installed (Window > Package Manager > FBX Exporter).";
                return false;
            }

            var exporter = asm.GetType("UnityEditor.Formats.Fbx.Exporter.ModelExporter");
            if (exporter == null) { error = "FBX Exporter: ModelExporter type not found."; return false; }

            try
            {
                var settingsType = asm.GetType("UnityEditor.Formats.Fbx.Exporter.ExportModelSettingsSerialize");
                var optionsIface = asm.GetType("UnityEditor.Formats.Fbx.Exporter.IExportOptions");
                var dataIface = asm.GetType("UnityEditor.Formats.Fbx.Exporter.IExportData");
                if (settingsType != null && optionsIface != null && dataIface != null)
                {
                    var opts = Activator.CreateInstance(settingsType, true);
                    Call(opts, "SetExportFormat", Enum(asm, "ExportFormat", "Binary"));
                    Call(opts, "SetModelAnimIncludeOption", Enum(asm, "Include", "Model"));
                    Call(opts, "SetObjectPosition", Enum(asm, "ObjectPosition", "WorldAbsolute"));
                    Call(opts, "SetExportUnredererd", true);
                    Call(opts, "SetUseMayaCompatibleNames", false);
                    Call(opts, "SetAnimatedSkinnedMesh", false);
                    Call(opts, "SetKeepInstances", false);
                    Call(opts, "SetEmbedTextures", false);
                    Call(opts, "SetPreserveImportSettings", false);

                    var dictType = typeof(Dictionary<,>).MakeGenericType(typeof(GameObject), dataIface);
                    var method = exporter.GetMethod("ExportObjects", BindingFlags.NonPublic | BindingFlags.Static, null,
                        new[] { typeof(string), typeof(UnityEngine.Object[]), optionsIface, dictType }, null);
                    if (method != null)
                    {
                        var result = method.Invoke(null, new object[] { path, new UnityEngine.Object[] { root }, opts, null }) as string;
                        if (result == null) { error = "FBX Exporter returned no file."; return false; }
                        binary = true;
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[s&box exporter] Binary FBX export via options failed, falling back to the public API: " + (e.InnerException ?? e).Message);
            }

            // Public API fallback (uses the project's FBX export settings, ASCII by default). s&box reads both.
            var pub = exporter.GetMethod("ExportObject", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string), typeof(UnityEngine.Object) }, null);
            if (pub == null) { error = "FBX Exporter: no usable export method."; return false; }
            var r = pub.Invoke(null, new object[] { path, root }) as string;
            if (r == null) { error = "FBX Exporter returned no file."; return false; }
            return true;
        }

        static object Enum(Assembly asm, string nested, string value)
        {
            var t = asm.GetType("UnityEditor.Formats.Fbx.Exporter.ExportSettings+" + nested);
            if (t == null) throw new Exception("enum ExportSettings." + nested + " not found");
            return System.Enum.Parse(t, value);
        }

        static void Call(object target, string method, object arg)
        {
            var m = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .FirstOrDefault(x => x.Name == method && x.GetParameters().Length == 1);
            if (m == null) throw new Exception(method + " not found on " + target.GetType().Name);
            m.Invoke(target, new[] { arg });
        }
    }
}
