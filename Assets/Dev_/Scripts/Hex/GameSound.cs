using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Plays the game's sound effects from a <see cref="SoundConfig"/>.
    ///
    /// Deliberately the only thing that touches an AudioSource. The game calls
    /// <see cref="PlayHexShot"/> and friends and never reasons about clips, volume or
    /// pitch - so retuning the audio means editing the asset, and swapping how sound is
    /// produced means editing this one file.
    ///
    /// Every call is safe when nothing is set up: no config, no clips, or no component at
    /// all just means silence. Audio should never be able to break the game.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class GameSound : MonoBehaviour
    {
        [Tooltip("The clips and levels. Without one, the game is silent.")]
        public SoundConfig config;

        AudioSource _source;

        /// <summary>
        /// The shared source. 2D and non-looping: these are UI-ish cues that should sound
        /// the same wherever the board happens to be, not positioned world audio.
        /// </summary>
        AudioSource Source
        {
            get
            {
                if (_source == null)
                {
                    _source = GetComponent<AudioSource>();
                    if (_source != null)
                    {
                        _source.playOnAwake = false;
                        _source.loop = false;
                        _source.spatialBlend = 0f;
                    }
                }
                return _source;
            }
        }

        // ------------------------------------------------------------------
        // The game's vocabulary
        // ------------------------------------------------------------------

        /// <summary>A tap that was accepted.</summary>
        public void PlayClick() => Play(config != null ? config.click : null);

        /// <summary>A stack pouring from the hand or the tray onto the belt.</summary>
        public void PlayStackToBelt() => Play(config != null ? config.stackToBelt : null);

        /// <summary>A spent rider parking back into the waiting tray.</summary>
        public void PlayStackToTray() => Play(config != null ? config.stackToTray : null);

        /// <summary>
        /// A hex crossing one cell of the board. Fired per cell, so the sound lasts
        /// exactly as long as the hex is travelling rather than stopping the moment it
        /// leaves the rider.
        /// </summary>
        public void PlayHexShot(int step) => Play(config != null ? config.hexShot : null, step);

        /// <summary>One hex fired from a rider, with no climb.</summary>
        public void PlayHexShot() => PlayHexShot(0);

        /// <summary>
        /// One hex of a completed run leaving. Fired per disc, so the merge is heard as a
        /// run of pops that lasts exactly as long as the stack takes to clear.
        ///
        /// <paramref name="step"/> is which pop this is, and climbs the pitch - a flat
        /// repeat of the same sample nine times reads as a stuck audio bug rather than a
        /// combo.
        /// </summary>
        public void PlayMerge(int step) => Play(config != null ? config.merge : null, step);

        /// <summary>A merge pop with no climb.</summary>
        public void PlayMerge() => PlayMerge(0);

        /// <summary>The whole stack cleared and the cell is empty.</summary>
        public void PlayStackCleared() => Play(config != null ? config.stackCleared : null);

        // ------------------------------------------------------------------

        /// <summary>
        /// Play one cue.
        ///
        /// PlayOneShot rather than Play, because these overlap constantly - a throw fires
        /// hex after hex while a merge is still ringing - and one source can carry any
        /// number of one-shots at once.
        /// </summary>
        public void Play(SoundConfig.Cue cue) => Play(cue, 0);

        /// <summary>Play one cue as the <paramref name="step"/>-th of a burst.</summary>
        public void Play(SoundConfig.Cue cue, int step)
        {
            if (cue == null || config == null || config.muted) return;
            if (cue.IsEmpty) return;

            AudioClip clip = cue.PickClip();
            if (clip == null) return;

            AudioSource source = Source;
            if (source == null) return;

            // Pitch is a property of the source, not of PlayOneShot, so it is set per
            // call. Overlapping one-shots therefore share the newest pitch - acceptable
            // for short cues, and the alternative is a pool of sources for no real gain.
            source.pitch = cue.PickPitch(step);
            source.PlayOneShot(clip, Mathf.Clamp01(cue.volume * config.masterVolume));
        }
    }
}
