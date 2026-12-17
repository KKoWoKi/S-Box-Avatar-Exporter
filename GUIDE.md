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

Give the avatar a name nobody else is likely to use (**Model name**: `shiro_outfit2` rather than `avatar`). Every
avatar's files go in `models/vrc_avatars/<name>/`, and two add-ons using the same name would cover each other's files.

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
| The publisher shows a **Source folder** and only one folder | That's **Publish Asset Pack…** from a folder's menu. Close it and use the title bar's **Publish..** (step 4). |
| Your avatar isn't in the Avatars window, or it says "No avatars here yet" | Its add-on isn't loaded. Are you in a game where the host has it on? In the editor: is the foundation subscribed (step 1)? |
| Friends see the normal Sandbox player instead of your avatar | Their game doesn't have the avatar. Check that the host has its add-on on, and that its visibility lets them download it (Unlisted). |
| The avatar is in the list but looks wrong | See [CUSTOMIZING.md](CUSTOMIZING.md). |
| The export report or the window says something you don't understand | The report is `models/vrc_avatars/<name>/<name>_export_report.txt` in the s&box project. Its notes at the end say what was guessed or left out. |

## Avatars from sbox.game links

Pasting an sbox.game link into the Avatars window is the other way to share an avatar: each player's game downloads
it when it's needed, whoever hosts. The exporter doesn't make those upload projects yet, so the Workshop add-ons above
are the way to go for now.
