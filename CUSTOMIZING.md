# Customising an avatar

Most changes are best made in Unity and exported again. Exporting writes the avatar's files in s&box from scratch,
so anything changed by hand in s&box is lost on the next export.

## Where to change what

| To change | Where | How |
|---|---|---|
| Which meshes go in | Unity, exporter's **Parts** tab | what's ticked |
| Outfits (Modular Avatar, VRCFury) | Unity | put them on the avatar as you would for VRChat. **Run the avatar's build tools** off leaves them out |
| The menu: toggles, sliders, material swaps, shape keys an outfit needs | Unity | make them as you would for VRChat, with VRCFury, Modular Avatar or by hand. The exporter's **Menu** tab leaves entries out |
| What the avatar starts with | Unity, exporter's **Menu** tab | tick **on at the start**, or move a slider. For parts the menu doesn't switch: **Starts on** or **Starts off** on the **Parts** tab |
| Parts players can switch one by one (like GMod bodygroups) | Unity, exporter's **Parts** tab | anything but **Always shown** makes a mesh a part, the name next to it says which (meshes with the same name switch together) |
| Name in the Avatars window | Unity, exporter's **Project** tab | **Name in the game** |
| Picture in the Avatars window | the avatar's s&box project | an image next to the `.vrcav`, made into a sprite: see [A picture of its own](#a-picture-of-its-own) |
| Facial expressions | Unity | they're the faces the avatar's hand signs show in VRChat. **Facial expressions** off leaves them out |
| Blinking | Unity, exporter's options | **Blink shapes**: the blend shapes that close the eyes. Empty finds them. A blink animation of the avatar's own comes along by itself |
| Hair, tail, ears, skirt movement (PhysBones) | Unity | the avatar's VRC PhysBone and collider components, as in VRChat. **PhysBones** off leaves them out |
| How materials look | Unity, exporter options | **Unlit materials**, **Roughness**, **Largest texture size**, **Cut out what's transparent** (fixes hair drawn in the wrong order), **Flip the normal maps' green** |
| Size | Unity | the player becomes as tall as the avatar is in Unity |
| Anything new (clothes, props, a different face) | Unity or Blender | edit the avatar there, then export again |

## Changing things in s&box

Open the avatar's own project in the s&box editor (`vrcav_<name>.sbproj`, which the exporter made). Its
files are under `Assets/models/vrc_avatars/<folder>/`: the avatar's name, in newer add-ons with a short code after it. Publish it again afterwards to update its Workshop item.

**Materials:** in the s&box editor's Asset Browser, open `models/vrc_avatars/<folder>/materials/` and double-click a
`.vmat` to change its colour, roughness, glow and so on. Exporting again puts back what the exporter makes, so if a
change should stay, look for an exporter option that does it.

**The `.vrcav` file:** `models/vrc_avatars/<folder>/<name>.vrcav` is plain text (JSON) with what the model itself can't
hold. These are safe to edit by hand:

| Field | What it is |
|---|---|
| `Title` | the name in the Avatars window |
| `Thumbnail` | the avatar's own picture, if it isn't called `thumbnail`: see [A picture of its own](#a-picture-of-its-own). The exporter doesn't write this line, so add it |
| `BodyGroups` > `DefaultOn` | whether a part starts on |
| `Expressions` > `Name` | an expression's name in the window and the wheel |
| `Expressions` > `AllowBlink` | whether the eyes keep blinking during that expression |
| `DefaultMorphs` | face shapes that are always on, with their `Weight` (0 to 1) |
| `BlinkMorphs` | the face shapes that close the eyes |

Leave the rest to the exporter: `Bones` (which bone is which), `MorphNames`, the heights, `PhysBones` and
`PhysBoneColliders`, which are worked out point by point from the Unity components, and `Menu`, `Animator`,
`AnimatedMorphs` and `AnimatedBones`, which point at each other by number.

## A picture of its own

The game makes the pictures in the Avatars window from the avatars' models. To show an image of your own instead (in that
window, in the wheel and on the icon in the C menu):

1. Open the avatar's own project in the s&box editor.
2. Call your image `thumbnail` (`thumbnail.png` or `thumbnail.jpg`) and put it next to the avatar's `.vrcav`, in
   `Assets/models/vrc_avatars/<folder>/`. 512×512 is plenty. Other shapes work too, but the window only shows the middle
   square, and the wheel a circle.
3. In the editor's Asset Browser, right-click the image, choose **Create Sprite** and save it under the suggested name,
   `thumbnail.sprite`.
4. Press Play and hold **C** to see it. Then publish the avatar again, so others see it too.

Both files stay when you export the avatar again. To change the picture, replace the image: the editor updates the sprite
by itself. To go back to the automatic picture, delete both.

s&box uploads the sprite, not the image. On the publisher's **Files** tab it's called `thumbnail.sprite_c`. **Create
Texture**, in the same menu, doesn't work for this.

If the picture should have another name, or be in another folder, add a line to the `.vrcav`, for example right after the
first `{`: `"Thumbnail": "face",` for a `face.sprite` next to it, or `"Thumbnail": "ui/faces/shiro",` for one elsewhere in
the project's `Assets`. Exporting again removes that line.

The picture on the avatar's Workshop page is a different one: that's the **Preview image** you pick when you publish.

## What's in an avatar's folder

Everything for an avatar is in `models/vrc_avatars/<folder>/`:

- `<name>.vmdl` and `<name>.fbx`: the model (meshes, skeleton, parts, face shapes). The `.vmdl` reads the `.fbx`.
- `materials/`: a `.vmat` per material, with its textures.
- `<name>.vrcav`: everything else: which bone is which, the face (lip sync, blinking, expressions), the parts, the
  menu and what it does, the PhysBones and the avatar's height.
- `thumbnail.sprite` and its image: the avatar's own picture, if you gave it one.

The upload only takes the compiled files and the `.vrcav`, not the `.fbx` and images, so it's much smaller than the
folder.

## Trying changes

Export, then press Play in the s&box editor and pick the avatar from the C menu (**Avatars**). In an avatar's own
add-on project, that needs the foundation from the Workshop (see [GUIDE.md](GUIDE.md), step 1).
In the window, the parts and expressions of the avatar you're wearing are on the right, with **Back to the default
parts**. While playing, press M for the avatar's menu, H for its expressions or J to show or hide its parts.
**FIRST PERSON** there shows your legs or body when you look down in first person, which is a quick way to see how
the clothes look from the wearer's eyes. Bones that hang off the chest rather than the head (some avatars' side hair)
stay in that view.
