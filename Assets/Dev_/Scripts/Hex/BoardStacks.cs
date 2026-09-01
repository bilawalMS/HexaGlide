using System.Collections.Generic;
using TMPro;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// The stacks standing on the board: builds a tower of discs per authored stack,
    /// colours each disc by the run it belongs to, and draws a count on the top one.
    ///
    /// This is not editor scaffolding. Riders throw hexes into stacks, so gameplay needs
    /// this renderer regardless of whether the level was painted by hand or loaded from
    /// an asset.
    ///
    /// Until level assets exist, <see cref="starts"/> is where authored stacks live -
    /// serialized on the component, so saving the scene preserves the work.
    /// </summary>
    [ExecuteAlways]
    public class BoardStacks : MonoBehaviour
    {
        [Header("Authored")]
        [Tooltip("The stacks a level starts with. Set by the Grid Maker.")]
        public List<StackData> starts = new List<StackData>();

        [Header("Layout")]
        [Tooltip("Extra lift on top of the measured cell surface. 0 sits the stack " +
                 "exactly on the board; nudge it only if the art needs it.")]
        public float baseLift = 0f;

        [Tooltip("Draw the top run's count on the top disc of every stack.")]
        public bool showCounts = true;

        [Tooltip("Cap on discs spawned per stack. A guard against runaway data, not a game rule.")]
        [Min(1)] public int maxDiscsPerStack = 24;

        public const string StackRootName = "Stacks";

        HexGrid _grid;

        /// <summary>Fast lookup by cell, rebuilt from <see cref="starts"/> on demand.</summary>
        readonly Dictionary<HexCoord, StackData> _index = new Dictionary<HexCoord, StackData>();
        bool _indexValid;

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

        void OnEnable() => Rebuild();

#if UNITY_EDITOR
        void OnValidate()
        {
            if (!isActiveAndEnabled) return;
            _indexValid = false;
            UnityEditor.EditorApplication.delayCall += DeferredRebuild;
        }

        void DeferredRebuild()
        {
            UnityEditor.EditorApplication.delayCall -= DeferredRebuild;

            // The delay means the scene may have been torn down, or this object turned
            // into a prefab asset, between the edit and now. Bail rather than throw.
            if (this == null || !isActiveAndEnabled) return;
            if (!gameObject.scene.IsValid()) return;
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;

            Rebuild();
        }
#endif

        // ------------------------------------------------------------------
        // Authored data
        // ------------------------------------------------------------------

        void ReindexIfNeeded()
        {
            if (_indexValid) return;
            _index.Clear();
            foreach (StackData s in starts)
                if (s != null) _index[s.coord] = s;
            _indexValid = true;
        }

        /// <summary>Call after touching <see cref="starts"/> directly.</summary>
        public void InvalidateIndex() => _indexValid = false;

        public bool TryGet(HexCoord coord, out StackData stack)
        {
            ReindexIfNeeded();
            return _index.TryGetValue(coord, out stack);
        }

        /// <summary>The stack on a cell, creating an empty one if there is none yet.</summary>
        public StackData GetOrCreate(HexCoord coord)
        {
            ReindexIfNeeded();
            if (_index.TryGetValue(coord, out StackData existing)) return existing;

            var created = new StackData(coord);
            starts.Add(created);
            _index[coord] = created;
            return created;
        }

        /// <summary>Add a run on top of a cell's stack.</summary>
        public void Append(HexCoord coord, StackSegment segment) => GetOrCreate(coord).Append(segment);

        /// <summary>Replace a cell's stack with a single run.</summary>
        public void SetTo(HexCoord coord, StackSegment segment) => GetOrCreate(coord).SetTo(segment);

        /// <summary>
        /// Take the top run off a cell. Removes the stack entirely once the last run
        /// goes, so an empty StackData never lingers in the authored list.
        /// </summary>
        public bool PeelTop(HexCoord coord)
        {
            if (!TryGet(coord, out StackData stack)) return false;
            if (!stack.PeelTop()) return false;
            if (stack.IsEmpty) Remove(coord);
            return true;
        }

        /// <summary>Take the whole stack off a cell. Returns true if there was one.</summary>
        public bool Remove(HexCoord coord)
        {
            ReindexIfNeeded();
            if (!_index.TryGetValue(coord, out StackData stack)) return false;
            starts.Remove(stack);
            _index.Remove(coord);
            return true;
        }

        /// <summary>Drop stacks that no longer sit on a cell, after the shape shrinks.</summary>
        public int PruneOrphans(HashSet<HexCoord> cells)
        {
            int removed = starts.RemoveAll(s => s == null || s.IsEmpty || !cells.Contains(s.coord));
            if (removed > 0) _indexValid = false;
            return removed;
        }

        /// <summary>Total hexes on the board, across every stack.</summary>
        public int TotalHexes()
        {
            int n = 0;
            foreach (StackData s in starts) if (s != null) n += s.Height;
            return n;
        }

        // ------------------------------------------------------------------
        // Rendering
        // ------------------------------------------------------------------

        [ContextMenu("Rebuild")]
        public void Rebuild()
        {
            _indexValid = false;

            // Swept and recreated even when there is nothing to build, so clearing the
            // last stack off a board actually clears it off the screen too.
            Transform root = StackView.FreshRoot(transform, StackRootName);

            HexGrid grid = Grid;
            if (grid == null || grid.hexPrefab == null) return;
            if (starts == null || starts.Count == 0) return;

            // The cell set is what decides whether a stack stands over a real cell, and it
            // is empty until the grid has built. This runs from OnEnable, which on a play
            // mode start happens before the grid's own OnEnable.
            grid.EnsureBuilt();

            if (!StackView.TryMeasure(grid.cellPrefab, grid.hexPrefab, baseLift, grid.discGap,
                                      out StackView.Metrics metrics)) return;

            foreach (StackData stack in starts)
            {
                if (stack == null || stack.IsEmpty) continue;
                if (!grid.CellSet.Contains(stack.coord)) continue;   // stack over a hole

                Transform stackRoot = NewStackRoot(root, stack, grid);
                StackView.Build(stack.stack, stackRoot, grid.hexPrefab, grid.colours,
                                metrics, showCounts, maxDiscsPerStack);
            }
        }

        /// <summary>
        /// Rebuild one cell's visual, leaving the rest of the board alone.
        ///
        /// A throw lands one hex at a time, and rebuilding all 61 cells per hex is what
        /// turns a pleasant animation into a stutter. Returns the stack's transform, so a
        /// caller can animate the thing that was just hit.
        /// </summary>
        public Transform RefreshStack(HexCoord coord, int hideFromTop = 0)
        {
            TryGet(coord, out StackData stack);
            return DrawStack(coord, stack?.stack, hideFromTop);
        }

        /// <summary>
        /// Rebuild one cell's visual from a stack that is <b>not</b> the authored data.
        ///
        /// The caller owns the discrepancy on purpose: hexes are applied to the data when
        /// they are fired and only reach the screen when they land, so mid-volley the data
        /// is ahead of what the player can see. Handing the picture in lets the count climb
        /// one hex at a time instead of snapping to the total on the first arrival.
        /// </summary>
        public Transform RefreshStack(HexCoord coord, HexStack view, int hideFromTop = 0)
            => DrawStack(coord, view, hideFromTop);

        /// <summary>
        /// Draw <paramref name="source"/> on a cell, minus <paramref name="hideFromTop"/>
        /// hexes off the top - the ones still in the air. Drawn from a copy, so trimming
        /// the picture never touches the data behind it.
        /// </summary>
        Transform DrawStack(HexCoord coord, HexStack source, int hideFromTop)
        {
            Transform root = transform.Find(StackRootName);
            if (root == null) { Rebuild(); root = transform.Find(StackRootName); }
            if (root == null) return null;

            // Hidden as well as destroyed, and hidden first. A deferred Destroy leaves the
            // pre-pop stack drawing for the rest of the frame, on top of the rebuilt stack
            // and the merge stand-ins about to be spawned in the same place.
            Transform existing = FindStackRoot(root, coord);
            if (existing != null) StackView.Discard(existing.gameObject);

            HexGrid grid = Grid;
            if (grid == null || grid.hexPrefab == null) return null;
            grid.EnsureBuilt();
            if (source == null || source.IsEmpty) return null;
            if (!grid.CellSet.Contains(coord)) return null;

            HexStack view = source;
            if (hideFromTop > 0)
            {
                view = source.Clone();
                view.TakeFromTop(hideFromTop);
                if (view.IsEmpty) return null;
            }

            if (!StackView.TryMeasure(grid.cellPrefab, grid.hexPrefab, baseLift, grid.discGap,
                                      out StackView.Metrics metrics)) return null;

            Transform stackRoot = NewStackRoot(root, coord, view.Height, grid);
            StackView.Build(view, stackRoot, grid.hexPrefab, grid.colours,
                            metrics, showCounts, maxDiscsPerStack);

            return stackRoot;
        }

        /// <summary>The transform holding a cell's discs, or null.</summary>
        public Transform FindStackRoot(HexCoord coord)
        {
            Transform root = transform.Find(StackRootName);
            return root == null ? null : FindStackRoot(root, coord);
        }

        static Transform FindStackRoot(Transform root, HexCoord coord)
        {
            string prefix = StackRootPrefix(coord);
            foreach (Transform child in root)
                if (child.name.StartsWith(prefix, System.StringComparison.Ordinal))
                    return child;
            return null;
        }

        Transform NewStackRoot(Transform root, StackData stack, HexGrid grid)
            => NewStackRoot(root, stack.coord, stack.Height, grid);

        Transform NewStackRoot(Transform root, HexCoord coord, int height, HexGrid grid)
        {
            var stackRoot = new GameObject($"{StackRootPrefix(coord)} h{height}").transform;
            stackRoot.SetParent(root, false);
            stackRoot.localPosition = grid.Layout.ToWorld(coord);
            return stackRoot;
        }

        /// <summary>
        /// Naming is load-bearing here: it is how a cell's visual is found again for a
        /// targeted refresh, so the coordinate has to lead the name and stay stable.
        /// </summary>
        static string StackRootPrefix(HexCoord coord) => $"Stack {coord} ";

    }
}
