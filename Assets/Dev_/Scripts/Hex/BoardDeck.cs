using System.Collections.Generic;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>Where stacks come from once the authored cards run out.</summary>
    public enum SupplyMode
    {
        [Tooltip("Start again from the top of the authored list, forever.")]
        LoopAuthored,

        [Tooltip("The entries above are the whole supply. When they run out nothing more " +
                 "is dealt and the hand runs down - which is what finishing a level looks " +
                 "like. Fill the list with Top Up so it holds exactly enough to clear the " +
                 "board; nothing is ever worked out during play.")]
        DeckOnly,
    }

    /// <summary>
    /// The supply of stacks the player draws from.
    ///
    /// The designer authors the opening cards - the first <see cref="HandSize"/> are what
    /// is dealt on screen, in the order written, and they are handed out <b>exactly as
    /// authored</b>. That is the strongest difficulty lever there is, and the one part of
    /// supply that is deliberately hand-placed.
    ///
    /// After those, cards are <b>worked out from the board</b>: the room left in every run
    /// is added up, what the player already holds is subtracted, and the rest is dealt
    /// until the total is met - then the deck is done. Nothing is rolled, so a deck built
    /// twice from the same board is the same deck, and supply is finite by construction:
    /// exactly enough to clear the level and not one hex more.
    ///
    /// Use <see cref="BuildCompleteDeck"/> or <see cref="TopUpDeck"/> to write that supply
    /// into <see cref="entries"/> up front, which is the normal way to set a level up -
    /// play then reads a fixed list and never computes supply mid-move.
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

        [Tooltip("How many of the entries above are hand-authored. Set the first time the " +
                 "deck is built out; -1 means every entry is authored. Building again trims " +
                 "back to this before appending, so it never doubles the deck - and the " +
                 "authored cards are never touched, reordered or regenerated.")]
        public int authoredCount = -1;

        [Header("Hand")]
        [Tooltip("Columns in the hand. The reference plays 3 columns of 3, front row tappable.")]
        [Min(1)] public int handColumns = 3;

        [Tooltip("How deep each hand column is. Ignored when Show Whole Deck is on.")]
        [Min(1)] public int handRows = 3;

        [Tooltip("Grow the rows until the entire deck is on screen at once, instead of " +
                 "showing a fixed few and queueing the rest off-screen. The front of each " +
                 "column is still the only tappable stack - this changes what you can see, " +
                 "not what you can do. Worth turning on with a deck built out by Build " +
                 "Complete Deck, where the whole supply is known up front.")]
        public bool showWholeDeck = false;

        [Header("Supply")]
        [Tooltip("What happens once the authored list above is used up. The authored cards " +
                 "are never touched either way.")]
        public SupplyMode afterAuthored = SupplyMode.DeckOnly;

        [Tooltip("Mix the built cards up instead of dealing them in the order they become " +
                 "playable, and vary their sizes, so the deck does not read as blocks of " +
                 "one colour at one size.\n\nThe risk is real: the unshuffled order puts " +
                 "the colours on TOP of the board first, because a colour buried under " +
                 "another run cannot be delivered at all. A buried colour dealt early can " +
                 "only ride a lap and park, and the tray frees a parked rider only once " +
                 "its colour is gone from the board entirely - so on a deeply layered " +
                 "board, shuffling can jam the tray. Turn it off if a level stops being " +
                 "winnable.")]
        public bool shuffleBuiltCards = true;

        [Tooltip("Seed for that shuffle. A fixed seed means rebuilding the same board gives " +
                 "the same deck, which is what keeps a level reproducible; 0 reshuffles on " +
                 "every rebuild. This affects the deck only while authoring - play itself " +
                 "reads the finished list and rolls nothing.")]
        public int deckShuffleSeed = 20260831;

        [Tooltip("Largest generated card. The board's rooms do not " +
                 "have to be filled one card each - a tall card feeds room after room as " +
                 "it laps, so 10 green means one rider clearing ten stacks instead of ten " +
                 "riders clearing one each. Lower it for more, smaller riders.")]
        [Min(1)] public int maxCardHeight = 10;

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

        HexaGlideGame _game;

        /// <summary>
        /// The rules in force, for the pop threshold and what a pop takes with it. Looked up
        /// the same way the grid is - supply has to agree with the rules the board is played
        /// under, or a plan that says "6 more blue" is answering a different game.
        /// </summary>
        GameRules Rules
        {
            get
            {
                if (_game == null) _game = GetComponentInParent<HexaGlideGame>();
#if UNITY_2023_1_OR_NEWER
                if (_game == null) _game = FindFirstObjectByType<HexaGlideGame>();
#else
                if (_game == null) _game = FindObjectOfType<HexaGlideGame>();
#endif
                return _game != null ? _game.rules : null;
            }
        }

        /// <summary>The run length that pops, from the rules when there are any.</summary>
        public int PopAt
        {
            get
            {
                GameRules r = Rules;
                return r != null ? Mathf.Max(2, r.popAt) : HexStack.PopAt;
            }
        }

        PopMode Popping
        {
            get
            {
                GameRules r = Rules;
                return r != null ? r.popping : PopMode.TopRunOnly;
            }
        }

        public int Count => entries?.Count ?? 0;

        /// <summary>How many stacks the hand holds at once.</summary>
        /// <summary>
        /// Rows the hand actually shows: <see cref="handRows"/> normally, or however many it
        /// takes to fit every card when <see cref="showWholeDeck"/> is on.
        /// </summary>
        public int HandRows
        {
            get
            {
                if (!showWholeDeck) return Mathf.Max(1, handRows);

                int columns = Mathf.Max(1, handColumns);
                return Mathf.Max(1, (Count + columns - 1) / columns);   // round up
            }
        }

        public int HandSize => Mathf.Max(1, handColumns) * HandRows;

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

            // Every card comes from the list, exactly as written. The list is the level's
            // supply - worked out by Top Up while authoring, never during play - so there is
            // nothing here that could invent a card the designer did not put there.
            if (position < Count) return entries[position]?.Clone();

            if (afterAuthored == SupplyMode.LoopAuthored)
                return Count == 0 ? null : entries[position % Count]?.Clone();

            // Deck Only, and any stale value: past the end there is nothing. Null is the
            // answer, not a failure - the deck is spent and the hand runs down, which is
            // what the end of a level looks like.
            return null;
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

        /// <summary>Hexes of each colour the deck currently supplies, counting every run.</summary>
        public Dictionary<int, int> SuppliedByColour()
        {
            var supplied = new Dictionary<int, int>();
            if (entries == null) return supplied;

            foreach (HexStack e in entries)
            {
                if (e?.segments == null) continue;

                foreach (StackSegment seg in e.segments)
                {
                    supplied.TryGetValue(seg.colourId, out int have);
                    supplied[seg.colourId] = have + seg.count;
                }
            }

            return supplied;
        }

        /// <summary>
        /// How the deck measures up against the board: what it is missing, and what it has
        /// spare. Both matter - short means the level cannot be finished, spare means riders
        /// that can only park in the tray.
        /// </summary>
        public void SupplyBalance(out Dictionary<int, int> shortfall,
                                  out Dictionary<int, int> surplus,
                                  out int needed, out int held)
        {
            shortfall = new Dictionary<int, int>();
            surplus = new Dictionary<int, int>();
            needed = 0;
            held = 0;

            Dictionary<int, int> need = BoardSupply.Need(Stacks, PopAt, Popping);
            Dictionary<int, int> supplied = SuppliedByColour();

            foreach (KeyValuePair<int, int> kv in need)
            {
                needed += kv.Value;
                supplied.TryGetValue(kv.Key, out int have);
                if (kv.Value > have) shortfall[kv.Key] = kv.Value - have;
            }

            foreach (KeyValuePair<int, int> kv in supplied)
            {
                held += kv.Value;
                need.TryGetValue(kv.Key, out int want);
                if (kv.Value > want) surplus[kv.Key] = kv.Value - want;
            }
        }

        /// <summary>
        /// Add whatever the deck is short of, and nothing else.
        ///
        /// Unlike <see cref="BuildCompleteDeck"/> this never removes an entry, so cards added
        /// or edited by hand survive it - which is the point. Everything already in the list
        /// counts as supply, so pressing it twice adds nothing the second time.
        ///
        /// <see cref="authoredCount"/> is moved to cover everything that was in the list
        /// before the top-up, so Reset To Authored afterwards gives back exactly the deck as
        /// it stood a moment ago rather than throwing hand-made edits away.
        /// </summary>
        [ContextMenu("Top Up Deck")]
        public void TopUpDeckMenu() => TopUpDeck();

        public int TopUpDeck()
        {
            entries ??= new List<HexStack>();

            var have = new List<HexStack>();
            foreach (HexStack e in entries) if (e != null) have.Add(e);

            List<HexStack> plan = BoardSupply.PlanAll(Stacks, PopAt, Popping, have, maxCardHeight,
                                                      ShuffleRng(), shuffleBuiltCards);
            if (plan.Count == 0) return 0;

            authoredCount = entries.Count;
            entries.AddRange(plan);

#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
            return plan.Count;
        }

        /// <summary>
        /// Fill the deck out with everything still needed to clear the board, once, so play
        /// never has to recompute supply mid-move.
        ///
        /// The authored cards stay exactly as written and stay first - they are the
        /// designer's opening, and <see cref="authoredCount"/> remembers where they end so
        /// this can be run again after the board is edited without the generated tail
        /// piling up. Everything after them is the plan from <see cref="BoardSupply"/>, in
        /// the order it becomes playable.
        /// </summary>
        [ContextMenu("Build Complete Deck")]
        public void BuildCompleteDeckMenu() => BuildCompleteDeck();

        public int BuildCompleteDeck()
        {
            entries ??= new List<HexStack>();

            // First run: whatever is in the list now is the authored opening.
            if (authoredCount < 0) authoredCount = entries.Count;

            int keep = Mathf.Clamp(authoredCount, 0, entries.Count);
            if (entries.Count > keep) entries.RemoveRange(keep, entries.Count - keep);

            var authored = new List<HexStack>();
            foreach (HexStack e in entries) if (e != null) authored.Add(e);

            List<HexStack> plan = BoardSupply.PlanAll(Stacks, PopAt, Popping, authored, maxCardHeight,
                                                      ShuffleRng(), shuffleBuiltCards);
            entries.AddRange(plan);

#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
            return plan.Count;
        }

        /// <summary>Throw the generated tail away and leave only the authored cards.</summary>
        [ContextMenu("Reset To Authored")]
        public void ResetToAuthored()
        {
            if (entries == null || authoredCount < 0) return;

            int keep = Mathf.Clamp(authoredCount, 0, entries.Count);
            if (entries.Count > keep) entries.RemoveRange(keep, entries.Count - keep);

#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        /// <summary>
        /// The generator for card sizes and order, or null when neither is wanted.
        ///
        /// Fresh per build and seeded, so building the same board twice gives the same deck.
        /// A seed of 0 means a different deck every time, which gives that up.
        /// </summary>
        System.Random ShuffleRng()
        {
            if (!shuffleBuiltCards) return null;
            return deckShuffleSeed == 0
                ? new System.Random()
                : new System.Random(deckShuffleSeed);
        }

        /// <summary>How many entries are the generated tail rather than authored.</summary>
        public int GeneratedCount => authoredCount < 0 ? 0 : Mathf.Max(0, Count - authoredCount);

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
            bool generating = afterAuthored != SupplyMode.LoopAuthored;

            if (Count == 0 && !generating)
            {
                // Looping, so "empty" is not "no more cards" - it is a hand that can never
                // refill, with no way to make progress.
                problems.Add("Deck is empty and set to loop, so it deadlocks the level. " +
                             "Author some cards, or switch After Authored to Complete The Board.");
                return problems;
            }

            if (generating && onBoard.Count == 0)
                problems.Add("Nothing is on the board, so there is nothing to supply.");

            // Meaningless when the hand is sized to the deck: the last row is simply
            // allowed to be short.
            if (Count < HandSize && !showWholeDeck)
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

        /// <summary>
        /// What is still needed to clear the board, as text. Answers "does this level add
        /// up?" without playing it - the question the random generator could never be asked,
        /// because its answer was always "endlessly".
        /// </summary>
        public string SupplyReport()
        {
            HexColorConfig cols = Grid != null ? Grid.colours : null;

            var authored = new List<HexStack>();
            if (entries != null)
                foreach (HexStack e in entries) if (e != null) authored.Add(e);

            Dictionary<int, int> need = BoardSupply.Need(Stacks, PopAt, Popping);

            var sb = new System.Text.StringBuilder();
            int total = 0;
            foreach (KeyValuePair<int, int> kv in need) total += kv.Value;

            sb.Append("To clear the board: ").Append(total).Append(" hexes");
            foreach (KeyValuePair<int, int> kv in need)
                sb.Append("\n  ").Append(Name(cols, kv.Key)).Append(" x").Append(kv.Value);

            List<HexStack> plan = BoardSupply.PlanAll(Stacks, PopAt, Popping, authored, maxCardHeight,
                                                      ShuffleRng(), shuffleBuiltCards);

            int planned = 0;
            foreach (HexStack c in plan) planned += c.Height;

            sb.Append("\nAuthored: ").Append(TotalHexes()).Append(" hexes in ").Append(Count).Append(" cards");
            sb.Append("\nStill to generate: ").Append(planned).Append(" hexes in ").Append(plan.Count).Append(" cards");
            foreach (HexStack c in plan)
                if (c.TryTop(out StackSegment t))
                    sb.Append("\n  ").Append(t.count).Append("x ").Append(Name(cols, t.colourId));

            return sb.ToString();
        }

        [ContextMenu("Log Supply Report")]
        void LogSupplyReport() => Debug.Log(SupplyReport(), this);

        static string Name(HexColorConfig colours, int id)
        {
            HexColorConfig.Entry e = colours != null ? colours.Get(id) : null;
            return e != null && !string.IsNullOrEmpty(e.name) ? e.name : $"#{id}";
        }
    }
}
