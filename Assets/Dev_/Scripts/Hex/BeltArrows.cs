using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Chevrons that slide around the belt loop, selling it as a conveyor.
    ///
    /// Purely cosmetic. Riders use the same <see cref="BeltPath"/>, so the arrows and
    /// the things they appear to carry can never drift out of agreement.
    /// </summary>
    [ExecuteAlways]
    public class BeltArrows : MonoBehaviour
    {
        [Header("Source")]
        public HexGrid grid;

        [Tooltip("Taken from the grid's colour config when left empty.")]
        public GameObject arrowPrefabOverride;

        [Header("Motion")]
        [Tooltip("Seconds for one full lap. 4.5s is how long a RIDER takes to lap in the " +
                 "reference; the decorative chevrons read better a little slower.")]
        [Min(0.1f)] public float lapSeconds = 6.5f;

        [Tooltip("The reference belt runs counter-clockwise: up the right, left across the top.")]
        public bool counterClockwise = true;

        [Header("Spacing")]
        [Tooltip("How many chevrons around the ring.")]
        [Min(1)] public int arrowCount = 12;

        [Tooltip("Lift above the belt surface so the sprite never z-fights the hex.")]
        public float heightAbove = 0.16f;

        [Header("Orientation")]
        [Tooltip("Lay the sprite flat in the board plane, the way the reference paints " +
                 "chevrons onto the belt. Off keeps the prefab's own rotation.")]
        public bool lieFlat = true;

        [Tooltip("Spins the sprite within its own plane, to account for which way the art " +
                 "points. Arrow.png points LEFT in its image, so it needs -90 on Z to line " +
                 "its tip up with the direction of travel.")]
        public Vector3 extraRotation = new Vector3(0f, 0f, -90f);

        [Tooltip("Turn each arrow to follow the belt direction.")]
        public bool alignToPath = true;

        [Header("Corners")]
        [Tooltip("Samples per belt cell. 1 is the raw ring with hard 60-degree corners; " +
                 "higher rounds the path off. 8 reads as a smooth track.")]
        [Range(1, 16)] public int pathSmoothing = 8;

        [Tooltip("Heading is averaged over this distance, so an arrow leans into a corner " +
                 "instead of snapping at the exact vertex. 0 disables.")]
        [Min(0f)] public float headingLookahead = 2f;

        [Tooltip("How quickly an arrow settles onto its new heading, in turns per second. " +
                 "0 snaps instantly.")]
        [Min(0f)] public float turnSharpness = 8f;

        [Header("Editor")]
        [Tooltip("Animate in the editor as well as in play mode.")]
        public bool animateInEditor = true;

        const string RootName = "Belt Arrows";

        BeltPath _path;
        Transform _root;
        Transform[] _arrows;
        float _distance;
        int _builtCount = -1;
        double _lastEditorTime;

        GameObject ArrowPrefab
        {
            get
            {
                if (arrowPrefabOverride != null) return arrowPrefabOverride;
                if (grid != null && grid.colours != null) return grid.colours.arrowPrefab;
                return null;
            }
        }

        void OnEnable()
        {
            if (grid == null) grid = GetComponentInParent<HexGrid>();
            Rebuild();
#if UNITY_EDITOR
            _lastEditorTime = UnityEditor.EditorApplication.timeSinceStartup;
            UnityEditor.EditorApplication.update += EditorTick;
#endif
        }

#if UNITY_EDITOR
        void OnDisable() => UnityEditor.EditorApplication.update -= EditorTick;

        void EditorTick()
        {
            if (this == null) { UnityEditor.EditorApplication.update -= EditorTick; return; }
            if (Application.isPlaying || !animateInEditor || !isActiveAndEnabled) return;

            double now = UnityEditor.EditorApplication.timeSinceStartup;
            float dt = (float)(now - _lastEditorTime);
            _lastEditorTime = now;
            Advance(Mathf.Clamp(dt, 0f, 0.1f));
        }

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
            Rebuild();
        }
