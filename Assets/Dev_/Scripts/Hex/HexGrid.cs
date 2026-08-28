using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// Builds the board: the grid of cells, plus the belt ring derived from it.
    ///
    /// The grid is the only thing authored. The belt is always generated from whatever
    /// shape the grid happens to be, so changing the shape re-wraps the belt for free.
    /// </summary>
    [ExecuteAlways]
    public class HexGrid : MonoBehaviour
    {
        public enum Shape { Hexagon, Rhombus, Custom }

        [Header("Shape")]
        [Tooltip("Which way up the hexes sit. Measured from the reference and confirmed " +
                 "against the authored mesh: FlatTop.")]
        public HexOrientation orientation = HexOrientation.FlatTop;

        public Shape shape = Shape.Hexagon;

        [Tooltip("Hexagon radius. 4 gives 61 cells + a 30-cell belt, matching the reference board.")]
        [Min(1)] public int radius = 4;

        [Min(1)] public int rhombusWidth = 6;
        [Min(1)] public int rhombusHeight = 6;

        [Tooltip("Used when Shape is Custom. Set by the Grid Maker.")]
        public List<HexCoord> customCells = new List<HexCoord>();

        [Header("Art")]
        public HexColorConfig colours;

        [Tooltip("Cell.prefab - one empty board cell.")]
        public GameObject cellPrefab;

        [Tooltip("Prefab for one conveyor belt cell. Leave empty to reuse the board cell " +
                 "prefab. The belt is the only part of the board the player never plays " +
                 "on, so it is worth being able to make it read differently. Unlike the " +
                 "board cells, belt cells keep whatever materials the prefab was authored " +
                 "with - nothing here overwrites them, so the prefab can carry its own " +
                 "outline renderer.")]
        public GameObject beltPrefab;

        [Tooltip("Hexes.prefab - one hex disc with its count label. Used to build stacks.")]
        public GameObject hexPrefab;

        [Header("Layout")]
        [Tooltip("Circumradius, centre to vertex. Read from the cell prefab automatically.")]
        public float hexSize = 1f;

        [Tooltip("Gap between cells. 1 = touching. The authored mesh already has a bevel, " +
                 "so 1 normally reads as a clean seam.")]
        [Range(0.85f, 1.25f)] public float spacing = 1f;

        [Tooltip("Height of a single hex disc. Read from the hex prefab automatically.")]
        public float hexThickness = 0.25f;

        [Tooltip("Extra air between the discs of a stack. 0 stacks them touching, the way " +
                 "the mesh thickness alone would. Applies everywhere a stack is drawn - " +
                 "board, hand, tray and rider - because a stack has to read the same in all " +
                 "four places.")]
        [Min(0f)] public float discGap = 0f;

        [Header("Belt")]
        [Tooltip("Draw the conveyor ring around the grid.")]
        public bool showBelt = true;

        [Tooltip("Belt sits slightly lower than the board so it reads as a separate surface.")]
        public float beltDrop = 0.05f;

        [Tooltip("Pushes the belt ring outward, away from the board, leaving a visible gap " +
                 "between the two. 0 keeps the belt touching the board the way the raw hex " +
                 "ring does. Riders and chevrons follow the belt, so they move with it.")]
        [Min(0f)] public float beltGap = 0f;

        // --- runtime ---
        readonly Dictionary<HexCoord, GameObject> _cells = new Dictionary<HexCoord, GameObject>();
        List<HexCoord> _belt = new List<HexCoord>();

        public IReadOnlyDictionary<HexCoord, GameObject> Cells => _cells;
        public IReadOnlyList<HexCoord> Belt => _belt;
        public HashSet<HexCoord> CellSet { get; private set; } = new HashSet<HexCoord>();

        /// <summary>
        /// How this board maps coordinates to local space. Orientation lives here rather
        /// than on a static, so a second board with a different orientation cannot
        /// silently re-point this one.
        /// </summary>
        public HexLayout Layout => new HexLayout(orientation, hexSize, spacing);

        void OnEnable() => Rebuild();

#if UNITY_EDITOR
        void OnValidate()
        {
            if (!isActiveAndEnabled) return;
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

        [ContextMenu("Rebuild")]
        /// <summary>
        /// Build the grid if it has not been built yet.
        ///
        /// <see cref="CellSet"/> is a plain HashSet, so Unity cannot serialize it:
        /// entering play mode empties it until <see cref="Rebuild"/> runs. Anything that
        /// consults it from its own OnEnable can therefore ask before the grid has an
        /// answer, and get a confident "no such cell" for every coordinate on the board.
        ///
        /// Unity initialises parents before children and the grid sits *under* the object
        /// carrying <see cref="BoardStacks"/>, so that is precisely the order that happens:
        /// the stacks asked first, were told the board had no cells, and silently drew
        /// nothing. Callers that depend on the cell set now ask for it rather than hoping
        /// they happen to run late enough.
        /// </summary>
        public void EnsureBuilt()
        {
            if (CellSet == null || CellSet.Count == 0) Rebuild();
        }

        public void Rebuild()
        {
            ClearChildren();

            if (cellPrefab == null)
            {
                Debug.LogWarning("[HexGrid] No cell prefab assigned. Nothing to build.", this);
                return;
            }

            List<HexCoord> cells = BuildShape();
            CellSet = new HashSet<HexCoord>(cells);
            _belt = HexShapes.BeltLoop(cells, Layout);

            ReadSizesFromPrefabs();

            var cellRoot = new GameObject(CellRootName).transform;
            cellRoot.SetParent(transform, false);
            foreach (HexCoord c in cells)
                _cells[c] = SpawnCell(cellPrefab, c, cellRoot, CellMaterial(), 0f, $"Cell {c}");

            if (showBelt)
            {
                var beltRoot = new GameObject(BeltRootName).transform;
                beltRoot.SetParent(transform, false);
                for (int i = 0; i < _belt.Count; i++)
                    SpawnCell(BeltPrefab, _belt[i], beltRoot, null, -beltDrop,
                              $"Belt {i:00} {_belt[i]}",
                              BeltLocalOf(_belt[i]) - Layout.ToWorld(_belt[i]));
            }
        }

        List<HexCoord> BuildShape()
        {
            switch (shape)
            {
                case Shape.Rhombus: return HexShapes.Rhombus(rhombusWidth, rhombusHeight);
                case Shape.Custom: return new List<HexCoord>(customCells);
                default: return HexShapes.Hexagon(radius);
            }
        }

        void ReadSizesFromPrefabs()
        {
            float s = DeriveSizeFromPrefab(cellPrefab, orientation);
            if (s > 0f) hexSize = s;

            float t = DeriveThickness(hexPrefab);
            if (t > 0f) hexThickness = t;
        }

        /// <summary>
        /// What the belt ring is built from. Falls back to the board cell, so leaving the
        /// field empty keeps the behaviour a board had before there was a choice.
        ///
        /// The belt's look lives entirely on this prefab. The colour config deliberately
        /// has no belt material, because one material field cannot describe an outline:
        /// the outline is an inverted hull, so it needs a second renderer (a duplicated
        /// child mesh) or a second material slot on top of the surface material.
        /// </summary>
        public GameObject BeltPrefab => beltPrefab != null ? beltPrefab : cellPrefab;

        GameObject SpawnCell(GameObject prefab, HexCoord coord, Transform parent, Material mat,
                             float yOffset, string label, Vector3 planarOffset = default)
        {
            if (prefab == null) return null;

#if UNITY_EDITOR
            GameObject go = Application.isPlaying
                ? Instantiate(prefab)
                : (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
#else
            GameObject go = Instantiate(prefab);
#endif
            go.name = label;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Layout.ToWorld(coord) + planarOffset
                                       + new Vector3(0f, yOffset, 0f);
            go.transform.localRotation = Quaternion.identity;

            if (mat != null)
                foreach (var rend in go.GetComponentsInChildren<MeshRenderer>())
                    rend.sharedMaterial = mat;

            return go;
        }

        Material CellMaterial() => colours != null ? colours.cellMaterial : null;

        /// <summary>
        /// Read the circumradius straight off the prefab, so whatever scale the authored
        /// mesh is built at, the grid tiles with no gaps.
        ///
        /// Always measures the FLAT-TO-FLAT axis, never point-to-point. Authored hex
        /// meshes usually have bevelled or rounded corners, which shortens the
        /// point-to-point extent and would make every cell sit slightly too close.
        /// Flat-to-flat is unaffected by corner rounding.
        ///
        ///   flat-top   : flat-to-flat runs along Z
        ///   pointy-top : flat-to-flat runs along X
        /// </summary>
        public static float DeriveSizeFromPrefab(GameObject prefab, HexOrientation orientation)
        {
            if (!TryMeasure(prefab, out Bounds b)) return -1f;

            float flatToFlat = orientation == HexOrientation.FlatTop ? b.size.z : b.size.x;
            if (flatToFlat <= 0.0001f) return -1f;
            return flatToFlat / Mathf.Sqrt(3f);
        }

        /// <summary>Height of one hex disc, so stacks can be spaced correctly.</summary>
        public static float DeriveThickness(GameObject prefab)
        {
            if (!TryMeasure(prefab, out Bounds b)) return -1f;
            return b.size.y > 0.0001f ? b.size.y : -1f;
        }

        /// <summary>
        /// Combined render bounds of a prefab, in its own local space, ignoring any
        /// TMP label.
        ///
        /// The label matters: a text mesh is far taller than the disc it sits on, and a
        /// naive measurement folds it in - which reads as a hex several times thicker
        /// than it is, and spaces every stack wrongly.
        /// </summary>
        public static bool TryMeasure(GameObject prefab, out Bounds bounds)
        {
            bounds = default;
            if (prefab == null) return false;

            var labels = new HashSet<Renderer>();
            foreach (var label in prefab.GetComponentsInChildren<TMPro.TMP_Text>(true))
            {
                var lr = label.GetComponent<Renderer>();
                if (lr != null) labels.Add(lr);
            }

            bool any = false;
            foreach (var rend in prefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (labels.Contains(rend)) continue;

                var mf = rend.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;

                // Measured relative to the prefab root, so a nested or offset mesh is
                // placed correctly rather than assumed to sit at the origin.
                Bounds local = TransformBounds(mf.sharedMesh.bounds, prefab.transform, rend.transform);

                if (!any) { bounds = local; any = true; }
                else bounds.Encapsulate(local);
            }

            return any;
        }

        static Bounds TransformBounds(Bounds mesh, Transform root, Transform child)
        {
            Vector3 c = mesh.center, e = mesh.extents;
            bool first = true;
            var result = new Bounds();

            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    c.x + (((i & 1) == 0) ? -e.x : e.x),
                    c.y + (((i & 2) == 0) ? -e.y : e.y),
                    c.z + (((i & 4) == 0) ? -e.z : e.z));

                Vector3 p = root.InverseTransformPoint(child.TransformPoint(corner));
                if (first) { result = new Bounds(p, Vector3.zero); first = false; }
                else result.Encapsulate(p);
            }

            return result;
        }

        public const string CellRootName = "Cells";
        public const string BeltRootName = "Belt";

        /// <summary>
        /// Clears only the roots this component owns. Anything else parented to the
        /// board - belt arrows, stacks, effects - survives a rebuild.
        /// </summary>
        void ClearChildren()
        {
            _cells.Clear();
            var doomed = new List<GameObject>();
            foreach (Transform child in transform)
                if (child.name == CellRootName || child.name == BeltRootName)
                    doomed.Add(child.gameObject);

            foreach (var d in doomed)
            {
                if (Application.isPlaying) Destroy(d);
                else DestroyImmediate(d);
            }
        }

        public Vector3 WorldOf(HexCoord c) => transform.TransformPoint(Layout.ToWorld(c));

        /// <summary>
        /// Where a BELT cell sits, which is not simply its hex position: the ring is pushed
        /// radially outward by <see cref="beltGap"/>.
        ///
        /// Everything that cares where the belt is goes through here - the cells that are
        /// spawned and the path riders and chevrons travel. Two ways of computing it would
        /// mean riders sliding along a belt that is no longer under them.
        /// </summary>
        public Vector3 BeltLocalOf(HexCoord c)
        {
            Vector3 p = Layout.ToWorld(c);
            if (beltGap <= 0f) return p;

            Vector3 dir = p - Layout.ToWorld(default);
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.000001f) return p;

            return p + dir.normalized * beltGap;
        }

        /// <summary>World-space counterpart of <see cref="BeltLocalOf"/>.</summary>
        public Vector3 BeltWorldOf(HexCoord c) => transform.TransformPoint(BeltLocalOf(c));

        /// <summary>
        /// Switch to a hand-authored shape, seeded from whatever is currently on screen.
        ///
        /// Painting has to start from the generated board rather than from nothing:
        /// flipping straight to Custom with an empty list would blank the board under
        /// the designer on the first click.
        /// </summary>
        public void AdoptGeneratedShapeAsCustom()
        {
            if (shape == Shape.Custom) return;
            customCells = BuildShape();
            shape = Shape.Custom;
        }
    }
}
