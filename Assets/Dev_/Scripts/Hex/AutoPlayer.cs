using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Plays the level by itself, one send at a time.
    ///
    /// A development tool, off unless asked. Two uses: watching the whole loop run without
    /// tapping, and - once levels get hand-tuned - answering "is this level actually
    /// winnable?" by letting it run and seeing whether it wins or jams.
    ///
    /// It plays badly on purpose. It sends the first thing available rather than choosing
    /// well, so a level it can win is comfortably winnable, and a level it jams is only
    /// evidence that skill is needed, not that the level is broken.
    /// </summary>
    public class AutoPlayer : MonoBehaviour
    {
        [Tooltip("Play by itself. Off by default - this is a tool, not part of the game.")]
        public bool enabledInPlay = false;

        [Tooltip("Seconds between sends.")]
        [Min(0.1f)] public float interval = 1.2f;

        [Tooltip("Re-send parked riders once the waiting tray is this full, mimicking the " +
                 "documented safe strategy levels are meant to resist.")]
        [Min(0)] public int preferTrayAt = 3;

        [Tooltip("Stop after this many sends, so a stuck level cannot spin forever. 0 = no cap.")]
        [Min(0)] public int maxSends = 200;

        public HexaGlideGame game;

        float _next;
        int _sends;
        int _column;

        void Awake()
        {
            if (game == null) game = GetComponent<HexaGlideGame>();

#if UNITY_EDITOR
            // The Editor pauses Play mode the moment its window loses focus, which stops
            // the loop dead half a send in and looks exactly like a hang. Only while
            // auto-playing, and never in a build.
            if (enabledInPlay) Application.runInBackground = true;
#endif
        }

        void Update()
        {
            if (!enabledInPlay || game == null || !game.IsPlaying) return;
            if (maxSends > 0 && _sends >= maxSends) return;
            if (Time.time < _next) return;

            _next = Time.time + interval;
            if (Send()) _sends++;
        }

        bool Send()
        {
            // Clearing the tray first is the documented safe line: it costs no hand card
            // and a parked rider that finds a match is a guaranteed pop.
            if (game.waitingTray != null && game.waitingTray.Count >= preferTrayAt && TrySendFromTray()) return true;
            if (TrySendFromHand()) return true;
            return TrySendFromTray();
        }

        bool TrySendFromHand()
        {
            if (game.playerDeck == null) return false;

            // Round-robin so it does not drain one column while the others sit full.
            for (int i = 0; i < game.playerDeck.Columns; i++)
            {
                int column = (_column + i) % game.playerDeck.Columns;
                if (game.SendFromHand(column))
                {
                    _column = (column + 1) % game.playerDeck.Columns;
                    return true;
                }
            }

            return false;
        }

        bool TrySendFromTray()
        {
            if (game.waitingTray == null) return false;

            for (int slot = 0; slot < game.waitingTray.Capacity; slot++)
                if (game.SendFromTray(slot)) return true;

            return false;
        }

        /// <summary>Sends made this run, for reading off after a validation pass.</summary>
        public int Sends => _sends;
    }
}
