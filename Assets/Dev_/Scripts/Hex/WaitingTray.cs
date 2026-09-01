using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// The waiting tray: parking for riders that came back with hexes left over, or
    /// completed a lap without finding a match.
    ///
    /// This is the danger meter, and the whole lose condition. A rider that needs a slot
    /// and cannot get one is a jam, and the level is over. Nothing else can lose it -
    /// the deck loops forever, so supply never runs out.
    ///
    /// Slots are re-sendable: tapping a parked rider puts it back on the belt. That is
    /// deliberate and is also the loophole levels are designed against - filling to
    /// capacity minus one and only ever re-sending is a slow but safe way to play, which
    /// mixed counts and several colours are what stop.
    ///
    /// Sits between the grid and the hand.
    /// </summary>
    [ExecuteAlways]
    public class WaitingTray : MonoBehaviour
    {
        [Header("Capacity")]
        [Tooltip("How many riders can be parked at once. The reference plays 5. " +
                 "Raising it makes a level far more forgiving; lowering it is brutal.")]
        [Min(1)] public int capacity = 5;

        [Header("Art")]
        [Tooltip("The empty slot - the column a parked rider stands in. One is spawned " +
                 "per slot. Optional: without it the parked stacks simply float.")]
        public GameObject slotPrefab;

        [Tooltip("Supplies the disc prefab and colours. Found in the scene if left empty.")]
        public HexGrid grid;

        [Tooltip("Material for the slot columns. Left empty they take the board's cell " +
                 "material, so the tray matches the grid. Set it here rather than on the " +
                 "spawned columns - those are generated and are replaced every rebuild.")]
        public Material slotMaterial;

        [Tooltip("Optional 'x/5' readout.")]
        public TMP_Text counterLabel;

        [Header("Layout")]
        [Tooltip("Centre of the tray, relative to this transform.")]
        public Vector3 origin = Vector3.zero;

        [Tooltip("Gap between slots, as a multiple of hex width. 1 = touching.")]
        [Min(0.1f)] public float slotSpacing = 1.15f;

        [Tooltip("Extra lift for stacks above the measured slot surface.")]
        public float stackLift = 0f;

        [Tooltip("Draw the count on parked stacks.")]
        public bool showCounts = true;

        public const string TrayRootName = "Slots";

        /// <summary>
        /// Parked riders. Null entries are empty slots, so slot order is stable.
        ///
        /// Not serialized: who is parked is play state, and freezing it into the scene
        /// would start every session with whatever the last playthrough left behind.
        /// </summary>
        [NonSerialized] List<HexStack> _parked = new List<HexStack>();

        /// <summary>
        /// Slots parked in data but not yet drawn, because a rider is still animating into
        /// each one.
        ///
        /// State the rebuild consults, rather than something hidden afterwards: a rebuild
        /// can be triggered from several places mid-flight - a thrown hex landing, a stuck
        /// rider released - and each one would recreate the slot art and undo a simple
        /// SetActive(false), showing the stack twice.
        ///
        /// A set, not one slot. Riders retire concurrently, and a single field let the
        /// second one clear the first's suppression: that slot drew while its rider was
        /// still in the air, and the reveal that followed only ever un-suppressed one, so
        /// the other stayed hidden for good and the tray disagreed with its own count.
        /// </summary>
        [NonSerialized] readonly HashSet<int> _suppressed = new HashSet<int>();

        public HexGrid Grid
        {
            get
            {
                if (grid != null) return grid;
#if UNITY_2023_1_OR_NEWER
                return grid = FindFirstObjectByType<HexGrid>();
#else
                return grid = FindObjectOfType<HexGrid>();
#endif
            }
        }

        void OnEnable()
        {
            FitToCapacity();
            Rebuild();
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (!isActiveAndEnabled) return;
            UnityEditor.EditorApplication.delayCall += DeferredRebuild;
        }

        void DeferredRebuild()
        {
            UnityEditor.EditorApplication.delayCall -= DeferredRebuild;
            if (this == null || !isActiveAndEnabled) return;
            if (!gameObject.scene.IsValid()) return;
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;

            FitToCapacity();
            Rebuild();
        }
#endif

        // ------------------------------------------------------------------
        // State
        // ------------------------------------------------------------------

        /// <summary>
        /// Grow or shrink the slot list to match <see cref="capacity"/>.
        ///
        /// Shrinking keeps the riders it can and drops the rest, which is safe because
        /// parked riders are play state rather than authored level data.
        /// </summary>
        public void FitToCapacity()
        {
            _parked ??= new List<HexStack>();
            int want = Mathf.Max(1, capacity);

            while (_parked.Count < want) _parked.Add(null);
            while (_parked.Count > want) _parked.RemoveAt(_parked.Count - 1);
        }

        public int Capacity => Mathf.Max(1, capacity);

        /// <summary>How many slots are occupied.</summary>
        public int Count
        {
            get
            {
                if (_parked == null) return 0;
                int n = 0;
                foreach (HexStack s in _parked) if (s != null && !s.IsEmpty) n++;
                return n;
            }
        }

        /// <summary>Every slot taken. The next rider that needs to park loses the level.</summary>
        public bool IsFull => Count >= Capacity;

        public HexStack SlotAt(int index) =>
            _parked != null && index >= 0 && index < _parked.Count ? _parked[index] : null;

        /// <summary>The first free slot, or -1 when jammed.</summary>
        public int FirstFreeSlot()
        {
            if (_parked == null) return -1;
            for (int i = 0; i < _parked.Count; i++)
                if (_parked[i] == null || _parked[i].IsEmpty) return i;
            return -1;
        }

        /// <summary>
        /// Park a rider. Returns false when there was no room - which is the lose
        /// condition, so callers must check it rather than assume it worked.
        /// </summary>
        public bool Park(HexStack rider)
        {
            if (rider == null || rider.IsEmpty) return true;   // nothing to park

            FitToCapacity();
            int slot = FirstFreeSlot();
            if (slot < 0) return false;

            _parked[slot] = rider;
            Rebuild();
            return true;
        }

        /// <summary>
        /// Take a parked rider back out, to send it round again. Frees the slot.
        /// </summary>
        public HexStack Take(int slot)
        {
            HexStack taken = SlotAt(slot);
            if (taken == null || taken.IsEmpty) return null;

            _parked[slot] = null;
            Rebuild();
            return taken;
        }

        /// <summary>
        /// The stuck-rider rule: a parked rider whose colours are all gone from the board
        /// vanishes for free and releases its slot.
        ///
        /// This is what stops a level becoming unwinnable - without it, a tray of riders
        /// with nowhere to go would jam permanently. Returns how many were released.
        /// </summary>
        public int ReleaseStuck(HashSet<int> coloursOnBoard)
        {
            if (_parked == null) return 0;

            int released = 0;
            var mine = new HashSet<int>();

            for (int i = 0; i < _parked.Count; i++)
            {
                HexStack rider = _parked[i];
                if (rider == null || rider.IsEmpty) continue;

                mine.Clear();
                rider.CollectColours(mine);

                bool anyUseful = false;
                foreach (int c in mine)
                    if (coloursOnBoard != null && coloursOnBoard.Contains(c)) { anyUseful = true; break; }

                if (!anyUseful)
                {
                    _parked[i] = null;
                    released++;
                }
            }

            if (released > 0) Rebuild();
            return released;
        }

        [ContextMenu("Clear")]
        public void Clear()
        {
            FitToCapacity();
            for (int i = 0; i < _parked.Count; i++) _parked[i] = null;
            Rebuild();
        }

        // ------------------------------------------------------------------
        // Layout and rendering
        // ------------------------------------------------------------------

        /// <summary>Where a slot sits, relative to this transform.</summary>
        public Vector3 PositionOf(int slot)
        {
            float width = HexWidth();
            float x = (slot - (Capacity - 1) * 0.5f) * slotSpacing * width;
            return origin + new Vector3(x, 0f, 0f);
        }

        /// <summary>
        /// How close a tap must land to a slot centre to count, in world units.
        /// Expressed in hex widths so it scales with the board's art.
        /// </summary>
        public float SlotRadius(float inHexWidths) => HexWidth() * inHexWidths;

        /// <summary>
        /// Hold a slot's stack back from being drawn while a rider animates into it.
        /// Pair every call with <see cref="RevealSlot"/>, including on the failure paths.
        /// </summary>
        public void SuppressSlot(int slot)
        {
            if (slot < 0 || !_suppressed.Add(slot)) return;
            Rebuild();
        }

        /// <summary>
        /// Draw a suppressed slot again, once its rider has landed. Returns the slot's
        /// transform so the caller can animate the arrival.
        /// </summary>
        public Transform RevealSlot(int slot)
        {
            if (slot < 0 || !_suppressed.Remove(slot)) return null;
            Rebuild();
            return SlotTransform(slot);
        }

        /// <summary>Un-suppress everything. A safety net for an interrupted animation.</summary>
        public void RevealAll()
        {
            if (_suppressed.Count == 0) return;
            _suppressed.Clear();
            Rebuild();
        }

        /// <summary>The built transform for a slot, or null.</summary>
        public Transform SlotTransform(int slot)
        {
            Transform root = transform.Find(TrayRootName);
            if (root == null || slot < 0) return null;

            foreach (Transform child in root)
                if (child.name.StartsWith($"Slot {slot}", System.StringComparison.Ordinal))
                    return child;

            return null;
        }

        /// <summary>Flat-to-flat width of one hex, so spacing reads in hexes not metres.</summary>
        float HexWidth()
        {
            HexGrid g = Grid;
            if (g == null) return 1f;
            return Mathf.Max(0.0001f, g.hexSize * Mathf.Sqrt(3f));
        }

        [ContextMenu("Rebuild")]
        public void Rebuild()
        {
            Transform root = StackView.FreshRoot(transform, TrayRootName);

            UpdateCounter();

            HexGrid g = Grid;
            if (g == null || g.hexPrefab == null) return;

            // Stacks stand on the slot art, so that is what the floor is measured from.
            // With no slot prefab assigned they stand on nothing, at the tray's own height.
            if (!StackView.TryMeasure(slotPrefab, g.hexPrefab, stackLift, g.discGap,
                                      out StackView.Metrics metrics)) return;

            for (int i = 0; i < Capacity; i++)
            {
                var slot = new GameObject($"Slot {i}").transform;
                slot.SetParent(root, false);
                slot.localPosition = PositionOf(i);

                if (slotPrefab != null) SpawnSlotArt(slot);

                // The column art still draws; only the stack waits for its rider to arrive.
                if (_suppressed.Contains(i)) continue;

                HexStack rider = SlotAt(i);
                if (rider == null || rider.IsEmpty) continue;

                slot.gameObject.name = $"Slot {i} [{rider}]";
                StackView.Build(rider, slot, g.hexPrefab, g.colours, metrics, showCounts);
            }
        }

        void SpawnSlotArt(Transform slot)
        {
#if UNITY_EDITOR
            GameObject art = Application.isPlaying
                ? Instantiate(slotPrefab)
                : (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(slotPrefab);
#else
            GameObject art = Instantiate(slotPrefab);
#endif
            art.name = "Column";
            art.transform.SetParent(slot, false);
            art.transform.localPosition = Vector3.zero;
            art.transform.localRotation = Quaternion.identity;

            // The board forces its cells to the palette's cell material; without the same
            // pass here the columns keep whatever material the prefab imported with, and
            // the tray drifts away from the grid it is meant to read as part of.
            Material mat = SlotMaterial();
            if (mat != null)
                foreach (var rend in art.GetComponentsInChildren<MeshRenderer>(true))
                    rend.sharedMaterial = mat;
        }

        /// <summary>The column material: the inspector override, else the board's cell material.</summary>
        Material SlotMaterial()
        {
            if (slotMaterial != null) return slotMaterial;

            HexGrid g = Grid;
            return g != null && g.colours != null ? g.colours.cellMaterial : null;
        }

        void UpdateCounter()
        {
            if (counterLabel == null) return;
            counterLabel.text = $"{Count}/{Capacity}";
        }

        /// <summary>
        /// Which slot a world point falls in, or -1. Used by tapping, so the input layer
        /// does not need to know the layout.
        /// </summary>
        public int SlotAtWorld(Vector3 worldPoint)
        {
            Vector3 local = transform.InverseTransformPoint(worldPoint) - origin;
            float width = HexWidth();
            if (width <= 0.0001f) return -1;

            float step = slotSpacing * width;
            int slot = Mathf.RoundToInt(local.x / step + (Capacity - 1) * 0.5f);

            return slot >= 0 && slot < Capacity ? slot : -1;
        }
    }
}
