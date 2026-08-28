using System;
using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// A run of same-coloured hexes inside a stack: "3 green".
    ///
    /// This is also HexaGlide's brush - the payload HexKit copies between the palette
    /// and the board without ever looking inside it. A plain value type on purpose:
    /// the brush gets copied constantly, and a payload holding a reference would alias
    /// the brush to every stack painted with it.
    /// </summary>
    [Serializable]
    public struct StackSegment
    {
        [Tooltip("Index into HexColorConfig.colours.")]
        public int colourId;

        [Tooltip("How many hexes of this colour, bottom to top.")]
        [Min(1)] public int count;

        public StackSegment(int colourId, int count)
        {
            this.colourId = colourId;
            this.count = count;
        }

        public bool IsEmpty => count <= 0;

        public override string ToString() => $"{count}x c{colourId}";
    }

    /// <summary>
    /// A stack of hexes: an ordered list of coloured runs, bottom first.
    /// "2 red, 3 green, 1 yellow" is three segments and six hexes.
    ///
    /// Deliberately not tied to the board. The same thing is a stack standing on a cell,
    /// a stack waiting in the hand, and a rider travelling the belt - so the counting,
    /// merging and peeling live here once rather than being rewritten per feature.
    ///
    /// A reference type. Stacks are mutated in place rather than copied around, and a
    /// struct wrapping a List would hand out shared lists on every copy. Where a genuine
    /// copy is wanted - drawing from the looping deck into the hand - use
    /// <see cref="Clone"/> and mean it.
    /// </summary>
    [Serializable]
    public class HexStack
    {
        [Tooltip("Coloured runs, bottom of the stack first.")]
        public List<StackSegment> segments = new List<StackSegment>();

        /// <summary>A run reaching this count pops and clears.</summary>
        public const int PopAt = 10;

        /// <summary>
        /// The most a single run can be authored at. A level cannot start with a run
        /// that would already have popped.
        /// </summary>
        public const int MaxAuthored = PopAt - 1;

        public HexStack() { }

        public HexStack(StackSegment segment)
        {
            if (!segment.IsEmpty) segments.Add(segment);
        }

        public HexStack(int colourId, int count) : this(new StackSegment(colourId, count)) { }

        /// <summary>An independent copy. Drawing from the deck must not hand out the authored entry.</summary>
        public HexStack Clone()
        {
            var copy = new HexStack();
            if (segments != null) copy.segments = new List<StackSegment>(segments);
            return copy;
        }

        public bool IsEmpty => Height <= 0;

        public int SegmentCount => segments?.Count ?? 0;

        /// <summary>Total hexes in the stack, across every colour.</summary>
        public int Height
        {
            get
            {
                if (segments == null) return 0;
                int n = 0;
                foreach (StackSegment s in segments) n += Mathf.Max(0, s.count);
                return n;
            }
        }

        /// <summary>
        /// The run at the top - the one a rider would meet first, and the one whose
        /// count is drawn on the stack.
        /// </summary>
        public bool TryTop(out StackSegment top)
        {
            if (segments != null && segments.Count > 0)
            {
                top = segments[segments.Count - 1];
                return true;
            }
            top = default;
            return false;
        }

        /// <summary>
        /// Add a run on top. Runs of the same colour merge rather than stacking as two
        /// separate bands, because two adjacent reds are one red run by definition.
        /// </summary>
        public void Append(StackSegment segment)
        {
            if (segment.IsEmpty) return;
            segments ??= new List<StackSegment>();

            int last = segments.Count - 1;
            if (last >= 0 && segments[last].colourId == segment.colourId)
            {
                StackSegment merged = segments[last];
                merged.count += segment.count;
                segments[last] = merged;
                return;
            }

            segments.Add(segment);
        }

        /// <summary>Replace the whole stack with a single run.</summary>
        public void SetTo(StackSegment segment)
        {
            segments ??= new List<StackSegment>();
            segments.Clear();
            if (!segment.IsEmpty) segments.Add(segment);
        }

        /// <summary>
        /// Remove hexes from the top of the stack, spilling into the runs below if the
        /// top run does not cover it. Returns how many were actually taken.
        ///
        /// This is what throwing does to a rider: it hands over as many as fit and keeps
        /// the rest, so a rider that empties its top run exposes the next colour down.
        /// </summary>
        public int TakeFromTop(int count)
        {
            if (count <= 0 || segments == null) return 0;

            int taken = 0;
            while (taken < count && segments.Count > 0)
            {
                int top = segments.Count - 1;
                StackSegment run = segments[top];
                int want = count - taken;

                if (run.count > want)
                {
                    run.count -= want;
                    segments[top] = run;
                    taken += want;
                    break;
                }

                taken += run.count;
                segments.RemoveAt(top);
            }

            return taken;
        }

        /// <summary>Take the top run off. False when there was nothing left to peel.</summary>
        public bool PeelTop()
        {
            if (segments == null || segments.Count == 0) return false;
            segments.RemoveAt(segments.Count - 1);
            return true;
        }

        /// <summary>Colour of each hex from bottom to top, for rendering.</summary>
        public IEnumerable<int> Discs()
        {
            if (segments == null) yield break;
            foreach (StackSegment s in segments)
                for (int i = 0; i < s.count; i++)
                    yield return s.colourId;
        }

        /// <summary>Every colour appearing anywhere in the stack.</summary>
        public void CollectColours(HashSet<int> into)
        {
            if (segments == null) return;
            foreach (StackSegment s in segments)
                if (!s.IsEmpty) into.Add(s.colourId);
        }

        public override string ToString() =>
            segments == null || segments.Count == 0
                ? "(empty)"
                : string.Join(" ", segments);
    }

    /// <summary>
    /// A stack standing on a board cell: a <see cref="HexStack"/> plus where it sits.
    ///
    /// The pass-throughs are here so callers that only care about the stack are not made
    /// to write <c>.stack.</c> everywhere.
    /// </summary>
    [Serializable]
    public class StackData
    {
        [Tooltip("Which cell this stack sits on.")]
        public HexCoord coord;

        [Tooltip("What is standing on the cell.")]
        public HexStack stack = new HexStack();

        /// <summary>A run reaching this count pops and clears.</summary>
        public const int PopAt = HexStack.PopAt;

        /// <summary>The most a single authored run can be.</summary>
        public const int MaxAuthored = HexStack.MaxAuthored;

        public StackData() { }

        public StackData(HexCoord coord)
        {
            this.coord = coord;
        }

        public bool IsEmpty => stack == null || stack.IsEmpty;
        public int Height => stack?.Height ?? 0;

        public bool TryTop(out StackSegment top)
        {
            top = default;
            return stack != null && stack.TryTop(out top);
        }

        public void Append(StackSegment segment) => Stack().Append(segment);
        public void SetTo(StackSegment segment) => Stack().SetTo(segment);
        public bool PeelTop() => stack != null && stack.PeelTop();

        public IEnumerable<int> Discs() => stack != null ? stack.Discs() : System.Linq.Enumerable.Empty<int>();
        public void CollectColours(HashSet<int> into) => stack?.CollectColours(into);

        HexStack Stack() => stack ??= new HexStack();

        public override string ToString() => $"{coord} [{stack}]";
    }
}
