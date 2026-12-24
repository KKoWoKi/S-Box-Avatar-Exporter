using System;
using System.Collections.Generic;
using UnityEngine;

namespace SboxExport
{
    [Serializable]
    public class SboxRendererEntry
    {
        public Renderer renderer;
        public string path = "";
        /// <summary>Export this mesh at all.</summary>
        public bool include = true;
        /// <summary>false: always visible. true: becomes a body group the player can switch on/off.</summary>
        public bool toggle = true;
        /// <summary>Body group name. Meshes sharing a name are switched together.</summary>
        public string group = "";
        /// <summary>Starting state of the body group.</summary>
        public bool defaultOn = true;
        public string note = "";
        /// <summary>
        /// An outfit's mesh on the outfit's own armature: the build tool that merges that armature into the avatar's
        /// ("Modular Avatar", "VRCFury"). Exported only when the build tools run (<see cref="SboxExportSettings.applyBuildTools"/>).
        /// </summary>
        public string mergedBy = "";
        /// <summary>The object right under the avatar that holds an outfit's mesh. "" for the avatar's own meshes.</summary>
        public string owner = "";
        /// <summary>What the scan gave it, to tell that from what was changed in the window.</summary>
        public string scannedGroup = "";
        public bool scannedOn, scannedInclude, scannedToggle;

        public SboxRendererEntry Copy() => (SboxRendererEntry)MemberwiseClone();
    }

    /// <summary>A parameter of the avatar's VRChat menu, and what it starts as in s&box.</summary>
    [Serializable]
    public class SboxMenuStart
    {
        public string parameter = "";
        public float value;
    }

    [Serializable]
    public class SboxExportSettings
    {
        public GameObject avatarRoot;
        /// <summary>Folder that contains the .sbproj.</summary>
        public string sboxProjectPath = "";
        /// <summary>Folder inside the project's Assets folder.</summary>
        public string assetFolder = "models/vrc_avatars";
        public string modelName = "";
        public string title = "";
        public List<SboxRendererEntry> renderers = new List<SboxRendererEntry>();

        public bool keepAllBlendShapes = false;
        public bool exportExpressions = true;
        /// <summary>Comma separated blend shape names to use for blinking (empty = detect).</summary>
        public string blinkShapes = "";

        public bool unlit = false;
        [Range(0, 1)] public float roughness = 0.85f;
        public int maxTextureSize = 2048;
        public bool flipNormalGreen = false;
        public bool translucentAsAlphaTest = false;
        /// <summary>Work out every mesh's normals from its shape instead of using the avatar's own.</summary>
        public bool recalculateNormals = false;

        /// <summary>Write the avatar's PhysBones and PhysBone colliders to the .vrcav for the s&box runtime to simulate.</summary>
        public bool exportPhysBones = true;

        /// <summary>
        /// Carry over the avatar's VRChat menu with everything it switches (parts, blend shapes, materials, bones), and the
        /// animations that run by themselves (its own blink, moving ears), for the foundation to play.
        /// </summary>
        public bool exportMenu = true;
        /// <summary>Menu entries to leave out, as "Page/Entry".</summary>
        public List<string> menuLeftOut = new List<string>();
        /// <summary>What the avatar starts with, where that's not what its VRChat parameters say.</summary>
        public List<SboxMenuStart> menuStart = new List<SboxMenuStart>();

        /// <summary>
        /// Export a copy of the avatar that its VRChat build tools (Modular Avatar and other NDMF plugins, VRCFury, the
        /// SDK's own steps) have processed, as an upload does: outfits on their own armature come out merged into the
        /// avatar's, with the tools' settings applied. Steps that only matter for real uploads (Poiyomi's and lilToon's
        /// material locking) are left out. The avatar in the scene is not touched.
        /// </summary>
        public bool applyBuildTools = true;

        /// <summary>
        /// Anim graph named in the model. s&box only builds the lip sync (viseme) table for models that have one;
        /// the avatar never runs it, so the stock human graph that ships with s&box is enough.
        /// </summary>
        public string animGraph = "models/citizen_human/animgraphs/human.vanmgrph";

        /// <summary>The same settings for another copy of the avatar and its meshes.</summary>
        public SboxExportSettings With(GameObject root, List<SboxRendererEntry> meshes)
        {
            var c = (SboxExportSettings)MemberwiseClone();
            c.avatarRoot = root;
            c.renderers = meshes;
            return c;
        }

        /// <summary>
        /// Goes behind the model name in the folder's name, so no other add-on has the same folder: see
        /// <see cref="SboxAddonProject.FolderId"/>. Set when exporting; empty outside avatar add-ons.
        /// </summary>
        [NonSerialized] public string folderId = "";

        public string AssetDir => (assetFolder.Trim().Trim('/', '\\').Replace('\\', '/') + "/" + SboxNames.File(modelName ?? "", "avatar") +
                                   (string.IsNullOrEmpty(folderId) ? "" : "_" + folderId)).ToLowerInvariant();
        public string SharedDir => (assetFolder.Trim().Trim('/', '\\').Replace('\\', '/') + "/shared").ToLowerInvariant();
    }

    /// <summary>Optional overrides for batch mode (-sboxConfig file.json), matched against renderer paths.</summary>
    [Serializable]
    public class SboxBatchConfig
    {
        public string[] exclude = new string[0];
        public string[] include = new string[0];
        public string[] alwaysOn = new string[0];
        public string[] defaultOn = new string[0];
        public string[] defaultOff = new string[0];
        public SboxGroupOverride[] groups = new SboxGroupOverride[0];
        public bool keepAllBlendShapes = false;
        public bool unlit = false;
        public bool recalculateNormals = false;
        public float roughness = -1;
        public int maxTextureSize = 0;
        public string blinkShapes = "";
        public string title = "";
        public string animGraph = ""; // "" = keep the default, "none" = no anim graph
        public bool noMenu = false;
        public string[] menuLeftOut = new string[0];
        public SboxMenuStart[] menuStart = new SboxMenuStart[0];
    }

    [Serializable]
    public class SboxGroupOverride
    {
        public string name = "";
        public string[] paths = new string[0];
    }
}
