using System.Collections.Generic;
using UnityEngine;
using HexKit;
using HexKit.Authoring;

namespace HexaGlide
{
    /// <summary>
    /// HexaGlide's side of the HexKit seam.
    ///
    /// HexKit knows how to run a stroke; it does not know what a HexaGlide cell holds,
    /// how a stack draws, or that a belt exists. This component supplies all three by
    /// wiring <see cref="HexGrid"/> and <see cref="BoardStacks"/> to
    /// <see cref="IBoardAdapter{TPayload}"/>.
    ///
    /// The payload is one <see cref="StackSegment"/> - a colour and a count. That a
    /// painted segment lands *on top of* whatever is already there, rather than
    /// replacing it, is a HexaGlide rule, so it lives in this class. The package's Paint
    /// tool just says "put the brush on this cell" and leaves the meaning to the game.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(BoardStacks))]
    public class HexaGlideBoardAdapter : MonoBehaviour, IBoardAdapter<StackSegment>
    {
        /// <summary>What the Paint tool does to a cell that already has a stack.</summary>
        public enum PaintMode
        {
            [Tooltip("Add the brush on top of whatever is already there.")]
            AddOnTop,

            [Tooltip("Throw the existing stack away and start again with the brush.")]
            Replace,
        }

        /// <summary>How much the Eraser takes off.</summary>
        public enum EraseMode
        {
            [Tooltip("Take off the top coloured run only.")]
            TopRun,

            [Tooltip("Take the whole stack off the cell.")]
            WholeStack,
        }

        [Header("Brush")]
        [Tooltip("Index into HexColorConfig.colours.")]
        public int brushColour = 0;

        [Tooltip("How many hexes the Paint tool adds. Capped at 9 - a level cannot " +
                 "start with a run that would already have popped.")]
        [Range(1, StackData.MaxAuthored)] public int brushCount = 3;

        [Header("Behaviour")]
        public PaintMode paintMode = PaintMode.AddOnTop;
        public EraseMode eraseMode = EraseMode.TopRun;

        [Header("Image import")]
        [Tooltip("Settings for painting the whole board from an image. Lives here rather " +
                 "than in an editor window so it survives a domain reload and an import " +
                 "can be repeated. See Docs/HexaGlide-ImageImport-Design.md.")]
        public ImageImportSettings imageImport = new ImageImportSettings();

        HexGrid _grid;
        BoardStacks _stacks;
        HexPainter<StackSegment> _painter;

        /// <summary>Cells as they stand mid-stroke, ahead of the next rebuild.</summary>
        readonly HashSet<HexCoord> _working = new HashSet<HexCoord>();
        bool _workingValid;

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

        /// <summary>
        /// The painter this board is edited through. One instance, so a scene-view driver
        /// and a runtime canvas share the same tool and brush state rather than each
        /// keeping their own.
        /// </summary>
        public HexPainter<StackSegment> Painter
        {
            get
            {
                if (_painter == null)
                {
                    _painter = new HexPainter<StackSegment>(this);
                    _painter.BrushChanged += OnBrushPicked;
                }
                SyncBrushToPainter();
                return _painter;
            }
        }

        void OnDisable() => _workingValid = false;

        // ------------------------------------------------------------------
        // Brush
        // ------------------------------------------------------------------

        void SyncBrushToPainter()
        {
            if (_painter == null) return;
            _painter.Brush = new StackSegment(brushColour, Mathf.Clamp(brushCount, 1, StackData.MaxAuthored));
        }

        /// <summary>The eyedropper writes back to the inspector fields, not just the painter.</summary>
        void OnBrushPicked(StackSegment picked)
        {
            brushColour = picked.colourId;
            brushCount = Mathf.Clamp(picked.count, 1, StackData.MaxAuthored);
        }

        // ------------------------------------------------------------------
        // IBoardAdapter
        // ------------------------------------------------------------------

        public HexLayout Layout => Grid.Layout;

        public Transform BoardTransform => Grid.transform;

        public IEnumerable<HexCoord> Cells
        {
            get { EnsureWorking(); return _working; }
        }

        public bool HasCell(HexCoord c)
        {
            EnsureWorking();
            return _working.Contains(c);
        }

        public void AddCell(HexCoord c)
        {
            EnsureWorking();
            if (!_working.Add(c)) return;
            Grid.customCells.Add(c);
        }

        public void RemoveCell(HexCoord c)
        {
            EnsureWorking();
            if (!_working.Remove(c)) return;
            Grid.customCells.Remove(c);
            // A stack floating over a hole is not a state the game can represent, so the
            // cell takes its stack with it.
            Stacks.Remove(c);
        }

        /// <summary>
        /// The eyedropper picks up the *top* run, since that is the one a rider would
        /// meet and the one drawn on the stack.
        /// </summary>
        public bool TryGetPayload(HexCoord c, out StackSegment payload)
        {
            payload = default;
            return Stacks.TryGet(c, out StackData stack) && stack.TryTop(out payload);
        }

        public void SetPayload(HexCoord c, StackSegment payload)
        {
            payload.count = Mathf.Clamp(payload.count, 1, StackData.MaxAuthored);

            if (paintMode == PaintMode.Replace) Stacks.SetTo(c, payload);
            else Stacks.Append(c, payload);
        }

        public void ClearPayload(HexCoord c)
        {
            if (eraseMode == EraseMode.WholeStack) Stacks.Remove(c);
            else Stacks.PeelTop(c);
        }

        public void Rebuild()
        {
            // The grid rebuilds first: it recomputes CellSet and re-derives the belt from
            // the new shape, and the stacks renderer skips any stack not standing on a cell.
            Grid.Rebuild();
            Stacks.PruneOrphans(Grid.CellSet);
            Stacks.Rebuild();
            MarkDirty();
        }

        // ------------------------------------------------------------------

        /// <summary>
        /// Painting always edits a custom shape. Seeded from whatever is on screen, so
        /// the first click does not blank a generated board.
        /// </summary>
        void EnsureWorking()
        {
            if (_workingValid) return;

            Grid.AdoptGeneratedShapeAsCustom();

            _working.Clear();
            foreach (HexCoord c in Grid.customCells)
                _working.Add(c);

            _workingValid = true;
        }

        /// <summary>Drop the cached shape after something edits the grid behind our back.</summary>
        public void InvalidateShape()
        {
            _workingValid = false;
            Stacks.InvalidateIndex();
        }

        void MarkDirty()
        {
#if UNITY_EDITOR
            if (Application.isPlaying) return;
            UnityEditor.EditorUtility.SetDirty(Grid);
            UnityEditor.EditorUtility.SetDirty(Stacks);
            if (gameObject.scene.IsValid())
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
#endif
        }
    }
}
