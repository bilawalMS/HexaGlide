using System;
using UnityEngine;
using HexKit;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace HexaGlide
{
    /// <summary>
    /// Turns a tap into a send.
    ///
    /// Picking is done in maths against the known slot positions, not with colliders -
    /// the same choice the board painter made, and for the same reason: the stacks are
    /// built from a prefab that carries no collider, and adding them per disc would mean
    /// maintaining physics state for something that is really just "which slot is nearest".
    /// </summary>
    public class TapInput : MonoBehaviour
    {
        [Header("Pieces")]
        public HexaGlideGame game;
        public PlayerDeck playerDeck;
        public WaitingTray waitingTray;
        public Camera worldCamera;

        [Header("Picking")]
        [Tooltip("How close a tap must land to a slot centre, as a multiple of hex width.")]
        [Range(0.3f, 1.5f)] public float tapRadius = 0.6f;

        [Tooltip("Log what each tap resolved to. Useful while tuning layout.")]
        public bool logTaps = false;

        void Awake()
        {
            if (game == null) game = GetComponentInParent<HexaGlideGame>();
            if (playerDeck == null && game != null) playerDeck = game.playerDeck;
            if (waitingTray == null && game != null) waitingTray = game.waitingTray;
            if (worldCamera == null) worldCamera = Camera.main;
        }

        void Update()
        {
            if (game == null || !game.IsPlaying) return;
            if (!TryGetTap(out Vector2 screenPoint)) return;
            if (!TryPickPlane(screenPoint, out Vector3 world)) return;

            // Tray first: a parked rider sits between the board and the hand, and a tap
            // that lands on one is unambiguous. The hand is the fallback.
            if (TryTapTray(world)) return;
            TryTapHand(world);
        }

        /// <summary>
        /// A press this frame, from touch or mouse. Only the first touch is considered -
        /// this game never needs two.
        ///
        /// The project runs the Input System package, where the old
        /// <c>UnityEngine.Input</c> class throws on every read rather than degrading. Both
        /// paths are kept so the component survives the project switching back.
        /// </summary>
        /// <summary>
        /// Optional tap source, for driving the game from something other than a device -
        /// a recorded replay, or a test.
        ///
        /// While this is set the device is ignored <b>completely</b>, so a captured run
        /// cannot be nudged by someone touching the real mouse mid-capture. Return the
        /// screen point of a press on the frame it happens, and null on every other frame.
        ///
        /// The hook lives here rather than this class reaching out to the recorder, so the
        /// game has no idea the ad rig exists and still builds without it.
        /// </summary>
        public static Func<Vector2?> TapSource;

        static bool TryGetTap(out Vector2 screenPoint)
        {
            screenPoint = default;

            if (TapSource != null)
            {
                Vector2? tap = TapSource();
                if (tap == null) return false;

                screenPoint = tap.Value;
                return true;
            }

#if ENABLE_INPUT_SYSTEM
            Touchscreen touch = Touchscreen.current;
            if (touch != null && touch.primaryTouch.press.wasPressedThisFrame)
            {
                screenPoint = touch.primaryTouch.position.ReadValue();
                return true;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                screenPoint = mouse.position.ReadValue();
                return true;
            }

            return false;
#else
            if (Input.touchCount > 0)
            {
                Touch touch = Input.GetTouch(0);
                if (touch.phase != TouchPhase.Began) return false;
                screenPoint = touch.position;
                return true;
            }

            if (Input.GetMouseButtonDown(0))
            {
                screenPoint = Input.mousePosition;
                return true;
            }

            return false;
#endif
        }

        /// <summary>Where a screen point meets the play plane.</summary>
        bool TryPickPlane(Vector2 screenPoint, out Vector3 world)
        {
            world = default;
            if (worldCamera == null) worldCamera = Camera.main;
            if (worldCamera == null) return false;

            var plane = new Plane(Vector3.up, Vector3.zero);
            Ray ray = worldCamera.ScreenPointToRay(screenPoint);

            if (!plane.Raycast(ray, out float distance)) return false;
            world = ray.GetPoint(distance);
            return true;
        }

        bool TryTapHand(Vector3 world)
        {
            if (playerDeck == null) return false;

            int column = NearestHandColumn(world, out float distance);
            if (column < 0) return false;

            if (logTaps) Debug.Log($"[TapInput] playerDeck column {column} at {distance:F2}.", this);
            return game.SendFromHand(column);
        }

        bool TryTapTray(Vector3 world)
        {
            if (waitingTray == null) return false;

            int best = -1;
            float bestDistance = float.MaxValue;
            float radius = waitingTray.SlotRadius(tapRadius);

            for (int slot = 0; slot < waitingTray.Capacity; slot++)
            {
                HexStack parked = waitingTray.SlotAt(slot);
                if (parked == null || parked.IsEmpty) continue;   // empty slots are not targets

                float d = Flat(world - waitingTray.transform.TransformPoint(waitingTray.PositionOf(slot)));
                if (d < bestDistance) { bestDistance = d; best = slot; }
            }

            if (best < 0 || bestDistance > radius) return false;

            if (logTaps) Debug.Log($"[TapInput] waitingTray slot {best} at {bestDistance:F2}.", this);
            return game.SendFromTray(best);
        }

        /// <summary>
        /// The nearest tappable hand column.
        ///
        /// Only the front stack of a column can be tapped, so only the front row is
        /// tested - the rows behind it are a preview of what is coming, not buttons.
        /// </summary>
        int NearestHandColumn(Vector3 world, out float distance)
        {
            distance = float.MaxValue;
            int best = -1;
            float radius = playerDeck.SlotRadius(tapRadius);

            for (int column = 0; column < playerDeck.Columns; column++)
            {
                HexStack front = playerDeck.Front(column);
                if (front == null || front.IsEmpty) continue;

                float d = Flat(world - playerDeck.transform.TransformPoint(playerDeck.PositionOf(column, 0)));
                if (d < distance) { distance = d; best = column; }
            }

            return distance <= radius ? best : -1;
        }

        /// <summary>Distance ignoring height, since everything is picked on one plane.</summary>
        static float Flat(Vector3 delta)
        {
            delta.y = 0f;
            return delta.magnitude;
        }
    }
}
