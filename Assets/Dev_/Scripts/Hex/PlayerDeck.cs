using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// The hand: the stacks dealt off the deck and shown to the player.
    ///
    /// This is where deck entries become things on screen. The deck is pure authored
    /// data; nothing exists until the hand deals from it.
    ///
    /// Layout is columns of stacks. Only the <b>front</b> stack of each column can be
    /// tapped, so the player has one real choice per column and can see the next two
    /// coming. Tapping promotes the column and pulls the next entry off the deck into
    /// the back of it.
    ///
    /// Front row sits nearest the board and the queue extends toward the player, which
    /// is the arrangement the design doc diagrams.
    /// </summary>
    [ExecuteAlways]
    public class PlayerDeck : MonoBehaviour
    {
        [Header("Source")]
        [Tooltip("Where the stacks come from. Found on the board if left empty.")]
        public BoardDeck deck;

        [Tooltip("Supplies the disc prefab, colours and sizing. Found on the board if left empty.")]
        public HexGrid grid;

        [Header("Layout")]
        [Tooltip("Centre of the hand, relative to this transform.")]
        public Vector3 origin = Vector3.zero;

        [Tooltip("Gap between columns, as a multiple of hex width. 1 = touching.")]
        [Min(0.1f)] public float columnSpacing = 1.15f;

        [Tooltip("Gap between rows, as a multiple of hex width. Ignored when Fixed Hand " +
                 "Depth is on.")]
        [Min(0.1f)] public float rowSpacing = 1.15f;

        [Tooltip("Hold the hand's total depth steady as rows are added, instead of letting " +
                 "it grow a row at a time. The spacing is derived from the depth below, so " +
                 "a 33-card deck occupies the same strip a 9-card hand did. Worth turning " +
                 "on with the deck's Show Whole Deck, where the row count follows the deck " +
                 "and a hand laid out to fit today runs off camera the moment the deck " +
                 "changes size.")]
        public bool fixedHandDepth = false;

        [Tooltip("That total depth, front row to back, in hex widths.")]
        [Min(0.5f)] public float handDepth = 6f;

        [Tooltip("Rows behind the front one are drawn smaller, so the front row reads as " +
                 "the playable one at a glance.")]
        [Range(0.4f, 1f)] public float backRowScale = 0.78f;

        [Tooltip("Draw the count on hand stacks.")]
        public bool showCounts = true;

        [Header("Front row outline")]
        [Tooltip("Outline the front stack of every column. This is the affordance for " +
                 "\"you can tap this\" - back rows are only previews, so they never get one.")]
        public bool showFrontRowOutline = true;

        [Tooltip("Material for the outline hull: HexaGlide/HexBelt with Cull set to Front. " +
                 "HandOutline.mat is set up for it. Without one, no outline is drawn.")]
        public Material outlineMaterial;

        [Tooltip("Outline colour.")]
        [ColorUsage(false, true)]
        public Color outlineColor = new Color(0.824f, 0.816f, 0.871f, 1f);

        [Tooltip("How far the outline hull is pushed out, in the disc's local units.")]
        [Min(0f)] public float outlineWidth = 0.01f;

        /// <summary>
        /// Timing for the promote, handed over by <see cref="HexaGlideGame"/> so the deck
        /// moves at the same pace as everything else rather than keeping its own clock.
        /// </summary>
        [NonSerialized] public AnimationConfig anim;

        /// <summary>
        /// Fallback pace when nothing has handed over a config - the deck previews itself
        /// in the editor with no game running.
        /// </summary>
        [Tooltip("Used only when no AnimationConfig has been supplied.")]
        [Min(0f)] public float promoteSecondsFallback = 0.22f;

        float PromoteDuration => anim != null
            ? anim.Scaled(anim.promoteSeconds)
            : promoteSecondsFallback;

        public const string HandRootName = "Slots";

        /// <summary>
        /// Slots, column-major: index = column * rows + row, row 0 being the front.
        /// Null means the slot is empty.
        ///
        /// Deliberately <b>not serialized</b>. A dealt hand is play state, not authored
        /// level data: serializing it froze one deal into the scene, and because the reset
        /// only triggered when the slot count changed, the hand went on replaying a hand
        /// dealt from a deck that no longer existed. The deck is the authored thing; the
        /// hand is always derived from it.
        /// </summary>
        [NonSerialized] List<HexStack> _slots = new List<HexStack>();

        /// <summary>Where the next draw comes from. Grows forever; the deck wraps it.</summary>
        [NonSerialized] int _drawPosition;

        public BoardDeck Deck => deck != null ? deck : deck = FindDeck();
        public HexGrid Grid => grid != null ? grid : grid = (Deck != null ? Deck.Grid : null);

        public int Columns => Deck != null ? Mathf.Max(1, Deck.handColumns) : 3;
        public int Rows => Deck != null ? Mathf.Max(1, Deck.HandRows) : 3;
        public int SlotCount => Columns * Rows;
        public int DrawPosition => _drawPosition;

        // Always a fresh deal: the hand is derived from the deck, so it must never show a
        // hand the current deck could not have produced.
        void OnEnable() => Deal();

#if UNITY_EDITOR
        void OnValidate()
        {
            if (!isActiveAndEnabled) return;
            UnityEditor.EditorApplication.delayCall += DeferredRebuild;
        }

        void DeferredRebuild()
        {
            UnityEditor.EditorApplication.delayCall -= DeferredRebuild;
            if (this == null || !isActiveAndEnabled) return;
            if (!gameObject.scene.IsValid()) return;
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;

            // Re-deal rather than redraw: an inspector edit is usually the deck or the
            // hand shape changing, and a stale hand is exactly the bug this avoids.
            Deal();
        }
#endif

        BoardDeck FindDeck()
        {
            var found = GetComponentInParent<BoardDeck>();
            if (found != null) return found;
#if UNITY_2023_1_OR_NEWER
            return FindFirstObjectByType<BoardDeck>();
#else
            return FindObjectOfType<BoardDeck>();
#endif
        }

        // ------------------------------------------------------------------
        // Dealing
        // ------------------------------------------------------------------

        int Index(int column, int row) => column * Rows + row;

        public HexStack SlotAt(int column, int row)
        {
            int i = Index(column, row);
            return _slots != null && i >= 0 && i < _slots.Count ? _slots[i] : null;
        }

        /// <summary>The stack at the front of a column - the only one that can be tapped.</summary>
        public HexStack Front(int column) => SlotAt(column, 0);

        /// <summary>
        /// Fill every slot from the top of the deck and start the draw position after them.
        /// </summary>
        [ContextMenu("Deal")]
        public void Deal()
        {
            _slots = new List<HexStack>(new HexStack[SlotCount]);
            _drawPosition = 0;

            BoardDeck d = Deck;
            if (d == null || d.Count == 0) { Rebuild(); return; }

            // Front row first, so the deck's opening cards are the ones the player can
            // tap immediately and later cards queue up behind them.
            //
            // The deck's order is the designer's strongest difficulty lever - it sets the
            // rhythm of what the board is offered and when - so it has to play out in the
            // order it was written. Dealing back-first inverts that: entry 0 ends up
            // furthest from the player and entry 8 gets played first.
            for (int row = 0; row < Rows; row++)
                for (int column = 0; column < Columns; column++)
                    _slots[Index(column, row)] = DrawNext();

            Rebuild();
        }

        HexStack DrawNext()
        {
            BoardDeck d = Deck;
            if (d == null || d.Count == 0) return null;

            // A copy, not the authored entry. A dealt stack gets thrown from and emptied,
            // and the deck may hand out that same authored card again.
            HexStack drawn = d.Draw(_drawPosition);
            _drawPosition++;
            return drawn;
        }

        /// <summary>
        /// Take the front stack of a column. The column promotes and the next deck entry
        /// slots into the back.
        ///
        /// Returns the stack that was taken, or null if that column was empty.
        /// </summary>
        public HexStack Take(int column)
        {
            if (column < 0 || column >= Columns) return null;

            HexStack taken = Front(column);
            if (taken == null) return null;

            // Grab the visuals before the data moves, so each one can be walked to its new
            // row rather than destroyed and rebuilt there.
            bool animate = Application.isPlaying && PromoteDuration > 0f;
            var movers = new List<Transform>();
            var fromRows = new List<int>();

            if (animate)
                for (int row = 1; row < Rows; row++)
                {
                    Transform t = SlotTransform(column, row);
                    if (t == null) continue;
                    movers.Add(t);
                    fromRows.Add(row);
                }

            for (int row = 0; row < Rows - 1; row++)
                _slots[Index(column, row)] = _slots[Index(column, row + 1)];

            _slots[Index(column, Rows - 1)] = DrawNext();

            if (!animate) { Rebuild(); return taken; }

            // The front slot goes now: the rider launched from here takes its place, so
            // leaving it would show the same stack twice for the length of the hop.
            Transform front = SlotTransform(column, 0);
            if (front != null) Destroy(front.gameObject);

            // Rename the movers up front. They are about to occupy those rows, and a
            // second tap on this column mid-animation must find them where the data says.
            for (int i = 0; i < movers.Count; i++)
                movers[i].name = SlotName(column, fromRows[i] - 1) + "(moving)";

            StartCoroutine(PromoteColumn(column, movers, fromRows));
            return taken;
        }

        /// <summary>
        /// Walk a column's stacks forward one row, and grow the freshly drawn card into the
        /// gap at the back.
        ///
        /// A full rebuild at the end normalises names, scales and positions, so any drift
        /// from an interrupted animation is corrected rather than accumulating.
        /// </summary>
        IEnumerator PromoteColumn(int column, List<Transform> movers, List<int> fromRows)
        {
            var startPos = new List<Vector3>();
            var endPos = new List<Vector3>();
            var startScale = new List<Vector3>();
            var endScale = new List<Vector3>();

            for (int i = 0; i < movers.Count; i++)
            {
                int toRow = fromRows[i] - 1;
                startPos.Add(movers[i].localPosition);
                endPos.Add(PositionOf(column, toRow));
                startScale.Add(movers[i].localScale);
                endScale.Add(Vector3.one * ScaleFor(toRow));

                // Outline the incoming front stack as the slide STARTS. The closing
                // Rebuild would otherwise be the first thing to add it, and the stack
                // would travel the whole way bare and pop its outline on arrival.
                if (toRow == 0) AddFrontRowOutline(movers[i]);
            }

            // The new card slides in from one row further back, on the same easing as the
            // stacks ahead of it. It is the deck feeding the queue, so it should read as
            // part of the same movement rather than appearing out of nowhere.
            Transform arriving = BuildBackSlot(column);
            Vector3 arrivingFrom = PositionOf(column, Rows);
            Vector3 arrivingTo = PositionOf(column, Rows - 1);
            if (arriving != null) arriving.localPosition = arrivingFrom;

            float duration = PromoteDuration;
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                float t = HexTween.EaseOutExpo(Mathf.Clamp01(elapsed / duration));

                for (int i = 0; i < movers.Count; i++)
                {
                    if (movers[i] == null) continue;
                    movers[i].localPosition = Vector3.Lerp(startPos[i], endPos[i], t);
                    movers[i].localScale = Vector3.Lerp(startScale[i], endScale[i], t);
                }

                if (arriving != null)
                    arriving.localPosition = Vector3.Lerp(arrivingFrom, arrivingTo, t);

                yield return null;
            }

            Rebuild();
        }

        /// <summary>The newly drawn card, built into the back row ready to be grown in.</summary>
        Transform BuildBackSlot(int column)
        {
            HexGrid g = Grid;
            if (g == null || g.hexPrefab == null) return null;
            if (!StackView.TryMeasure(null, g.hexPrefab, 0f, g.discGap,
                                      out StackView.Metrics metrics)) return null;

            Transform root = transform.Find(HandRootName);
            return root == null ? null : BuildSlot(root, g, metrics, column, Rows - 1);
        }

        // ------------------------------------------------------------------
        // Layout and rendering
        // ------------------------------------------------------------------

        /// <summary>
        /// Where a slot sits, relative to this transform.
        ///
        /// Row 0 is the front and sits furthest along -Z, so on a camera looking down the
        /// board the playable row is nearest the player and the queue recedes behind it.
        /// </summary>
        public Vector3 PositionOf(int column, int row)
        {
            float width = HexWidth();

            float x = (column - (Columns - 1) * 0.5f) * columnSpacing * width;
            float z = -(row - (Rows - 1) * 0.5f) * RowGap * width;

            return origin + new Vector3(x, 0f, z);
        }

        /// <summary>
        /// The gap actually used between rows: the authored <see cref="rowSpacing"/>, or one
        /// derived from <see cref="handDepth"/> so the hand keeps its footprint however many
        /// rows the deck asks for.
        /// </summary>
        public float RowGap
        {
            get
            {
                if (!fixedHandDepth) return rowSpacing;

                int gaps = Rows - 1;
                return gaps <= 0 ? rowSpacing : Mathf.Max(0.05f, handDepth / gaps);
            }
        }

        /// <summary>
        /// How close a tap must land to a slot centre to count, in world units.
        /// Expressed in hex widths so it scales with the board's art.
        /// </summary>
        public float SlotRadius(float inHexWidths) => HexWidth() * inHexWidths;

        /// <summary>Flat-to-flat width of one hex, so spacing reads in hexes rather than metres.</summary>
        float HexWidth()
        {
            HexGrid g = Grid;
            if (g == null) return 1f;
            return Mathf.Max(0.0001f, g.hexSize * Mathf.Sqrt(3f));
        }

        [ContextMenu("Rebuild")]
        public void Rebuild()
        {
            Transform root = StackView.FreshRoot(transform, HandRootName);

            HexGrid g = Grid;
            if (g == null || g.hexPrefab == null) return;
            if (_slots == null) return;

            // The hand stands on nothing, so there is no ground prefab to measure from.
            if (!StackView.TryMeasure(null, g.hexPrefab, 0f, g.discGap,
                                      out StackView.Metrics metrics)) return;

            for (int column = 0; column < Columns; column++)
                for (int row = 0; row < Rows; row++)
                    BuildSlot(root, g, metrics, column, row);
        }

        /// <summary>Build one slot's visual, or nothing if the slot is empty.</summary>
        Transform BuildSlot(Transform root, HexGrid g, StackView.Metrics metrics, int column, int row)
        {
            HexStack stack = SlotAt(column, row);
            if (root == null || stack == null || stack.IsEmpty) return null;

            var slot = new GameObject(SlotName(column, row) + $"[{stack}]").transform;
            slot.SetParent(root, false);
            slot.localPosition = PositionOf(column, row);
            slot.localScale = Vector3.one * ScaleFor(row);

            StackView.Build(stack, slot, g.hexPrefab, g.colours, metrics, showCounts);
            if (row == 0) AddFrontRowOutline(slot);
            return slot;
        }

        /// <summary>
        /// Naming is load-bearing: it is how a slot's visual is found again so it can be
        /// animated to a new row instead of being destroyed and rebuilt in place.
        /// </summary>
        static string SlotName(int column, int row) => $"Slot c{column} r{row} ";

        /// <summary>Rows behind the front are drawn smaller, so the playable row reads at a glance.</summary>
        float ScaleFor(int row) => row == 0 ? 1f : backRowScale;

        /// <summary>
        /// Give one slot's stack the "tappable" outline.
        ///
        /// The component outlines every disc in the tower rather than the tower as a
        /// whole, which is what we want: the discs sit flush, so each disc's hull is
        /// occluded by the ones above and below it and only the sideways expansion
        /// survives. What is left reads as a single outline around the whole stack.
        /// </summary>
        void AddFrontRowOutline(Transform slot)
        {
            if (slot == null || !showFrontRowOutline || outlineMaterial == null) return;
            if (slot.GetComponent<HexOutline>() != null) return;

            var outline = slot.gameObject.AddComponent<HexOutline>();
            outline.outlineMaterial = outlineMaterial;
            outline.color = outlineColor;
            outline.width = outlineWidth;
            outline.includeChildren = true;   // the discs are children of the slot

            // AddComponent already fired OnEnable, which ran Apply() against an unset
            // material and did nothing. The fields are only filled in above, so the
            // outline has to be applied again here or it never appears at all.
            outline.Apply();
        }

        /// <summary>The built transform for a slot, or null.</summary>
        public Transform SlotTransform(int column, int row)
        {
            Transform root = transform.Find(HandRootName);
            if (root == null) return null;

            string prefix = SlotName(column, row);
            foreach (Transform child in root)
                if (child.name.StartsWith(prefix, StringComparison.Ordinal))
                    return child;

            return null;
        }

        // ------------------------------------------------------------------

        /// <summary>
        /// Which column a world point falls in, or -1. Used by tapping; kept here so the
        /// input layer does not need to know the layout.
        /// </summary>
        public int ColumnAt(Vector3 worldPoint)
        {
            Vector3 local = transform.InverseTransformPoint(worldPoint) - origin;
            float width = HexWidth();
            if (width <= 0.0001f) return -1;

            float step = columnSpacing * width;
            int column = Mathf.RoundToInt(local.x / step + (Columns - 1) * 0.5f);

            return column >= 0 && column < Columns ? column : -1;
        }
    }
}
