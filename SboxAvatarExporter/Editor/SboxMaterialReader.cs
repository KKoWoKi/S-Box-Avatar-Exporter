using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SboxExport
{
    /// <summary>A texture a material uses, and where on it a point of the surface looks (uv * scale + offset).</summary>
    public sealed class SboxTextureUse
    {
        public Texture texture;
        public Vector2 scale = Vector2.one;
        public Vector2 offset = Vector2.zero;
    }

    /// <summary>
    /// Reads a material's settings. A locked Poiyomi shader renames the settings its avatar animates, so for those a
    /// setting the shader doesn't list is looked up in what the material has saved. For other shaders it isn't there:
    /// what's saved is then a leftover of a shader the material had before.
    /// </summary>
    public sealed class SboxMaterialReader
    {
        readonly Material material;
        readonly bool lookInSaved;
        Dictionary<string, float> numbers;
        Dictionary<string, Color> colors;
        Dictionary<string, SboxTextureUse> textures;

        public SboxMaterialReader(Material m, bool lookInSaved)
        {
            material = m;
            this.lookInSaved = lookInSaved;
        }

        /// <summary>Does the shader have this switch, and is it on?</summary>
        public bool On(string name) => material.HasProperty(name) && Number(name, 0f) > 0.5f;

        public float Number(string name, float fallback)
        {
            if (material.HasProperty(name))
            {
                try { return material.GetFloat(name); } catch { return fallback; }
            }
            Load();
            return numbers.TryGetValue(name, out var v) ? v : fallback;
        }

        public int Whole(string name, int fallback = 0) => Mathf.RoundToInt(Number(name, fallback));

        public Vector4 Vector(string name, Vector4 fallback)
        {
            if (material.HasProperty(name))
            {
                try { return material.GetVector(name); } catch { return fallback; }
            }
            Load();
            return colors.TryGetValue(name, out var v) ? (Vector4)v : fallback;
        }

        /// <summary>
        /// A colour in linear light, as the shader gets it. Unity converts a material's plain colours from sRGB, but hands
        /// colours the shader marks [HDR] (glow, usually) over as they are.
        /// </summary>
        public Color Linear(string name, Color fallback)
        {
            if (material.HasProperty(name))
            {
                Color c;
                try { c = material.GetColor(name); } catch { return fallback; }
                int i = material.shader != null ? material.shader.FindPropertyIndex(name) : -1;
                bool hdr = i >= 0 && (material.shader.GetPropertyFlags(i) & ShaderPropertyFlags.HDR) != 0;
                return hdr ? c : Degamma(c);
            }
            Load();
            // Only glow colours are looked up this way, and those are [HDR].
            return colors.TryGetValue(name, out var v) ? v : fallback;
        }

        /// <summary>The texture and its tiling, or null when none is set.</summary>
        public SboxTextureUse Texture(string name)
        {
            if (material.HasProperty(name))
            {
                try
                {
                    var t = material.GetTexture(name);
                    return t == null ? null : new SboxTextureUse
                    {
                        texture = t, scale = material.GetTextureScale(name), offset = material.GetTextureOffset(name),
                    };
                }
                catch { return null; }
            }
            Load();
            return textures.TryGetValue(name, out var v) && v.texture != null ? v : null;
        }

        /// <summary>Does the shader read black where this texture isn't set? Most read white.</summary>
        public bool EmptyIsBlack(string name)
        {
            int i = material.shader != null ? material.shader.FindPropertyIndex(name) : -1;
            return i >= 0 && material.shader.GetPropertyType(i) == ShaderPropertyType.Texture &&
                   material.shader.GetPropertyTextureDefaultName(i) == "black";
        }

        /// <summary>Is a switch for the shader's glow off? Shaders name it _EmissionEnable, _UseEmission, _EmissionToggle...</summary>
        public bool GlowSwitchedOff()
        {
            var shader = material.shader;
            for (int i = 0; shader != null && i < shader.GetPropertyCount(); i++)
            {
                var type = shader.GetPropertyType(i);
                if (type == ShaderPropertyType.Texture || type == ShaderPropertyType.Color || type == ShaderPropertyType.Vector) continue;
                var name = shader.GetPropertyName(i).ToLowerInvariant();
                if (name.Contains("emissi") && (name.Contains("enable") || name.Contains("use") || name.Contains("toggle")) &&
                    !On(shader.GetPropertyName(i))) return true;
            }
            return false;
        }

        static Color Degamma(Color c)
        {
            var l = c.linear;
            l.a = c.a;
            return l;
        }

        void Load()
        {
            if (numbers != null) return;
            numbers = new Dictionary<string, float>();
            colors = new Dictionary<string, Color>();
            textures = new Dictionary<string, SboxTextureUse>();
            var saved = lookInSaved ? new SerializedObject(material).FindProperty("m_SavedProperties") : null;
            if (saved == null) return;
            Each(saved.FindPropertyRelative("m_Floats"), (n, v) => numbers[n] = v.floatValue);
            Each(saved.FindPropertyRelative("m_Ints"), (n, v) => numbers[n] = v.intValue);
            Each(saved.FindPropertyRelative("m_Colors"), (n, v) => colors[n] = v.colorValue);
            Each(saved.FindPropertyRelative("m_TexEnvs"), (n, v) => textures[n] = new SboxTextureUse
            {
                texture = v.FindPropertyRelative("m_Texture")?.objectReferenceValue as Texture,
                scale = v.FindPropertyRelative("m_Scale")?.vector2Value ?? Vector2.one,
                offset = v.FindPropertyRelative("m_Offset")?.vector2Value ?? Vector2.zero,
            });
        }

        static void Each(SerializedProperty list, Action<string, SerializedProperty> read)
        {
            if (list == null || !list.isArray) return;
            for (int i = 0; i < list.arraySize; i++)
            {
                var pair = list.GetArrayElementAtIndex(i);
                var name = pair.FindPropertyRelative("first");
                var value = pair.FindPropertyRelative("second");
                if (name != null && value != null && name.propertyType == SerializedPropertyType.String) read(name.stringValue, value);
            }
        }
    }
}
