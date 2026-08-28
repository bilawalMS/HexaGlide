using System;
using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// Builds one cell's stack: the image colour on top, generated filler beneath.
    ///
    /// Every constraint here is load-bearing, and one of them is a trap.
    /// <see cref="HexStack.Append"/> merges adjacent runs of the same colour, so filler
    /// that happened to draw the top colour would fuse into it and produce a run above
    /// <see cref="HexStack.MaxAuthored"/> - a stack the game considers already popped.
    /// The colour of each filler run is therefore chosen to differ from the run above it.
    /// </summary>
    public static class StackBuilder
    {
        /// <summary>What a generated stack is allowed to look like.</summary>
        [Serializable]
        public struct Rules
        {
            [Tooltip("Most hexes one cell may hold, across every run.")]
            public int maxStackHeight;

            [Tooltip("Most runs one stack may contain, counting the image colour on top.")]
            public int maxColoursPerStack;

            [Tooltip("Allowed counts for the top run. Also sets the room a rider can " +
                     "fill, since room = PopAt - count.")]
            public int[] topRunCounts;

            [Tooltip("Palette indices the hidden filler may use.")]
            public int[] fillerColours;

            [Tooltip("Combined with each cell's coordinate. 0 means a different board every time.")]
            public int seed;

            [Tooltip("Make every stack exactly Max Stack Height tall. Off, the filler takes " +
                     "random sizes and totals vary from cell to cell.")]
            public bool exactHeight;

            public static Rules Default => new Rules
            {
                maxStackHeight = 15,
                maxColoursPerStack = 3,
                topRunCounts = new[] { 6, 9 },
                fillerColours = Array.Empty<int>(),
                seed = 20260828,
                exactHeight = false,
            };
        }

        /// <summary>
        /// A generator for one cell, seeded from that cell's coordinate.
        ///
        /// Deliberately not drawn from one shared sequence. <see cref="HexGrid.CellSet"/>
        /// is a HashSet with no guaranteed iteration order, so a shared RNG would hand
        /// different stacks to different cells between runs and "same seed, same board"
        /// would quietly be false. Per-cell seeding also means re-importing after editing
        /// one cell never reshuffles its neighbours.
        /// </summary>
        static System.Random RngFor(int seed, HexCoord coord)
        {
            unchecked
            {
                int h = seed * 397;
                h ^= coord.q * 73856093;
                h ^= coord.r * 19349663;
                return new System.Random(h);
            }
        }

        /// <summary>
        /// A stack whose top run is <paramref name="topColourId"/>, obeying every rule.
        /// Returns an empty stack for a background cell.
        /// </summary>
        public static HexStack Build(int topColourId, HexCoord coord, Rules rules)
        {
            var stack = new HexStack();
            if (topColourId < 0) return stack;

            System.Random rng = RngFor(rules.seed, coord);

            int[] tops = rules.topRunCounts != null && rules.topRunCounts.Length > 0
                ? rules.topRunCounts
                : new[] { 6, 9 };

            int topCount = Mathf.Clamp(tops[rng.Next(tops.Length)], 1, HexStack.MaxAuthored);

            // The top run alone may exceed a badly configured ceiling; never emit an
            // illegal stack because a setting was wrong.
            int maxHeight = Mathf.Max(topCount, rules.maxStackHeight);
            int maxRuns = Mathf.Max(1, rules.maxColoursPerStack);

            // Assembled top-down because the top is the fixed point, then reversed:
            // HexStack stores runs bottom-first.
            var runs = new List<StackSegment> { new StackSegment(topColourId, topCount) };
            int budget = maxHeight - topCount;

            if (rules.exactHeight) FillExactly(rng, runs, budget, maxRuns, rules.fillerColours);
            else FillLoosely(rng, runs, budget, maxRuns, rules.fillerColours);

            for (int i = runs.Count - 1; i >= 0; i--) stack.Append(runs[i]);
            return stack;
        }

        /// <summary>Random run sizes; the total lands wherever it lands, under the ceiling.</summary>
        static void FillLoosely(System.Random rng, List<StackSegment> runs, int budget,
                                int maxRuns, int[] pool)
        {
            while (budget > 0 && runs.Count < maxRuns)
            {
                int colour = PickFiller(rng, pool, runs[runs.Count - 1].colourId);
                if (colour < 0) break;

                int size = rng.Next(1, Mathf.Min(HexStack.MaxAuthored, budget) + 1);
                runs.Add(new StackSegment(colour, size));
                budget -= size;
            }
        }

        /// <summary>
        /// Consume the budget exactly, so every stack ends up the same height.
        ///
        /// This can be impossible - 6 hexes across at most 2 runs needs two filler
        /// colours to alternate between, and a single-colour pool cannot supply them.
        /// Rather than emit an illegal stack, this leaves the budget unspent; the
        /// importer checks feasibility up front and reports it, and Validate catches
        /// anything that slips through.
        /// </summary>
        static void FillExactly(System.Random rng, List<StackSegment> runs, int budget,
                                int maxRuns, int[] pool)
        {
            if (budget <= 0) return;

            int maxFillerRuns = Mathf.Max(0, maxRuns - runs.Count);
            if (maxFillerRuns == 0) return;

            int minRuns = Mathf.CeilToInt(budget / (float)HexStack.MaxAuthored);
            if (minRuns > maxFillerRuns) return;          // cannot reach the total
            if (minRuns > budget) return;                 // cannot give every run at least 1

            int highest = Mathf.Min(maxFillerRuns, budget);
            int count = rng.Next(minRuns, highest + 1);

            int[] parts = SplitExactly(rng, budget, count);

            for (int i = 0; i < parts.Length; i++)
            {
                int colour = PickFiller(rng, pool, runs[runs.Count - 1].colourId);

                if (colour < 0)
                {
                    // No alternative colour left. Fold what remains into the run above if
                    // it still fits, so the height stays exact; otherwise stop short and
                    // let the caller report it.
                    int remaining = 0;
                    for (int k = i; k < parts.Length; k++) remaining += parts[k];

                    StackSegment above = runs[runs.Count - 1];
                    if (above.count + remaining <= HexStack.MaxAuthored)
                    {
                        above.count += remaining;
                        runs[runs.Count - 1] = above;
                    }
                    return;
                }

                runs.Add(new StackSegment(colour, parts[i]));
            }
        }

        /// <summary>Split <paramref name="total"/> into exactly N runs, each 1..MaxAuthored.</summary>
        static int[] SplitExactly(System.Random rng, int total, int count)
        {
            var parts = new int[count];
            for (int i = 0; i < count; i++) parts[i] = 1;

            int remaining = total - count;
            while (remaining > 0)
            {
                bool anyRoom = false;
                for (int i = 0; i < count; i++)
                    if (parts[i] < HexStack.MaxAuthored) { anyRoom = true; break; }
                if (!anyRoom) break;

                int pick = rng.Next(count);
                if (parts[pick] >= HexStack.MaxAuthored) continue;

                parts[pick]++;
                remaining--;
            }

            return parts;
        }

        /// <summary>
        /// A filler colour that differs from the run above it, or -1 when the pool offers
        /// no alternative - in which case the stack simply ends rather than growing a run
        /// that Append would merge.
        /// </summary>
        static int PickFiller(System.Random rng, int[] pool, int above)
        {
            if (pool == null || pool.Length == 0) return -1;

            var options = new List<int>(pool.Length);
            for (int i = 0; i < pool.Length; i++)
                if (pool[i] >= 0 && pool[i] != above) options.Add(pool[i]);

            if (options.Count == 0) return -1;
            return options[rng.Next(options.Count)];
        }

        /// <summary>
        /// Every invariant a generated stack must satisfy, as readable problems. An empty
        /// list means the stack is good.
        ///
        /// Kept as a method rather than a throwaway check because these failures are
        /// invisible on screen: an oversized or merged run looks perfectly fine and only
        /// surfaces later as a level whose rooms the deck can never fill.
        /// </summary>
        public static List<string> Validate(HexStack stack, Rules rules, int expectedTopColour)
        {
            var problems = new List<string>();

            if (stack == null || stack.IsEmpty)
            {
                problems.Add("stack is empty");
                return problems;
            }

            if (stack.Height > rules.maxStackHeight)
                problems.Add($"height {stack.Height} exceeds {rules.maxStackHeight}");

            if (rules.exactHeight && stack.Height != rules.maxStackHeight)
                problems.Add($"height {stack.Height} is not the exact {rules.maxStackHeight} asked for");

            if (stack.SegmentCount > rules.maxColoursPerStack)
                problems.Add($"{stack.SegmentCount} runs exceeds {rules.maxColoursPerStack}");

            for (int i = 0; i < stack.segments.Count; i++)
            {
                StackSegment s = stack.segments[i];

                if (s.count < 1 || s.count > HexStack.MaxAuthored)
                    problems.Add($"run {i} count {s.count} outside 1..{HexStack.MaxAuthored}");

                if (i > 0 && stack.segments[i - 1].colourId == s.colourId)
                    problems.Add($"runs {i - 1} and {i} share colour {s.colourId} - Append would merge them");
            }

            if (stack.TryTop(out StackSegment top))
            {
                if (top.colourId != expectedTopColour)
                    problems.Add($"top colour {top.colourId}, expected {expectedTopColour}");

                bool listed = false;
                if (rules.topRunCounts != null)
                    for (int i = 0; i < rules.topRunCounts.Length; i++)
                        if (rules.topRunCounts[i] == top.count) listed = true;

                if (!listed)
                    problems.Add($"top count {top.count} is not one of the allowed top runs");
            }

            return problems;
        }
    }
}
