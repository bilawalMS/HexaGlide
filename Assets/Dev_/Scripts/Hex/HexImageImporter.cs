using System;
using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// Everything one image import needs.
    ///
    /// Serialized on a component rather than held in an editor window, so an import is
    /// repeatable and survives a domain reload - a value living only in a window would be
    /// gone by the next recompile.
    /// </summary>
    [Serializable]
    public class ImageImportSettings
    {
        [Tooltip("The image to reproduce. Needs Read/Write enabled in its import settings.")]
        public Texture2D sourceImage;

        [Header("Stacks")]
        [Tooltip("Most hexes one cell may hold, across every run.")]
        [Min(1)] public int maxStackHeight = 15;

        [Tooltip("Most colours one stack may contain, counting the image colour on top.")]
        [Min(1)] public int maxColoursPerStack = 3;

        [Tooltip("Make every stack exactly Max Stack Height tall. Off, filler sizes are " +
                 "random and totals vary from cell to cell.")]
        public bool exactHeight;

        [Tooltip("Allowed counts for the top run - the run whose colour reproduces the " +
                 "image. This also decides the room a rider can fill, since " +
                 "room = 10 - count, so it sets what the deck will generate for this cell.")]
        public int[] topRunCounts = { 6, 9 };

        [Header("Colours")]
        [Tooltip("Palette indices matching may use. Empty means all of them.")]
        public int[] allowedColours = Array.Empty<int>();

        [Tooltip("Palette indices the hidden filler may use. Empty means the same set as " +
                 "above. Restricting this to one dark colour makes the picture decay into " +
                 "a silhouette as runs pop, instead of shattering into noise.")]
        public int[] fillerColours = Array.Empty<int>();

        [Header("Background")]
        [Tooltip("Pixels below this alpha leave their cell empty.")]
        [Range(0f, 1f)] public float backgroundAlpha = 0.5f;

        [Tooltip("Also treat pixels near a chosen colour as background.")]
        public bool useColourKey;

        public Color backgroundColor = Color.black;

        [Min(0f)] public float backgroundTolerance = 0.15f;

        [Header("Sampling")]
        [Tooltip("Samples taken per cell. They vote on the palette colour, so an odd " +
                 "number avoids most ties.")]
        [Range(1, 19)] public int samplesPerCell = 7;

        [Tooltip("Combined with each cell's coordinate to pick filler. 0 means a " +
                 "different result on every import.")]
        public int seed = 20260828;
    }

    /// <summary>
    /// Joins sampling, matching and stack building into a board's worth of stacks.
    ///
    /// Reports problems rather than throwing, and never returns a partial board. A caller
    /// that receives false must write nothing: replacing <see cref="BoardStacks.starts"/>
    /// with a half-finished import would destroy authored work that cannot be recovered
    /// from the image.
    /// </summary>
    public static class HexImageImporter
    {
        public static bool TryImport(HexGrid grid, ImageImportSettings settings,
                                     out List<StackData> result, out List<string> problems)
        {
            result = null;
            problems = new List<string>();

            if (grid == null) { problems.Add("No HexGrid."); return false; }
            if (settings == null) { problems.Add("No import settings."); return false; }

            // The cell set is runtime-only and empty until the grid has built.
            grid.EnsureBuilt();

            HexColorConfig palette = grid.colours;
            if (palette == null || palette.Count == 0)
            {
                problems.Add("The grid has no colour config, so there is nothing to match against.");
                return false;
            }

            List<int> allowed = Expand(settings.allowedColours, palette.Count);
            if (allowed.Count == 0)
            {
                problems.Add("No allowed colours - every cell would resolve to background.");
                return false;
            }

            // Resolved once: these are the colours the board actually renders, which are
            // not the config's tint swatches.
            Color[] rendered = PaletteMatcher.ResolveColours(palette);

            var cells = new List<HexCoord>(grid.CellSet);

            if (!HexImageSampler.TryBuild(grid, cells, settings.sourceImage,
                                          settings.samplesPerCell, out var perCell, out string error))
            {
                problems.Add(error);
                return false;
            }

            List<int> filler = settings.fillerColours != null && settings.fillerColours.Length > 0
                ? Expand(settings.fillerColours, palette.Count)
                : allowed;

            var rules = new StackBuilder.Rules
            {
                maxStackHeight = settings.maxStackHeight,
                maxColoursPerStack = settings.maxColoursPerStack,
                topRunCounts = settings.topRunCounts,
                fillerColours = filler.ToArray(),
                seed = settings.seed,
                exactHeight = settings.exactHeight,
            };

            if (settings.exactHeight &&
                !ExactHeightIsPossible(rules, filler, out string why))
            {
                problems.Add(why);
                return false;
            }

            // Sorted, so the serialized list is stable between imports and scene diffs
            // stay readable. CellSet's own order is not guaranteed.
            cells.Sort((a, b) => a.q != b.q ? a.q.CompareTo(b.q) : a.r.CompareTo(b.r));

            var built = new List<StackData>(cells.Count);
            int background = 0;

            foreach (HexCoord c in cells)
            {
                int colour = Vote(perCell[c], rendered, allowed, settings);

                if (colour == PaletteMatcher.Background) { background++; continue; }

                HexStack stack = StackBuilder.Build(colour, c, rules);
                List<string> bad = StackBuilder.Validate(stack, rules, colour);

                if (bad.Count > 0)
                {
                    // A single illegal stack means the settings are wrong, not that one
                    // cell is unlucky. Fail the whole import rather than write a board
                    // with a run the deck can never fill.
                    problems.Add($"cell {c}: {string.Join("; ", bad)}");
                    return false;
                }

                built.Add(new StackData(c) { stack = stack });
            }

            if (built.Count == 0)
            {
                problems.Add($"All {cells.Count} cells resolved to background, so the board " +
                             "would be cleared. Check Background Alpha, or whether the image " +
                             "has an alpha channel at all.");
                return false;
            }

            problems.Add($"{built.Count} stacks, {background} cells left empty.");
            result = built;
            return true;
        }

        /// <summary>
        /// The most frequent palette index among a cell's samples.
        ///
        /// A tie goes to the centre sample, which is index 0 - so a hex sitting exactly on
        /// a colour boundary takes the colour under its middle rather than an arbitrary one.
        /// </summary>
        static int Vote(Color[] samples, Color[] palette, List<int> allowed,
                        ImageImportSettings s)
        {
            var tally = new Dictionary<int, int>();
            int centre = PaletteMatcher.Background;

            for (int i = 0; i < samples.Length; i++)
            {
                int id = PaletteMatcher.Match(samples[i], palette, allowed, s.backgroundAlpha,
                                              s.useColourKey, s.backgroundColor, s.backgroundTolerance);
                if (i == 0) centre = id;
                tally[id] = tally.TryGetValue(id, out int n) ? n + 1 : 1;
            }

            int best = centre;
            int bestCount = -1;

            foreach (KeyValuePair<int, int> kv in tally)
            {
                bool wins = kv.Value > bestCount || (kv.Value == bestCount && kv.Key == centre);
                if (wins) { best = kv.Key; bestCount = kv.Value; }
            }

            return best;
        }

        /// <summary>
        /// Whether every top run count can actually reach the exact height.
        ///
        /// Checked once up front, because the alternative is discovering it per cell and
        /// reporting the same problem sixty times - or worse, quietly producing stacks of
        /// the wrong height.
        /// </summary>
        static bool ExactHeightIsPossible(StackBuilder.Rules rules, List<int> filler, out string why)
        {
            why = null;

            int[] tops = rules.topRunCounts != null && rules.topRunCounts.Length > 0
                ? rules.topRunCounts
                : new[] { 6, 9 };

            int fillerRuns = Mathf.Max(0, rules.maxColoursPerStack - 1);

            foreach (int t in tops)
            {
                int top = Mathf.Clamp(t, 1, HexStack.MaxAuthored);
                int budget = rules.maxStackHeight - top;

                if (budget < 0)
                {
                    why = $"Exact Height {rules.maxStackHeight} is smaller than a top run of {top}.";
                    return false;
                }

                if (budget == 0) continue;

                if (fillerRuns == 0)
                {
                    why = $"Exact Height {rules.maxStackHeight} needs {budget} more hexes under a " +
                          $"top run of {top}, but Max Colours Per Stack is 1 so there is no room " +
                          "for filler. Raise it to 2 or more.";
                    return false;
                }

                int minRuns = Mathf.CeilToInt(budget / (float)HexStack.MaxAuthored);
                if (minRuns > fillerRuns)
                {
                    why = $"Exact Height {rules.maxStackHeight} needs {budget} hexes under a top run " +
                          $"of {top}. That takes at least {minRuns} filler runs, but Max Colours " +
                          $"Per Stack of {rules.maxColoursPerStack} leaves room for only " +
                          $"{fillerRuns}. Raise Max Colours Per Stack to {minRuns + 1}, or lower " +
                          "Max Stack Height.";
                    return false;
                }

                // Alternating runs need somewhere to alternate to.
                if (minRuns >= 2 && filler.Count < 2)
                {
                    why = $"Exact Height {rules.maxStackHeight} needs at least {minRuns} filler runs " +
                          $"under a top run of {top}, but only {filler.Count} filler colour is " +
                          "allowed. Adjacent runs must differ, so add a second Filler Colour.";
                    return false;
                }
            }

            return true;
        }

        /// <summary>Chosen indices, filtered to real ones. Empty means every index.</summary>
        static List<int> Expand(int[] chosen, int paletteCount)
        {
            var list = new List<int>();

            if (chosen == null || chosen.Length == 0)
            {
                for (int i = 0; i < paletteCount; i++) list.Add(i);
                return list;
            }

            for (int i = 0; i < chosen.Length; i++)
            {
                int v = chosen[i];
                if (v >= 0 && v < paletteCount && !list.Contains(v)) list.Add(v);
            }

            return list;
        }
    }
}
