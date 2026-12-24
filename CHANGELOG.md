# Changelog

## 0.5.1

If your avatar came out fine with 0.5.0, you don't need to export it again.

- **Exports that never finished**: on some avatars, the export stayed at "Reading the avatar's menu and animations" for
  good. It happened when an animation keeps adding to a value, like a timer or a meter that fills up.
- Should reading a menu ever take more than two minutes, the export now goes on without it, and the report says so.
- **Missing menus**: an avatar could lose its whole menu ("the avatar's animator came out wrong" in the report) when its
  animator has state machines inside state machines.
- Some menu entries that work with such growing values were left out. They come along now.

## 0.5.0

Export an avatar again to get these. Its menu needs the newest VRC Avatar Foundation: restart s&box so Steam gets it.

- **The avatar's VRChat menu comes along**: toggles, buttons, outfit switches (one number for all outfits works too),
  sliders and sticks do in s&box what they do in VRChat, whether VRCFury, Modular Avatar or you made them. They show and
  hide parts, change blend shapes, swap materials, and move, turn and resize bones. In the game, **M** opens the menu
  as a wheel. What doesn't come along: [README.md](README.md#the-avatars-menu).
- **Animations that run by themselves come along**: a blink of the avatar's own, moving ears, a wagging tail.
- **Expressions**: the exporter plays every hand sign and takes the face it shows. So avatars that work their faces out in
  several steps (many Japanese ones do) get theirs too, and the ears or whatever else goes with a face move along.
- **New window**, with tabs for the project, the parts, the menu and the options, and the Export button always in reach.
  - It lists the avatars in the open scenes, and **Export to s&box...** is in an avatar's right-click menu in the
    Hierarchy.
  - It remembers each avatar's project, names, parts and options, so exporting one again takes one click. For avatars
    exported before, it looks up the project they're in.
  - A new add-on project is made right in the window. It warns when a project already holds another avatar.
  - The new **Menu** tab shows the avatar's menu: untick what should stay behind, and set what the avatar starts with.
- **Torn meshes on very big avatars**: since 0.4.1, avatars with hundreds of bones and lots of outfits could come out with
  some outfits torn apart. Fixed, and big avatars' files are about a quarter smaller now.
- **Unity crashes while exporting**: Unity's FBX package could crash Unity when it cleaned up its memory in the wrong
  moment. The exporter keeps that from happening while it writes the model.
- **More than 32 parts**: s&box ran out of room for them, and the last ones switched other parts too. Up to 63 parts work
  now.
- Effects that cover the whole screen, like the black or white sphere that blinds other players, start unticked. In
  s&box they'd be a big solid ball around the avatar.
- Writing the model takes about a third less time.
- **PhysBones**: more of their settings work like in VRChat. (Skirts that lift all around like a flower are fixed in VRC
  Avatar Foundation itself, no new export needed.)
  - Limits of bones that don't point along their own Y axis (some ears, ribbons and hair) point the right way. They were
    up to about 11 degrees off.
  - Curves are read where VRChat reads them: by how many bones it is from the root, not by the distance.
  - Multi-Child Type counts wherever a chain forks, not only at its root.
  - The PhysBone's version (1.0 or 1.1, gravity works differently in them), how thick its root is, Is Animated, and
    Bones As Spheres on colliders come along too.
- The exporter, the guide and the README.txt in new projects now say that the s&box editor takes a few minutes to open
  a project and freezes now and then meanwhile. It's loading, with an empty project too: leave it alone, it
  usually comes back.
- The guide explains why an avatar can work in the s&box editor but not in the game (its project was made in the s&box
  editor, so its `.vrcav` file wasn't uploaded), and how to fix such a project by hand.
- The guide explains the error "Unable to load one or more of the requested types" about lots of add-ons at once: one of
  them is broken and stops the others.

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
