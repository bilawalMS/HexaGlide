using System;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Every sound the game plays, in one asset.
    ///
    /// Out of the scripts for the same reason <see cref="AnimationConfig"/> is: audio is
    /// tuned far more often than logic, and tuning it should not mean editing a component
    /// on one GameObject in one scene. As an asset it can be swapped, duplicated for a
    /// quieter variant, and reused by any scene.
    ///
    /// Create via: Assets > Create > HexaGlide > Sound Config
    /// </summary>
    [CreateAssetMenu(menuName = "HexaGlide/Sound Config", fileName = "SoundConfig")]
    public class SoundConfig : ScriptableObject
    {
        /// <summary>
        /// One sound event: the clips it may use, and how loud.
        ///
        /// A LIST of clips, not one, because the shot and merge fire constantly and a
        /// single sample becomes obvious very quickly. One clip in the list behaves
        /// exactly like a single-clip field, so nothing is lost by starting there.
        /// </summary>
        [Serializable]
        public class Cue
        {
            [Tooltip("Clips this event may play. More than one and a random clip is chosen " +
                     "each time, which stops a repeated sound becoming grating. Leave the " +
                     "list EMPTY to silence this event entirely.")]
            public AudioClip[] clips = Array.Empty<AudioClip>();

            [Tooltip("Loudness for this event, before the master volume.")]
            [Range(0f, 1f)] public float volume = 1f;

            [Tooltip("Playback speed. 1 is the recorded pitch.")]
            [Range(0.1f, 3f)] public float pitch = 1f;

            [Tooltip("Random pitch wobble either side of Pitch, in semitone-ish units. A " +
                     "little stops rapid repeats sounding mechanical; 0 plays it straight.")]
            [Range(0f, 0.5f)] public float pitchJitter = 0f;

            [Tooltip("Added to Pitch for each step through a burst, so a run of pops climbs " +
                     "instead of repeating flat. This is what makes a merge read as one " +
                     "event building rather than the same sound fired nine times.")]
            [Range(0f, 0.3f)] public float pitchStep = 0.06f;

            [Tooltip("Pitch stops climbing after this many steps, so a very long run does " +
                     "not end up squeaking.")]
            [Range(1, 20)] public int pitchStepCap = 8;

            /// <summary>Nothing to play - an event with no clips is deliberately silent.</summary>
            public bool IsEmpty => clips == null || clips.Length == 0;

            /// <summary>A clip at random, or null when the event is silent.</summary>
            public AudioClip PickClip()
            {
                if (IsEmpty) return null;
                if (clips.Length == 1) return clips[0];
                return clips[UnityEngine.Random.Range(0, clips.Length)];
            }

            /// <summary>Pitch for one playback, with the jitter applied.</summary>
            public float PickPitch() => PickPitch(0);

            /// <summary>
            /// Pitch for the <paramref name="step"/>-th playback in a burst: the base
            /// pitch, climbed by the step and then wobbled.
            /// </summary>
            public float PickPitch(int step)
            {
                float climbed = pitch + Mathf.Min(Mathf.Max(0, step), pitchStepCap) * pitchStep;
                if (pitchJitter <= 0f) return Mathf.Max(0.01f, climbed);
                return Mathf.Max(0.01f, climbed + UnityEngine.Random.Range(-pitchJitter, pitchJitter));
            }
        }

        [Header("Master")]
        [Tooltip("Volume for everything at once. Reach for this first; the per-event " +
                 "volumes below balance the mix against each other, this sets the level.")]
        [Range(0f, 1f)] public float masterVolume = 1f;

        [Tooltip("Silence everything without clearing the clips.")]
        public bool muted;

        [Header("Events")]
        [Tooltip("A tap that is accepted - the player successfully sent a stack.")]
        public Cue click = new Cue();

        [Tooltip("The tapped stack pouring from the hand or the tray onto the belt.")]
        public Cue stackToBelt = new Cue();

        [Tooltip("A spent rider parking back into the waiting tray. Worth its own sound " +
                 "rather than reusing the belt one: the tray is the danger meter, so a " +
                 "stack going INTO it should not sound like a stack setting off.")]
        public Cue stackToTray = new Cue();

        [Tooltip("One hex fired from a rider toward a stack. This is the most frequent " +
                 "sound in the game - a throw fires one hex at a time - so it is the one " +
                 "most worth giving several clips and a little pitch jitter.")]
        public Cue hexShot = new Cue();

        [Tooltip("One hex of a completed run leaving. Fires per disc, on that disc's own " +
                 "collapse, so a merge is heard as a run of pops lasting exactly as long " +
                 "as the stack takes to clear.")]
        public Cue merge = new Cue();

        [Tooltip("The whole stack gone - the cell is now empty. Fires once, after the last " +
                 "pop, as the payoff to the run rather than on top of it. Clearing a cell " +
                 "is the thing the player was aiming for, so it is worth its own sound.")]
        public Cue stackCleared = new Cue();
    }
}
