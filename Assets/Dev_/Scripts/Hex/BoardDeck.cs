using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>Where stacks come from once the authored cards run out.</summary>
    public enum SupplyMode
    {
        [Tooltip("Start again from the top of the authored list, forever.")]
        LoopAuthored,

        [Tooltip("Generate stacks from what is actually on the board: a colour that is " +
                 "present, and a count that can be used.")]
        GenerateFromBoard,
    }

    /// <summary>
    /// The supply of stacks the player draws from.
    ///
    /// The designer authors the opening cards - the first <see cref="HandSize"/> are what
    /// is dealt on screen, in the order written, and they are handed out <b>exactly as
    /// authored</b>. That is the strongest difficulty lever there is, and the one part of
    /// supply that is deliberately hand-placed.
    ///
    /// After those, cards are <b>built from the board</b>: a colour standing on top of
    /// some stack, and a count that exactly fills one of their rooms. Supply is endless
    /// either way, so a level is never lost on running out of hexes - only on jamming
    /// the tray.
    ///
    /// Until level assets exist this lives on a serialized component beside
    /// <see cref="BoardStacks"/>, so saving the scene preserves the work.
    /// </summary>
    [ExecuteAlways]
    public class BoardDeck : MonoBehaviour
    {
        [Header("Authored")]
        [Tooltip("The draw order. Loops back to the top when exhausted.")]
        public List<HexStack> entries = new List<HexStack>();

        [Header("Hand")]
        [Tooltip("Columns in the hand. The reference plays 3 columns of 3, front row tappable.")]
        [Min(1)] public int handColumns = 3;

        [Tooltip("How deep each hand column is.")]
        [Min(1)] public int handRows = 3;

        [Header("Supply")]
        [Tooltip("What happens once the authored list above is used up. Generated cards " +
                 "always follow the board - a colour on top of a stack, and a count that " +
                 "exactly fills one of them. The authored cards above are never touched.")]
        public SupplyMode afterAuthored = SupplyMode.GenerateFromBoard;

        [Tooltip("Seed for generation. A fixed seed keeps the level reproducible, which is " +
                 "what makes a result worth reporting; 0 means a different run every time.")]
        public int randomSeed = 20260827;

        HexGrid _grid;
        BoardStacks _stacks;

        public HexGrid Grid => _grid != null ? _grid : _grid = FindGrid();

        /// <summary>
        /// The board this belongs to. Looked up on this GameObject first, then a
        /// parent, then the scene - the grid lives on its own object now, so it is
        /// usually not a sibling.
        /// </summary>
        HexGrid FindGrid()
        {
            HexGrid found = GetComponent<HexGrid>();
            if (found == null) found = GetComponentInParent<HexGrid>();
            if (found == null) found = GetComponentInChildren<HexGrid>();
#if UNITY_2023_1_OR_NEWER
            if (found == null) found = FindFirstObjectByType<HexGrid>();
#else
            if (found == null) found = FindObjectOfType<HexGrid>();
#endif
            return found;
        }
        public BoardStacks Stacks => _stacks != null ? _stacks : _stacks = GetComponent<BoardStacks>();

        public int Count => entries?.Count ?? 0;

        /// <summary>How many stacks the hand holds at once.</summary>
        public int HandSize => Mathf.Max(1, handColumns) * Mathf.Max(1, handRows);

        // ------------------------------------------------------------------
        // Drawing
        // ------------------------------------------------------------------

        /// <summary>
        /// The authored entry at a draw position, or null once past the authored list.
        /// Does not wrap and does not generate - this is the authored data, nothing else.
        /// </summary>
        public HexStack At(int position) =>
            position >= 0 && position < Count ? entries[position] : null;

        /// <summary>
        /// The stack to hand out at a draw position.
        ///
        /// The authored entries come first, in order - the first <see cref="HandSize"/> of
        /// them are the opening hand the designer sees on screen. After those, supply
        /// follows <see cref="afterAuthored"/>.
        ///
        /// Always a copy: a dealt stack gets thrown from and emptied, so handing out the
        /// authored object would let play quietly consume the level.
        /// </summary>
        public HexStack Draw(int position)
        {
            if (position < 0) position = 0;

            // Authored cards are handed out exactly as written. They are the designer's
            // opening, and second-guessing them would take away the one part of supply
            // that is deliberately hand-placed.
            if (position < Count) return entries[position]?.Clone();

            if (afterAuthored == SupplyMode.LoopAuthored)
                return Count == 0 ? null : entries[position % Count]?.Clone();

            // Past the authored list, every card is built from the board.
            return Generate(position);
        }

        /// <summary>
        /// Build a card from the board: a colour standing on top of some stack, and a
        /// count that exactly fills one of that colour's rooms.
        ///
        /// This runs per draw rather than once, so supply tracks the board as it changes -
        /// a board of 9s deals 1s, and the moment a 2 appears it deals an 8.
        ///
        /// Exact fits, not merely counts that fit: a send then pops a run and empties the
        /// rider together. A rider that cannot empty is not a harder card, it is one that
        /// rides a lap, parks, and takes a tray slot out of play for good.
        /// </summary>
        HexStack Generate(int position)
        {
            Dictionary<int, List<int>> rooms = ReachableRooms();

            // Nothing reachable: the level is won, or every colour is buried. Fall back to
            // the authored list rather than inventing a colour that cannot exist.
            if (rooms.Count == 0)
                return Count == 0 ? null : entries[position % Count]?.Clone();

            System.Random rng = RngFor(position);

            var colours = new List<int>(rooms.Keys);
            colours.Sort();   // a dictionary has no order; sort so a seed means one thing

            int colour = colours[rng.Next(colours.Count)];
            List<int> options = rooms[colour];

            return new HexStack(colour, options[rng.Next(options.Count)]);
        }

        /// <summary>
        /// Room left in every stack, grouped by the colour on top of it.
        ///
        /// Only top runs count: a colour buried under another run cannot be delivered into
        /// until the run above it pops, so a rider of that colour would have nowhere to go.
        /// </summary>
        Dictionary<int, List<int>> ReachableRooms()
        {
            var rooms = new Dictionary<int, List<int>>();
            if (Stacks?.starts == null) return rooms;

            foreach (StackData s in Stacks.starts)
            {
                if (s == null || s.IsEmpty) continue;
                if (!s.TryTop(out StackSegment top)) continue;

                int room = HexStack.PopAt - top.count;
                if (room <= 0) continue;

                if (!rooms.TryGetValue(top.colourId, out List<int> list))
                    rooms[top.colourId] = list = new List<int>();

                list.Add(room);
            }

            return rooms;
        }

        /// <summary>
        /// Stable per draw position, so re-dealing in the editor shows the same cards
        /// instead of reshuffling every time the inspector is touched.
        /// </summary>
        System.Random RngFor(int position)
        {
            if (randomSeed == 0) return new System.Random(Environment.TickCount + position);

            unchecked { return new System.Random(randomSeed * 397 + position); }
        }


        /// <summary>The opening hand: the first <see cref="HandSize"/> draws, as copies.</summary>
        public List<HexStack> DealOpeningHand()
        {
            var hand = new List<HexStack>();
            for (int i = 0; i < HandSize; i++)
                hand.Add(Draw(i));
            return hand;
        }


        // ------------------------------------------------------------------
        // Authoring
        // ------------------------------------------------------------------

        public void Add(HexStack entry)
        {
            if (entry == null || entry.IsEmpty) return;
            entries ??= new List<HexStack>();
            entries.Add(entry);
        }

        public void Insert(int index, HexStack entry)
        {
            if (entry == null || entry.IsEmpty) return;
            entries ??= new List<HexStack>();
            entries.Insert(Mathf.Clamp(index, 0, entries.Count), entry);
        }

        public void RemoveAt(int index)
        {
            if (entries == null || index < 0 || index >= entries.Count) return;
            entries.RemoveAt(index);
        }

        /// <summary>Move an entry by one place. No-op at the ends.</summary>
        public bool Move(int index, int delta)
        {
            if (entries == null) return false;
            int to = index + delta;
            if (index < 0 || index >= entries.Count) return false;
            if (to < 0 || to >= entries.Count) return false;

            (entries[index], entries[to]) = (entries[to], entries[index]);
            return true;
        }

        /// <summary>Total hexes in one pass of the deck.</summary>
        public int TotalHexes()
        {
            int n = 0;
            if (entries != null)
                foreach (HexStack e in entries) if (e != null) n += e.Height;
            return n;
        }

        public HashSet<int> ColoursUsed()
        {
            var set = new HashSet<int>();
            if (entries != null)
                foreach (HexStack e in entries) e?.CollectColours(set);
            return set;
        }

        // ------------------------------------------------------------------
        // Validation
        // ------------------------------------------------------------------

        /// <summary>
        /// The two deck rules from Docs/HexaGlide-Levels-and-GridMaker.md. Both describe
        /// levels that are broken rather than merely hard, so they are worth surfacing
        /// while authoring rather than at load.
        /// </summary>
        public List<string> Validate()
        {
            var problems = new List<string>();

            var onBoard = new HashSet<int>();
            BoardStacks stacks = Stacks;
            if (stacks != null)
                foreach (StackData s in stacks.starts)
                    s?.CollectColours(onBoard);

            HexColorConfig colours = Grid != null ? Grid.colours : null;
            bool generating = afterAuthored == SupplyMode.GenerateFromBoard;

            if (Count == 0 && !generating)
            {
                // Looping, so "empty" is not "no more cards" - it is a hand that can never
                // refill, with no way to make progress.
                problems.Add("Deck is empty and set to loop, so it deadlocks the level. " +
                             "Author some cards, or switch After Authored to Generate From Board.");
                return problems;
            }

            if (generating && onBoard.Count == 0)
                problems.Add("Nothing is on the board, so there is no colour to generate from.");

            if (Count < HandSize)
            {
                string tail = generating
                    ? $"the remaining {HandSize - Count} are generated from the board."
                    : "the opening hand repeats the deck, so the first moves are duplicates.";
                problems.Add($"{Count} authored cards for a hand of {HandSize} - {tail}");
            }

            var inDeck = ColoursUsed();

            // Only meaningful when the authored list is the whole supply. Generation draws
            // its colours from the board by construction, so it cannot strand one.
            if (!generating)
                foreach (int c in onBoard)
                    if (!inDeck.Contains(c))
                        problems.Add($"Colour {Name(colours, c)} is on the board but not in the deck, " +
                                     "so it can never be cleared.");

            foreach (int c in inDeck)
                if (!onBoard.Contains(c))
                    problems.Add($"Colour {Name(colours, c)} is authored in the deck but not on the " +
                                 "board. Those riders can only ever park in the tray.");

            return problems;
        }

        static string Name(HexColorConfig colours, int id)
        {
            HexColorConfig.Entry e = colours != null ? colours.Get(id) : null;
            return e != null && !string.IsNullOrEmpty(e.name) ? e.name : $"#{id}";
        }
    }
}
