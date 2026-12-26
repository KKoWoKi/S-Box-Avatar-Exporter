# s&box Avatar Exporter

A Unity editor tool that turns a VRChat avatar into an avatar for s&box Sandbox. Players wear it with the
[VRC Avatar Foundation](https://steamcommunity.com/sharedfiles/filedetails/?id=3857417679) add-on from the Steam
Workshop, and everyone in the game sees it.

Version 0.5.1. What changed: [CHANGELOG.md](CHANGELOG.md).

## What it brings over

- **Model**: an FBX and an s&box `.vmdl`, with the skeleton rebuilt cleanly and the avatar's current pose as the rest
  pose.
- **Materials**: lilToon, Poiyomi, Standard and Graphlit toon shaders become s&box's standard material: main texture
  times colour, lilToon's HSV adjustment, cutout or transparent with alpha masks, two-sided, normal map, and glow
  (emission) with its masks, mixed with the base colour the way lilToon and Poiyomi do.
- **The VRChat menu**: toggles, buttons, outfit switches, sliders and sticks, made with VRCFury, Modular Avatar or by
  hand, with everything they do to parts, blend shapes, materials and bones. See [The avatar's menu](#the-avatars-menu).
- **Its own animations**: ones that run by themselves, like a hand-made blink, moving ears or a wagging tail.
- **Parts**: clothes, hair pieces and the like can also be switched on and off one by one, like GMod bodygroups.
- **Outfits**: outfits put on the avatar with Modular Avatar or VRCFury, merged onto its skeleton with their
  PhysBones. See [Outfits](#outfits).
- **Face**: the 15 VRChat visemes, so the avatar lip-syncs to s&box voice chat; blinking; and the hand-gesture
  expressions from the avatar's FX controller.
- **PhysBones**: the avatar's VRC PhysBones and PhysBone colliders, with VRChat's curves applied.
- **Height**: the player becomes as tall as the avatar.

The rest happens in the game, in the foundation add-on: the player's animations (walking, running, jumping,
crouching, swimming) play on the avatar, held items go into its hands, weapons show its arms in first person, it
keeps its look as a ragdoll, and everyone in the game sees everyone's avatar.

## Requirements

- Unity 2022.3 (made with 2022.3.22f1) with Unity's **FBX Exporter** package (`com.unity.formats.fbx`, tested with
  4.2.1).
- An avatar set up with the VRChat Avatars SDK (tested with 3.10.6). The exporter reads the SDK's components by
  name, so it compiles without the SDK, but the visemes, eye height, expressions and PhysBones come from them.
- s&box, which comes with its editor.

## Installing

1. Download this repository (**Code > Download ZIP**, or a release).
2. Put the `SboxAvatarExporter` folder, the one with `Editor` in it, into your avatar project's `Assets` folder. Keep
   the `.meta` files.
3. If the project doesn't have the FBX Exporter yet, the exporter's window has a button that installs it. By hand:
   **Window > Package Manager > Unity Registry > FBX Exporter > Install**.

The exporter is under **Tools > s&box Avatar Exporter**. To update it, replace the folder with the newer one.

## Quick start

[GUIDE.md](GUIDE.md) goes through this step by step.

1. Subscribe to [VRC Avatar Foundation](https://steamcommunity.com/sharedfiles/filedetails/?id=3857417679) on the
   Steam Workshop.
2. In Unity, right-click your avatar in the Hierarchy and choose **Export to s&box...** (or open **Tools > s&box Avatar
   Exporter** and pick it there).
3. On the **Project** tab, give it a short name, pick a folder and click **Make the add-on**. That makes an s&box add-on
   project for this avatar.
4. Click **Export to s&box**.
5. Click **Open in s&box**. The editor takes a few minutes to open a project, and stops answering now and then while it
   loads: leave it alone, it usually comes back. Press Play to try the avatar (hold C, then **Avatars**), then publish
   it to the Steam Workshop.
6. Host a Sandbox game with both add-ons on. Friends who join download them on the way in.

## The exporter window

**Avatar** at the top is the object with the VRC Avatar Descriptor. With none picked, the window lists the avatars in the
open scenes. The **Export to s&box** button is always at the bottom, with what's still missing next to it.

- **Project**: the name players see, and the s&box project the avatar goes to. For an avatar without one, **Make the
  add-on** makes it:
  - **Short name** names the project and the avatar's files. Keep it once the avatar is on the Workshop.
  - **Organisation** is your organisation's ident on sbox.game, which Workshop uploads go under. Empty is fine: pick it
    later in s&box's Project Settings.
- **Parts**: the avatar's meshes, and those of every outfit. What's ticked comes along. Anything that isn't **Always
  shown** is a part players switch, and meshes with the same part name switch together. What the avatar's menu switches
  is switched there. Meshes on an armature that nothing merges, EditorOnly objects, and effects that cover the whole
  screen start unticked, with the reason next to them.
- **Menu**: the avatar's VRChat menu. **Show the menu** reads it, to leave entries out or change what the avatar starts
  with. You don't have to: without that, all of it comes along. See [The avatar's menu](#the-avatars-menu).
- **Options**: what comes along (**Facial expressions**, **PhysBones**, **Run the avatar's build tools**, **Keep all
  blend shapes**), how it looks (**Largest texture size**, **Roughness**, **Unlit materials**, **Cut out what's
  transparent** for hair drawn in the wrong order, **Recalculate normals** for an avatar that looks flat or oddly
  shaded, **Flip the normal maps' green**), and special cases (**Blink shapes**, names and folders, and **Anim graph**,
  see below).

The window remembers all of this for each avatar, in the Unity project's `UserSettings/SboxAvatarExporter` folder. For an
avatar you exported with an older version, it looks for the project next to the last one you used, and takes over its
names and the meshes you left out.

After an export the window says what came along, what to check, and what was guessed or left out. The same is in the
report next to the avatar's files.

Where it exports to decides what it writes:

| Project | What happens |
|---|---|
| An avatar add-on (made by the exporter) | Only the avatar goes in. This is the one to publish. |
| The VRC Avatar Foundation's own project | Fine for trying an avatar out, but it would go into the foundation's upload. The window warns. |
| A Sandbox add-on you made in the s&box editor | The avatar works there, but s&box leaves its `.vrcav` file out of the upload, so the game doesn't list it. [GUIDE.md](GUIDE.md#a-project-you-made-in-the-sbox-editor) says how to fix that. |
| Any other s&box project | The avatar's files are written, but nothing in that project wears them. |

The files, in the project's `Assets` folder:

```
models/vrc_avatars/<name>_<code>/<name>.fbx
models/vrc_avatars/<name>_<code>/<name>.vmdl
models/vrc_avatars/<name>_<code>/<name>.vrcav    everything the model can't hold (bones, face, parts, menu, PhysBones, height)
models/vrc_avatars/<name>_<code>/materials/*.vmat, *.png
models/vrc_avatars/<name>_<code>/<name>_export_report.txt
```

The code belongs to the add-on project. Add-ons made before 0.4.1, and other s&box projects, have none (`<name>/`).

Exporting again overwrites them, and the s&box editor picks up the change. [CUSTOMIZING.md](CUSTOMIZING.md) says what
to change where.

The model names the stock `models/citizen_human/animgraphs/human.vanmgrph` as its anim graph. The avatar never runs
it (the player body's pose is copied instead), but s&box only builds a model's lip sync table when the model has an
anim graph. Change **Anim graph** (or `"animGraph"` in `overrides.json`, `"none"` to leave it out) for another one.

## The avatar's menu

Before exporting, the exporter copies the avatar, runs its build tools on the copy (see [Outfits](#outfits)), and reads the
menu and the animator they leave, whether VRCFury, Modular Avatar or you made them. In the game, **M** opens the menu as
a wheel, with its pages and pictures.

**What comes along**: toggles, buttons, sliders and sticks that

- show and hide things, outfits that switch each other off or share one number included;
- change blend shapes, like the ones that shrink the body under an outfit, or a hair style;
- swap materials;
- move, turn or resize bones;

and the animations that run without any menu, like a blink of the avatar's own or moving ears. "Write Defaults" can be on
or off. VRChat's saved parameters are kept for the next time, and the synced ones are shared with the other players.

**What doesn't**: face tracking, sliders for material settings (hue, glow, dissolve), sounds, particles, lights,
constraints, contacts, and VRChat's own layers for walking, sitting, AFK and emotes (GoGo Loco). Entries that only do
such things are left out of the menu; the **Menu** tab can show them.

It needs VRC Avatar Foundation in its newest version, which Steam brings when s&box restarts.

If reading an avatar's animator takes more than two minutes, the export goes on without the menu, and the report says so.

## Outfits

Put outfits on the avatar the way you would for VRChat, with Modular Avatar (Merge Armature) or VRCFury (Armature
Link). Before exporting, the exporter copies the avatar and runs its VRChat build tools on the copy, the same steps an
upload runs: the outfits' bones are merged into the avatar's skeleton, their PhysBones come along, and what the tools
set up (Blendshape Sync, Shape Changer, objects they remove) is applied. Steps only an upload needs, like Poiyomi's and
lilToon's material locking, are left out. The avatar in the scene isn't changed, and the copy is removed afterwards.

- An outfit that the avatar's menu switches is switched there. Any other becomes one part, named after the outfit's
  object. Give its meshes different part names to switch them separately. A mesh switched off inside its outfit (the
  other of two skirts) is a part of its own.
- Everything starts as the avatar does in VRChat: as in the scene, with the build tools' menu defaults applied (a Modular
  Avatar toggle that starts on). The report lists parts that start differently from the scene. What you set by hand
  stays as you set it.
- The avatar's own clothes are parts too: switch them off in the game to wear an outfit instead, or switch them off
  in Unity before exporting so the avatar starts in the outfit.
- PhysBones of an outfit that's switched off rest until it's shown.
- s&box can switch up to 63 parts. With more than that, the least important ones always show, and the report says which.
  Untick outfits you don't need: each one also makes the avatar's files bigger.
- Untick **Run the avatar's build tools** in the options to export the avatar as it is in the scene. Outfits on their own
  armature are then left out, and so are the toggles those tools make.

## In the game

Hold C and click **Avatars** (the icon at the top left, or the **Avatars** menu in the bar along the top). The window
lists every avatar that's loaded, with the worn avatar's parts and expressions, its height, a first-person setting (see
your legs or body when you look down), and safety limits for avatars from sbox.game links. An avatar can have
[a picture of its own](CUSTOMIZING.md#a-picture-of-its-own) in there.

| Key | Opens |
|---|---|
| M | The avatar's menu, as a wheel |
| H | The same wheel at the expressions |
| J | The same wheel at the parts the menu doesn't switch |

Tap the key and click, or hold it, point at something and let go. The Avatars window can change these keys. Expressions,
parts and the menu are synced to other players.

## Batch mode

```
Unity.exe -batchmode -projectPath "<your Unity project>" -executeMethod SboxExport.SboxAvatarExporterBatch.Run
  -sboxScene "Assets/MyAvatar/MyAvatar.unity" -sboxAvatar "MyAvatar"
  -sboxProject "<folder with your .sbproj>" -sboxName myavatar -sboxTitle "My Avatar"
  [-sboxDiag diag.txt] [-sboxDiagOnly] [-sboxConfig overrides.json]
  [-sboxNewAddon "<folder for the avatar's add-on project>" [-sboxOrg yourorg]] [-sboxNoBuildTools]
```

Leave out `-quit`: Unity closes by itself when the export is done, and with `-quit` it would close before that. Leave
out `-nographics` too: textures are read through the graphics card, and the exporter stops without one.

`-sboxNewAddon` makes the avatar's add-on project in that folder (or uses the one already there) and exports into it
instead of `-sboxProject`. `-sboxNoBuildTools` exports the avatar as it is in the scene, without running its build
tools first.

`overrides.json` (all optional; paths are relative to the avatar, `*` at the end matches a prefix):

```json
{
  "exclude": ["Some/Mesh"], "include": ["Outfit/Mesh"],
  "alwaysOn": ["Body"], "defaultOn": ["Hair"], "defaultOff": ["Hat"],
  "groups": [ { "name": "Costume", "paths": ["Costume_Dress", "Costume_Shoes"] } ],
  "keepAllBlendShapes": false, "unlit": false, "roughness": 0.85, "maxTextureSize": 2048,
  "blinkShapes": "", "title": "", "animGraph": "", "recalculateNormals": false,
  "noMenu": false, "menuLeftOut": ["Outfits/Old Dress"], "menuStart": [ { "parameter": "Outfit", "value": 3 } ]
}
```

`menuLeftOut` takes menu entries as `Page/Entry`, `menuStart` the VRChat parameters that should start differently.

## Limits

- **Shading**: toon shaders become s&box's standard lit shader (roughness 0.85, no metalness). Rim light, matcaps,
  outlines, shadow ramps, decals and lilToon's 2nd and 3rd texture layers aren't converted. **Unlit materials** gives
  a flatter look.
- **Glow** that blinks, scrolls or depends on the light is exported as it looks on average in a lit place. A glow that
  only shows with music, or that's placed with the mesh's second UV set, is left out; the report says so.
- **Outfits** come along when Modular Avatar or VRCFury merges them. An outfit on an armature of its own that nothing
  merges isn't exported.
- **The menu**: what it doesn't bring along is [above](#the-avatars-menu).
- **Animation** is retargeted by rotation, with the hips scaled to the avatar's height. The avatar stands with its
  soles on the floor, but with very different proportions the feet can slide a little while it walks.
- **Bones**: s&box moves at most 255 in one mesh. A mesh on more is cut into several, which look and switch as one; the
  report says so. The avatar as a whole can have more.
- **PhysBones** (1.0 and 1.1): pull, spring, gravity, immobile, stiffness, limits and the avatar's own colliders carry
  over, and work much like in VRChat. Grabbing and posing them, stretching, and other players' colliders don't carry
  over. A PhysBone on a bone the player's animation moves (the head, the hips) sways the bones below it, not that bone.
- **DynamicBones** aren't exported. Turn them into PhysBones first: **VRChat SDK > Utilities > Convert DynamicBones To
  PhysBones**.
- **Expressions** are the faces that hand signs show, one hand at a time. Faces for two signs at once, and face tracking
  (OSC), are left out.
- **Visemes** use the shapes the avatar descriptor names. If one looks weak in s&box, check the descriptor: a
  face-tracking shape (for example `FTViseme aa`) moves the mouth less than the avatar's `vrc.v_*` shapes.
- Eye look and PhysBone contacts aren't converted.
- Extra material slots (multi-pass outline and fur tricks) are ignored.
- Normal maps are written in Unity's convention. If bumps look inverted in s&box, export again with **Flip normal map
  green**.

## More

- [GUIDE.md](GUIDE.md): from Unity to a game with friends, step by step.
- [CUSTOMIZING.md](CUSTOMIZING.md): what can be changed on an avatar, and where.
- [CHANGELOG.md](CHANGELOG.md): what changed in each version.

## Licence

MIT: use it, change it and share it, in anything, as long as the licence text comes along. See [LICENSE](LICENSE).
