using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Builds the visual for a <see cref="HexStack"/>: a tower of discs, one per hex,
    /// coloured by the run it belongs to, with the top run's count on the top disc.
    ///
    /// Shared by the board and the hand on purpose. A stack has to look identical
    /// wherever it is, because the player is meant to read "that one goes on that one" -
    /// two renderers would drift and break exactly that.
    /// </summary>
    public static class StackView
    {
        /// <summary>
        /// Vertical placement, measured once per rebuild rather than per disc.
        /// </summary>
        public struct Metrics
        {
            /// <summary>Y of the surface the stack stands on.</summary>
            public float floor;

            /// <summary>How far the disc prefab's pivot sits above its own underside.</summary>
            public float discOrigin;

            /// <summary>Height of one disc.</summary>
            public float thickness;

            /// <summary>Extra air between discs, from HexGrid.discGap.</summary>
            public float gap;

            /// <summary>Rise per disc: the mesh's own height plus whatever air is asked for.</summary>
            public float Step => thickness + gap;

            public float YFor(int index) => floor + discOrigin + index * Step;
        }

        /// <summary>
        /// Work out where discs go.
        ///
        /// <paramref name="groundPrefab"/> is what the stack stands on - a board cell, or
        /// null for the hand, which stands on nothing. Its measured top becomes the floor,
        /// so the first disc's underside rests on the surface rather than sinking into it:
        /// the disc pivot is centred in its mesh, so placing the pivot at the surface
        /// buries half the disc.
        /// </summary>
        public static bool TryMeasure(GameObject groundPrefab, GameObject discPrefab,
                                      float lift, float discGap, out Metrics metrics)
        {
            metrics = default;
            if (!HexGrid.TryMeasure(discPrefab, out Bounds disc)) return false;

            metrics.thickness = disc.size.y > 0.0001f ? disc.size.y : 0.25f;
            metrics.gap = Mathf.Max(0f, discGap);
            metrics.discOrigin = -disc.min.y;
            metrics.floor = lift;

            if (groundPrefab != null && HexGrid.TryMeasure(groundPrefab, out Bounds ground))
                metrics.floor = ground.max.y + lift;

            return true;
        }

        /// <summary>
        /// Spawn the discs for one stack under <paramref name="parent"/>, at the parent's
        /// origin. Returns how many discs were built.
        /// </summary>
        public static int Build(HexStack stack, Transform parent, GameObject discPrefab,
                                HexColorConfig colours, Metrics metrics,
                                bool showCount = true, int maxDiscs = 24)
        {
            if (stack == null || parent == null || discPrefab == null) return 0;

            int last = Mathf.Min(stack.Height, Mathf.Max(1, maxDiscs)) - 1;
            if (last < 0) return 0;

            int i = 0;
            foreach (int colourId in stack.Discs())
            {
                if (i > last) break;

                Material mat = colours != null ? colours.MaterialFor(colourId) : null;
                GameObject disc = SpawnDisc(discPrefab, parent, metrics.YFor(i), mat);

                // Only the top disc carries a number, and it is the top run's count -
                // that run is what a rider meets and what fills toward a pop.
                string label = null;
                if (showCount && i == last && stack.TryTop(out StackSegment top))
                    label = top.count.ToString();

                SetLabel(disc, label);
                i++;
            }

            return i;
        }

        static GameObject SpawnDisc(GameObject prefab, Transform parent, float y, Material mat)
        {
#if UNITY_EDITOR
            GameObject go = Application.isPlaying
                ? Object.Instantiate(prefab)
                : (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
#else
            GameObject go = Object.Instantiate(prefab);
#endif
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, y, 0f);
            go.transform.localRotation = Quaternion.identity;

            if (mat != null) Recolour(go, mat);

            return go;
        }

        /// <summary>
        /// Tint the disc without touching the count label.
        ///
        /// A TMP_Text draws through a MeshRenderer of its own, so recolouring every
        /// renderer in the prefab replaces the font atlas material with the stack colour
        /// and the number silently vanishes.
        /// </summary>
        public static void Recolour(GameObject disc, Material mat)
        {
            var labels = new HashSet<Renderer>();
            foreach (var label in disc.GetComponentsInChildren<TMP_Text>(true))
            {
                var r = label.GetComponent<Renderer>();
                if (r != null) labels.Add(r);
            }

            foreach (var rend in disc.GetComponentsInChildren<MeshRenderer>(true))
                if (!labels.Contains(rend))
                    rend.sharedMaterial = mat;
        }

        /// <summary>Write the count onto a disc, or hide its label when text is null.</summary>
        public static void SetLabel(GameObject disc, string text)
        {
            var label = disc.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return;

            if (string.IsNullOrEmpty(text))
            {
                label.gameObject.SetActive(false);
                return;
            }

            label.gameObject.SetActive(true);
            label.text = text;
        }

        /// <summary>
        /// Destroy the children of a root, edit-mode safe. Rebuilding whole roots rather
        /// than diffing them keeps authored state the single source of truth.
        /// </summary>
        /// <summary>
        /// Retire a generated visual so it stops rendering <b>this</b> frame.
        ///
        /// <c>Object.Destroy</c> does not remove anything until the end of the frame. A
        /// visual replaced and destroyed in the same call therefore draws twice over for
        /// one frame: once as the thing that is going, once as its replacement. On a stack
        /// that is mid-merge that is three sets of discs in one place - the pre-pop stack,
        /// the rebuilt one, and the merge stand-ins - which reads as the stack blinking out
        /// and returning with a different number on it.
        ///
        /// Deactivating first is what makes the swap invisible. The rename matters too:
        /// stack roots are looked up by name prefix, and a doomed root still answers to its
        /// name until the end of the frame.
        /// </summary>
        public static void Discard(GameObject go)
        {
            if (go == null) return;

            if (!Application.isPlaying) { Object.DestroyImmediate(go); return; }

            go.SetActive(false);
            go.name = DiscardedName;
            Object.Destroy(go);
        }

        /// <summary>Name a discarded visual takes, so a name lookup cannot match it.</summary>
        public const string DiscardedName = "(discarded)";

        public static void ClearChildren(Transform root)
        {
            if (root == null) return;

            var doomed = new List<GameObject>();
            foreach (Transform child in root) doomed.Add(child.gameObject);

            foreach (var d in doomed) Discard(d);
        }

        /// <summary>
        /// Find or make a plain child, <b>not</b> marked as generated.
        ///
        /// Use this for a container the owner manages itself, item by item - riders in
        /// flight, for one. Marking it would make it fair game for the next
        /// <see cref="FreshRoot"/> sweep on the same parent, which would delete live
        /// riders the moment a stack rebuilt.
        /// </summary>
        public static Transform Root(Transform parent, string name)
        {
            if (parent == null) return null;

            Transform existing = parent.Find(name);
            if (existing != null) return existing;

            var made = new GameObject(name).transform;
            made.SetParent(parent, false);
            return made;
        }

        /// <summary>
        /// An empty generated root under <paramref name="parent"/>, ready to build into.
        ///
        /// Sweeps away <b>every</b> previously generated root first, found by marker
        /// rather than by name. Matching on name looks equivalent and is not: rename the
        /// root and the old one is orphaned rather than cleared, leaving a duplicate set
        /// of objects behind for every rename.
        ///
        /// Children without <see cref="GeneratedContent"/> are left alone, so anything
        /// hand-placed under here survives a rebuild.
        /// </summary>
        public static Transform FreshRoot(Transform parent, string name)
        {
            if (parent == null) return null;

            var doomed = new List<GameObject>();
            foreach (Transform child in parent)
                if (child.GetComponent<GeneratedContent>() != null)
                    doomed.Add(child.gameObject);

            foreach (var d in doomed) Discard(d);

            var made = new GameObject(name).transform;
            made.gameObject.AddComponent<GeneratedContent>();
            made.SetParent(parent, false);
            return made;
        }
    }
}
