# From Unity to a game with friends

This guide takes a VRChat avatar from Unity to a game of s&box Sandbox where your friends can see it.

## How it works

Two kinds of add-on on the Steam Workshop make it work:

- **[VRC Avatar Foundation](https://steamcommunity.com/sharedfiles/filedetails/?id=3857417679)**: the scripts that
  let players wear avatars. Everyone uses the same one.
- **One add-on per avatar**: just that avatar's model, materials and settings. The exporter makes these, and you
  publish them.

When you host a game, everyone who joins downloads the add-ons you have on, scripts included. So your friends don't
need to subscribe to anything: they join, wait for the download, and can pick any avatar you brought.

The catch: it's the **host's** add-ons that count. If a friend hosts instead, they need to subscribe to the same
add-ons first. Avatars you subscribed to don't come with you into someone else's game.

## What you need

- s&box, which comes with its editor.
- The Unity project your avatar is in, with the exporter installed (see [README.md](README.md#installing)) and
  Unity's FBX Exporter package.

## 1. Subscribe to the foundation

Open [VRC Avatar Foundation](https://steamcommunity.com/sharedfiles/filedetails/?id=3857417679) on the Steam Workshop
and press **Subscribe**. Its add-on is then on in Sandbox, and it loads when you press Play in the s&box editor too.

## 2. Export your avatar as an add-on

1. In Unity, open the scene your avatar is in. Right-click the avatar in the Hierarchy and choose **Export to s&box...**,
   or open **Tools > s&box Avatar Exporter** and click it there.
2. On the **Project** tab, make an add-on project for it:
   - **Short name** names the project and its files: `shiro` makes `vrcav_shiro`. Keep it once the avatar is on the
     Workshop.
   - **Make it in** is the folder for it, for example the one your other s&box projects are in.
   - **Organisation** can stay empty. You can pick it later, in s&box's Project Settings.
   - Click **Make the add-on**.

   If the avatar has a project already, the window finds it by itself, or you pick it with **...**.
3. Click **Export to s&box**. That takes a minute or two.

That's all it needs. The other tabs are for when you want something different:

- **Parts** has every mesh. Untick outfits you don't want: each one makes the download bigger.
- **Menu** shows the avatar's VRChat menu, once you click **Show the menu**. Untick what should stay behind, and tick what
  the avatar should start with, another outfit for example.
- **Options** has the rest, like the size of the textures.

The window remembers it all for each avatar. When the export is done, it says what came along and what to check.

The avatar's files go in a folder of its own, `models/vrc_avatars/<name>_<code>/`. The code belongs to the add-on
project, so two people's avatars with the same name don't cover each other's files. Projects made with 0.4.0 or older
have no code: there, give the avatar a name nobody else is likely to use (**Short name** in the options: `shiro_outfit2`
rather than `avatar`).

To try it, click **Open in s&box** and press Play there. (Or open `vrcav_<name>.sbproj` in the s&box editor yourself.) The
foundation loads with it. Hold **C** and click **Avatars**: your avatar is in the window. Once you wear it, **M** opens its
menu: hold M, point at something and let go, or press M shortly and click.

The game makes the avatar's picture in that window from its model. To use an image of your own, see
[A picture of its own](CUSTOMIZING.md#a-picture-of-its-own). It's best done before you publish.

Opening a project takes the s&box editor a few minutes, the first time above all. Its window freezes more than once
while it loads, and it may say "Not responding" or show a small **Stall Detected** box. Leave it alone: it usually
comes back by itself. Closing it only makes it start over.

## 3. Put the avatar on the Workshop

0. Navigate to your newly created project, open the `vrcav_<name>.sbproj`. If you can't open the project via 
   `.sbproj` format, navigate to your S&Box installation folder and open `sbox-dev.exe`.
   Add the `vrcav_<name>.sbproj` project to the S&Box editor and open it from there.

1. Click the project's name in the editor's title bar (top right), then **Publish..**. The **Workshop Publisher**
   window opens.

   Don't use **Publish Asset Pack…** from a folder's right-click menu in the Asset Browser. That opens the same
   window for just that one folder (it shows **Source folder**), as a separate item that leaves the rest out. It also
   uploads your source files: the avatar's FBX and textures.
2. On **Details**, leave **Workshop item** on **Create new item**. Optionally drop a picture onto **Preview image**
   (under 1 MB, so 512×512 is plenty: Steam refuses bigger previews, and s&box doesn't shrink them). Then choose who
   can see it under **Visibility**:
   - **Unlisted** (the default) is the one to use for friends. Anyone in your game can download it, but it doesn't
     show up in Workshop searches.
   - **Friends only** limits it to your Steam friends. Someone in your game who isn't your Steam friend may not be
     able to download it.
   - **Public** lists it on the Workshop for everyone.
3. On **Files**, click the `models/vrc_avatars/<name>` row to open it. The avatar's `.vrcav` file has to be in there. If
   it isn't, the game won't list the avatar: see [below](#a-project-you-made-in-the-sbox-editor).
4. Click **Create item**. When it's done, the button changes to **View on Workshop**: open the item's page and press
   **Subscribe**, so it's in the games you host

## 4. Play together

1. Make sure both add-ons are on. Subscribed add-ons start out on; Sandbox's add-ons page can switch them off.
2. Start Sandbox and host a game.
3. Your friends join your game (from your Steam profile, an invite, or s&box's list of games). Their game downloads
   both add-ons on the way in.
4. Everyone holds **C**, clicks **Avatars** and picks one. Everybody sees everybody's avatar, ragdolls included, and what
   they set in their menu (**M**).

## Updating an avatar

Export it again into the same project (the exporter remembers it), then publish again: it goes to the same Workshop
item. Players get the new version the next time they join. Restart s&box after publishing, so your own game has it
too.

## A project you made in the s&box editor

**Make the add-on** (step 2) makes a project that's set up for avatars. A project you made in the s&box editor
isn't: the avatar works when you press Play there, but once it's on the Workshop, the game doesn't list it.

**Why:** next to the avatar's model is a small file, `<name>.vrcav`. It holds what the model can't (bones, face, parts,
PhysBones), and it's how the Avatars window finds avatars. s&box doesn't know this kind of file, so it leaves it out of
the upload unless the project asks for it. In the editor the file is there, on your PC, so everything works.

**To check:** in the Workshop Publisher, open **Files** and click the `models/vrc_avatars/<name>` row. If there's a
`<name>.vmdl_c` in it but no `<name>.vrcav`, this is why.

**The easy way** is to let the exporter make the project: on its **Project** tab, click **Make a new add-on...**, export
the avatar into that one and publish it. To update the Workshop item you already have, pick it under **Workshop item** instead of **Create
new item**.

**To fix your own project**, change one line in its project file. The s&box editor has no setting for it in add-on
projects.

1. Close the s&box editor. While it's open it doesn't notice the change, and puts the old line back when you publish.
2. Open the project's folder, and in it the file that ends in `.sbproj`, with Notepad.
3. Find the line that starts with `"Resources"`. Normally it's this:

   ```
   "Resources": null,
   ```

   Change it to this, with the quotes and the comma:

   ```
   "Resources": "**/*.vrcav",
   ```

   It tells s&box to upload the project's `.vrcav` files too.
4. Save the file, open the project in the s&box editor again and click **Publish..**. The `.vrcav` file should be on
   **Files** now.
5. Click **Upload update**. Then restart s&box, so your own game gets the new version.

Two more things that the exporter's own projects have:

- A few letters and digits behind the name of the avatar's folder. Without them, your avatar and someone else's with the
  same name cover each other's files. So give it a **Short name** (in the options) that nobody else is likely to use,
  and export it again.
- s&box's **Sandbox Game Addon** template comes with a sample, a pet melon in `Assets/entity`. It goes into your
  upload too, unless you delete that folder.

## If something's wrong

| What you see | Why, and what to do |
|---|---|
| The s&box editor freezes when you open the project | Most likely it's still loading. While it starts, s&box checks thousands of its own files and stops answering for up to a minute at a time, with an empty project too. A slower PC takes longer. Close Unity and other big programs, then leave the editor alone for 10 minutes. Still frozen? In Steam, update s&box and verify its files (**Properties > Installed Files**), then open another project or a new, empty one. If that freezes too, it isn't the avatar. There's a [reported s&box bug](https://github.com/Facepunch/sbox-public/issues/12374) with which some projects never finish opening. We couldn't reproduce it, so we can't promise a fix. |
| The publisher shows a **Source folder** and only one folder | That's **Publish Asset Pack…** from a folder's menu. Close it and use the title bar's **Publish..** (step 3). |
| Holding **C** shows no **Avatars** icon or menu | The foundation isn't loaded in this game. Add-ons are only read when a game starts: subscribe first, then start the game, or restart it. In someone else's game, the host's add-ons count, not yours. In Sandbox's list of add-ons, check that VRC Avatar Foundation is on and shows no error; if it shows one, restart s&box so Steam gets the newest version. |
| The console says "Unable to load one or more of the requested types" about lots of add-ons, and the **Avatars** icon is missing | One broken add-on stops the scripts of the others from loading, the foundation's too: s&box loads them all together, and leaves out one after another until the rest works. The last of those lines usually names the broken one. Switch that add-on off and start a new game. In someone else's game, the host has to do it. |
| There's no **Avatars** icon, other add-ons with scripts are missing too, and the console says "Duplicate type declaration" | Two add-ons use the same name in their scripts, and s&box then loads no add-on's scripts at all. The foundation had that with another add-on until its update of 2026-12-26: restart s&box so Steam gets the newest one. If the message stays, two other add-ons clash. Switch off the ones you added or updated last and start a new game. In someone else's game, the host has to do it. |
| Your exported avatar isn't in the game | An export is a project, not an add-on yet. Open it in the s&box editor and press Play to try it (step 2), or publish it and subscribe to it (step 3). |
| Your avatar works in the s&box editor, but the game doesn't list it once it's on the Workshop | Its `.vrcav` file isn't in the upload, most likely because the project was made in the s&box editor. See [A project you made in the s&box editor](#a-project-you-made-in-the-sbox-editor). If the file is there: are you subscribed to the avatar, and did you restart s&box since? |
| The export stays at "Reading the avatar's menu and animations" | Version 0.5.0 could get stuck there for good on some avatars. End Unity in Windows' Task Manager and get the newest version of the exporter. Since 0.5.1, the export goes on without the menu if reading it takes longer than two minutes. |
| **M** opens a wheel with only **Avatar** in it, or without some of the avatar's menu | The avatar was exported with a version older than 0.5.0, before menus came along: export it again. The same if its report says "the avatar's animator came out wrong": 0.5.1 fixes a cause of that. If only some entries are missing, they do things s&box can't show, like sounds or face tracking. The exporter's **Menu** tab lists them. |
| Parts switch that shouldn't, or the menu switches nothing | The avatar was exported with 0.5.0 or newer, but the foundation is older. Restart s&box so Steam gets the newest one. |
| An outfit is torn apart, on an avatar with lots of outfits | Exports made with 0.4.1 could do that to very big avatars. Export it again. |
| The Avatars window doesn't list your avatar, or says "No avatars here yet" | Its add-on isn't loaded. Are you in a game where the host has it on? In the editor: is the foundation subscribed (step 1)? |
| Your avatar's own picture doesn't show in the Avatars window | It needs a sprite, not just the image: see [A picture of its own](CUSTOMIZING.md#a-picture-of-its-own). In the s&box editor, the console says what's missing once the window has been open. If it shows there but not in the game, publish the avatar again and restart s&box, which also gets you the newest foundation. |
| Friends see the normal Sandbox player instead of your avatar | Their game doesn't have the avatar. Check that the host has its add-on on, and that its visibility lets them download it (Unlisted). |
| The avatar is stretched like spaghetti, or its hair and tail are stiff | It was put on with another player model add-on. Those list every human-like model, these avatars too, but can't move them right. Take it off there and pick it in **Avatars** instead. |
| Your s&box character's hair, beard, clothes or watch show on the avatar, you see two bodies at once, or the avatar stands with its arms out | Another player model add-on has a model on you as well. Set it back to its default there. The newest foundation also copes with both by itself: restart s&box so Steam gets it. |
| The arms or legs bend the wrong way, or the avatar stands on its toes | Restart s&box so Steam gets the newest foundation. If the avatar was exported with 0.4.0 or older, export it again too: s&box threw away bones without a mesh on them, often an arm's. |
| The avatar, or a big part of it, stays frozen with its arms out while you walk | One mesh on more than 255 bones, which s&box can't move. Avatar optimisers make them by merging everything into one. Since 0.4.1 the exporter cuts such a mesh into several: export again. |
| Part of a mesh is blown up or torn apart | A blend shape set far past its range. VRChat stops it at the end of the range; so does the exporter since 0.4.1. Export again. |
| The avatar, or its head, is all white or one bright colour | A glow without its mask. Fixed in 0.4.1: export again. If it's still too bright, the report names the material: switch its emission off in Unity and export again. |
| The avatar looks flat, or the light on it looks wrong | Its normals are missing or broken, which toon shaders don't show. Since 0.4.1 missing ones are worked out. If it still looks wrong, tick **Recalculate normals** in the options and export again. |
| Hair, ears or a tail don't move | The report's PhysBones line says how many came along, and its notes why others didn't. DynamicBones have to become PhysBones first: **VRChat SDK > Utilities > Convert DynamicBones To PhysBones**. |
| The avatar looks different in another way | See [CUSTOMIZING.md](CUSTOMIZING.md). |
| The export says something you don't understand | The report, `<name>_export_report.txt`, is next to the avatar's files in the s&box project. **Check these** at the top is what probably needs a fix; the notes at the end say what was guessed or left out. |

If none of this helps, open an issue on GitHub or leave a comment on the foundation's Workshop page. The export report
says the most about an avatar that looks wrong, and `sbox/logs/sbox.log` (in Steam's `steamapps/common` folder) about
an add-on that doesn't load. Look through them first: they can hold folder names from your PC.

## Avatars from sbox.game links

The Avatars window also has a box for sbox.game links. It doesn't work at the moment: s&box doesn't let add-ons see which
files an upload has, and the foundation doesn't download what it can't check first. Share avatars as Workshop add-ons, as
described above.
