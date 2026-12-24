using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SboxExport
{
    /// <summary>
    /// Which blend shapes come along as morphs, and what they're called in s&box. A morph moves every mesh of the model
    /// that has one of that name. So blend shapes of one name are one morph if the avatar moves them together, and
    /// otherwise get a name each (a "Shrink" that only one of two outfits follows).
    /// </summary>
    public sealed class SboxMorphs
    {
        public sealed class Morph
        {
            /// <summary>Its name in s&box.</summary>
            public string name;
            /// <summary>The blend shape's own name.</summary>
            public string shape;
            /// <summary>The animator's output that sets it, or -1.</summary>
            public int output;
            /// <summary>A mesh that has it: the face, if it's one of the face's.</summary>
            public SkinnedMeshRenderer mesh;
        }

        /// <summary>In the order they were first asked for.</summary>
        public readonly List<Morph> all = new List<Morph>();

        readonly Dictionary<(string, int), Morph> known = new Dictionary<(string, int), Morph>();
        readonly SboxNameTable names = new SboxNameTable(false);
        readonly SboxFace face;
        readonly SboxToggles toggles;
        readonly bool keepAll;
        int anonymous;

        public SboxMorphs(SboxFace face, SboxToggles toggles, bool keepAll)
        {
            this.face = face;
            this.toggles = toggles;
            this.keepAll = keepAll;
            // The face's come first, so they get the plain names.
            foreach (var v in face.visemes) foreach (var kv in v) Get(face.faceMesh, kv.Key);
            foreach (var b in face.blinkShapes) Get(face.faceMesh, b);
            foreach (var e in face.expressions)
                foreach (var kv in e.shapes)
                    foreach (var mesh in e.meshes[kv.Key].OrderBy(m => m == face.faceMesh ? 0 : 1)) Get(mesh, kv.Key);
        }

        /// <summary>The morph a mesh's blend shape becomes. Null when it's baked into the mesh as it is.</summary>
        public Morph Get(SkinnedMeshRenderer mesh, string shape)
        {
            if (mesh == null || string.IsNullOrEmpty(shape)) return null;
            int output = toggles.MorphOutput(mesh, shape);
            if (output < 0 && !keepAll)
            {
                if (!face.keep.Contains(shape)) return null;
                // Other meshes move with the face's blend shapes. But not where the avatar's animator moves the face's: it
                // would move theirs too, if it was meant to.
                if (mesh != face.faceMesh && toggles.MorphOutput(face.faceMesh, shape) >= 0) return null;
            }
            if (known.TryGetValue((shape, output), out var m)) return m;
            m = new Morph { name = names.Take(SboxNames.Morph(shape) ?? "Morph" + (++anonymous)), shape = shape, output = output, mesh = mesh };
            known[(shape, output)] = m;
            all.Add(m);
            return m;
        }

        /// <summary>The morphs of an expression, with how much of each it shows (0..1).</summary>
        public List<KeyValuePair<Morph, float>> Of(SboxExpression e) =>
            e.shapes.SelectMany(kv => e.meshes[kv.Key].Select(mesh => Get(mesh, kv.Key)).Where(m => m != null).Distinct()
                .Select(m => new KeyValuePair<Morph, float>(m, kv.Value))).ToList();
    }
}
