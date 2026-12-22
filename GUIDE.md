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

1. In Unity, open **Tools > s&box Avatar Exporter** and drag your avatar into **Avatar**.
2. Click **New avatar add-on...** and choose a folder for the project, for example the folder your other s&box
   projects are in. It makes a project called `vrcav_<name>` there and picks it as the place to export to. If the
   avatar has a project already, choose the folder that one is in: the exporter offers to use it.
3. Check the meshes and parts, then click **Export to s&box**.

Outfits you've put on the avatar with Modular Avatar or VRCFury come along, each as a part you switch in the game
(hold **C**, **Avatars**, then the parts list). Untick the ones you don't want: every outfit makes the download
bigger. To start in an outfit, switch it on and the avatar's own clothes off in Unity before exporting.

The avatar's files go in a folder of its own, `models/vrc_avatars/<name>_<code>/`. The code belongs to the add-on
project, so two people's avatars with the same name don't cover each other's files. Projects made with 0.4.0 or older
have no code: there, give the avatar a name nobody else is likely to use (**Model name**: `shiro_outfit2` rather than
`avatar`).

When it's done, the window says what came along and what to check.

To try it: open `vrcav_<name>.sbproj` (in the folder from step 3) in the s&box editor and press Play. The foundation
loads with it. Hold **C** and click **Avatars**: your avatar is in the window.

## 3. Put the avatar on the Workshop

0. Navigate to your newly created project, open the `vrcav_<name>.sbproj`. If you can't open the project via 
   `.sbproj` format, navigate to your S&Box installation folder and open `sbox-dev.exe`.
   Add the `vrcav_<name>.sbproj` project to the S&Box editor and open it from there.

1. Click the project's name in the editor's title bar (top right), then **Publish..**. The **Workshop Publisher**
   window opens.

   Don't use **Publish Asset Pack…** from a folder's right-click menu in the Asset Browser. That opens the same
   window for just that one folder (it shows **Source folder**), as a separate item that leaves the rest out.
2. On **Details**, leave **Workshop item** on **Create new item**. Optionally drop a picture onto **Preview image**
   (under 1 MB, so 512×512 is plenty: Steam refuses bigger previews, and s&box doesn't shrink them). Then choose who
   can see it under **Visibility**:
   - **Unlisted** (the default) is the one to use for friends. Anyone in your game can download it, but it doesn't
     show up in Workshop searches.
   - **Friends only** limits it to your Steam friends. Someone in your game who isn't your Steam friend may not be
     able to download it.
   - **Public** lists it on the Workshop for everyone.
3. Click **Create item**. When it's done, the button changes to **View on Workshop**: open the item's page and press
   **Subscribe**, so it's in the games you host

## 4. Play together

1. Make sure both add-ons are on. Subscribed add-ons start out on; Sandbox's add-ons page can switch them off.
2. Start Sandbox and host a game.
3. Your friends join your game (from your Steam profile, an invite, or s&box's list of games). Their game downloads
   both add-ons on the way in.
4. Everyone holds **C**, clicks **Avatars** and picks one. Everybody sees everybody's avatar, ragdolls included.

## Updating an avatar

Export it again into the same project (the exporter remembers it), then publish again: it goes to the same Workshop
item. Players get the new version the next time they join. Restart s&box after publishing, so your own game has it
too.

## If something's wrong

| What you see | Why, and what to do |
|---|---|
| The publisher shows a **Source folder** and only one folder | That's **Publish Asset Pack…** from a folder's menu. Close it and use the title bar's **Publish..** (step 3). |
| Holding **C** shows no **Avatars** icon or menu | The foundation isn't loaded in this game. Add-ons are only read when a game starts: subscribe first, then start the game, or restart it. In someone else's game, the host's add-ons count, not yours. In Sandbox's list of add-ons, check that VRC Avatar Foundation is on and shows no error; if it shows one, restart s&box so Steam gets the newest version. |
| Your exported avatar isn't in the game | An export is a project, not an add-on yet. Open it in the s&box editor and press Play to try it (step 2), or publish it and subscribe to it (step 3). |
| The Avatars window doesn't list your avatar, or says "No avatars here yet" | Its add-on isn't loaded. Are you in a game where the host has it on? In the editor: is the foundation subscribed (step 1)? |
| Friends see the normal Sandbox player instead of your avatar | Their game doesn't have the avatar. Check that the host has its add-on on, and that its visibility lets them download it (Unlisted). |
| The avatar is stretched like spaghetti, or its hair and tail are stiff | It was put on with another player model add-on. Those list every human-like model, these avatars too, but can't move them right. Take it off there and pick it in **Avatars** instead. |
| Your s&box character's hair, beard, clothes or watch show on the avatar, you see two bodies at once, or the avatar stands with its arms out | Another player model add-on has a model on you as well. Set it back to its default there. The newest foundation also copes with both by itself: restart s&box so Steam gets it. |
| The arms or legs bend the wrong way, or the avatar stands on its toes | Restart s&box so Steam gets the newest foundation. If the avatar was exported with 0.4.0 or older, export it again too: s&box threw away bones without a mesh on them, often an arm's. |
| The avatar, or a big part of it, stays frozen with its arms out while you walk | One mesh on more than 255 bones, which s&box can't move. Avatar optimisers make them by merging everything into one. Since 0.4.1 the exporter cuts such a mesh into several: export again. |
| Part of a mesh is blown up or torn apart | A blend shape set far past its range. VRChat stops it at the end of the range; so does the exporter since 0.4.1. Export again. |
| The avatar, or its head, is all white or one bright colour | A glow without its mask. Fixed in 0.4.1: export again. If it's still too bright, the report names the material: switch its emission off in Unity and export again. |
| The avatar looks flat, or the light on it looks wrong | Its normals are missing or broken, which toon shaders don't show. Since 0.4.1 missing ones are worked out. If it still looks wrong, tick **Recalculate normals** and export again. |
| Hair, ears or a tail don't move | The report's PhysBones line says how many came along, and its notes why others didn't. DynamicBones have to become PhysBones first: **VRChat SDK > Utilities > Convert DynamicBones To PhysBones**. |
| The avatar looks different in another way | See [CUSTOMIZING.md](CUSTOMIZING.md). |
| The export says something you don't understand | The report, `<name>_export_report.txt`, is next to the avatar's files in the s&box project. **Check these** at the top is what probably needs a fix; the notes at the end say what was guessed or left out. |

If none of this helps, open an issue on GitHub or leave a comment on the foundation's Workshop page. The export report
says the most about an avatar that looks wrong, and `sbox/logs/sbox.log` (in Steam's `steamapps/common` folder) about
an add-on that doesn't load. Look through them first: they can hold folder names from your PC.

## Avatars from sbox.game links

Pasting an sbox.game link into the Avatars window is the other way to share an avatar: each player's game downloads
it when it's needed, whoever hosts. The exporter doesn't make those upload projects yet, so the Workshop add-ons above
are the way to go for now.
