using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace SboxExport
{
    public sealed class SboxMaterialOut
    {
        public Material source;
        public string name;
        /// <summary>Path relative to the s&box Assets folder.</summary>
        public string vmatPath;
        public string summary;
        /// <summary>The name of a shader the exporter has no rules for, or null.</summary>
        public string unknownShader;
        /// <summary>Its glow is white and as bright everywhere, so the avatar's colours may drown in it.</summary>
        public bool washesOut;
    }

    /// <summary>
    /// Turns lilToon / Poiyomi / Standard (and best-effort anything else) materials into s&box
    /// standard.vfx materials. Colour tint and lilToon HSV adjustments are baked into the texture.
    /// </summary>
    public static class SboxMaterialExporter
    {
        static float[] s2l;

        enum AlphaMode { Opaque, AlphaTest, Translucent }

        public static SboxMaterialOut Export(Material m, string name, SboxExportSettings s, string assetsAbs, string matDir,
            Dictionary<string, string> cache, string mark = null)
        {
            InitTables();
            var shaderName = m.shader != null ? m.shader.name : "";
            var sl = shaderName.ToLowerInvariant();
            bool lil = sl.Contains("liltoon") || sl.Contains("lil/") || m.HasProperty("_lilToonVersion");
            bool poi = sl.Contains("poiyomi");
            bool standard = sl == "standard" || sl == "standard (specular setup)" || sl.StartsWith("autodesk");

            var o = new SboxMaterialOut { source = m, name = name, vmatPath = matDir + "/" + name + ".vmat" };
            var notes = new List<string>();
            var reader = new SboxMaterialReader(m, poi);

            // ---- base colour ----
            Texture mainTex = Tex(m, "_MainTex") ?? Tex(m, "_BaseMap") ?? Tex(m, "_BaseColorMap");
            if (mainTex == null) { try { mainTex = m.mainTexture; } catch { } }
            string tintName = m.HasProperty("_Color") ? "_Color" : "_BaseColor";
            // Poiyomi can take the tint from one of the material's four theme colours.
            int theme = poi ? reader.Whole("_ColorThemeIndex") : 0;
            float tintAlpha = (Col(m, tintName) ?? Color.white).a;
            if (theme >= 1 && theme <= 4) tintName = "_GlobalThemeColor" + (theme - 1);
            Color tint = reader.Linear(tintName, Color.white);
            Vector4 hsvg = lil && m.HasProperty("_MainTexHSVG") ? m.GetVector("_MainTexHSVG") : new Vector4(0, 1, 1, 1);
            bool toneCorrect = lil && (Mathf.Abs(hsvg.x) > 1e-4f || Mathf.Abs(hsvg.y - 1) > 1e-4f || Mathf.Abs(hsvg.z - 1) > 1e-4f || Mathf.Abs(hsvg.w - 1) > 1e-4f);

            // ---- alpha ----
            // Shader names first (lilToon, UTS, arktoon... ship one shader per mode), then the blend state the
            // material really renders with. Converted materials often keep a stale _Mode from an older shader.
            var mode = AlphaMode.Opaque;
            int queue = m.renderQueue;
            if (sl.Contains("cutout") || sl.Contains("clip")) mode = AlphaMode.AlphaTest;
            else if (sl.Contains("transparent") || sl.Contains("fade") || sl.Contains("onepasstrans") || sl.Contains("twopasstrans")) mode = AlphaMode.Translucent;
            else if (m.HasProperty("_DstBlend") && m.HasProperty("_SrcBlend"))
            {
                int dst = Mathf.RoundToInt(m.GetFloat("_DstBlend"));
                if (dst == 10 || dst == 1) mode = AlphaMode.Translucent; // OneMinusSrcAlpha (alpha, premultiplied) or One (additive)
                else if ((standard || poi) && m.HasProperty("_Mode"))
                {
                    int md = Mathf.RoundToInt(m.GetFloat("_Mode"));
                    if (md == 1 || (poi && md == 2)) mode = AlphaMode.AlphaTest;
                }
                else if (queue >= 2450 && queue < 3000) mode = AlphaMode.AlphaTest;
            }
            else if ((standard || poi) && m.HasProperty("_Mode"))
            {
                int md = Mathf.RoundToInt(m.GetFloat("_Mode"));
                if (poi) mode = md == 1 || md == 2 ? AlphaMode.AlphaTest : md >= 3 ? AlphaMode.Translucent : AlphaMode.Opaque;
                else mode = md == 1 ? AlphaMode.AlphaTest : md >= 2 ? AlphaMode.Translucent : AlphaMode.Opaque;
            }
            else if (queue >= 3000) mode = AlphaMode.Translucent;
            else if (queue >= 2450) mode = AlphaMode.AlphaTest;
            if (mode == AlphaMode.Translucent && s.translucentAsAlphaTest) mode = AlphaMode.AlphaTest;
            float cutoff = Mathf.Clamp(Flt(m, "_Cutoff", 0.5f), 0.01f, 0.99f);

            bool twoSided = m.HasProperty("_Cull") && Mathf.RoundToInt(m.GetFloat("_Cull")) == 0;
            bool unlit = s.unlit || sl.StartsWith("unlit/") || sl.Contains("/unlit");

            // ---- alpha mask ----
            // lilToon: _AlphaMaskMode 1 replace, 2 multiply, 3 add, 4 subtract, using the mask's red channel.
            // Graphlit toon shaders: _AlphaMaskToggle replaces alpha with the mask.
            Texture maskTex = null;
            int maskMode = 0;
            float maskScale = 1f, maskValue = 0f;
            Vector2 maskTile = Vector2.one, maskOffset = Vector2.zero;
            if (mode != AlphaMode.Opaque)
            {
                if (lil && m.HasProperty("_AlphaMaskMode") && Mathf.RoundToInt(m.GetFloat("_AlphaMaskMode")) > 0)
                {
                    maskMode = Mathf.RoundToInt(m.GetFloat("_AlphaMaskMode"));
                    maskTex = Tex(m, "_AlphaMask");
                    maskScale = Flt(m, "_AlphaMaskScale", 1f);
                    maskValue = Flt(m, "_AlphaMaskValue", 0f);
                }
                else if (!lil && m.HasProperty("_AlphaMaskToggle") && m.GetFloat("_AlphaMaskToggle") > 0.5f && Tex(m, "_AlphaMask") != null)
                {
                    maskMode = 1;
                    maskTex = Tex(m, "_AlphaMask");
                }
                if (maskTex != null)
                {
                    maskTile = m.GetTextureScale("_AlphaMask");
                    maskOffset = m.GetTextureOffset("_AlphaMask");
                }
                if (maskMode > 0) notes.Add("alpha from mask '" + (maskTex != null ? maskTex.name : "white") + "'");
            }

            // ---- textures ----
            int w = 4, h = 4;
            Color32[] mainPx = null, colorPx = null;
            void LoadColor()
            {
                if (colorPx != null) return;
                bool srgb = true;
                if (mainTex != null) mainPx = Read(mainTex, s.maxTextureSize, out w, out h, out srgb);
                else { mainPx = new Color32[16]; for (int i = 0; i < 16; i++) mainPx[i] = new Color32(255, 255, 255, 255); }
                colorPx = new Color32[mainPx.Length];
                for (int i = 0; i < mainPx.Length; i++)
                {
                    var c = mainPx[i];
                    float r = srgb ? s2l[c.r] : c.r / 255f, g = srgb ? s2l[c.g] : c.g / 255f, b = srgb ? s2l[c.b] : c.b / 255f;
                    if (toneCorrect) ToneCorrect(ref r, ref g, ref b, hsvg);
                    colorPx[i] = new Color32(L2S(r * tint.r), L2S(g * tint.g), L2S(b * tint.b), 255);
                }
            }
            string colorKey = "color|" + Id(mainTex) + "|" + tint + "|" + hsvg + "|" + s.maxTextureSize;

            // Glow comes first: some glows change the base colour under them.
            string emitPath = null;
            float emitStops = 0f;
            var glow = SboxEmission.Of(m, reader, shaderName, lil, poi, notes);
            SboxEmission.Baked baked = null;
            if (glow != null)
            {
                string key = "emit|" + glow.Key + "|" + s.maxTextureSize + (glow.UsesBase ? "|" + colorKey : "");
                bool done = cache.TryGetValue(key, out emitPath);
                if (!done || glow.ChangesBase)
                {
                    LoadColor();
                    baked = glow.Bake(colorPx, w, h, s.maxTextureSize);
                }
                if (!done && baked != null && !baked.dark)
                {
                    emitPath = WritePng(assetsAbs, matDir, name + "_emit", baked.w, baked.h, baked.glow);
                    cache[key] = emitPath;
                    cache[key + "|stops"] = baked.stops.ToString("R", CultureInfo.InvariantCulture);
                    cache[key + "|white"] = baked.washesOut ? "yes" : "";
                }
                if (emitPath != null)
                {
                    emitStops = float.Parse(cache[key + "|stops"], CultureInfo.InvariantCulture);
                    o.washesOut = cache[key + "|white"] != "";
                }
                if (baked != null && baked.baseTimes != null)
                {
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                            var c = colorPx[y * w + x];
                            colorPx[y * w + x] = new Color32(Times(c.r, 0, u, v), Times(c.g, 1, u, v), Times(c.b, 2, u, v), 255);
                        }
                    byte Times(byte color, int channel, float u, float v) =>
                        L2S(s2l[color] * Mathf.GammaToLinearSpace(Bilinear(baked.baseTimes, baked.w, baked.h, u, v, channel) / 255f));
                    colorKey += "|under " + glow.Key;
                    notes.Add("base colour changed where it glows");
                }
            }
            bool emissionOn = emitPath != null;

            string colorPath, transPath = null;
            {
                string key = colorKey + "|" + (mode != AlphaMode.Opaque) + "|" + tintAlpha
                    + "|" + maskMode + "|" + Id(maskTex) + "|" + maskScale + "|" + maskValue + "|" + maskTile + "|" + maskOffset;
                if (!cache.TryGetValue(key, out colorPath))
                {
                    LoadColor();
                    colorPath = WritePng(assetsAbs, matDir, name + "_color", w, h, colorPx);
                    cache[key] = colorPath;
                    if (mode != AlphaMode.Opaque)
                    {
                        var alpha = BuildAlpha(mainPx, w, h, mainTex != null, tintAlpha, maskMode, maskTex, maskScale, maskValue, maskTile, maskOffset,
                            s.maxTextureSize, out int aw, out int ah);
                        cache[key + "|trans"] = WritePng(assetsAbs, matDir, name + "_trans", aw, ah, alpha);
                    }
                }
                if (mode != AlphaMode.Opaque) cache.TryGetValue(key + "|trans", out transPath);
                if (mode != AlphaMode.Opaque && transPath == null) mode = AlphaMode.Opaque;
            }
            if (mainTex == null) notes.Add("no main texture (solid colour)");
            if (toneCorrect) notes.Add("lilToon HSV/gamma baked");

            // normal map
            string normalPath = null;
            Texture bump = Tex(m, "_BumpMap");
            if (lil && m.HasProperty("_UseBumpMap") && m.GetFloat("_UseBumpMap") < 0.5f) bump = null;
            if (bump != null)
            {
                float scale = Flt(m, "_BumpScale", 1f);
                string key = "normal|" + Id(bump) + "|" + scale + "|" + s.flipNormalGreen + "|" + s.maxTextureSize;
                if (!cache.TryGetValue(key, out normalPath))
                {
                    var px = Read(bump, s.maxTextureSize, out int nw, out int nh, out _);
                    var outPx = new Color32[px.Length];
                    for (int i = 0; i < px.Length; i++)
                    {
                        var c = px[i];
                        float x = (c.r / 255f) * (c.a / 255f) * 2f - 1f;
                        float y = c.g / 255f * 2f - 1f;
                        x *= scale; y *= scale;
                        float z = Mathf.Sqrt(Mathf.Max(0f, 1f - x * x - y * y));
                        var n = new Vector3(x, y, Mathf.Max(z, 1e-3f)).normalized;
                        if (s.flipNormalGreen) n.y = -n.y;
                        outPx[i] = new Color32(ToByte(n.x * 0.5f + 0.5f), ToByte(n.y * 0.5f + 0.5f), ToByte(n.z * 0.5f + 0.5f), 255);
                    }
                    normalPath = WritePng(assetsAbs, matDir, name + "_normal", nw, nh, outPx);
                    cache[key] = normalPath;
                }
            }

            // roughness / metalness
            float roughness = s.roughness, metalness = 0f;
            if (standard)
            {
                if (Tex(m, "_MetallicGlossMap") == null)
                {
                    roughness = 1f - Flt(m, "_Glossiness", 1f - s.roughness);
                    metalness = Flt(m, "_Metallic", 0f);
                }
                else notes.Add("metallic/smoothness map not converted");
            }
            byte rb = ToByte(roughness);
            string roughKey = "rough|" + rb;
            if (!cache.TryGetValue(roughKey, out var roughPath))
            {
                var px = new Color32[16];
                for (int i = 0; i < 16; i++) px[i] = new Color32(rb, rb, rb, 255);
                roughPath = WritePng(assetsAbs, matDir, "_rough_" + rb, 4, 4, px);
                cache[roughKey] = roughPath;
            }

            // texture tiling (V flips between Unity and Source 2)
            Vector2 st = Vector2.one, off = Vector2.zero;
            if (mainTex != null && m.HasProperty("_MainTex"))
            {
                st = m.GetTextureScale("_MainTex");
                off = m.GetTextureOffset("_MainTex");
            }
            bool tiled = (st - Vector2.one).sqrMagnitude > 1e-8f || off.sqrMagnitude > 1e-8f;
            if (tiled) off = new Vector2(off.x, 1f - st.y - off.y);

            // ---- vmat ----
            var sb = new StringBuilder();
            sb.Append("// Generated by the s&box Avatar Exporter from Unity material \"").Append(m.name.Replace("\"", "'"))
              .Append("\" (").Append(shaderName.Replace("\"", "'")).Append(")\n\n");
            sb.Append("Layer0\n{\n\tshader \"standard.vfx\"\n\n");
            if (mode == AlphaMode.AlphaTest) sb.Append("\tF_ALPHA_TEST 1\n");
            if (mode == AlphaMode.Translucent) sb.Append("\tF_TRANSLUCENT 1\n");
            if (twoSided) sb.Append("\tF_RENDER_BACKFACES 1\n");
            if (emissionOn) sb.Append("\tF_SELF_ILLUM 1\n");
            if (unlit) sb.Append("\tF_UNLIT 1\n");
            sb.Append('\n');

            sb.Append("\t//---- Ambient Occlusion ----\n");
            sb.Append("\tTextureAmbientOcclusion \"materials/default/default_ao.tga\"\n\n");

            sb.Append("\t//---- Color ----\n");
            sb.Append("\tg_flModelTintAmount \"1.000\"\n");
            sb.Append("\tg_vColorTint \"[1.000000 1.000000 1.000000 0.000000]\"\n");
            sb.Append("\tTextureColor \"").Append(colorPath).Append("\"\n\n");

            sb.Append("\t//---- Fog ----\n\tg_bFogEnabled \"1\"\n\n");

            sb.Append("\t//---- Metalness ----\n\tg_flMetalness \"").Append(SboxIO.F3(metalness)).Append("\"\n\n");

            sb.Append("\t//---- Normal ----\n");
            sb.Append("\tTextureNormal \"").Append(normalPath ?? "materials/default/default_normal.tga").Append("\"\n\n");

            sb.Append("\t//---- Roughness ----\n");
            sb.Append("\tTextureRoughness \"").Append(roughPath).Append("\"\n\n");

            if (emissionOn)
            {
                sb.Append("\t//---- Self Illum ----\n");
                sb.Append("\tg_flSelfIllumAlbedoFactor \"0.000\"\n");
                sb.Append("\tg_flSelfIllumBrightness \"").Append(SboxIO.F3(emitStops)).Append("\"\n");
                sb.Append("\tg_flSelfIllumScale \"1.000\"\n");
                sb.Append("\tg_vSelfIllumTint \"[1.000000 1.000000 1.000000 0.000000]\"\n");
                sb.Append("\tTextureSelfIllumMask \"").Append(emitPath).Append("\"\n\n");
            }

            sb.Append("\t//---- Texture Coordinates ----\n");
            sb.Append("\tg_vTexCoordOffset \"[").Append(SboxIO.F3(off.x)).Append(' ').Append(SboxIO.F3(off.y)).Append("]\"\n");
            sb.Append("\tg_vTexCoordScale \"[").Append(SboxIO.F3(st.x)).Append(' ').Append(SboxIO.F3(st.y)).Append("]\"\n\n");

            if (mode != AlphaMode.Opaque)
            {
                sb.Append("\t//---- Translucent ----\n");
                if (mode == AlphaMode.AlphaTest) sb.Append("\tg_flAlphaTestReference \"").Append(SboxIO.F3(cutoff)).Append("\"\n");
                else sb.Append("\tg_flOpacityScale \"1.000\"\n");
                sb.Append("\tTextureTranslucency \"").Append(transPath).Append("\"\n");
            }
            // The avatar's menu finds the materials it swaps by their mark: scripts can't replace one by its number.
            if (mark != null) sb.Append("\n\tAttributes\n\t{\n\t\t\"").Append(mark).Append("\" \"1\"\n\t}\n");
            sb.Append("}\n");

            SboxIO.WriteText(Path.Combine(assetsAbs, o.vmatPath), sb.ToString());

            o.summary = shaderName + " -> " + mode + (twoSided ? ", two-sided" : "") + (normalPath != null ? ", normal map" : "") +
                        (emissionOn ? ", glow" : "") + (unlit ? ", unlit" : "") + (notes.Count > 0 ? " (" + string.Join("; ", notes.Distinct()) + ")" : "");
            if (!lil && !poi && !standard) o.unknownShader = shaderName;
            return o;
        }

        /// <summary>Shared fully transparent material used to hide the player's own body (the Human or citizen model).</summary>
        public static void WriteInvisibleMaterial(string assetsAbs, string sharedDir)
        {
            var px = new Color32[16];
            for (int i = 0; i < 16; i++) px[i] = new Color32(0, 0, 0, 255);
            var trans = WritePng(assetsAbs, sharedDir, "invisible_trans", 4, 4, px);
            for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
            var color = WritePng(assetsAbs, sharedDir, "invisible_color", 4, 4, px);
            var vmat =
                "// Fully transparent material: hides the animated stand-in body behind a VRC avatar.\n\n" +
                "Layer0\n{\n\tshader \"standard.vfx\"\n\n\tF_ALPHA_TEST 1\n\n" +
                "\tTextureColor \"" + color + "\"\n" +
                "\tg_flAlphaTestReference \"0.500\"\n" +
                "\tTextureTranslucency \"" + trans + "\"\n}\n";
            SboxIO.WriteText(Path.Combine(assetsAbs, sharedDir, "invisible.vmat"), vmat);
        }

        // ---- helpers ----

        /// <summary>
        /// Opacity as the source shader computes it: main texture alpha times the colour's alpha, then the alpha
        /// mask if the material uses one. Written as linear grey (s&box reads TextureTranslucency as linear).
        /// </summary>
        static Color32[] BuildAlpha(Color32[] main, int w, int h, bool hasMain, float tintAlpha, int maskMode, Texture maskTex,
            float maskScale, float maskValue, Vector2 maskTile, Vector2 maskOffset, int maxSize, out int aw, out int ah)
        {
            aw = w; ah = h;
            Color32[] mask = null;
            int mw = 0, mh = 0;
            bool maskSrgb = false;
            if (maskMode > 0 && maskTex != null)
            {
                mask = Read(maskTex, maxSize, out mw, out mh, out maskSrgb);
                if (!hasMain || mw * mh > aw * ah) { aw = mw; ah = mh; }
            }
            var outPx = new Color32[aw * ah];
            bool same = aw == w && ah == h;
            for (int y = 0; y < ah; y++)
            {
                for (int x = 0; x < aw; x++)
                {
                    float u = (x + 0.5f) / aw, v = (y + 0.5f) / ah;
                    float a = (same ? main[y * w + x].a : Bilinear(main, w, h, u, v, 3)) / 255f * tintAlpha;
                    if (maskMode > 0)
                    {
                        float mv = 1f;
                        if (mask != null)
                        {
                            mv = Bilinear(mask, mw, mh, u * maskTile.x + maskOffset.x, v * maskTile.y + maskOffset.y, 0) / 255f;
                            if (maskSrgb) mv = Mathf.GammaToLinearSpace(mv);
                        }
                        mv = Mathf.Clamp01(mv * maskScale + maskValue);
                        switch (maskMode)
                        {
                            case 1: a = mv; break;
                            case 2: a *= mv; break;
                            case 3: a = Mathf.Clamp01(a + mv); break;
                            case 4: a = Mathf.Clamp01(a - mv); break;
                        }
                    }
                    byte ab = ToByte(Mathf.Clamp01(a));
                    outPx[y * aw + x] = new Color32(ab, ab, ab, 255);
                }
            }
            return outPx;
        }

        /// <summary>Bilinear sample of one channel (0-255), wrapping like a repeating texture. v = 0 is the bottom row.</summary>
        static float Bilinear(Color32[] px, int w, int h, float u, float v, int channel)
        {
            u -= Mathf.Floor(u);
            v -= Mathf.Floor(v);
            float fx = u * w - 0.5f, fy = v * h - 0.5f;
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0, ty = fy - y0;
            int x1 = ((x0 + 1) % w + w) % w, y1 = ((y0 + 1) % h + h) % h;
            x0 = (x0 % w + w) % w;
            y0 = (y0 % h + h) % h;
            float a = Channel(px[y0 * w + x0], channel), b = Channel(px[y0 * w + x1], channel);
            float c = Channel(px[y1 * w + x0], channel), d = Channel(px[y1 * w + x1], channel);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        static float Channel(Color32 c, int channel) => channel == 0 ? c.r : channel == 1 ? c.g : channel == 2 ? c.b : c.a;

        static void InitTables()
        {
            if (s2l != null) return;
            s2l = new float[256];
            for (int i = 0; i < 256; i++) s2l[i] = Mathf.GammaToLinearSpace(i / 255f);
        }

        static string Id(UnityEngine.Object o) => o == null ? "none" : o.GetInstanceID().ToString();

        static Texture Tex(Material m, string prop)
        {
            if (!m.HasProperty(prop)) return null;
            try { return m.GetTexture(prop); } catch { return null; }
        }

        static Color? Col(Material m, string prop)
        {
            if (!m.HasProperty(prop)) return null;
            try { return m.GetColor(prop); } catch { return null; }
        }

        static float Flt(Material m, string prop, float fallback)
        {
            if (!m.HasProperty(prop)) return fallback;
            try { return m.GetFloat(prop); } catch { return fallback; }
        }

        static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
        static byte L2S(float linear) => ToByte(Mathf.LinearToGammaSpace(Mathf.Clamp01(linear)));

        /// <summary>lilToon's lilToneCorrection (gamma, then HSV shift/scale).</summary>
        static void ToneCorrect(ref float r, ref float g, ref float b, Vector4 hsvg)
        {
            r = Mathf.Pow(Mathf.Abs(r), hsvg.w); g = Mathf.Pow(Mathf.Abs(g), hsvg.w); b = Mathf.Pow(Mathf.Abs(b), hsvg.w);
            Color.RGBToHSV(new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b)), out float h, out float s, out float v);
            h = Mathf.Repeat(h + hsvg.x, 1f);
            s = Mathf.Clamp01(s * hsvg.y);
            v = Mathf.Clamp01(v * hsvg.z);
            var c = Color.HSVToRGB(h, s, v, false);
            r = c.r; g = c.g; b = c.b;
        }

        static Color32[] Read(Texture tex, int maxSize, out int w, out int h, out bool srgb)
        {
            w = Mathf.Max(1, tex.width);
            h = Mathf.Max(1, tex.height);
            if (maxSize > 0 && (w > maxSize || h > maxSize))
            {
                float k = (float)maxSize / Mathf.Max(w, h);
                w = Mathf.Max(1, Mathf.RoundToInt(w * k));
                h = Mathf.Max(1, Mathf.RoundToInt(h * k));
            }
            return Read(tex, w, h, Vector2.one, Vector2.zero, out srgb);
        }

        /// <summary>
        /// A texture's pixels at this size, read through the graphics card (it may not be readable, and is usually
        /// compressed). Each pixel's uv is turned into uv * scale + offset first.
        /// </summary>
        internal static Color32[] Read(Texture tex, int w, int h, Vector2 scale, Vector2 offset, out bool srgb)
        {
            srgb = GraphicsFormatUtility.IsSRGBFormat(tex.graphicsFormat);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32,
                srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(tex, rt, scale, offset);
                RenderTexture.active = rt;
                var tmp = new Texture2D(w, h, TextureFormat.RGBA32, false, !srgb);
                tmp.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tmp.Apply(false);
                var px = tmp.GetPixels32();
                UnityEngine.Object.DestroyImmediate(tmp);
                return px;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        static string WritePng(string assetsAbs, string dir, string baseName, int w, int h, Color32[] px)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            tex.SetPixels32(px);
            tex.Apply(false);
            var bytes = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);
            var rel = dir + "/" + baseName + ".png";
            var abs = Path.Combine(assetsAbs, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(abs));
            File.WriteAllBytes(abs, bytes);
            return rel;
        }
    }
}
