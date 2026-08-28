using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// Reads the source image at each board cell's position.
    ///
    /// Returns the raw samples rather than one averaged colour per cell, because
    /// averaging is the wrong operation for this input: a hex straddling the boundary
    /// between two solid colours averages to a third colour that appears nowhere in the
    /// source, and pixel art is all boundaries. The caller matches each sample to the
    /// palette and takes the most frequent answer, which always returns a colour that is
    /// actually present in the image.
    /// </summary>
    public static class HexImageSampler
    {
        /// <summary>
        /// Sample <paramref name="image"/> once per cell, <paramref name="samplesPerCell"/>
        /// times each. Index 0 of every array is the hex centre, so a caller can break a
        /// tie toward it.
        /// </summary>
        public static bool TryBuild(HexGrid grid, IEnumerable<HexCoord> cells, Texture2D image,
                                    int samplesPerCell,
                                    out Dictionary<HexCoord, Color[]> perCell, out string error)
        {
            perCell = null;
            error = null;

            if (grid == null) { error = "No HexGrid."; return false; }
            if (image == null) { error = "No source image assigned."; return false; }

            // The failure this will actually hit. GetPixelBilinear throws on a normally
            // imported texture, and Unity's own message does not say what to do about it.
            if (!image.isReadable)
            {
                error = $"'{image.name}' is not readable. Select it in the Project window, " +
                        "then tick Read/Write in its import settings and Apply.";
                return false;
            }

            var list = new List<HexCoord>();
            if (cells != null) list.AddRange(cells);
            if (list.Count == 0)
            {
                error = "The board has no cells. Rebuild the grid before importing.";
                return false;
            }

            // Board footprint in world XZ, measured from the cells themselves rather than
            // assumed from the shape, so a custom board is handled the same as a hexagon.
            Vector3 min = Vector3.positiveInfinity;
            Vector3 max = Vector3.negativeInfinity;
            foreach (HexCoord c in list)
            {
                Vector3 p = grid.WorldOf(c);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }

            // Half a hex of padding on each side. Cell positions are centres, so without
            // it the outermost cells would sample exactly on the image border, where the
            // clamp repeats the edge pixel.
            float pad = Mathf.Max(0.0001f, grid.hexSize);
            min -= new Vector3(pad, 0f, pad);
            max += new Vector3(pad, 0f, pad);

            float spanX = Mathf.Max(0.0001f, max.x - min.x);
            float spanZ = Mathf.Max(0.0001f, max.z - min.z);

            // Fit, never stretch: a square image on a wide board leaves margins rather
            // than distorting the picture.
            float scale = Mathf.Min(1f / spanX, 1f / spanZ);
            float offsetU = (1f - spanX * scale) * 0.5f;
            float offsetV = (1f - spanZ * scale) * 0.5f;

            int n = Mathf.Max(1, samplesPerCell);
            float radius = grid.hexSize * 0.5f;

            var result = new Dictionary<HexCoord, Color[]>(list.Count);

            foreach (HexCoord c in list)
            {
                Vector3 centre = grid.WorldOf(c);
                var samples = new Color[n];

                for (int i = 0; i < n; i++)
                {
                    Vector3 p = centre;

                    // Sample 0 is the centre; the rest form a ring inside the hex.
                    if (i > 0)
                    {
                        float a = (i - 1) / (float)Mathf.Max(1, n - 1) * Mathf.PI * 2f;
                        p += new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius * 0.6f;
                    }

                    float u = offsetU + (p.x - min.x) * scale;
                    float v = offsetV + (p.z - min.z) * scale;
                    samples[i] = image.GetPixelBilinear(Mathf.Clamp01(u), Mathf.Clamp01(v));
                }

                result[c] = samples;
            }

            perCell = result;
            return true;
        }
    }
}
