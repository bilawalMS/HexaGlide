using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// Solves a camera framing that fits the board into a chosen rectangle of the screen.
    ///
    /// This is a TOOL, not part of normal setup. The gameplay camera is hand-tuned, so
    /// this does nothing unless asked: either tick <see cref="continuous"/>, or run
    /// HexaGlide > Debug > Auto-Frame Camera (one shot).
    ///
    /// Handles orthographic and perspective cameras.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Camera))]
    public class BoardCamera : MonoBehaviour
    {
        [Header("Target")]
        public HexGrid grid;

        [Header("Framing")]
        [Tooltip("Downward tilt in degrees. 90 is straight down, lower leans in to show stack sides.")]
        [Range(35f, 90f)] public float tilt = 65f;

        [Tooltip("Screen rect the board should fill, in viewport space (0-1).")]
        public Rect viewportRect = new Rect(0.04f, 0.33f, 0.92f, 0.64f);

        [Tooltip("Overwrite the camera transform every frame. Off by default so it never " +
                 "silently fights hand-tuned values.")]
        public bool continuous = false;

        [Tooltip("Also drive the tilt. Off keeps whatever rotation the camera already has.")]
        public bool applyTilt = false;

        Camera _cam;

        void OnEnable() => _cam = GetComponent<Camera>();
        void Update() { if (continuous) Frame(); }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (!isActiveAndEnabled || !continuous) return;
            UnityEditor.EditorApplication.delayCall += DeferredFrame;
        }

        void DeferredFrame()
        {
            UnityEditor.EditorApplication.delayCall -= DeferredFrame;
            if (this == null || !isActiveAndEnabled) return;
            if (!gameObject.scene.IsValid()) return;
            Frame();
        }
#endif

        [ContextMenu("Frame Now")]
        public void Frame()
        {
            if (_cam == null) _cam = GetComponent<Camera>();
            if (_cam == null || grid == null) return;

            List<Vector3> pts = BoardCorners();
            if (pts.Count == 0) return;

            if (applyTilt) transform.rotation = Quaternion.Euler(tilt, 0f, 0f);

            Vector3 centre = Vector3.zero;
            foreach (var p in pts) centre += p;
            centre /= pts.Count;

            // Orthographic and perspective differ only in what controls apparent size:
            // ortho scales with orthographicSize, perspective with distance. Projecting
            // the corners and recentring the pivot are shared.
            Vector3 pivot = centre;
            float dist = _cam.orthographic ? 30f : 12f;

            for (int pass = 0; pass < 24; pass++)
            {
                transform.position = pivot - transform.forward * dist;
                if (!ProjectedBounds(pts, out Rect proj)) return;

                float scale = Mathf.Max(proj.width / viewportRect.width,
                                        proj.height / viewportRect.height);
                if (scale <= 0.0001f) break;

                if (_cam.orthographic)
                    _cam.orthographicSize *= Mathf.Lerp(1f, scale, 0.7f);
                else
                    dist *= Mathf.Lerp(1f, scale, 0.7f);

                Vector2 err = viewportRect.center - proj.center;

                Vector3 right = transform.right;
                Vector3 up = Vector3.Cross(right, Vector3.up).normalized;
                if (up.sqrMagnitude < 0.01f) up = transform.up;

                float worldPerViewportY = _cam.orthographic
                    ? 2f * _cam.orthographicSize
                    : 2f * dist * Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float worldPerViewportX = worldPerViewportY * _cam.aspect;

                pivot += right * (-err.x * worldPerViewportX) + up * (-err.y * worldPerViewportY);

                if (Mathf.Abs(scale - 1f) < 0.002f && err.magnitude < 0.002f) break;
            }

            transform.position = pivot - transform.forward * dist;
        }

        bool ProjectedBounds(List<Vector3> pts, out Rect rect)
        {
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            foreach (Vector3 p in pts)
            {
                Vector3 v = _cam.WorldToViewportPoint(p);
                if (!_cam.orthographic && v.z <= 0f) { rect = default; return false; }
                minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x);
                minY = Mathf.Min(minY, v.y); maxY = Mathf.Max(maxY, v.y);
            }
            rect = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return true;
        }

        /// <summary>Outer corners of every board and belt cell, in world space.</summary>
        List<Vector3> BoardCorners()
        {
            var pts = new List<Vector3>();
            float s = grid.hexSize * grid.spacing;
            float off = grid.Layout.CornerAngleOffset;

            void AddHex(HexCoord c)
            {
                Vector3 centre = grid.WorldOf(c);
                for (int i = 0; i < 6; i++)
                {
                    float a = Mathf.Deg2Rad * (60f * i + off);
                    pts.Add(centre + new Vector3(s * Mathf.Cos(a), 0f, s * Mathf.Sin(a)));
                }
            }

            foreach (var kv in grid.Cells) AddHex(kv.Key);
            if (grid.showBelt) foreach (var b in grid.Belt) AddHex(b);
            return pts;
        }
    }
}
