using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// The handful of motions this game needs, as coroutines.
    ///
    /// Written rather than pulled in: HexaSort's editor reached for DOTween and that is
    /// part of why it could not be lifted anywhere. Four easing curves and two paths do
    /// not justify a dependency, and keeping them here means the whole project still has
    /// none.
    ///
    /// Every routine is time-based rather than frame-based, so animation speed does not
    /// change with framerate.
    /// </summary>
    public static class HexTween
    {
        /// <summary>Slow at both ends. The default for anything the eye follows.</summary>
        public static float EaseInOut(float t) => t * t * (3f - 2f * t);

        /// <summary>Fast out of the gate, settling at the end. Good for a throw.</summary>
        public static float EaseOut(float t) => 1f - (1f - t) * (1f - t);

        /// <summary>Overshoots slightly and settles back. Gives a landing some weight.</summary>
        public static float EaseBack(float t)
        {
            const float overshoot = 1.70158f;
            float u = t - 1f;
            return u * u * ((overshoot + 1f) * u + overshoot) + 1f;
        }

        /// <summary>
        /// Barely moves, then goes all at once.
        ///
        /// This is the curve that makes a collapse feel like a collapse: a linear or
        /// quadratic shrink spends most of its time at a readable size and reads as
        /// something being scaled down, while an exponential one holds still and then
        /// snaps, which reads as something giving way.
        /// </summary>
        public static float EaseInExpo(float t) =>
            t <= 0f ? 0f : Mathf.Pow(2f, 10f * (t - 1f));

        /// <summary>Goes at once, then eases to a stop. The mirror of <see cref="EaseInExpo"/>.</summary>
        public static float EaseOutExpo(float t) =>
            t >= 1f ? 1f : 1f - Mathf.Pow(2f, -10f * t);

        /// <summary>Slow, fast, slow - the exponential version of <see cref="EaseInOut"/>.</summary>
        public static float EaseInOutExpo(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return t < 0.5f
                ? Mathf.Pow(2f, 20f * t - 10f) * 0.5f
                : (2f - Mathf.Pow(2f, -20f * t + 10f)) * 0.5f;
        }

        /// <summary>
        /// Move along a straight line with an arc over it, as if thrown.
        ///
        /// <paramref name="height"/> is the peak of the arc above the straight path.
        /// </summary>
        public static IEnumerator Arc(Transform target, Vector3 from, Vector3 to,
                                      float height, float duration)
        {
            if (target == null) yield break;
            if (duration <= 0f) { target.position = to; yield break; }

            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                if (target == null) yield break;

                float t = Mathf.Clamp01(elapsed / duration);
                target.position = ArcPoint(from, to, height, t);
                yield return null;
            }

            if (target != null) target.position = to;
        }

        /// <summary>A point on the arc. Exposed so a caller can preview the path.</summary>
        /// <summary>
        /// A point along a series of hops from <paramref name="from"/> to
        /// <paramref name="to"/> - a bunny bouncing across, rather than one long lob.
        ///
        /// Each hop covers an equal share of the distance and gets its own parabola, with
        /// <paramref name="decay"/> shrinking the height as it goes so the motion settles
        /// instead of bouncing forever. <paramref name="hops"/> of 1 is exactly
        /// <see cref="ArcPoint"/>.
        ///
        /// Horizontal progress is eased WITHIN each hop rather than across the whole
        /// journey, which is what sells it: a hop should push off hard and land soft, and
        /// easing the journey as a whole would instead make the middle hops rush past.
        /// </summary>
        public static Vector3 HopPoint(Vector3 from, Vector3 to, float height,
                                       int hops, float decay, float t)
        {
            hops = Mathf.Max(1, hops);
            t = Mathf.Clamp01(t);

            if (hops == 1) return ArcPoint(from, to, height, t);

            float scaled = t * hops;
            int hop = Mathf.Min(Mathf.FloorToInt(scaled), hops - 1);
            float local = scaled - hop;

            Vector3 flat = Vector3.Lerp(from, to, (hop + EaseInOut(local)) / hops);

            float hopHeight = height * Mathf.Pow(Mathf.Clamp01(decay), hop);
            float lift = 4f * hopHeight * local * (1f - local);

            return flat + new Vector3(0f, lift, 0f);
        }

        public static Vector3 ArcPoint(Vector3 from, Vector3 to, float height, float t)
        {
            Vector3 flat = Vector3.Lerp(from, to, EaseInOut(t));

            // A parabola peaking at the midpoint, so the lift is symmetrical however far
            // apart the ends are.
            float lift = 4f * height * t * (1f - t);
            return flat + new Vector3(0f, lift, 0f);
        }

        /// <summary>
        /// Follow a series of waypoints at constant speed, with a small hop between each.
        ///
        /// This is how a thrown hex crosses the board: it visibly steps over each cell
        /// between the belt and the stack rather than sliding, which is what makes the
        /// reach rule legible - you can see which cells it passed and which it did not.
        /// </summary>
        public static IEnumerator HopAlong(Transform target, IList<Vector3> waypoints,
                                           float hopHeight, float secondsPerHop)
        {
            if (target == null || waypoints == null || waypoints.Count == 0) yield break;

            Vector3 from = target.position;

            for (int i = 0; i < waypoints.Count; i++)
            {
                Vector3 to = waypoints[i];

                // The last hop lands, so give it the softer arc; the rest skim.
                float height = i == waypoints.Count - 1 ? hopHeight : hopHeight * 0.6f;
                yield return Arc(target, from, to, height, secondsPerHop);

                from = to;
            }
        }

        /// <summary>
        /// Hop from cell to cell while tumbling end over end.
        ///
        /// The flip is about the axis across the direction of travel, so the hex turns the
        /// way a thrown disc actually would rather than spinning on the spot. It also
        /// makes each cell crossed countable - a hex that flips four times went four
        /// cells, which is the reach rule made visible.
        ///
        /// Rotation accumulates from the transform's current orientation, so a hex that
        /// changes direction mid-path does not snap back.
        /// </summary>
        /// <summary>
        /// <paramref name="onHopStart"/> fires as each hop begins, with its index. It
        /// exists so a caller can sound every cell the hex crosses without duplicating
        /// this loop's timing, which is the only thing that knows when a hop actually
        /// starts.
        /// </summary>
        public static IEnumerator TumbleAlong(Transform target, IList<Vector3> waypoints,
                                              float hopHeight, float secondsPerHop,
                                              float degreesPerCell, float dwellSeconds = 0f,
                                              System.Action<int> onHopStart = null)
        {
            if (target == null || waypoints == null || waypoints.Count == 0) yield break;

            Vector3 from = target.position;

            for (int i = 0; i < waypoints.Count; i++)
            {
                onHopStart?.Invoke(i);

                bool isLast = i == waypoints.Count - 1;
                Vector3 to = waypoints[i];
                float height = isLast ? hopHeight : hopHeight * 0.6f;

                Vector3 travel = to - from;
                travel.y = 0f;

                // Perpendicular to travel, in the ground plane: the axis a disc thrown
                // that way would tumble around.
                Vector3 axis = travel.sqrMagnitude > 0.000001f
                    ? Vector3.Cross(Vector3.up, travel.normalized)
                    : target.right;

                Quaternion startRotation = target.rotation;
                Quaternion endRotation = Quaternion.AngleAxis(degreesPerCell, axis) * startRotation;

                if (secondsPerHop <= 0f)
                {
                    target.position = to;
                    target.rotation = endRotation;
                }
                else
                {
                    for (float elapsed = 0f; elapsed < secondsPerHop; elapsed += Time.deltaTime)
                    {
                        if (target == null) yield break;

                        float t = Mathf.Clamp01(elapsed / secondsPerHop);
                        target.position = ArcPoint(from, to, height, t);

                        // Linear spin against an eased position, so the tumble reads as a
                        // steady rotation rather than speeding up and slowing with the hop.
                        target.rotation = Quaternion.SlerpUnclamped(startRotation, endRotation, t);
                        yield return null;
                    }

                    if (target == null) yield break;
                    target.position = to;
                    target.rotation = endRotation;
                }

                // Settle on the cell before moving on, so the hex reads as occupying each
                // cell in turn rather than sliding over the board. Not after the last hop,
                // which lands on the stack and is merged immediately.
                if (!isLast && dwellSeconds > 0f)
                    yield return new WaitForSeconds(dwellSeconds);

                from = to;
            }
        }

        /// <summary>Scale between two values, for a spawn or a vanish.</summary>
        public static IEnumerator ScaleTo(Transform target, Vector3 from, Vector3 to,
                                          float duration, bool back = false)
            => ScaleTo(target, from, to, duration, back ? (Func<float, float>)EaseBack : EaseOut);

        /// <summary>Scale between two values on a chosen curve.</summary>
        public static IEnumerator ScaleTo(Transform target, Vector3 from, Vector3 to,
                                          float duration, Func<float, float> ease)
        {
            if (target == null) yield break;
            if (duration <= 0f) { target.localScale = to; yield break; }

            ease ??= EaseOut;

            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                if (target == null) yield break;

                float t = Mathf.Clamp01(elapsed / duration);
                target.localScale = Vector3.LerpUnclamped(from, to, ease(t));
                yield return null;
            }

            if (target != null) target.localScale = to;
        }

        /// <summary>A quick squash and recover, for a stack taking a hit.</summary>
        public static IEnumerator Nudge(Transform target, float amount, float duration)
        {
            if (target == null || duration <= 0f) yield break;

            Vector3 rest = target.localScale;
            var squashed = new Vector3(rest.x * (1f + amount), rest.y * (1f - amount), rest.z * (1f + amount));

            yield return ScaleTo(target, rest, squashed, duration * 0.4f);
            yield return ScaleTo(target, squashed, rest, duration * 0.6f, back: true);

            if (target != null) target.localScale = rest;
        }

        /// <summary>Wait, but skippable by a caller that sets the duration to zero.</summary>
        public static IEnumerator Pause(float seconds)
        {
            if (seconds <= 0f) yield break;
            yield return new WaitForSeconds(seconds);
        }
    }
}
