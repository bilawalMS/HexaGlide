using System;
using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>Which colour of a board stack a rider is allowed to match.</summary>
    public enum MatchMode
    {
        [Tooltip("Only the top run counts. A rider meets the top of a stack, so that is " +
                 "what it can add to.")]
        TopRun,

        [Tooltip("Any run in the stack counts as a match. More forgiving, and lets a " +
                 "rider feed a colour buried under another.")]
        AnyRun,
    }

    /// <summary>What disappears when a run reaches the pop threshold.</summary>
    public enum PopMode
    {
        [Tooltip("Only the completed run pops. Whatever was underneath is revealed and " +
                 "becomes the new top.")]
        TopRunOnly,

        [Tooltip("The whole stack clears and the cell empties, however many runs were " +
                 "underneath.")]
        WholeStack,
    }

    /// <summary>
    /// The tunable rules of play.
    ///
    /// <see cref="matching"/> and <see cref="popping"/> exist as settings rather than
    /// hard-coded behaviour because the original rules were written for single-colour
    /// stacks and do not say what they mean now that stacks are layered:
    /// "the first same-colour stack it can reach" and "a stack reaching 10 pops" both
    /// have two defensible readings. The defaults are the top-run reading; flipping
    /// either is a single change here rather than a rewrite.
    /// </summary>
    [Serializable]
    public class GameRules
    {
        [Tooltip("A run reaching this many hexes pops.")]
        [Min(2)] public int popAt = HexStack.PopAt;

        [Tooltip("Which run of a board stack a rider may add to.")]
        public MatchMode matching = MatchMode.TopRun;

        [Tooltip("What clears when a run reaches the pop threshold.")]
        public PopMode popping = PopMode.TopRunOnly;

        [Tooltip("Stop a rider after it has fed one stack. Off by default: a rider keeps " +
                 "moving and each hex finds its own target, so one lap can feed several " +
                 "stacks. Turn on to restore the original one-delivery-per-ride rule.")]
        public bool oneDeliveryPerRide = false;
    }

    /// <summary>What a rider did when it stopped.</summary>
    public struct ThrowResult
    {
        public bool matched;
        public HexCoord target;
        public int thrown;
        public bool popped;
        public bool cellEmptied;

        public static ThrowResult None => new ThrowResult { matched = false };
    }

    /// <summary>
    /// A throw decided but not yet made.
    ///
    /// Deciding up front and applying hex by hex is what lets the throw be animated one
    /// hex at a time while staying exactly as correct as an instant throw: the count is
    /// fixed at the moment the rider stops, so a hex in flight cannot overfill a run or
    /// arrive after a pop it caused.
    /// </summary>
    public struct ThrowPlan
    {
        public bool valid;
        public HexCoord target;

        /// <summary>Inward direction from the belt cell, so the flight can follow the line.</summary>
        public int direction;

        /// <summary>Which run of the target receives the hexes.</summary>
        public int runIndex;

        /// <summary>How many hexes will be thrown in total.</summary>
        public int count;

        public int colourId;

        public static ThrowPlan None => new ThrowPlan { valid = false };
    }

    /// <summary>
    /// The board-facing rules: what a rider can reach, and what happens when it throws.
    ///
    /// Kept free of MonoBehaviour so the whole mechanic can be reasoned about - and later
    /// simulated by a level validator - without a scene.
    /// </summary>
    public static class BoardRules
    {
        /// <summary>
        /// The first stack a rider can hit from a belt cell, or false if the lines from
        /// here are all blocked or empty.
        ///
        /// A rider fires along the straight hex lines running inward, and can only hit the
        /// <b>first</b> stack on a line - anything behind it is blocked. That is what makes
        /// the board peel from the outside in, and it is why a buried stack becomes
        /// reachable only once the one in front of it clears.
        /// </summary>
        public static bool TryFindTarget(HexCoord beltCell, HashSet<HexCoord> grid,
                                         BoardStacks stacks, int colourId, GameRules rules,
                                         out HexCoord target, out int direction)
        {
            target = default;
            direction = -1;
            if (grid == null || stacks == null) return false;

            foreach (int dir in HexShapes.InwardDirections(beltCell, grid))
            {
                if (!TryFirstStackOnLine(beltCell, dir, grid, stacks, out StackData hit)) continue;
                if (!Accepts(hit, colourId, rules)) continue;   // blocked by a wrong colour

                target = hit.coord;
                direction = dir;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Decide a throw from a belt cell: what it hits, along which line, and how many
        /// hexes go across.
        /// </summary>
        public static bool TryPlan(HexCoord beltCell, HashSet<HexCoord> grid, BoardStacks stacks,
                                   HexStack rider, GameRules rules, out ThrowPlan plan)
        {
            plan = ThrowPlan.None;
            if (rider == null || !rider.TryTop(out StackSegment top)) return false;

            if (!TryFindTarget(beltCell, grid, stacks, top.colourId, rules,
                               out HexCoord targetCoord, out int direction)) return false;
            if (!stacks.TryGet(targetCoord, out StackData target)) return false;
            if (!TryFindRun(target.stack, top.colourId, rules, out int runIndex)) return false;

            int popAt = rules != null ? Mathf.Max(2, rules.popAt) : HexStack.PopAt;
            int room = popAt - target.stack.segments[runIndex].count;
            if (room <= 0) return false;

            plan.valid = true;
            plan.target = targetCoord;
            plan.direction = direction;
            plan.runIndex = runIndex;
            plan.colourId = top.colourId;

            // Partial fills are the mechanic: throw as many as fit and keep the rest.
            plan.count = Mathf.Min(top.count, room);

            return plan.count > 0;
        }

        /// <summary>
        /// Move a single hex from the rider into the target, applying a pop if that hex
        /// completes the run. Called once per hex so the animation and the data advance
        /// together.
        /// </summary>
        public static bool ApplyOne(HexStack rider, StackData target, int runIndex,
                                    BoardStacks stacks, GameRules rules,
                                    out bool popped, out bool emptied)
        {
            popped = false;
            emptied = false;

            if (rider == null || target?.stack?.segments == null) return false;
            if (runIndex < 0 || runIndex >= target.stack.segments.Count) return false;

            int popAt = rules != null ? Mathf.Max(2, rules.popAt) : HexStack.PopAt;

            StackSegment run = target.stack.segments[runIndex];
            if (run.count >= popAt) return false;

            if (rider.TakeFromTop(1) != 1) return false;

            run.count++;
            target.stack.segments[runIndex] = run;

            if (run.count >= popAt)
            {
                popped = true;

                if (rules != null && rules.popping == PopMode.WholeStack)
                    target.stack.segments.Clear();
                else
                    target.stack.segments.RemoveAt(runIndex);
            }

            if (target.IsEmpty)
            {
                // A cleared cell empties and stays empty forever - riders never create
                // new stacks, so this cell is out of play for the rest of the level.
                stacks?.Remove(target.coord);
                emptied = true;
            }

            return true;
        }

        /// <summary>
        /// The cells a thrown hex crosses, from the belt cell up to and including the
        /// target. Used to fly the hex over the board rather than sliding it straight
        /// there, so the reach rule stays visible.
        /// </summary>
        public static List<HexCoord> LineTo(HexCoord beltCell, int direction, HexCoord target)
        {
            var path = new List<HexCoord>();
            HexCoord c = beltCell;

            for (int step = 0; step < 64; step++)
            {
                c = c.Neighbour(direction);
                path.Add(c);
                if (c == target) break;
            }

            return path;
        }

        /// <summary>
        /// Walk one straight line inward and return the first stack on it.
        ///
        /// Stops at the first cell that is not part of the board: a gap blocks the throw
        /// rather than letting it skip across to the far side.
        /// </summary>
        public static bool TryFirstStackOnLine(HexCoord from, int direction, HashSet<HexCoord> grid,
                                               BoardStacks stacks, out StackData hit)
        {
            hit = null;
            HexCoord c = from;

            // The line leaves a finite board, but a guard keeps a malformed grid from
            // hanging the game rather than merely misbehaving.
            for (int step = 0; step < 64; step++)
            {
                c = c.Neighbour(direction);
                if (!grid.Contains(c)) return false;

                if (stacks.TryGet(c, out StackData found) && !found.IsEmpty)
                {
                    hit = found;
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether a rider of this colour may add to this stack.</summary>
        public static bool Accepts(StackData stack, int colourId, GameRules rules)
        {
            if (stack == null || stack.IsEmpty) return false;   // empty cells are never a target

            if (rules != null && rules.matching == MatchMode.AnyRun)
            {
                var colours = new HashSet<int>();
                stack.CollectColours(colours);
                return colours.Contains(colourId);
            }

            return stack.TryTop(out StackSegment top) && top.colourId == colourId;
        }

        /// <summary>
        /// Throw from a rider into a board stack and apply the consequences.
        ///
        /// Partial fills are the point of the mechanic: a rider throws as many as fit and
        /// keeps the rest, so <c>thrown = min(rider run, room)</c>. A rider only empties
        /// cleanly when the stack it meets has enough room.
        /// </summary>
        public static ThrowResult Throw(HexStack rider, StackData target, ThrowPlan plan,
                                        BoardStacks stacks, GameRules rules)
        {
            var result = ThrowResult.None;
            if (!plan.valid || rider == null || target == null || target.IsEmpty) return result;

            result.target = plan.target;

            // Deliberately the same per-hex step the animation drives, run to completion.
            // An instant path with its own arithmetic would be a second implementation of
            // the rule, free to disagree with the animated one.
            for (int i = 0; i < plan.count; i++)
            {
                if (!ApplyOne(rider, target, plan.runIndex, stacks, rules,
                              out bool popped, out bool emptied)) break;

                result.matched = true;
                result.thrown++;
                result.popped |= popped;
                result.cellEmptied |= emptied;

                if (popped) break;   // the run is gone; nothing more can land in it
            }

            return result;
        }

        /// <summary>
        /// Which run of a stack a rider of this colour feeds, honouring
        /// <see cref="MatchMode"/>.
        /// </summary>
        public static bool TryFindRunIndex(HexStack stack, int colourId, GameRules rules, out int index)
            => TryFindRun(stack, colourId, rules, out index);

        static bool TryFindRun(HexStack stack, int colourId, GameRules rules, out int index)
        {
            index = -1;
            if (stack == null || stack.segments == null || stack.segments.Count == 0) return false;

            if (rules == null || rules.matching == MatchMode.TopRun)
            {
                int top = stack.segments.Count - 1;
                if (stack.segments[top].colourId != colourId) return false;
                index = top;
                return true;
            }

            // AnyRun: feed the highest matching run, so the throw still lands as close to
            // the top as the rules allow.
            for (int i = stack.segments.Count - 1; i >= 0; i--)
                if (stack.segments[i].colourId == colourId) { index = i; return true; }

            return false;
        }

        /// <summary>Every colour currently standing on the board.</summary>
        public static HashSet<int> ColoursOnBoard(BoardStacks stacks)
        {
            var set = new HashSet<int>();
            if (stacks?.starts == null) return set;
            foreach (StackData s in stacks.starts) s?.CollectColours(set);
            return set;
        }
    }
}
