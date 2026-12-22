# Customising an avatar

Most changes are best made in Unity and exported again. Exporting writes the avatar's files in s&box from scratch,
so anything changed by hand in s&box is lost on the next export.

## Where to change what

| To change | Where | How |
|---|---|---|
| Which meshes go in | Unity, exporter window | the **Export** column |
| Outfits (Modular Avatar, VRCFury) | Unity | put them on the avatar as you would for VRChat. Each becomes a part named after the outfit; **Run build tools (outfits)** off leaves them out |
| Shape keys an outfit needs (shrinking the body under it) | Unity | set them on the avatar before exporting: menus and toggles don't come along, so s&box gets the shape keys as they are |
| Parts players can switch on and off (like GMod bodygroups) | Unity, exporter window | **Toggle** makes a mesh a part, **Body group** names it (meshes with the same name switch together), **On** says whether it starts on |
| Name in the Avatars window | Unity, exporter window | **Display name** |
| Facial expressions | Unity | they're read from the avatar's FX controller (hand gesture animations). **Facial expressions** off leaves them out |
| Blinking | Unity, exporter window | **Blink shape(s)**: the blend shapes that close the eyes. Empty finds them |
| Hair, tail, ears, skirt movement (PhysBones) | Unity | the avatar's VRC PhysBone and collider components, as in VRChat. **PhysBones** off leaves them out |
| How materials look | Unity, exporter options | **Unlit materials**, **Roughness**, **Max texture size**, **Transparent -> cutout** (fixes hair drawn in the wrong order), **Flip normal map green** |
| Size | Unity | the player becomes as tall as the avatar is in Unity |
| Anything new (clothes, props, a different face) | Unity or Blender | edit the avatar there, then export again |

## Changing things in s&box

Open the avatar's own project in the s&box editor (`vrcav_<name>.sbproj`, which **New avatar add-on...** made). Its
files are under `Assets/models/vrc_avatars/<folder>/`: the avatar's name, in newer add-ons with a short code after it. Publish it again afterwards to update its Workshop item.

**Materials:** in the s&box editor's Asset Browser, open `models/vrc_avatars/<folder>/materials/` and double-click a
`.vmat` to change its colour, roughness, glow and so on. Exporting again puts back what the exporter makes, so if a
change should stay, look for an exporter option that does it.

**The `.vrcav` file:** `models/vrc_avatars/<folder>/<name>.vrcav` is plain text (JSON) with what the model itself can't
hold. These are safe to edit by hand:

| Field | What it is |
|---|---|
| `Title` | the name in the Avatars window |
| `BodyGroups` > `DefaultOn` | whether a part starts on |
| `Expressions` > `Name` | an expression's name in the window and the H key list |
| `Expressions` > `AllowBlink` | whether the eyes keep blinking during that expression |
| `DefaultMorphs` | face shapes that are always on, with their `Weight` (0 to 1) |
| `BlinkMorphs` | the face shapes that close the eyes |

Leave the rest to the exporter: `Bones` (which bone is which), `MorphNames`, the heights, and `PhysBones` and
`PhysBoneColliders`, which are worked out point by point from the Unity components.

## What's in an avatar's folder

Everything for an avatar is in `models/vrc_avatars/<folder>/`:

- `<name>.vmdl` and `<name>.fbx`: the model (meshes, skeleton, parts, face shapes). The `.vmdl` reads the `.fbx`.
- `materials/`: a `.vmat` per material, with its textures.
- `<name>.vrcav`: everything else: which bone is which, the face (lip sync, blinking, expressions), the parts, the
  PhysBones and the avatar's height.

The upload only takes the compiled files and the `.vrcav`, not the `.fbx` and images, so it's much smaller than the
folder.

## Trying changes

Export, then press Play in the s&box editor and pick the avatar from the C menu (**Avatars**). In an avatar's own
add-on project, that needs the foundation from the Workshop (see [GUIDE.md](GUIDE.md), step 1).
In the window, the parts and expressions of the avatar you're wearing are on the right, with **Back to the default
parts**. While playing, hold H and press 1-9 for an expression, or hold J and press 1-0 to show or hide a part.
**FIRST PERSON** there shows your legs or body when you look down in first person, which is a quick way to see how
the clothes look from the wearer's eyes. Bones that hang off the chest rather than the head (some avatars' side hair)
stay in that view.
