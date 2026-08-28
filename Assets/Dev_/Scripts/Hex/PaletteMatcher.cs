using System.Collections.Generic;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Maps an arbitrary colour onto the authored palette.
    ///
    /// Matching is against <see cref="HexColorConfig.Entry.tint"/> - the editor swatch -
    /// rather than the material, because a material's colour may live under any property
    /// name depending on its shader, and the swatch is what the designer actually picked.
    /// </summary>
    public static class PaletteMatcher
    {
        /// <summary>Not a palette colour: the cell should hold no stack at all.</summary>
        public const int Background = -1;

        /// <summary>
        /// Weighted Euclidean RGB distance.
        ///
        /// The weights approximate how much each channel contributes to perceived
        /// difference, which plain RGB distance ignores - unweighted, it will happily
        /// call a dark blue and a dark green the same colour.
        /// </summary>
        public static float Distance(Color a, Color b)
        {
            float dr = (a.r - b.r) * 2f;
            float dg = (a.g - b.g) * 4f;
            float db = (a.b - b.b) * 3f;
            return Mathf.Sqrt(dr * dr + dg * dg + db * db);
        }

        /// <summary>
        /// The colour a palette entry actually renders as.
        ///
        /// NOT the tint. The tint is an editor swatch, and in this project nobody kept it
        /// in sync with the materials - entry 7 is called Black with a grey tint of
        /// #464646, but its material draws #432D24, a brown. Matching on tints therefore
        /// picks colours that are not the ones the board shows, and the imported picture
        /// comes out in the wrong palette.
        ///
        /// The material wins; the tint is only a fallback for an entry with no material.
        /// </summary>
        public static Color DisplayColourOf(HexColorConfig.Entry entry)
        {
            if (entry == null) return Color.magenta;
            Material m = entry.material;
            if (m == null) return entry.tint;

            // Named first, because a shader may expose several colours and the first one
            // declared is not necessarily the albedo - ChipGradientEffect also has
            // _Colour_2 and _Specular_Colour.
            string[] preferred = { "_Colour_1", "_BaseColor", "_Color", "_MainColor", "_Tint" };
            for (int i = 0; i < preferred.Length; i++)
                if (m.HasProperty(preferred[i])) return m.GetColor(preferred[i]);

            Shader sh = m.shader;
            if (sh != null)
            {
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    if (sh.GetPropertyType(i) != UnityEngine.Rendering.ShaderPropertyType.Color) continue;
                    return m.GetColor(sh.GetPropertyName(i));
                }
            }

            return entry.tint;
        }

        /// <summary>
        /// Every palette entry's rendered colour, resolved once.
        ///
        /// Resolving per sample would mean a shader property lookup for every colour of
        /// every sample of every cell - tens of thousands on a large board.
        /// </summary>
        public static Color[] ResolveColours(HexColorConfig palette)
        {
            if (palette == null) return new Color[0];

            var colours = new Color[palette.Count];
            for (int i = 0; i < palette.Count; i++) colours[i] = DisplayColourOf(palette.Get(i));
            return colours;
        }

        /// <summary>
        /// The nearest allowed index among already-resolved colours, or
        /// <see cref="Background"/>.
        /// </summary>
        public static int Match(Color c, IReadOnlyList<Color> palette, IReadOnlyList<int> allowed,
                                float backgroundAlpha, bool useColourKey,
                                Color backgroundColor, float backgroundTolerance)
        {
            if (palette == null || palette.Count == 0) return Background;
            if (c.a < backgroundAlpha) return Background;
            if (useColourKey && Distance(c, backgroundColor) <= backgroundTolerance) return Background;

            int best = Background;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < palette.Count; i++)
            {
                if (!IsAllowed(allowed, i)) continue;

                float d = Distance(c, palette[i]);
                if (d < bestDistance) { bestDistance = d; best = i; }
            }

            return best;
        }

        /// <summary>
        /// The nearest allowed palette index, or <see cref="Background"/>.
        ///
        /// <paramref name="allowed"/> restricts which indices may be matched, and an empty
        /// or null list means all of them. Restricting matters: a level meant to read in
        /// three colours should match against three, rather than scattering near-misses
        /// across all eight.
        /// </summary>
        public static int Match(Color c, HexColorConfig palette, IReadOnlyList<int> allowed,
                                float backgroundAlpha, bool useColourKey,
                                Color backgroundColor, float backgroundTolerance)
        {
            if (palette == null) return Background;
            if (c.a < backgroundAlpha) return Background;
            if (useColourKey && Distance(c, backgroundColor) <= backgroundTolerance) return Background;

            int best = Background;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < palette.Count; i++)
            {
                if (!IsAllowed(allowed, i)) continue;

                HexColorConfig.Entry entry = palette.Get(i);
                if (entry == null) continue;

                float d = Distance(c, DisplayColourOf(entry));
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i;
                }
            }

            return best;
        }

        /// <summary>
        /// Whether an index may be matched. An empty list means "no restriction".
        ///
        /// Written out rather than using List.Contains, because the parameter is an
        /// IReadOnlyList - that interface carries no Contains, and reaching for LINQ for
        /// one membership test would be the only LINQ in this part of the codebase.
        /// </summary>
        static bool IsAllowed(IReadOnlyList<int> allowed, int index)
        {
            if (allowed == null || allowed.Count == 0) return true;

            for (int i = 0; i < allowed.Count; i++)
                if (allowed[i] == index) return true;

            return false;
        }
    }
}
