using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SboxExport
{
    /// <summary>
    /// An s&amp;box add-on project that holds one avatar, made to go on the Steam Workshop. It has no code of its own:
    /// the VRC Avatar Foundation add-on brings the scripts. Everyone in a game can wear and see the avatar when the
    /// host has both add-ons enabled, because everyone who joins downloads the host's add-ons.
    /// </summary>
    public static class SboxAddonProject
    {
        /// <summary>The project metadata key that marks an avatar add-on.</summary>
        public const string MetaKey = "VrcAvatarAddon";

        /// <summary>The project metadata key with the <see cref="FolderId"/>.</summary>
        public const string FolderIdKey = "VrcAvatarFolderId";

        /// <summary>The scene the editor opens, and plays with the Play button.</summary>
        const string SceneFile = "scenes/avatar_test.scene";

        /// <summary>A package ident for the avatar's add-on: lowercase letters, digits and underscores.</summary>
        public static string Ident(string name)
        {
            var id = "vrcav_" + SboxNames.File(name, "avatar");
            return id.Length > 32 ? id.Substring(0, 32).TrimEnd('_') : id;
        }

        /// <summary>The project's .sbproj, or null if the folder hasn't got one.</summary>
        public static string ProjectFile(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
            return Directory.GetFiles(folder, "*.sbproj").FirstOrDefault();
        }

        /// <summary>The script the VRC Avatar Foundation add-on is recognised by.</summary>
        const string FoundationScript = "Assets/vrc_avatars/scripts/VrcAvatarPlayer.csx";

        /// <summary>
        /// Is this the VRC Avatar Foundation add-on? It has its scripts already, and everything in its Assets folder
        /// goes into its upload, so an avatar exported into it is uploaded with it.
        /// </summary>
        public static bool IsFoundation(string folder)
        {
            return ProjectFile(folder) != null && File.Exists(Path.Combine(folder, FoundationScript));
        }

        /// <summary>Was this project made by <see cref="Create"/>, to hold one avatar?</summary>
        public static bool IsAvatarAddon(string folder)
        {
            return Regex.IsMatch(ProjectText(folder), "\"" + MetaKey + "\"\\s*:\\s*true");
        }

        /// <summary>
        /// A few letters and digits that end the name of this add-on's avatar folder ("mayo_4f0c91d2"). s&amp;box puts the
        /// files of all the add-ons in a game into one place, so two add-ons with a "mayo" folder would load each other's
        /// avatar. Empty for projects made before version 0.4.1: their avatars stay where they were published.
        /// </summary>
        public static string FolderId(string folder)
        {
            var found = Regex.Match(ProjectText(folder), "\"" + FolderIdKey + "\"\\s*:\\s*\"([a-z0-9_]+)\"");
            return found.Success ? found.Groups[1].Value : "";
        }

        /// <summary>The names of the avatars a project holds.</summary>
        public static List<string> Avatars(string folder)
        {
            var assets = Path.Combine(folder, "Assets");
            if (!Directory.Exists(assets)) return new List<string>();
            return Directory.GetFiles(assets, "*.vrcav", SearchOption.AllDirectories).Select(Path.GetFileNameWithoutExtension).Distinct().ToList();
        }

        static string ProjectText(string folder)
        {
            var file = ProjectFile(folder);
            if (file == null) return "";
            try { return File.ReadAllText(file); }
            catch (IOException) { return ""; }
        }

        /// <summary>
        /// Makes the project in <paramref name="folder"/>, which has to be missing or empty. <paramref name="org"/> is
        /// the sbox.game organisation it's published under; empty leaves it to be picked in the editor's Project Settings.
        /// </summary>
        public static void Create(string folder, string ident, string title, string org)
        {
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                throw new Exception(folder + " already has files in it. Pick another folder.");

            org = SboxNames.File(org ?? "", "");
            if (org.Length == 0) org = "local";
            if (string.IsNullOrWhiteSpace(title)) title = ident;

            SboxIO.WriteText(Path.Combine(folder, ident + ".sbproj"),
                "{\n" +
                "  \"Title\": " + SboxIO.Json(title.Trim()) + ",\n" +
                "  \"Type\": \"addon\",\n" +
                "  \"Org\": " + SboxIO.Json(org) + ",\n" +
                "  \"Ident\": " + SboxIO.Json(ident) + ",\n" +
                "  \"Schema\": 1,\n" +
                "  \"IncludeSourceFiles\": false,\n" +
                "  \"Resources\": \"**/*.vrcav\",\n" +
                "  \"PublishUsedAssetsOnly\": false,\n" +
                "  \"PackageReferences\": [],\n" +
                "  \"EditorReferences\": null,\n" +
                "  \"Mounts\": null,\n" +
                "  \"IsStandaloneOnly\": false,\n" +
                "  \"Metadata\": {\n" +
                "    \"StartupScene\": \"" + SceneFile + "\",\n" +
                "    \"ParentPackage\": \"facepunch.sandbox\",\n" +
                "    \"" + MetaKey + "\": true,\n" +
                "    \"" + FolderIdKey + "\": \"" + Guid.NewGuid().ToString("N").Substring(0, 8) + "\"\n" +
                "  }\n" +
                "}\n");

            SboxIO.WriteText(Path.Combine(folder, "Assets", SceneFile), Scene());
            SboxIO.WriteText(Path.Combine(folder, "README.txt"), Readme(ident));
        }

        /// <summary>Sandbox's own testing scene: the flat map it starts new add-ons with.</summary>
        static string Scene() =>
            "{\n" +
            "  \"__guid\": \"" + Guid.NewGuid() + "\",\n" +
            "  \"GameObjects\": [\n" +
            "    {\n" +
            "      \"__guid\": \"" + Guid.NewGuid() + "\",\n" +
            "      \"__version\": 2,\n" +
            "      \"Flags\": 0,\n" +
            "      \"Name\": \"Map\",\n" +
            "      \"Position\": \"0,0,0\",\n" +
            "      \"Rotation\": \"0,0,0,1\",\n" +
            "      \"Scale\": \"1,1,1\",\n" +
            "      \"Tags\": \"\",\n" +
            "      \"Enabled\": true,\n" +
            "      \"NetworkMode\": 2,\n" +
            "      \"NetworkFlags\": 0,\n" +
            "      \"NetworkOrphaned\": 0,\n" +
            "      \"NetworkTransmit\": true,\n" +
            "      \"OwnerTransfer\": 1,\n" +
            "      \"Components\": [\n" +
            "        {\n" +
            "          \"__type\": \"Sandbox.MapInstance\",\n" +
            "          \"__guid\": \"" + Guid.NewGuid() + "\",\n" +
            "          \"__enabled\": true,\n" +
            "          \"Flags\": 0,\n" +
            "          \"__version\": 1,\n" +
            "          \"EnableCollision\": true,\n" +
            "          \"MapName\": \"3819030036\",\n" +
            "          \"NoOrigin\": false,\n" +
            "          \"OnComponentDestroy\": null,\n" +
            "          \"OnComponentDisabled\": null,\n" +
            "          \"OnComponentEnabled\": null,\n" +
            "          \"OnComponentFixedUpdate\": null,\n" +
            "          \"OnComponentStart\": null,\n" +
            "          \"OnComponentUpdate\": null,\n" +
            "          \"OnMapLoaded\": null,\n" +
            "          \"OnMapUnloaded\": null,\n" +
            "          \"UseMapFromLaunch\": false\n" +
            "        }\n" +
            "      ],\n" +
            "      \"Children\": []\n" +
            "    }\n" +
            "  ],\n" +
            "  \"SceneProperties\": {\n" +
            "    \"NetworkInterpolation\": true,\n" +
            "    \"TimeScale\": 1,\n" +
            "    \"WantsSystemScene\": true,\n" +
            "    \"Metadata\": {}\n" +
            "  },\n" +
            "  \"ResourceVersion\": 3,\n" +
            "  \"Title\": null,\n" +
            "  \"Description\": null,\n" +
            "  \"__references\": [],\n" +
            "  \"__version\": 3\n" +
            "}\n";

        static string Readme(string ident) =>
            "This s&box add-on holds one VRC avatar. The s&box Avatar Exporter made it.\n" +
            "\n" +
            "It has no scripts: the VRC Avatar Foundation add-on brings them. Players can wear and see this avatar in a\n" +
            "game whose host has both add-ons enabled.\n" +
            "\n" +
            "To put it on the Steam Workshop:\n" +
            "1. Open " + ident + ".sbproj in the s&box editor. That takes a few minutes. Its window freezes now and then\n" +
            "   while it loads, and may say \"Not responding\": leave it alone, it usually comes back by itself.\n" +
            "2. In Project Settings, set Organization Ident to your sbox.game organisation, if it says \"local\".\n" +
            "   That menu can make one for you (Create New Organisation).\n" +
            "3. Click the project's name in the editor's title bar, then Publish.. (not Publish Asset Pack from a\n" +
            "   folder's menu: that uploads one folder on its own). The Workshop Publisher window opens.\n" +
            "4. Leave Workshop item on Create new item and Visibility on Unlisted. A picture is optional: keep it under\n" +
            "   1 MB (512x512 is plenty), Steam refuses bigger ones.\n" +
            "5. The Files tab should list models and scenes. Click Create item.\n" +
            "6. When it says View on Workshop, open the item's page and Subscribe, so it's in the games you host.\n" +
            "\n" +
            "To update it, export the avatar into this project again and publish again: it goes to the same item.\n" +
            "GUIDE.md, which comes with the s&box Avatar Exporter, explains all of this step by step.\n";
    }
}
