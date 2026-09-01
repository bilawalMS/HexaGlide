using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Every timing, curve and asset the game's animation uses, in one asset.
    ///
    /// Out of the scripts on purpose: feel is tuned far more often than logic, and tuning
    /// it should not mean editing a component on one GameObject in one scene. As an asset
    /// it can be swapped, duplicated for a "fast" variant, diffed, and reused by any scene
    /// that loads a level.
    ///
    /// Create via: Assets > Create > HexaGlide > Animation Config
    /// </summary>
    [CreateAssetMenu(menuName = "HexaGlide/Animation Config", fileName = "AnimationConfig")]
    public class AnimationConfig : ScriptableObject
    {
        [Header("Master")]
        [Tooltip("Speed for every animation at once. 1 is the authored pace, 2 twice as " +
                 "fast, 0.5 half. Reach for this first; the timings below shape the feel, " +
                 "this sets the pace.")]
        [Range(0.1f, 5f)] public float animationSpeed = 1f;

        [Header("Boarding")]
        [Tooltip("Seconds for a tapped stack to hop from the deck or tray onto the belt.")]
        [Min(0f)] public float boardingSeconds = 0.35f;

        [Tooltip("Height of that hop.")]
        [Min(0f)] public float boardingArc = 1.6f;

        [Tooltip("How a stack pours from one place to another - out of the hand, out of " +
                 "the tray, and back into it. The discs leave one at a time and string out " +
                 "along a shared arc rather than the stack moving as a block. Traced from " +
                 "HexaSort's rainbow clip; see StackPour.")]
        public PourProfile boardingPour = new PourProfile();

        [Header("Belt")]
        [Tooltip("Seconds for a rider to travel one full lap of the belt. The reference " +
                 "laps in ~4.5s. This is the authored pace; the dial below scales it.")]
        [Min(0.5f)] public float beltLapSeconds = 4.5f;

        [Tooltip("Extra speed multiplier for the belt orbit only, on top of the master. " +
                 "Above 1 the riders circle faster without their hops or merges changing.")]
        [Range(0.1f, 6f)] public float beltSpeed = 1f;

        [Header("Throwing")]
        [Tooltip("Seconds a thrown hex takes to cross one cell, before the speed multipliers.")]
        [Min(0.01f)] public float hexHopSeconds = 0.14f;

        [Tooltip("How long a thrown hex rests on each cell before hopping to the next. " +
                 "This is what makes it read as stepping cell to cell rather than sliding.")]
        [Min(0f)] public float hexCellDwellSeconds = 0.06f;

        [Tooltip("Extra speed multiplier for the flight only, on top of the master.")]
        [Range(0.1f, 6f)] public float hexSpeed = 1f;

        [Tooltip("Height of a thrown hex's hop over each cell.")]
        [Min(0f)] public float hexHopArc = 0.5f;

        [Tooltip("Extra height the hex cruises at while crossing the board. A hex rests on " +
                 "each cell exactly, and it is tumbling, so its corners cut down through the " +
                 "cell it is passing over. Raise this until they clear. The landing point is " +
                 "not lifted - the last hop still drops onto the stack.")]
        [Min(0f)] public float hexFlightLift = 0.2f;

        [Tooltip("Degrees a thrown hex tumbles per cell crossed. 180 flips it onto its " +
                 "other face each cell; 360 is a full roll.")]
        public float hexSpinDegrees = 180f;

        [Tooltip("Minimum gap between shots from one rider, so a fast rider does not empty " +
                 "itself into one stack in a single frame.")]
        [Min(0f)] public float betweenHexSeconds = 0.12f;

        [Header("Deck")]
        [Tooltip("Seconds for a column to promote after its front stack is sent. The stacks " +
                 "walk forward a row and the new card slides in at the back. 0 snaps.")]
        [Min(0f)] public float promoteSeconds = 0.22f;

        [Header("Waiting tray")]
        [Tooltip("Seconds for a spent rider to hop into the waiting tray.")]
        [Min(0f)] public float leavingSeconds = 0.35f;

        [Tooltip("Seconds for a parked stack to settle once it lands in its slot.")]
        [Min(0f)] public float trayLandSeconds = 0.18f;

        [Tooltip("Scale a parked stack pops in from. Below 1 it grows into place, above 1 " +
                 "it squashes down into it.")]
        [Range(0.2f, 1.6f)] public float trayLandScale = 0.65f;

        [Header("Merge")]
        [Tooltip("Speed of the whole merge - stagger, flash and collapse together - on top " +
                 "of the master. This is the dial for making a pop snappier or more drawn " +
                 "out without touching anything else.")]
        [Range(0.1f, 6f)] public float mergeSpeed = 1f;

        [Tooltip("Gap between one merging hex leaving and the next. This is what makes a " +
                 "pop read as a run collapsing rather than a stack blinking out.")]
        [Min(0f)] public float mergeStagger = 0.05f;

        [Tooltip("How long a hex holds the flash before it collapses.")]
        [Min(0f)] public float mergeFlashSeconds = 0.1f;

        [Tooltip("How long a merging hex takes to shrink away.")]
        [Min(0.01f)] public float mergeShrinkSeconds = 0.25f;

        [Tooltip("How far a hex swells while it flashes, before it collapses. 1 disables " +
                 "the swell and it simply shrinks.")]
        [Range(1f, 1.6f)] public float mergePunchScale = 1.18f;

        [Header("Assets")]
        [Tooltip("Flash material a hex turns just before it merges away. Leave empty to " +
                 "use the one on HexColorConfig.")]
        public Material mergeMaterial;

        [Tooltip("Hex used for thrown and merging hexes. Leave empty to use the board's " +
                 "own hex prefab, which is almost always what you want.")]
        public GameObject hexPrefab;

        /// <summary>
        /// A duration under the master speed. Every animation length goes through here, so
        /// one dial moves all of them and their relative rhythm is preserved.
        /// </summary>
        public float Scaled(float seconds) => seconds / Mathf.Max(0.01f, animationSpeed);

        /// <summary>
        /// A merge duration, under both the master speed and the merge-only one. Every
        /// stage of the merge goes through here so raising <see cref="mergeSpeed"/> keeps
        /// the stagger, flash and collapse in proportion instead of only shortening one.
        /// </summary>
        public float MergeScaled(float seconds) => Scaled(seconds) / Mathf.Max(0.01f, mergeSpeed);

        /// <summary>
        /// Seconds for one lap of the belt, under both the master speed and the belt-only
        /// one. Riders read this every frame rather than at launch, so moving either dial
        /// moves the stacks that are already orbiting.
        /// </summary>
        public float BeltLapScaled() => Scaled(beltLapSeconds) / Mathf.Max(0.01f, beltSpeed);
    }
}
