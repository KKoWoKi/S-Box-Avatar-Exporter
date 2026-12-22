using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SboxExport
{
    /// <summary>
    /// A material's glow (emission), worked out for each point of its texture the way lilToon, Poiyomi and Unity's Standard
    /// shader do it: map, mask, colour, strength, and how it mixes with the base colour. s&box's standard shader only adds
    /// one glow texture on top, so all of it is baked into that one, and into the colour texture where a glow replaces or
    /// multiplies the base colour. Glows that change over time or with the light come out as they look in a lit place.
    /// </summary>
    public sealed class SboxEmission
    {
        /// <summary>Glows brighter than this many times white are held here: more only blooms the shape away.</summary>
        const float Brightest = 8f;
        /// <summary>What lilToon's and Poiyomi's "fluorescence" (a glow that shows in the dark) leaves in a lit place.</summary>
        const float FluorescenceWhenLit = 0.2f;

        enum Mix { Replace = 0, Add = 1, Screen = 2, Multiply = 3 }

        sealed class Layer
        {
            public SboxTextureUse map, mask, secondMask;
            public Color color;          // linear, strength included
            public float amount = 1f;    // how much of it shows, 0-1
            public float fromBase;       // how much the base colour tints it, 0-1
            public Mix mix = Mix.Add;
            public bool alsoReplaces;    // Poiyomi's "Replace Base Color": fades the base colour out, then adds the glow too
            public float hue;            // how far its hue is turned, 0-1
            public bool mapAlpha;        // the map's alpha counts
            public int maskChannel;      // 0-3, or -1 for the mask's colour and alpha
            public bool maskInverted;
            public int secondMaskChannel, secondMaskBlend = 2;   // Poiyomi's list of mask blends: 2 multiplies

            public Color32[] mapPx, maskPx, secondMaskPx;
            public bool mapSrgb, maskSrgb, secondMaskSrgb;
        }

        public sealed class Baked
        {
            public int w, h;
            /// <summary>The glow, as sRGB. Black where nothing glows.</summary>
            public Color32[] glow;
            /// <summary>What to multiply the glow by, in stops (powers of two).</summary>
            public float stops;
            /// <summary>What to multiply the base colour by, as sRGB. Null when the glow leaves it alone.</summary>
            public Color32[] baseTimes;
            /// <summary>Nothing glows: all it does is change the base colour (a glow that multiplies).</summary>
            public bool dark;
            /// <summary>It's bright, nearly white, and just as much so everywhere: the texture may drown in it.</summary>
            public bool washesOut;
        }

        readonly List<Layer> layers = new List<Layer>();
        Vector2 mainScale = Vector2.one, mainOffset = Vector2.zero;
        float[] toLinear;

        /// <summary>Everything the glow depends on, to tell materials with the same one.</summary>
        public string Key { get; private set; } = "";
        /// <summary>Does the glow depend on the base colour, or change it?</summary>
        public bool UsesBase => ChangesBase || layers.Any(l => l.fromBase > 0f);
        public bool ChangesBase => layers.Any(l => l.mix != Mix.Add || l.alsoReplaces);

        /// <summary>The material's glow, or null when it has none. What couldn't be converted goes in the notes.</summary>
        public static SboxEmission Of(Material m, SboxMaterialReader p, string shaderName, bool lil, bool poi, List<string> notes)
        {
            var e = new SboxEmission();
            var main = p.Texture("_MainTex");
            if (main != null) { e.mainScale = main.scale; e.mainOffset = main.offset; }

            if (lil)
            {
                e.LilToon(p, shaderName, "", notes);
                e.LilToon(p, shaderName, "2nd", notes);
            }
            else if (poi)
            {
                for (int i = 0; i < 4; i++) e.Poiyomi(p, i, notes);
            }
            else if (m.shader != null)
            {
                // Unity's own names, which most other shaders use too. Unity's shaders switch the glow with a keyword.
                var keyword = m.shader.keywordSpace.FindKeyword("_EMISSION");
                if (keyword.isValid ? m.IsKeywordEnabled(keyword) : !p.GlowSwitchedOff())
                    e.Standard(p, keyword.isValid || shaderName.StartsWith("VRChat/"), notes);
            }

            e.layers.RemoveAll(l => l.color.maxColorComponent * l.amount < 0.002f);
            if (e.layers.Count == 0) return null;
            e.Key = string.Join("+", e.layers.Select(l => Id(l.map) + "," + Id(l.mask) + "," + Id(l.secondMask) + "," + l.color + "," + l.amount +
                "," + l.fromBase + "," + l.mix + "," + l.alsoReplaces + "," + l.hue + "," + l.mapAlpha + "," + l.maskChannel + "," + l.maskInverted + "," +
                l.secondMaskChannel + "," + l.secondMaskBlend));
            // The glow's texture gets the main one's tiling. Where the main one repeats and the glow doesn't, only the first
            // repeat is right.
            if (e.layers.Any(l => new[] { l.map, l.mask, l.secondMask }.Any(t => t != null &&
                    (Mathf.Abs(e.mainScale.x) > 1.001f && !WholeNumber(t.scale.x) || Mathf.Abs(e.mainScale.y) > 1.001f && !WholeNumber(t.scale.y)))))
                notes.Add("the main texture repeats and the glow doesn't, so the glow may sit wrong");
            return e;
        }

        static bool WholeNumber(float f) => Mathf.Abs(f - Mathf.Round(f)) < 0.001f;

        static string Id(SboxTextureUse t) => t == null ? "-" : t.texture.GetInstanceID() + "@" + t.scale + t.offset;

        // ---------------- the shaders' settings ----------------

        void LilToon(SboxMaterialReader p, string shaderName, string which, List<string> notes)
        {
            if (!p.On("_UseEmission" + which)) return;
            string n = "_Emission" + which;
            var map = p.Texture(n + "Map");
            if (map != null && p.Whole(n + "Map_UVMode") != 0)
            {
                notes.Add("glow left out: its texture isn't placed with the mesh's first UV set");
                return;
            }
            var color = p.Linear(n + "Color", Color.white);
            var l = new Layer
            {
                map = FromMesh(map),
                mapAlpha = true,
                mask = p.Texture(n + "BlendMask"),   // placed with the main texture's tiling already applied
                maskChannel = -1,
                color = color,
                amount = Mathf.Clamp01(p.Number(n + "Blend", 1f) * color.a),
                fromBase = Mathf.Clamp01(p.Number(n + "MainStrength", 0f)),
                mix = (Mix)Mathf.Clamp(p.Whole(n + "BlendMode", 1), 0, 3),
            };
            if (shaderName.ToLowerInvariant().Contains("lite"))
            {
                // lilToon Lite: always added, masked by the blue of its three-in-one mask.
                l.mask = p.Texture("_TriMask");
                l.maskChannel = 2;
                l.mix = Mix.Add;
                l.amount = 1f;
                l.mapAlpha = false;
                l.fromBase = 0f;
            }
            float fluorescence = Mathf.Clamp01(p.Number(n + "Fluorescence", 0f));
            l.color *= 1f - fluorescence * (1f - FluorescenceWhenLit);
            // Blinking swings between "off" and "on": halfway, on average.
            l.amount *= 1f - 0.5f * Mathf.Clamp01(p.Vector(n + "Blink", Vector4.zero).x);
            if (p.On(n + "UseGrad"))
            {
                var gradient = p.Texture(n + "GradTex");
                if (gradient != null) l.color *= Average(gradient.texture);
            }
            if (p.On("_UseAudioLink") && p.On("_AudioLink2Emission" + which))
            {
                // Without music it falls back to a value of its own, which is off unless the avatar's maker set one.
                var idle = p.Vector("_AudioLinkDefaultValue", Vector4.zero);
                l.amount *= Mathf.Clamp01(idle.x - 0.5f * idle.y);
                if (l.amount < 0.002f) notes.Add("glow left out: it only shows with music (AudioLink)");
            }
            layers.Add(l);
        }

        void Poiyomi(SboxMaterialReader p, int i, List<string> notes)
        {
            string s = i == 0 ? "" : i.ToString();
            if (!p.On("_EnableEmission" + s)) return;
            // Its default is 0, and avatars often keep it there for a menu to turn up.
            float strength = p.Number("_EmissionStrength" + s, 0f);
            if (strength <= 0f) return;

            var map = p.Texture("_EmissionMap" + s);
            var mask = p.Texture("_EmissionMask" + s);
            if ((map != null && p.Whole("_EmissionMap" + s + "UV") != 0) || (mask != null && p.Whole("_EmissionMask" + s + "UV") != 0))
            {
                notes.Add("glow left out: its texture isn't placed with the mesh's first UV set");
                return;
            }

            // A colour can come from the material's four theme colours. Themes above those follow music.
            int theme = p.Whole("_EmissionColor" + s + "ThemeIndex");
            var color = p.Linear(theme >= 1 && theme <= 4 ? "_GlobalThemeColor" + (theme - 1) : "_EmissionColor" + s, Color.white);

            // Glow in the dark: how bright it is where there's light.
            if (p.On("_EnableGITDEmission" + s)) strength *= Mathf.Clamp01(p.Number("_GITDEMaxEmissionMultiplier" + s, 0f));
            if (strength <= 0f) { notes.Add("glow left out: it only shows in the dark"); return; }
            if (p.On("_EmissionBlinkingEnabled" + s))
                strength *= Mathf.Max(0f, 0.5f * (p.Number("_EmissiveBlink_Min" + s, 0f) + p.Number("_EmissiveBlink_Max" + s, 1f)));
            // Bands of light moving over it are half as bright as its strength at their brightest.
            if (p.On("_ScrollingEmission" + s)) strength *= 0.5f;
            strength *= 1f - Mathf.Clamp01(p.Number("_EmissionFluorescence" + s, 0f)) * (1f - FluorescenceWhenLit);
            strength *= Mathf.Max(0f, p.Number("_PPEmissionMultiplier", 1f));

            var l = new Layer
            {
                color = color * strength,
                fromBase = p.On("_EmissionBaseColorAsMap" + s) ? 1f : 0f,
                mask = FromMesh(mask),
                maskChannel = Mathf.Clamp(p.Whole("_EmissionMask" + s + "Channel"), 0, 3),
                maskInverted = p.On("_EmissionMaskInvert" + s),
                alsoReplaces = p.On("_EmissionReplace" + i) || (i == 0 && p.On("_EmissionReplace")),
                hue = p.On("_EmissionHueShiftEnabled" + s) ? Mathf.Repeat(p.Number("_EmissionHueShift" + s, 0f), 1f) : 0f,
            };
            // "Center out" runs the map over the surface by viewing angle, so only its colour carries over.
            if (map != null && p.On("_EmissionCenterOutEnabled" + s)) l.color *= Average(map.texture);
            else l.map = FromMesh(map);

            int global = p.Whole("_EmissionMask" + i + "GlobalMask");
            if (global >= 1 && global <= 16)
            {
                string texture = "_GlobalMaskTexture" + (global - 1) / 4;
                var use = p.Texture(texture);
                if (use != null && p.Whole(texture + "UV") == 0)
                {
                    l.secondMask = FromMesh(use);
                    l.secondMaskChannel = (global - 1) % 4;
                    l.secondMaskBlend = p.Whole("_EmissionMask" + i + "GlobalMaskBlendType", 2);
                }
            }
            layers.Add(l);
        }

        /// <summary>Unity's Standard shader, and others that name their settings after it.</summary>
        /// <param name="sure">It's known that this shader's glow is on.</param>
        void Standard(SboxMaterialReader p, bool sure, List<string> notes)
        {
            var map = p.Texture("_EmissionMap");
            var mask = p.Texture("_EmissionMask");
            var color = p.Linear("_EmissionColor", Color.black) * p.Number("_EmissionStrength", 1f);
            if (color.maxColorComponent < 0.002f || (map == null && p.EmptyIsBlack("_EmissionMap"))) return;
            if (map != null && (p.Whole("_EmissionUV") != 0 || p.Whole("_EmissionMapUV") != 0))
            {
                notes.Add("glow left out: its texture isn't placed with the mesh's first UV set");
                return;
            }
            // Bright white everywhere would bury the avatar's own texture. An unfamiliar shader that says so most likely has
            // its glow switched off some other way.
            if (!sure && map == null && mask == null && Mathf.Min(color.r, Mathf.Min(color.g, color.b)) > 0.4f)
            {
                notes.Add("glow left out: plain white, so probably switched off in Unity");
                return;
            }
            layers.Add(new Layer
            {
                // Placed with the main texture's tiling.
                map = map == null ? null : new SboxTextureUse { texture = map.texture },
                mask = FromMesh(mask),
                color = color,
            });
        }

        /// <summary>
        /// A texture placed on the mesh's own UVs, seen from the main texture's: the exported textures all share the main
        /// texture's tiling.
        /// </summary>
        SboxTextureUse FromMesh(SboxTextureUse t)
        {
            if (t == null) return null;
            var by = new Vector2(Mathf.Abs(mainScale.x) > 1e-4f ? t.scale.x / mainScale.x : t.scale.x,
                                 Mathf.Abs(mainScale.y) > 1e-4f ? t.scale.y / mainScale.y : t.scale.y);
            return new SboxTextureUse { texture = t.texture, scale = by, offset = t.offset - Vector2.Scale(mainOffset, by) };
        }

        static Color Average(Texture t)
        {
            var px = SboxMaterialExporter.Read(t, 32, 32, Vector2.one, Vector2.zero, out bool srgb);
            var sum = Color.black;
            foreach (var c in px) sum += srgb ? ((Color)c).linear : (Color)c;
            sum /= px.Length;
            sum.a = 1f;
            return sum;
        }

        // ---------------- baking ----------------

        /// <param name="baseColor">The exported colour texture, as sRGB.</param>
        public Baked Bake(Color32[] baseColor, int baseW, int baseH, int maxSize)
        {
            int w = 4, h = 4;
            void Fit(int tw, int th)
            {
                if (maxSize > 0 && (tw > maxSize || th > maxSize))
                {
                    float k = (float)maxSize / Mathf.Max(tw, th);
                    tw = Mathf.Max(1, Mathf.RoundToInt(tw * k));
                    th = Mathf.Max(1, Mathf.RoundToInt(th * k));
                }
                if (tw * th > w * h) { w = tw; h = th; }
            }
            foreach (var l in layers)
                foreach (var t in new[] { l.map, l.mask, l.secondMask })
                    if (t != null) Fit(t.texture.width, t.texture.height);
            if (UsesBase) Fit(baseW, baseH);

            foreach (var l in layers)
            {
                if (l.map != null) l.mapPx = SboxMaterialExporter.Read(l.map.texture, w, h, l.map.scale, l.map.offset, out l.mapSrgb);
                if (l.mask != null) l.maskPx = SboxMaterialExporter.Read(l.mask.texture, w, h, l.mask.scale, l.mask.offset, out l.maskSrgb);
                if (l.secondMask != null) l.secondMaskPx = SboxMaterialExporter.Read(l.secondMask.texture, w, h, l.secondMask.scale, l.secondMask.offset, out l.secondMaskSrgb);
            }
            toLinear = new float[256];
            for (int i = 0; i < 256; i++) toLinear[i] = Mathf.GammaToLinearSpace(i / 255f);

            var b = new Baked { w = w, h = h, glow = new Color32[w * h] };
            if (ChangesBase) b.baseTimes = new Color32[w * h];

            var light = new Vector3[w * h];
            float peak = 0f;
            double sum = 0;
            float whitest = 0f;
            for (int i = 0; i < light.Length; i++)
            {
                Point(i, w, h, baseColor, baseW, baseH, out var glow, out var times);
                light[i] = glow;
                if (b.baseTimes != null) b.baseTimes[i] = Srgb(times);
                float most = Mathf.Max(glow.x, Mathf.Max(glow.y, glow.z));
                if (most > peak) peak = most;
                sum += most;
                if (most > 1e-4f) whitest = Mathf.Max(whitest, Mathf.Min(glow.x, Mathf.Min(glow.y, glow.z)) / most);
            }
            b.dark = peak < 0.002f;
            if (b.dark && b.baseTimes == null) return null;
            // The texture uses its full range, and the brightness on top of it says how bright its brightest point is.
            float scale = peak > 1f ? 1f / peak : 1f;
            float held = Mathf.Min(peak, Brightest);
            b.stops = held > 1f ? Mathf.Log(held, 2f) : 0f;
            double mean = sum / light.Length;
            b.washesOut = mean > 0.5 && mean > 0.8 * peak && whitest > 0.75f;
            for (int i = 0; i < light.Length; i++) b.glow[i] = Srgb(light[i] * scale);
            foreach (var l in layers) l.mapPx = l.maskPx = l.secondMaskPx = null;
            return b;
        }

        /// <summary>One point: the light its glow adds, and what's left of the base colour under it. Linear.</summary>
        void Point(int i, int w, int h, Color32[] baseColor, int baseW, int baseH, out Vector3 glow, out Vector3 baseTimes)
        {
            glow = Vector3.zero;
            baseTimes = Vector3.one;
            for (int k = 0; k < layers.Count; k++)
            {
                var l = layers[k];
                float r = l.color.r, g = l.color.g, b = l.color.b, a = l.amount;
                if (l.mapPx != null)
                {
                    var c = l.mapPx[i];
                    r *= Value(c.r, l.mapSrgb); g *= Value(c.g, l.mapSrgb); b *= Value(c.b, l.mapSrgb);
                    if (l.mapAlpha) a *= c.a / 255f;
                }
                if (l.maskChannel < 0)
                {
                    if (l.maskPx != null)
                    {
                        var c = l.maskPx[i];
                        r *= Value(c.r, l.maskSrgb); g *= Value(c.g, l.maskSrgb); b *= Value(c.b, l.maskSrgb);
                        a *= c.a / 255f;
                    }
                }
                else
                {
                    float mask = l.maskPx != null ? Channel(l.maskPx[i], l.maskChannel, l.maskSrgb) : 1f;   // no mask is a white one
                    if (l.maskInverted) mask = 1f - mask;
                    if (l.secondMaskPx != null) mask = Blend(mask, Channel(l.secondMaskPx[i], l.secondMaskChannel, l.secondMaskSrgb), l.secondMaskBlend);
                    a *= mask;
                }

                if (l.fromBase > 0f)
                {
                    var c = w == baseW && h == baseH ? baseColor[i]
                        : baseColor[Mathf.Min(baseH - 1, i / w * baseH / h) * baseW + Mathf.Min(baseW - 1, i % w * baseW / w)];
                    r *= Mathf.Lerp(1f, toLinear[c.r], l.fromBase);
                    g *= Mathf.Lerp(1f, toLinear[c.g], l.fromBase);
                    b *= Mathf.Lerp(1f, toLinear[c.b], l.fromBase);
                }

                if (l.hue != 0f)
                {
                    Color.RGBToHSV(new Color(r, g, b), out float hue, out float saturation, out float value);
                    var turned = Color.HSVToRGB(Mathf.Repeat(hue + l.hue, 1f), saturation, value, true);
                    r = turned.r; g = turned.g; b = turned.b;
                }

                var e = new Vector3(r, g, b);
                switch (l.mix)
                {
                    case Mix.Add:
                        glow += e * a;
                        if (l.alsoReplaces)
                        {
                            var s = new Vector3(Mathf.Clamp01(r * a), Mathf.Clamp01(g * a), Mathf.Clamp01(b * a));
                            float m = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
                            glow += s * m;
                            baseTimes *= 1f - m;
                        }
                        break;
                    case Mix.Replace:
                        glow = glow * (1f - a) + e * a;
                        baseTimes *= 1f - a;
                        break;
                    case Mix.Screen:
                        glow += e * a;
                        baseTimes = Vector3.Scale(baseTimes, new Vector3(1f - Mathf.Clamp01(r * a), 1f - Mathf.Clamp01(g * a), 1f - Mathf.Clamp01(b * a)));
                        break;
                    case Mix.Multiply:
                        var t = new Vector3(Mathf.Lerp(1f, r, a), Mathf.Lerp(1f, g, a), Mathf.Lerp(1f, b, a));
                        glow = Vector3.Scale(glow, t);
                        baseTimes = Vector3.Scale(baseTimes, t);
                        break;
                }
            }
        }

        /// <summary>Poiyomi's ways to mix a mask with one of its global masks.</summary>
        static float Blend(float mask, float other, int how)
        {
            switch (how)
            {
                case 0: mask = other; break;
                case 1: mask -= other; break;
                case 3: mask = other > 0f ? mask / other : 1f; break;
                case 4: mask = Mathf.Min(mask, other); break;
                case 5: mask = Mathf.Max(mask, other); break;
                case 6: mask = (mask + other) * 0.5f; break;
                case 7: mask += other; break;
                default: mask *= other; break;
            }
            return Mathf.Clamp01(mask);
        }

        float Value(byte v, bool srgb) => srgb ? toLinear[v] : v / 255f;

        float Channel(Color32 c, int channel, bool srgb) =>
            channel == 0 ? Value(c.r, srgb) : channel == 1 ? Value(c.g, srgb) : channel == 2 ? Value(c.b, srgb) : c.a / 255f;

        static Color32 Srgb(Vector3 v) => new Color32(Byte(v.x), Byte(v.y), Byte(v.z), 255);
        static byte Byte(float linear) => (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(linear)) * 255f), 0, 255);
    }
}