#endif

        void Update()
        {
            if (Application.isPlaying) Advance(Time.deltaTime);
        }

        [ContextMenu("Rebuild")]
        public void Rebuild()
        {
            if (grid == null) grid = GetComponentInParent<HexGrid>();

            FindOrCreateRoot();
            ClearArrows();

            _path = BeltPath.FromGrid(grid, heightAbove, pathSmoothing);
            _builtCount = 0;

            GameObject prefab = ArrowPrefab;
            if (prefab == null)
            {
                Debug.LogWarning("[BeltArrows] No arrow prefab. Set it on the colour config " +
                                 "(Belt > Arrow Prefab) or in Arrow Prefab Override.", this);
                return;
            }
            if (_path == null || !_path.IsValid)
            {
                Debug.LogWarning("[BeltArrows] Belt path is empty. Does the grid have a belt?", this);
                return;
            }

            _arrows = new Transform[arrowCount];
            for (int i = 0; i < arrowCount; i++)
            {
#if UNITY_EDITOR
                GameObject go = Application.isPlaying
                    ? Instantiate(prefab)
                    : (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
#else
                GameObject go = Instantiate(prefab);
#endif
                go.name = $"Arrow {i:00}";
                go.transform.SetParent(_root, false);
                _arrows[i] = go.transform;
            }

            _builtCount = arrowCount;
            Place(0f);   // 0 = snap into place, no easing on the first frame
        }

        void Advance(float dt)
        {
            if (_arrows == null || _builtCount != arrowCount || _path == null || !_path.IsValid)
            {
                // Grid reshaped, or the count changed in the inspector.
                if (Application.isPlaying || _builtCount != arrowCount) Rebuild();
                if (_arrows == null || _path == null || !_path.IsValid) return;
            }

            float dir = counterClockwise ? 1f : -1f;
            _distance += dir * (_path.Length / lapSeconds) * dt;
            Place(dt);
        }

        void Place(float dt)
        {
            if (_arrows == null || _path == null || !_path.IsValid) return;

            float step = _path.Length / Mathf.Max(1, _arrows.Length);
            float dirSign = counterClockwise ? 1f : -1f;

            for (int i = 0; i < _arrows.Length; i++)
            {
                Transform t = _arrows[i];
                if (t == null) continue;

                float d = _distance + i * step;
                _path.Sample(d, out Vector3 pos, out Vector3 tangent);
                t.position = pos;

                if (!alignToPath && !lieFlat) continue;

                if (alignToPath && headingLookahead > 0f)
                    tangent = _path.SmoothTangent(d, headingLookahead);

                // Travelling backwards means the heading points the other way.
                tangent *= dirSign;

                // A SpriteRenderer draws in its local XY plane. Rotating +90 on X lays it
                // in the board plane facing up, and maps the sprite's "up" onto world +Z.
                // Yawing by the tangent angle then points that "up" along the belt.
                Quaternion flat = lieFlat ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity;
                Quaternion yaw = alignToPath
                    ? Quaternion.AngleAxis(Mathf.Atan2(tangent.x, tangent.z) * Mathf.Rad2Deg, Vector3.up)
                    : Quaternion.identity;

                Quaternion target = yaw * flat * Quaternion.Euler(extraRotation);

                // Frame-rate independent easing, so the turn looks the same at any fps.
                t.rotation = (dt > 0f && turnSharpness > 0f)
                    ? Quaternion.Slerp(t.rotation, target, 1f - Mathf.Exp(-turnSharpness * dt))
                    : target;
            }
        }

        void FindOrCreateRoot()
        {
            if (_root != null) return;
            Transform existing = transform.Find(RootName);
            if (existing != null) { _root = existing; return; }

            var go = new GameObject(RootName);
            go.transform.SetParent(transform, false);
            _root = go.transform;
        }

        void ClearArrows()
        {
            if (_root == null) return;
            for (int i = _root.childCount - 1; i >= 0; i--)
            {
                GameObject child = _root.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }
            _arrows = null;
        }
    }
}
