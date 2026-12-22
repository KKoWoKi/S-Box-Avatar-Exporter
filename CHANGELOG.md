# Changelog

## 0.4.1 (2026-12-22)

Fixes for problems people reported, and a few found on the way. Export an avatar again to get them.

- **Missing arm and leg bones**: s&box threw away bones no mesh is attached to. On avatars whose arms and legs follow
  twist bones, that was the arms and legs themselves, and they bent the wrong way. The model now keeps every bone.
- **White or brightly coloured avatars**: a glow with only a mask was exported without the mask, so everything glowed.
  Glow is now worked out from map, mask, colour, strength and blend mode, for both of lilToon's emissions and all
  four of Poiyomi's, and it can replace, tint or darken the base colour as it does in Unity.
- **Frozen avatars**: s&box can't move a mesh on more than 255 bones, so the whole mesh stayed in its T-pose. Avatar
  optimisers make such meshes by merging everything into one. They're cut into several now, which look and switch as
  one. An avatar with more than 256 bones in all is fine, so the old warning about that is gone.
- **Blown-up meshes**: blend shapes set past their range (a slider typed to 5000) are held at its end, as VRChat does.
- **Flat or wrong shading**: normals that are missing or point nowhere are worked out from the mesh's shape. New
  option **Recalculate normals** does that for all of them (`"recalculateNormals"` in `overrides.json`).
- **Mirrored meshes** (an earring copied to the other side with a scale of -1) are no longer inside out, and skinned
  meshes without bones sit where Unity shows them.
- **PhysBones**: one rooted on the head, the hips or another bone the body moves now sways the hair or skirt below it.
  A second PhysBone on the same bone counts when it moves other branches, and one that starts below another (a ribbon on
  hair) keeps its own settings.
- DynamicBones and missing scripts are pointed out, with how to turn them into PhysBones.
- New add-on projects put the avatar in a folder with a code of its own (`shiro_1a2b3c4d`), so avatars with the same
  name don't cover each other's files. Add-ons made before keep their folder.
- The window shows a summary after exporting, what to check, and all the notes. Reasons PhysBones were left out are
  counted instead of listed one by one.
- Batch mode: the README's command had `-quit`, with which nothing was exported. It's gone, and the exporter says so
  when it's there.

## 0.4.0 (2026-12-17)

- **Outfits**: outfits put on with Modular Avatar (Merge Armature) or VRCFury (Armature Link) are exported. The
  exporter copies the avatar, runs its VRChat build tools on the copy (as an upload does, without the upload-only
  material locking of Poiyomi and lilToon), exports the copy and removes it, along with what the tools left in their
  temporary folders. New option **Run build tools (outfits)**, on by default; `-sboxNoBuildTools` in batch mode.
- Each outfit is one part, named after its object; a mesh switched off inside its outfit is a part of its own.
  Parts start as VRChat shows the avatar (the build tools' menu defaults applied), unless set by hand in the window.
  Parts with the same name in different outfits no longer switch together.
- PhysBones on switched-off objects count when everything they move is in parts that start hidden (an outfit's), and
  the foundation rests them while those parts are hidden. Before, every PhysBone on a switched-off object was skipped.
- Bone names lose the suffix Modular Avatar adds when it merges an armature (`Hair$1234...` becomes `Hair`).
- A warning when an avatar has more than 64 parts, the most s&box can switch.
- Window: drag the grip under the mesh list to make it taller (double-click resets it), filter the list by name, body
  group or note, and the whole window scrolls. The Body group column widens with the window.
- Batch mode starts exporting once the editor has finished loading, so the build tools are set up.
- Exporting stops with a clear message when Unity runs without a graphics device (`-nographics`), instead of writing
  blank textures.
- Resting hidden outfits' PhysBones needs the VRC Avatar Foundation update whose change log mentions outfits. Older
  foundations simulate them all the time, which still works.

## 0.3.0 (2026-12-17)

- Removed **Install s&box code**. It copied an early version of the avatar scripts into s&box game projects, without
  PhysBones, held items, first-person arms or ragdolls. Avatars are worn in s&box Sandbox with the
  [VRC Avatar Foundation](https://steamcommunity.com/sharedfiles/filedetails/?id=3857417679) add-on.
- Exporting into a project that's neither an avatar add-on nor the foundation writes only the avatar, and the window
  and the report say that nothing in that project wears it.
- The material that hides the player's own body is only written into the foundation's project, the one place that
  uses it.
- New README, with GUIDE.md (from Unity to a game with friends) and CUSTOMIZING.md.
- Released under the MIT licence.

## 0.2.0 (2026-12-16)

- **New avatar add-on...** makes an s&box add-on project for one avatar, ready for the Steam Workshop, and the
  **sbox.game org** field fills in its organisation. Batch mode: `-sboxNewAddon` and `-sboxOrg`. Exporting into such
  a project writes only the avatar.
- PhysBones and PhysBone colliders go into the `.vrcav`, with VRChat's curves applied (**PhysBones** option).
- The VRC Avatar Foundation's own project is recognised: the window warns that an avatar exported there goes into the
  foundation's upload, and no code is copied into it.

## 0.1.0

- First version: model and skeleton, materials, parts (body groups), visemes, blinking and hand-gesture expressions,
  and batch mode with `overrides.json`.
