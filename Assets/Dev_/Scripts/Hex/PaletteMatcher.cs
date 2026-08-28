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

                float d = Distance(c, entry.tint);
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
