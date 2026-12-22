# s&box Avatar Exporter

A Unity editor tool that turns a VRChat avatar into an avatar for s&box Sandbox. Players wear it with the
[VRC Avatar Foundation](https://steamcommunity.com/sharedfiles/filedetails/?id=3857417679) add-on from the Steam
Workshop, and everyone in the game sees it.

Version 0.4.1. What changed: [CHANGELOG.md](CHANGELOG.md).

## What it brings over

- **Model**: an FBX and an s&box `.vmdl`, with the skeleton rebuilt cleanly and the avatar's current pose as the rest
  pose.
- **Materials**: lilToon, Poiyomi, Standard and Graphlit toon shaders become s&box's standard material: main texture
  times colour, lilToon's HSV adjustment, cutout or transparent with alpha masks, two-sided, normal map, and glow
  (emission) with its masks, mixed with the base colour the way lilToon and Poiyomi do.
- **Parts**: meshes you mark as toggles become body groups, like GMod bodygroups. Meshes with the same group name
  switch together, so a whole outfit can be one part.
- **Outfits**: outfits put on the avatar with Modular Avatar or VRCFury, merged onto its skeleton with their
  PhysBones, each one a part you switch in the game. See [Outfits](#outfits).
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
- To put avatars on the Steam Workshop: an sbox.game organisation. It's free; [GUIDE.md](GUIDE.md) says how to make
  one.

## Installing

1. Download this repository (**Code > Download ZIP**, or a release).
2. Put the `SboxAvatarExporter` folder, the one with `Editor` in it, into your avatar project's `Assets` folder. Keep
   the `.meta` files.
3. If the project doesn't have the FBX Exporter yet: **Window > Package Manager > Unity Registry > FBX Exporter >
   Install**. The window says so if it's missing.

The exporter is under **Tools > s&box Avatar Exporter**.

## Quick start

[GUIDE.md](GUIDE.md) goes through this step by step.

1. Subscribe to [VRC Avatar Foundation](https://steamcommunity.com/sharedfiles/filedetails/?id=3857417679) on the
   Steam Workshop.
2. In Unity, open **Tools > s&box Avatar Exporter** and drag your avatar (the object with the VRC Avatar Descriptor)
   into **Avatar**.
3. Click **New avatar add-on...** and pick a folder. It makes an s&box add-on project for this avatar there.
4. Check the meshes and parts, then click **Export to s&box**.
5. Open the new project (`vrcav_<name>.sbproj`) in the s&box editor. Press Play to try the avatar (hold C, then
   **Avatars**), then publish it to the Steam Workshop.
6. Host a Sandbox game with both add-ons on. Friends who join download them on the way in.

## The exporter window

- **Avatar**: the object with the VRC Avatar Descriptor.
- **s&box project**: the folder with the `.sbproj` to export into. **New avatar add-on...** makes one and picks it.
- **sbox.game org**: your organisation's ident, written into new add-on projects so they're ready to publish. Empty
  is fine: pick it later in s&box's Project Settings.
- **Asset folder**, **Model name**, **Display name**: where the files go, their name, and the name players see. An
  avatar add-on made with 0.4.1 or newer adds a short code of its own to the avatar's folder (the window shows it), so
  two people's `shiro` don't cover each other's files. In add-ons made before that, give the avatar a name nobody else
  is likely to use.
- **Meshes**: **Export** takes a mesh along. Outfits that Modular Avatar or VRCFury merge start ticked, one part per
  outfit; meshes on an armature that nothing merges, and EditorOnly objects, start unticked. **Toggle** makes a mesh
  a part named in **Body group**, and **On** says whether it starts shown. Unticked **Toggle** means always shown.
  Drag the grip under the list to make it taller (double-click it to reset), and type in the box next to **Meshes** to
  show only meshes whose name, body group or note contains that text.
- Options: **Facial expressions**, **PhysBones**, **Run build tools (outfits)** (see [Outfits](#outfits)), **Keep
  all blend shapes**, **Blink shape(s)** (empty finds them), **Unlit materials**, **Roughness**, **Max texture
  size**, **Transparent -> cutout** (fixes hair drawn in the wrong order), **Flip normal map green**, **Recalculate
  normals** (for an avatar that looks flat or oddly shaded in s&box), and **Anim graph** (see below).

After an export the window says what came along, what to check, and what was guessed or left out. The same is in the
report next to the avatar's files.

Where it exports to decides what it writes:

| Project | What happens |
|---|---|
| An avatar add-on (made by **New avatar add-on...**) | Only the avatar goes in. This is the one to publish. |
| The VRC Avatar Foundation's own project | Fine for trying an avatar out, but it would go into the foundation's upload. The window warns. |
| Any other s&box project | The avatar's files are written, but nothing in that project wears them. |

The files, in the project's `Assets` folder:

```
models/vrc_avatars/<name>_<code>/<name>.fbx
models/vrc_avatars/<name>_<code>/<name>.vmdl
models/vrc_avatars/<name>_<code>/<name>.vrcav    everything the model can't hold (bones, face, parts, PhysBones, height)
models/vrc_avatars/<name>_<code>/materials/*.vmat, *.png
models/vrc_avatars/<name>_<code>/<name>_export_report.txt
```

The code belongs to the add-on project. Add-ons made before 0.4.1, and other s&box projects, have none (`<name>/`).

Exporting again overwrites them, and the s&box editor picks up the change. [CUSTOMIZING.md](CUSTOMIZING.md) says what
to change where.

The model names the stock `models/citizen_human/animgraphs/human.vanmgrph` as its anim graph. The avatar never runs
it (the player body's pose is copied instead), but s&box only builds a model's lip sync table when the model has an
anim graph. Change **Anim graph** (or `"animGraph"` in `overrides.json`, `"none"` to leave it out) for another one.

## Outfits

Put outfits on the avatar the way you would for VRChat, with Modular Avatar (Merge Armature) or VRCFury (Armature
Link). Before exporting, the exporter copies the avatar and runs its VRChat build tools on the copy, the same steps an
upload runs: the outfits' bones are merged into the avatar's skeleton, their PhysBones come along, and what the tools
set up (Blendshape Sync, Shape Changer, objects they remove) is applied. Steps only an upload needs, like Poiyomi's and
lilToon's material locking, are left out. The avatar in the scene isn't changed, and the copy is removed afterwards.

- Each outfit becomes one part, named after the outfit's object. Give its meshes different **Body group** names to
  switch them separately. A mesh switched off inside its outfit (the other of two skirts) is a part of its own.
- Parts start as the avatar does in VRChat: as in the scene, with the build tools' menu defaults applied (a Modular
  Avatar toggle that starts on). The report lists parts that start differently from the scene. A part's **On**
  ticked or unticked by hand stays as you set it.
- The avatar's own clothes are parts too: switch them off in the game to wear an outfit instead, or switch them off
  in Unity before exporting so the avatar starts in the outfit.
- PhysBones of an outfit that's switched off rest until it's shown.
- s&box can switch up to 64 parts, so untick outfits you don't need: each one also makes the avatar's files bigger.
- VRChat menus don't come along: a shape key a menu changes (shrinking the body under an outfit, say) isn't switched
  with the part. Set it in Unity before exporting; the avatar's current shape keys are what s&box gets.
- Untick **Run build tools (outfits)** to export the avatar as it is in the scene. Outfits on their own armature are
  then left out.

## In the game

Hold C and click **Avatars** (the icon at the top left, or the **Avatars** menu in the bar along the top). The window
lists every avatar that's loaded, with the worn avatar's parts and expressions, a first-person setting (see your
legs or body when you look down), and safety limits for avatars from sbox.game links.

| Hold | Then | Does |
|---|---|---|
| H | 1-9 | Play an expression (press again or 0 for neutral) |
| J | 1-0 | Show or hide a part |
| H or J | Mouse wheel | Next or previous page of the list |

Expressions and parts are synced to other players.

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
  "blinkShapes": "", "title": "", "animGraph": "", "recalculateNormals": false
}
```

## Limits

- **Shading**: toon shaders become s&box's standard lit shader (roughness 0.85, no metalness). Rim light, matcaps,
  outlines, shadow ramps, decals and lilToon's 2nd and 3rd texture layers aren't converted. **Unlit materials** gives
  a flatter look.
- **Glow** that blinks, scrolls or depends on the light is exported as it looks on average in a lit place. A glow that
  only shows with music, or that's placed with the mesh's second UV set, is left out; the report says so.
- **Outfits** come along when Modular Avatar or VRCFury merges them. An outfit on an armature of its own that nothing
  merges isn't exported. Modular Avatar and VRCFury menus and toggles don't carry over: each outfit is a part, and
  shape keys keep the value they have in Unity.
- **Animation** is retargeted by rotation, with the hips scaled to the avatar's height. The avatar stands with its
  soles on the floor, but with very different proportions the feet can slide a little while it walks.
- **Bones**: s&box moves at most 255 in one mesh. A mesh on more is cut into several, which look and switch as one; the
  report says so. The avatar as a whole can have more.
- **PhysBones**: pull, spring, gravity, immobile, stiffness, angle limits and the avatar's own colliders carry over.
  Grabbing and posing them, and other players' colliders, don't. A PhysBone on a bone the player's animation moves
  (the head, the hips) sways the bones below it, not that bone.
- **DynamicBones** aren't exported. Turn them into PhysBones first: **VRChat SDK > Utilities > Convert DynamicBones To
  PhysBones**.
- **Expressions** come from the FX layers driven by `GestureLeft` and `GestureRight`. Face tracking (OSC) layers and
  other menu-driven face toggles are skipped.
- **Visemes** use the shapes the avatar descriptor names. If one looks weak in s&box, check the descriptor: a
  face-tracking shape (for example `FTViseme aa`) moves the mouth less than the avatar's `vrc.v_*` shapes.
- Eye look, PhysBone contacts, VRChat menus and parameters, and VRCFury toggles aren't converted.
- Extra material slots (multi-pass outline and fur tricks) are ignored.
- Normal maps are written in Unity's convention. If bumps look inverted in s&box, export again with **Flip normal map
  green**.

## More

- [GUIDE.md](GUIDE.md): from Unity to a game with friends, step by step.
- [CUSTOMIZING.md](CUSTOMIZING.md): what can be changed on an avatar, and where.
- [CHANGELOG.md](CHANGELOG.md): what changed in each version.

## Licence

MIT: use it, change it and share it, in anything, as long as the licence text comes along. See [LICENSE](LICENSE).
