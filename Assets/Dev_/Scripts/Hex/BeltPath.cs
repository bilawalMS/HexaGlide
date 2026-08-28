using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// A closed loop through the belt cells, with distance-based sampling.
    ///
    /// This is the single source of truth for "where along the belt" anything is —
    /// the moving chevrons now, and the riders later. Both need the same answer to
    /// "give me the position and heading at distance d", so it lives in one place.
    ///
    /// The raw belt is a ring of hex centres, which as a polyline turns 60 degrees in a
    /// single step at each corner of the board. Anything following it would snap round.
    /// So the loop is smoothed with a closed Catmull-Rom spline and resampled evenly,
    /// giving a continuously turning path and constant speed along it.
    /// </summary>
    public class BeltPath
    {
        readonly List<Vector3> _points = new List<Vector3>();     // resampled, dense
        readonly List<float> _cumulative = new List<float>();
        readonly List<float> _nodeDistance = new List<float>();   // per original belt cell

        public float Length { get; private set; }
        public int Count => _points.Count;
        public int NodeCount => _nodeDistance.Count;
        public bool IsValid => _points.Count >= 3 && Length > 0.0001f;

        /// <summary>
        /// Build from a grid's belt ring, in world space.
        /// <paramref name="smoothing"/> is samples per belt cell: 1 is the raw polyline
        /// with hard corners, 8 or so reads as a smooth track.
        /// </summary>
        public static BeltPath FromGrid(HexGrid grid, float heightOffset = 0f, int smoothing = 8)
        {
            var path = new BeltPath();
            if (grid == null || grid.Belt == null || grid.Belt.Count < 3) return path;

            var nodes = new List<Vector3>(grid.Belt.Count);
            foreach (HexCoord c in grid.Belt)
                nodes.Add(grid.BeltWorldOf(c) + new Vector3(0f, heightOffset, 0f));

            path.Build(nodes, Mathf.Max(1, smoothing));
            return path;
        }

        void Build(List<Vector3> nodes, int smoothing)
        {
            _points.Clear();
            _nodeDistance.Clear();
            int n = nodes.Count;

            if (smoothing <= 1)
            {
                _points.AddRange(nodes);
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    Vector3 p0 = nodes[(i - 1 + n) % n];
                    Vector3 p1 = nodes[i];
                    Vector3 p2 = nodes[(i + 1) % n];
                    Vector3 p3 = nodes[(i + 2) % n];

                    for (int s = 0; s < smoothing; s++)
                        _points.Add(CatmullRom(p0, p1, p2, p3, s / (float)smoothing));
                }
            }

            Recalculate();

            // Remember where each original belt cell sits along the loop, so riders can
            // later be told to stop "at belt cell 12" rather than at a raw distance.
            int step = smoothing <= 1 ? 1 : smoothing;
            for (int i = 0; i < n; i++)
            {
                int idx = Mathf.Min(i * step, _cumulative.Count - 1);
                _nodeDistance.Add(_cumulative[idx]);
            }
        }

        /// <summary>Standard Catmull-Rom: the curve passes through p1 and p2.</summary>
        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * ((2f * p1)
                         + (-p0 + p2) * t
                         + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
                         + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        void Recalculate()
        {
            _cumulative.Clear();
            Length = 0f;
            if (_points.Count < 2) return;

            // Closed loop: the last segment wraps back to the first point.
            for (int i = 0; i < _points.Count; i++)
            {
                _cumulative.Add(Length);
                Length += Vector3.Distance(_points[i], _points[(i + 1) % _points.Count]);
            }
        }

        /// <summary>
        /// Position and heading at a distance along the loop. Distance wraps, so any
        /// value is valid and the caller never has to think about the seam.
        /// </summary>
        public void Sample(float distance, out Vector3 position, out Vector3 tangent)
        {
            position = Vector3.zero;
            tangent = Vector3.forward;
            if (!IsValid) return;

            float d = Mathf.Repeat(distance, Length);

            int seg = FindSegment(d);
            Vector3 p0 = _points[seg];
            Vector3 p1 = _points[(seg + 1) % _points.Count];

            float segStart = _cumulative[seg];
            float segEnd = (seg + 1 < _points.Count) ? _cumulative[seg + 1] : Length;
            float t = Mathf.Clamp01((d - segStart) / Mathf.Max(0.0001f, segEnd - segStart));

            position = Vector3.Lerp(p0, p1, t);

            Vector3 dir = p1 - p0;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.000001f) tangent = dir.normalized;
        }

        /// <summary>
        /// Heading averaged over a short span, which stops the direction jittering when
        /// the sample lands near a segment boundary.
        /// </summary>
        public Vector3 SmoothTangent(float distance, float span)
        {
            Sample(distance - span * 0.5f, out Vector3 back, out _);
            Sample(distance + span * 0.5f, out Vector3 fwd, out _);
            Vector3 dir = fwd - back;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.000001f)
            {
                Sample(distance, out _, out Vector3 t);
                return t;
            }
            return dir.normalized;
        }

        int FindSegment(float d)
        {
            // Binary search over the cumulative table.
            int lo = 0, hi = _cumulative.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (_cumulative[mid] <= d) lo = mid; else hi = mid - 1;
            }
            return lo;
        }

        /// <summary>Distance along the loop of original belt cell <paramref name="index"/>.</summary>
        public float DistanceOfNode(int index)
        {
            if (_nodeDistance.Count == 0) return 0f;
            return _nodeDistance[((index % _nodeDistance.Count) + _nodeDistance.Count) % _nodeDistance.Count];
        }

        public Vector3 PointAt(int index) => _points[Mathf.Clamp(index, 0, _points.Count - 1)];
    }
}
