using System;
using TMPro;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Keeps the score and announces every change.
    ///
    /// Deliberately the only thing that owns the number, the same arrangement
    /// <see cref="GameSound"/> has with audio. The game calls <see cref="AddMerge"/> and
    /// <see cref="AddStackCleared"/> and never does the arithmetic itself, so retuning what
    /// a merge is worth means editing this one component - and anything that wants to react
    /// listens to <see cref="Changed"/> rather than watching the number each frame.
    ///
    /// Every call is safe when nothing is set up: no label, or no component on the game at
    /// all, just means no score is kept. Scoring should never be able to break the game.
    /// </summary>
    public class GameScore : MonoBehaviour
    {
        [Header("Values")]
        [Tooltip("Points for each hex that merges away. Awarded per disc as it pops rather " +
                 "than once per merge, so the total climbs through the collapse the way the " +
                 "merge sound climbs in pitch.")]
        [Min(0)] public int pointsPerHex = 10;

        [Tooltip("Added again for each step further into the run: with 5 the first hex of a " +
                 "merge is worth the base, the second the base plus 5, and so on. 0 makes " +
                 "every hex in a run worth the same.")]
        [Min(0)] public int stepBonus = 0;

        [Tooltip("Bonus when a stack clears right down to an empty cell, on top of the " +
                 "hexes themselves. This is the payoff a full clear is worth over a pop.")]
        [Min(0)] public int stackClearedBonus = 50;

        [Header("Display")]
        [Tooltip("Optional label to write the total into. Leave empty to keep the score " +
                 "silent and read it from Score or Changed instead.")]
        public TMP_Text label;

        [Tooltip("Format for that label. {0} is the total.")]
        public string labelFormat = "{0}";

        /// <summary>The running total.</summary>
        public int Score { get; private set; }

        /// <summary>What the most recent award added.</summary>
        public int LastGain { get; private set; }

        /// <summary>
        /// Raised on every change, with the new total and what was just added. UI and
        /// indicators hang off this rather than polling, so they react on the frame the
        /// score actually moves.
        /// </summary>
        public event Action<int, int> Changed;

        void OnEnable() => Show();

        /// <summary>
        /// One hex of a completed run merging away. <paramref name="step"/> is its index
        /// within that run - the same index the merge sound pitches off - so a longer run
        /// is worth progressively more.
        /// </summary>
        public void AddMerge(int step) => Add(pointsPerHex + stepBonus * Mathf.Max(0, step));

        /// <summary>One merged hex, with no step bonus.</summary>
        public void AddMerge() => AddMerge(0);

        /// <summary>A stack cleared right down to an empty cell.</summary>
        public void AddStackCleared() => Add(stackClearedBonus);

        /// <summary>
        /// Back to zero. Named rather than using Unity's <c>Reset</c> message so the
        /// editor's Reset menu cannot silently wipe a score.
        /// </summary>
        public void ResetScore()
        {
            Score = 0;
            LastGain = 0;
            Show();
            Changed?.Invoke(Score, 0);
        }

        void Add(int points)
        {
            if (points == 0) return;

            LastGain = points;
            Score += points;
            Show();
            Changed?.Invoke(Score, points);
        }

        void Show()
        {
            if (label == null) return;
            label.text = string.IsNullOrEmpty(labelFormat)
                ? Score.ToString()
                : string.Format(labelFormat, Score);
        }
    }
}
