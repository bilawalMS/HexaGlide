using System;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// The project's colour set. One asset, referenced by everything that needs to
    /// know what a colour looks like.
    ///
    /// Create via: Assets > Create > HexaGlide > Colour Config
    /// </summary>
    [CreateAssetMenu(menuName = "HexaGlide/Colour Config", fileName = "HexColorConfig")]
    public class HexColorConfig : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            [Tooltip("Readable name, used in level data and the grid maker.")]
            public string name = "Green";

            [Tooltip("Material for stacks of this colour.")]
            public Material material;

            [Tooltip("Editor-only swatch, so the grid maker can draw a colour chip.")]
            public Color tint = Color.green;
        }

        [Header("Gameplay colours")]
        [Tooltip("The playable stack colours. Levels use a subset of these.")]
        public Entry[] colours = new Entry[8];

        [Header("Board")]
        [Tooltip("Material for an empty grid cell.")]
        public Material cellMaterial;

        [Tooltip("Flash material a hex turns just before it merges away. Optional - " +
                 "without one the hexes shrink in their own colour.")]
        public Material mergeMaterial;

        [Header("Belt")]
        [Tooltip("Prefab for one moving chevron on the belt. A prefab rather than a bare " +
                 "sprite so the arrow can carry its own renderer, material and orientation.")]
        public GameObject arrowPrefab;

        public int Count => colours != null ? colours.Length : 0;

        public Entry Get(int index)
        {
            if (colours == null || index < 0 || index >= colours.Length) return null;
            return colours[index];
        }

        public int IndexOf(string colourName)
        {
            if (colours == null) return -1;
            for (int i = 0; i < colours.Length; i++)
                if (colours[i] != null && colours[i].name == colourName) return i;
            return -1;
        }

        public Material MaterialFor(int index) => Get(index)?.material;

        public Color TintFor(int index) => Get(index)?.tint ?? Color.magenta;
    }
}
