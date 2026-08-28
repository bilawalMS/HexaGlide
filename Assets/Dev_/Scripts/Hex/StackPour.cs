using System;
using System.Collections;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Shape of a stack pouring from one place to another.
    ///
    /// Traced frame by frame from HexaSort's rainbow-tile clip (`Assets/Rainbow out.mp4`).
    /// The important discovery there: the stack is never moved as an object. It dissolves
    /// into a stream of individual discs that leave one at a time, travel a shared arc,
    /// and pile back up on arrival. The ribbon of discs strung along the curve IS the
    /// effect - no squash, no bounce, no clever path.
    /// </summary>
    [Serializable]
    public class PourProfile
    {
        [Tooltip("How long the whole pour takes, from the first disc leaving to the last " +
                 "one landing. This wants to be far longer than a simple hop - the ribbon " +
                 "needs time to be seen.")]
        [Min(0.05f)] public float seconds = 0.75f;

        [Tooltip("Height of the arc the discs travel.")]
        [Min(0f)] public float arc = 2.5f;

        [Tooltip("How much of the pour is spent releasing discs, as a fraction. This is " +
                 "the length of the ribbon: low and the stack moves almost as a block, " +
                 "high and it strings out into a long stream. The single most important " +
                 "number here.")]
        [Range(0f, 0.95f)] public float spread = 0.75f;

        [Tooltip("How far each disc rotates to follow the curve. Mid-flight the discs turn " +
                 "onto their edges, which is what gives the fanned, flip-book look; they " +
                 "are flat again by the time they land. 0 keeps them level throughout.")]
        [Range(0f, 1f)] public float tilt = 0.8f;

        /// <summary>Nothing to spread or tilt - the caller may as well use a plain arc.</summary>
        public bool IsFlat => spread <= 0.0001f && tilt <= 0.0001f;
    }

    /// <summary>
    /// A stack pouring from one place to another, one disc at a time.
    ///
    /// Every disc runs the same arc between its own slot in the source stack and its own
    /// slot in the destination, just started later than the disc below it. That single
    /// delay is what produces the ribbon: at any instant the discs occupy a whole span of
    /// the curve rather than a single point on it.
    ///
    /// Discs are released from the BOTTOM of the stack, not the top. The reference clip
    /// peels from the top, which inverts the stack - harmless for a uniform rainbow, but
    /// it would reorder a HexaGlide stack's colour runs and change what the cargo is.
    /// Bottom-first looks all but identical and cannot corrupt the data.
    /// </summary>
    public static class StackPour
    {
        public static IEnumerator Play(Transform target, Vector3 from, Vector3 to,
                                       PourProfile p)
        {
            if (target == null) yield break;
            p ??= new PourProfile();

            int count = target.childCount;
            float duration = Mathf.Max(0.05f, p.seconds);

            if (count == 0 || p.IsFlat)
            {
                yield return HexTween.Arc(target, from, to, p.arc, duration);
                target.position = to;
                yield break;
            }

            var discs = new Transform[count];
            var restLocalPos = new Vector3[count];
            var restLocalRot = new Quaternion[count];
            var startWorld = new Vector3[count];

            for (int i = 0; i < count; i++)
            {
                discs[i] = target.GetChild(i);
                restLocalPos[i] = discs[i].localPosition;
                restLocalRot[i] = discs[i].localRotation;
                startWorld[i] = discs[i].position;
            }

            // The parent arrives immediately; the discs are driven in world space over the
            // top of it and handed back to it as each one lands.
            target.position = to;
            Vector3 shift = to - from;

            float release = duration * p.spread;      // time spent letting discs go
            float travel = duration - release;        // one disc's own flight
            if (travel <= 0.0001f) travel = duration;

            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                for (int i = 0; i < count; i++)
                {
                    if (discs[i] == null) continue;

                    // Child 0 is the bottom disc, and it leaves first.
                    float rank = count <= 1 ? 0f : i / (float)(count - 1);
                    float t = Mathf.Clamp01((elapsed - rank * release) / travel);

                    Vector3 a = startWorld[i];
                    Vector3 b = startWorld[i] + shift;

                    discs[i].position = HexTween.ArcPoint(a, b, p.arc, t);

                    if (p.tilt > 0.0001f)
                        discs[i].rotation = TangentRotation(a, b, p.arc, t, p.tilt);
                }
                yield return null;
            }

            // Land exactly, level, and back onto the parent's own layout - so the rider
            // rides as an ordinary column afterwards and nothing drifts over a lap.
            for (int i = 0; i < count; i++)
            {
                if (discs[i] == null) continue;
                discs[i].localPosition = restLocalPos[i];
                discs[i].localRotation = restLocalRot[i];
            }
        }

        /// <summary>
        /// A disc turned to face along the curve, most at the middle and not at all at
        /// either end.
        ///
        /// The weight is a sine so the disc leaves flat, turns up onto its edge through
        /// the middle of the arc, and is level again by the time it lands - which is what
        /// the reference does, and why the landed stack looks tidy rather than skewed.
        /// </summary>
        static Quaternion TangentRotation(Vector3 a, Vector3 b, float height, float t, float tilt)
        {
            const float step = 0.02f;
            Vector3 ahead = HexTween.ArcPoint(a, b, height, Mathf.Min(1f, t + step));
            Vector3 behind = HexTween.ArcPoint(a, b, height, Mathf.Max(0f, t - step));

            Vector3 tangent = ahead - behind;
            if (tangent.sqrMagnitude < 0.000001f) return Quaternion.identity;

            float weight = Mathf.Sin(t * Mathf.PI) * Mathf.Clamp01(tilt);
            Quaternion full = Quaternion.FromToRotation(Vector3.up, tangent.normalized);

            return Quaternion.Slerp(Quaternion.identity, full, weight);
        }
    }
}
