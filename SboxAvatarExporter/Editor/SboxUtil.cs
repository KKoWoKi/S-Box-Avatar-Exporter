using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SboxExport
{
    /// <summary>Name helpers that produce identifiers ModelDoc / s&box are happy with.</summary>
    public static class SboxNames
    {
        /// <summary>ASCII letters, digits and single underscores. Accents are stripped, everything else
        /// becomes an underscore. Never starts with a digit. Returns <paramref name="fallback"/> when nothing is left.</summary>
        public static string Identifier(string s, string fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            var norm = s.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(norm.Length);
            foreach (char c in norm)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                if (ok) sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
            }
            var r = sb.ToString().Trim('_');
            if (r.Length == 0) return fallback;
            if (char.IsDigit(r[0])) r = fallback + "_" + r;
            return r;
        }

        /// <summary>Morph names: letters and digits only, words joined camel-case ("vrc.v_aa" -> "vrcVAa").
        /// Returns null when the name has no ASCII letters/digits at all (e.g. Japanese-only names).</summary>
        public static string Morph(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var norm = s.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(norm.Length);
            bool newWord = false;
            foreach (char c in norm)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                if (!ok) { newWord = sb.Length > 0; continue; }
                if (newWord && char.IsLetter(c)) sb.Append(char.ToUpperInvariant(c));
                else sb.Append(c);
                newWord = false;
            }
            if (sb.Length == 0) return null;
            var r = sb.ToString();
            if (char.IsDigit(r[0])) r = "m" + r;
            return r;
        }

        public static string File(string s, string fallback) => Identifier(s, fallback).ToLowerInvariant();

        /// <summary>Drops the "$guid" Modular Avatar's Merge Armature adds to an outfit's bone names
        /// ("Skirt_L$9f2c4e1a-...") so exported bones keep their own names.</summary>
        public static string Unmangle(string s) =>
            string.IsNullOrEmpty(s) || s.IndexOf('$') < 0 ? s : MangleSuffix.Replace(s, "");

        static readonly Regex MangleSuffix = new Regex(
            @"\$[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}");
    }

    /// <summary>Hands out unique names (case-insensitive).</summary>
    public sealed class SboxNameTable
    {
        readonly HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly bool underscore;

        public SboxNameTable(bool underscoreSuffix = true) { underscore = underscoreSuffix; }

        public string Take(string wanted)
        {
            if (used.Add(wanted)) return wanted;
            for (int i = 2; ; i++)
            {
                var n = underscore ? wanted + "_" + i : wanted + i;
                if (used.Add(n)) return n;
            }
        }

        public bool Contains(string n) => used.Contains(n);
    }

    /// <summary>Minimal KeyValues3 text writer (what ModelDoc .vmdl files are made of).</summary>
    public sealed class Kv3Object
    {
        public readonly List<KeyValuePair<string, object>> Items = new List<KeyValuePair<string, object>>();

        public Kv3Object Set(string key, object value) { Items.Add(new KeyValuePair<string, object>(key, value)); return this; }

        public static string Header =
            "<!-- kv3 encoding:text:version{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d} format:modeldoc29:version{3cec427c-1b0e-4d48-a90a-0436f33a6041} -->";

        public string ToDocument()
        {
            var sb = new StringBuilder();
            sb.Append(Header).Append('\n');
            WriteObject(sb, this, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        static void Indent(StringBuilder sb, int n) { for (int i = 0; i < n; i++) sb.Append('\t'); }

        static void WriteObject(StringBuilder sb, Kv3Object o, int depth)
        {
            Indent(sb, depth); sb.Append("{\n");
            foreach (var kv in o.Items)
            {
                Indent(sb, depth + 1);
                sb.Append(kv.Key).Append(" = ");
                WriteValue(sb, kv.Value, depth + 1);
                sb.Append('\n');
            }
            Indent(sb, depth); sb.Append('}');
        }

        static bool IsScalar(object v) => !(v is Kv3Object) && !(v is System.Collections.IList);

        static void WriteValue(StringBuilder sb, object v, int depth)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case string s: sb.Append('"').Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"'); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
                case float f: sb.Append(Float(f)); return;
                case double d: sb.Append(Float((float)d)); return;
                case Kv3Object o:
                    sb.Append('\n');
                    WriteObject(sb, o, depth);
                    return;
                case System.Collections.IList list:
                    bool allScalar = true;
                    foreach (var e in list) if (!IsScalar(e)) { allScalar = false; break; }
                    if (allScalar)
                    {
                        sb.Append("[ ");
                        for (int k = 0; k < list.Count; k++)
                        {
                            if (k > 0) sb.Append(", ");
                            WriteValue(sb, list[k], depth);
                        }
                        sb.Append(list.Count > 0 ? " ]" : "]");
                        return;
                    }
                    sb.Append('\n');
                    Indent(sb, depth); sb.Append("[\n");
                    foreach (var e in list)
                    {
                        if (e is Kv3Object eo) WriteObject(sb, eo, depth + 1);
                        else { Indent(sb, depth + 1); WriteValue(sb, e, depth + 1); }
                        sb.Append(",\n");
                    }
                    Indent(sb, depth); sb.Append(']');
                    return;
                default:
                    sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                    return;
            }
        }

        public static string Float(float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) f = 0;
            return f.ToString("0.0#####", CultureInfo.InvariantCulture);
        }
    }

    public static class SboxIO
    {
        public static void WriteText(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // s&box tools write UTF-8 without BOM.
            System.IO.File.WriteAllText(path, text.Replace("\r\n", "\n"), new UTF8Encoding(false));
        }

        public static string F3(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);
        public static string F6(float v) => v.ToString("0.000000", CultureInfo.InvariantCulture);

        /// <summary>Escape a string for a JSON literal.</summary>
        public static string Json(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        public static string JsonFloat(float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) f = 0;
            return f.ToString("0.######", CultureInfo.InvariantCulture);
        }

        public static string RelativePath(Transform root, Transform t)
        {
            if (t == null) return "";
            if (t == root) return "";
            var parts = new List<string>();
            for (var p = t; p != null && p != root; p = p.parent) parts.Add(p.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
