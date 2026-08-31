using System.Collections.Generic;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// What the board still needs to be cleared completely, and the cards that would supply
    /// exactly that and nothing more.
    ///
    /// Asking "what is a legal card right now?" gives endless supply, and lets a colour keep
    /// arriving long after the board has run out of use for it. This answers the other
    /// question instead: "how many hexes of each colour finish this level?" Add up the room
    /// in every run, subtract what is already in play, and the deck can be dealt to that
    /// total with no hex left over - and with no dice, so the answer is the same every time.
    ///
    /// Kept free of MonoBehaviour like <see cref="BoardRules"/>, so a level's supply can be
    /// checked without a scene.
    /// </summary>
    public static class BoardSupply
    {
        /// <summary>
        /// Hexes of each colour needed to merge every run on the board away.
        ///
        /// Every run counts, not just the top one: a stack of <c>4xBlue | 9xGreen</c> needs
        /// 1 Green to pop the top, and then 6 Blue to clear what it was covering. Under
        /// <see cref="PopMode.WholeStack"/> only the top run counts, because completing it
        /// takes everything underneath with it.
        /// </summary>
        public static Dictionary<int, int> Need(BoardStacks stacks, int popAt, PopMode popping)
        {
            var need = new Dictionary<int, int>();
            if (stacks?.starts == null) return need;

            foreach (StackData s in stacks.starts)
            {
                if (s == null || s.IsEmpty) continue;

                List<StackSegment> segments = s.stack.segments;
                int from = popping == PopMode.WholeStack ? segments.Count - 1 : 0;

                for (int i = from; i < segments.Count; i++)
                {
                    int room = popAt - segments[i].count;
                    if (room <= 0) continue;

                    need.TryGetValue(segments[i].colourId, out int have);
                    need[segments[i].colourId] = have + room;
                }
            }

            return need;
        }

        /// <summary>
        /// Hexes needed per colour, split by how deep in a stack the run sits: index 0 is
        /// the top runs, index 1 what they are covering, and so on.
        ///
        /// Depth is delivery order. A colour buried two runs down cannot be used until both
        /// runs above it pop, so a deck dealt in depth order hands the player cards roughly
        /// as they become playable instead of front-loading ones that can only park.
        /// </summary>
        public static List<Dictionary<int, int>> NeedByDepth(BoardStacks stacks, int popAt,
                                                            PopMode popping)
        {
            var byDepth = new List<Dictionary<int, int>>();
            if (stacks?.starts == null) return byDepth;

            foreach (StackData s in stacks.starts)
            {
                if (s == null || s.IsEmpty) continue;

                List<StackSegment> segments = s.stack.segments;
                int depths = popping == PopMode.WholeStack ? 1 : segments.Count;

                for (int d = 0; d < depths; d++)
                {
                    StackSegment seg = segments[segments.Count - 1 - d];   // depth 0 = top
                    int room = popAt - seg.count;
                    if (room <= 0) continue;

                    while (byDepth.Count <= d) byDepth.Add(new Dictionary<int, int>());

                    byDepth[d].TryGetValue(seg.colourId, out int have);
                    byDepth[d][seg.colourId] = have + room;
                }
            }

            return byDepth;
        }

        /// <summary>
        /// The whole remaining supply as a list of cards, in the order it becomes playable.
        ///
        /// This is the whole of supply: the deck is built out from it up front, and play
        /// never computes a card. A level can also be checked for adding up before it is
        /// played, which is what the Supply box in the deck inspector shows.
        /// </summary>
        /// <param name="rng">
        /// When given, card <b>sizes</b> are varied instead of every card coming out at the
        /// cap, so a built deck does not read as a column of identical numbers. Pass null
        /// for the plain "as large as possible" split.
        /// </param>
        /// <param name="shuffle">
        /// Shuffle the finished plan, losing the depth ordering. Looks better and is riskier
        /// - see the remarks on <see cref="BoardDeck.shuffleBuiltCards"/>. Needs
        /// <paramref name="rng"/>.
        /// </param>
        public static List<HexStack> PlanAll(BoardStacks stacks, int popAt, PopMode popping,
                                            IReadOnlyList<HexStack> outstanding, int maxCardHeight,
                                            System.Random rng = null, bool shuffle = false)
        {
            var plan = new List<HexStack>();

            List<Dictionary<int, int>> byDepth = NeedByDepth(stacks, popAt, popping);
            if (byDepth.Count == 0) return plan;

            // What is already in play, as a pool that gets *consumed* as the depths are
            // walked. Subtracting the same cards from each depth separately would count
            // every one of them once per depth and under-supply the deck by that much.
            var spare = new Dictionary<int, int>();
            if (outstanding != null)
                foreach (HexStack o in outstanding)
                {
                    if (o?.segments == null) continue;
                    foreach (StackSegment seg in o.segments)
                    {
                        spare.TryGetValue(seg.colourId, out int held);
                        spare[seg.colourId] = held + seg.count;
                    }
                }

            int cap = Mathf.Max(1, maxCardHeight);

            foreach (Dictionary<int, int> level in byDepth)
            {
                var colours = new List<int>(level.Keys);
                colours.Sort();   // a dictionary has no order; sort so the deck is stable

                foreach (int colour in colours)
                {
                    int left = level[colour];

                    // Cards already held go against the shallowest need first, since that is
                    // what they can actually reach.
                    if (spare.TryGetValue(colour, out int held) && held > 0)
                    {
                        int used = Mathf.Min(held, left);
                        left -= used;
                        spare[colour] = held - used;
                    }

                    while (left > 0)
                    {
                        // Varied where a generator is given. The floor keeps cards worth
                        // sending - a deck of 1s and 2s is a lot of riders for the same
                        // hexes - and the total is unchanged either way, so the deck still
                        // clears the board exactly.
                        int height = rng == null
                            ? Mathf.Min(left, cap)
                            : Mathf.Min(left, rng.Next(Mathf.Max(1, (cap + 1) / 2), cap + 1));

                        plan.Add(new HexStack(colour, height));
                        left -= height;
                    }
                }
            }

            if (shuffle && rng != null) Shuffle(plan, rng);

            return plan;
        }

        /// <summary>Fisher-Yates, so the order is uniform and the seed reproduces it.</summary>
        static void Shuffle(List<HexStack> cards, System.Random rng)
        {
            for (int i = cards.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (cards[i], cards[j]) = (cards[j], cards[i]);
            }
        }
    }
}
