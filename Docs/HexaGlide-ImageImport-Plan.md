# Image to Hex Board — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn a source image into a level's starting stacks, where each board cell's top run reproduces the image colour at that cell's position.

**Architecture:** Three pure units (match, sample, build) with no `UnityEditor` dependency, an orchestrator that joins them, and an editor section that applies the result to `BoardStacks.starts` in one undo step. The pure units carry no scene access so the planned runtime in-game editor can drive the same core.

**Tech Stack:** Unity 6000.3.5f2, URP 17.3, C# 9, `Assembly-CSharp` (no asmdef), Git on branch `Image-support`.

**Spec:** `Docs/HexaGlide-ImageImport-Design.md`

**Status: executed 2026-08-28.** All six tasks are implemented and verified. Two things
were discovered during execution and are NOT reflected in the task text below:

1. Task 1's `allowed.Contains(i)` does not compile — `IReadOnlyList<int>` has no
   `Contains`. The shipped code uses an explicit loop.
2. Matching against `Entry.tint` was wrong and has been reversed; see the correction in
   §5 of the spec. The shipped `PaletteMatcher` resolves the material's colour.

An `Exact Height` option was added afterwards, at Bilawal's request, so every stack can be
the same total height. It is not in the tasks below.

## Global Constraints

- **No run may exceed 9.** `HexStack.MaxAuthored = 9`; a run of `PopAt = 10` has already popped.
- **Adjacent runs must differ in colour.** `HexStack.Append` merges same-colour neighbours, which would silently produce an illegal oversized run.
- **Stack limits:** at most **15** hexes and at most **3** runs per cell.
- **Top run** is the image colour, at a count from `topRunCounts` (default `6` or `9`).
- **Segments are stored bottom-first** — the image colour is the *last* segment.
- **Determinism:** RNG is seeded per cell from `(seed, coord.q, coord.r)`. `HexGrid.CellSet` is a `HashSet` with no guaranteed order, so a single shared RNG would make "same seed, same result" false.
- **Board layout is an input.** Never write `HexGrid.customCells`, `shape` or `radius`.
- **Palette matching uses `HexColorConfig.Entry.tint`**, not the material.
- New files go in `Assets/Dev_/Scripts/Hex/` (runtime assembly), **not** `Assets/Dev_/Editor/`.

## Testing note — read before Task 1

This code cannot have unit tests, and the reason is structural rather than laziness: Unity forbids an `.asmdef` test assembly from referencing `Assembly-CSharp`, and `HexStack`, `StackData` and `HexColorConfig` all live there. Moving them into an asmdef is a large refactor well outside this feature.

So each task verifies through **`mcp__UnityMCP__execute_code` with `compiler:"roslyn"`**, asserting invariants across every generated cell and reporting counts — not a spot check. Where a check is worth keeping, it is written as a permanent `Validate()` method returning `List<string>`, following the pattern `BoardDeck.Validate()` already establishes in this codebase.

`execute_code` defaults to CodeDom, which fails in this project on a corrupt `com.unity.collections` cache. **Always pass `compiler:"roslyn"`.**

---

## File Structure

| File | Responsibility |
| --- | --- |
| `Assets/Dev_/Scripts/Hex/PaletteMatcher.cs` | Colour → palette index, or Background |
| `Assets/Dev_/Scripts/Hex/StackBuilder.cs` | Top colour + seed → a legal `HexStack`, plus `Validate` |
| `Assets/Dev_/Scripts/Hex/HexImageSampler.cs` | Board cells + texture → sample colours per cell |
| `Assets/Dev_/Scripts/Hex/HexImageImporter.cs` | Settings type; joins the three into `List<StackData>` |
| `Assets/Dev_/Editor/BoardPaintTool.cs` | *(modify)* "Paint From Image" section |

---

### Task 1: PaletteMatcher

**Files:**
- Create: `Assets/Dev_/Scripts/Hex/PaletteMatcher.cs`

**Interfaces:**
- Consumes: `HexColorConfig` (`Count`, `Get(int)` → `Entry` with `.tint`, `.name`)
- Produces:
  - `const int PaletteMatcher.Background = -1`
  - `float PaletteMatcher.Distance(Color a, Color b)`
  - `int PaletteMatcher.Match(Color c, HexColorConfig palette, IReadOnlyList<int> allowed, float backgroundAlpha, bool useColourKey, Color backgroundColor, float backgroundTolerance)`

- [ ] **Step 1: Write the file**

```csharp
using System.Collections.Generic;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Maps an arbitrary colour onto the authored palette.
    ///
    /// Matching is against <see cref="HexColorConfig.Entry.tint"/> - the editor swatch -
    /// rather than the material, because a material's colour may live under any property
    /// name depending on its shader.
    /// </summary>
    public static class PaletteMatcher
    {
        /// <summary>Not a palette colour: the cell should hold no stack at all.</summary>
        public const int Background = -1;

        /// <summary>
        /// Weighted Euclidean RGB. The weights approximate how much each channel
        /// contributes to perceived difference, which plain RGB distance ignores - it
        /// would happily call a dark blue and a dark green the same colour.
        /// </summary>
        public static float Distance(Color a, Color b)
        {
            float dr = (a.r - b.r) * 2f;
            float dg = (a.g - b.g) * 4f;
            float db = (a.b - b.b) * 3f;
            return Mathf.Sqrt(dr * dr + dg * dg + db * db);
        }

        /// <summary>
        /// Nearest allowed palette index, or <see cref="Background"/>.
        ///
        /// <paramref name="allowed"/> restricts which indices may be matched. A level
        /// meant to read in three colours matches against three, rather than scattering
        /// near-misses across all eight.
        /// </summary>
        public static int Match(Color c, HexColorConfig palette, IReadOnlyList<int> allowed,
                                float backgroundAlpha, bool useColourKey,
                                Color backgroundColor, float backgroundTolerance)
        {
            if (palette == null) return Background;
            if (c.a < backgroundAlpha) return Background;
            if (useColourKey && Distance(c, backgroundColor) <= backgroundTolerance) return Background;

            int best = Background;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < palette.Count; i++)
            {
                if (allowed != null && allowed.Count > 0 && !allowed.Contains(i)) continue;

                HexColorConfig.Entry entry = palette.Get(i);
                if (entry == null) continue;

                float d = Distance(c, entry.tint);
                if (d < bestDistance) { bestDistance = d; best = i; }
            }

            return best;
        }
    }
}
```

- [ ] **Step 2: Compile**

Call `mcp__UnityMCP__refresh_unity` with `mode:"force"`, `scope:"all"`, `compile:"request"`, then `mcp__UnityMCP__read_console` filtering errors. Expected: zero errors.

- [ ] **Step 3: Verify matching against the real palette**

Run via `execute_code` (`compiler:"roslyn"`). This reproduces the measurement from the spec, so a regression in the weights is visible:

```csharp
var grid = UnityEngine.Object.FindFirstObjectByType<HexaGlide.HexGrid>();
var sb = new System.Text.StringBuilder();
var all = new System.Collections.Generic.List<int>();
Color Hex(string h) { ColorUtility.TryParseHtmlString(h, out Color c); return c; }

foreach (var probe in new[] { "#FDBD0F", "#F8C871", "#1664D9", "#C5C62D", "#20284A", "#F3F3F3" })
{
    int id = HexaGlide.PaletteMatcher.Match(Hex(probe), grid.colours, all, 0.5f, false, Color.black, 0f);
    sb.AppendLine(probe + " -> " + (id < 0 ? "Background" : grid.colours.Get(id).name));
}
// Alpha 0 must be Background regardless of colour.
sb.AppendLine("alpha0 -> " + HexaGlide.PaletteMatcher.Match(new Color(1,0,0,0), grid.colours, all, 0.5f, false, Color.black, 0f));
// An allow-list of {1} must return 1 for anything non-transparent.
var only = new System.Collections.Generic.List<int> { 1 };
sb.AppendLine("restricted red -> " + HexaGlide.PaletteMatcher.Match(Color.red, grid.colours, only, 0.5f, false, Color.black, 0f));
return sb.ToString();
```

Expected: `#FDBD0F` → Yellow, `#1664D9` → Blue, `#F3F3F3` → White, `alpha0 -> -1`, `restricted red -> 1`.

- [ ] **Step 4: Commit**

```bash
git add "Assets/Dev_/Scripts/Hex/PaletteMatcher.cs"
git commit -m "feat: palette matching for image import"
```

---

### Task 2: StackBuilder

**Files:**
- Create: `Assets/Dev_/Scripts/Hex/StackBuilder.cs`

**Interfaces:**
- Consumes: `HexStack`, `StackSegment`, `HexCoord`
- Produces:
  - `StackBuilder.Rules` (fields `maxStackHeight`, `maxColoursPerStack`, `topRunCounts`, `fillerColours`, `seed`; static `Default`)
  - `HexStack StackBuilder.Build(int topColourId, HexCoord coord, Rules rules)`
  - `List<string> StackBuilder.Validate(HexStack stack, Rules rules, int expectedTopColour)`

- [ ] **Step 1: Write the file**

```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// Builds one cell's stack: the image colour on top, generated filler beneath.
    ///
    /// Every constraint here is load-bearing, and one is a trap:
    /// <see cref="HexStack.Append"/> merges adjacent runs of the same colour, so filler
    /// that happens to draw the top colour would fuse into it and produce a run above
    /// <see cref="HexStack.MaxAuthored"/> - a stack the game treats as already popped.
    /// </summary>
    public static class StackBuilder
    {
        [Serializable]
        public struct Rules
        {
            public int maxStackHeight;
            public int maxColoursPerStack;
            public int[] topRunCounts;
            public int[] fillerColours;
            public int seed;

            public static Rules Default => new Rules
            {
                maxStackHeight = 15,
                maxColoursPerStack = 3,
                topRunCounts = new[] { 6, 9 },
                fillerColours = Array.Empty<int>(),
                seed = 20260828,
            };
        }

        /// <summary>
        /// A generator for one cell.
        ///
        /// Seeded from the coordinate rather than drawn from a shared sequence:
        /// <see cref="HexGrid.CellSet"/> is a HashSet with no guaranteed iteration order,
        /// so a shared RNG would hand different stacks to different cells between runs and
        /// "same seed, same board" would quietly be false.
        /// </summary>
        static System.Random RngFor(int seed, HexCoord coord)
        {
            unchecked
            {
                int h = seed * 397;
                h ^= coord.q * 73856093;
                h ^= coord.r * 19349663;
                return new System.Random(h);
            }
        }

        public static HexStack Build(int topColourId, HexCoord coord, Rules rules)
        {
            var stack = new HexStack();
            if (topColourId < 0) return stack;

            System.Random rng = RngFor(rules.seed, coord);

            int[] tops = rules.topRunCounts != null && rules.topRunCounts.Length > 0
                ? rules.topRunCounts
                : new[] { 6, 9 };

            int topCount = Mathf.Clamp(tops[rng.Next(tops.Length)], 1, HexStack.MaxAuthored);
            int maxHeight = Mathf.Max(topCount, rules.maxStackHeight);
            int maxRuns = Mathf.Max(1, rules.maxColoursPerStack);

            // Built top-down, then reversed: segments are stored bottom-first.
            var runs = new List<StackSegment> { new StackSegment(topColourId, topCount) };
            int budget = maxHeight - topCount;

            while (budget > 0 && runs.Count < maxRuns)
            {
                int colour = PickFiller(rng, rules.fillerColours, runs[runs.Count - 1].colourId);
                if (colour < 0) break;

                int size = rng.Next(1, Mathf.Min(HexStack.MaxAuthored, budget) + 1);
                runs.Add(new StackSegment(colour, size));
                budget -= size;
            }

            for (int i = runs.Count - 1; i >= 0; i--) stack.Append(runs[i]);
            return stack;
        }

        /// <summary>A colour from the allowed set that differs from the run above it.</summary>
        static int PickFiller(System.Random rng, int[] pool, int above)
        {
            if (pool == null || pool.Length == 0) return -1;

            var options = new List<int>(pool.Length);
            foreach (int c in pool) if (c != above && c >= 0) options.Add(c);
            if (options.Count == 0) return -1;

            return options[rng.Next(options.Count)];
        }

        /// <summary>
        /// Every invariant the stack must satisfy, as readable problems. Empty means good.
        ///
        /// Kept as a method rather than a throwaway check because these failures are
        /// invisible on screen - an oversized or merged run looks fine and surfaces later
        /// as a level the deck cannot supply.
        /// </summary>
        public static List<string> Validate(HexStack stack, Rules rules, int expectedTopColour)
        {
            var problems = new List<string>();
            if (stack == null || stack.IsEmpty)
            {
                problems.Add("stack is empty");
                return problems;
            }

            if (stack.Height > rules.maxStackHeight)
                problems.Add($"height {stack.Height} exceeds {rules.maxStackHeight}");

            if (stack.SegmentCount > rules.maxColoursPerStack)
                problems.Add($"{stack.SegmentCount} runs exceeds {rules.maxColoursPerStack}");

            for (int i = 0; i < stack.segments.Count; i++)
            {
                StackSegment s = stack.segments[i];
                if (s.count < 1 || s.count > HexStack.MaxAuthored)
                    problems.Add($"run {i} count {s.count} outside 1..{HexStack.MaxAuthored}");
                if (i > 0 && stack.segments[i - 1].colourId == s.colourId)
                    problems.Add($"runs {i - 1} and {i} share colour {s.colourId} - Append would merge them");
            }

            if (stack.TryTop(out StackSegment top))
            {
                if (top.colourId != expectedTopColour)
                    problems.Add($"top colour {top.colourId}, expected {expectedTopColour}");

                bool listed = false;
                if (rules.topRunCounts != null)
                    foreach (int c in rules.topRunCounts) if (c == top.count) listed = true;
                if (!listed) problems.Add($"top count {top.count} is not one of the allowed top runs");
            }

            return problems;
        }
    }
}
```

- [ ] **Step 2: Compile**

`refresh_unity` then `read_console`. Expected: zero errors.

- [ ] **Step 3: Verify invariants across a large sample**

This is the task's real test — every invariant, over many cells and both top counts:

```csharp
var sb = new System.Text.StringBuilder();
var rules = HexaGlide.StackBuilder.Rules.Default;
rules.fillerColours = new[] { 0, 2, 3, 5, 7 };

int built = 0, bad = 0;
var seen = new System.Collections.Generic.HashSet<string>();
for (int q = -12; q <= 12; q++)
for (int r = -12; r <= 12; r++)
{
    var coord = new HexKit.HexCoord(q, r);
    int topColour = 1;
    var st = HexaGlide.StackBuilder.Build(topColour, coord, rules);
    var problems = HexaGlide.StackBuilder.Validate(st, rules, topColour);
    built++;
    if (problems.Count > 0) { bad++; if (bad < 6) sb.AppendLine(coord + ": " + string.Join("; ", problems)); }
    seen.Add(st.ToString());
}
sb.AppendLine("built=" + built + "  invalid=" + bad + "  distinct shapes=" + seen.Count);

// Determinism: same coord + same seed must give an identical stack.
var a = HexaGlide.StackBuilder.Build(1, new HexKit.HexCoord(3, -2), rules);
var b = HexaGlide.StackBuilder.Build(1, new HexKit.HexCoord(3, -2), rules);
sb.AppendLine("deterministic=" + (a.ToString() == b.ToString()) + "  (" + a + ")");

// A filler pool containing ONLY the top colour must produce no filler, not a merged run.
var trap = rules; trap.fillerColours = new[] { 1 };
var t = HexaGlide.StackBuilder.Build(1, new HexKit.HexCoord(0, 0), trap);
sb.AppendLine("merge trap: segments=" + t.SegmentCount + " height=" + t.Height
              + " problems=" + HexaGlide.StackBuilder.Validate(t, trap, 1).Count);
return sb.ToString();
```

Expected: `invalid=0`, `deterministic=True`, and the merge trap yields `segments=1` with `0` problems — never a run above 9.

- [ ] **Step 4: Commit**

```bash
git add "Assets/Dev_/Scripts/Hex/StackBuilder.cs"
git commit -m "feat: generate legal stacks for image import"
```

---

### Task 3: HexImageSampler

**Files:**
- Create: `Assets/Dev_/Scripts/Hex/HexImageSampler.cs`

**Interfaces:**
- Consumes: `HexGrid` (`WorldOf`, `hexSize`), `Texture2D`
- Produces: `bool HexImageSampler.TryBuild(HexGrid grid, IEnumerable<HexCoord> cells, Texture2D image, int samplesPerCell, out Dictionary<HexCoord, Color[]> perCell, out string error)`

- [ ] **Step 1: Write the file**

```csharp
using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// Reads the source image at each cell's position on the board.
    ///
    /// Returns the raw samples rather than one averaged colour, because averaging is the
    /// wrong operation for this input: a hex straddling two solid colours averages to a
    /// third colour that appears nowhere in the source, and pixel art is all boundaries.
    /// The caller matches each sample to the palette and takes the most frequent result,
    /// which always returns a colour that is actually present.
    /// </summary>
    public static class HexImageSampler
    {
        public static bool TryBuild(HexGrid grid, IEnumerable<HexCoord> cells, Texture2D image,
                                    int samplesPerCell,
                                    out Dictionary<HexCoord, Color[]> perCell, out string error)
        {
            perCell = null;
            error = null;

            if (grid == null) { error = "No HexGrid."; return false; }
            if (image == null) { error = "No source image."; return false; }

            if (!image.isReadable)
            {
                error = $"'{image.name}' is not readable. Select it in the Project window and " +
                        "tick Read/Write in the import settings.";
                return false;
            }

            var list = new List<HexCoord>(cells ?? new List<HexCoord>());
            if (list.Count == 0) { error = "The board has no cells. Rebuild the grid first."; return false; }

            // Board footprint in world XZ, from the cells themselves.
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (HexCoord c in list)
            {
                Vector3 p = grid.WorldOf(c);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }

            // Half a hex of padding, so edge cells sample inside the image rather than on
            // its border where a clamp would repeat the outermost pixel.
            float pad = Mathf.Max(0.0001f, grid.hexSize);
            min -= new Vector3(pad, 0f, pad);
            max += new Vector3(pad, 0f, pad);

            float spanX = Mathf.Max(0.0001f, max.x - min.x);
            float spanZ = Mathf.Max(0.0001f, max.z - min.z);

            // Fit, never stretch: a square image on a wide board leaves margins.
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
                    if (i > 0)
                    {
                        // Centre first, then a ring - so a tie can be broken toward the centre.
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
```

- [ ] **Step 2: Compile**

`refresh_unity` then `read_console`. Expected: zero errors.

- [ ] **Step 3: Verify sampling covers the board and reports unreadable textures**

```csharp
var sb = new System.Text.StringBuilder();
var grid = UnityEngine.Object.FindFirstObjectByType<HexaGlide.HexGrid>();

// A synthetic readable texture: left half red, right half blue.
var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
for (int y = 0; y < 64; y++)
for (int x = 0; x < 64; x++) tex.SetPixel(x, y, x < 32 ? Color.red : Color.blue);
tex.Apply();

bool ok = HexaGlide.HexImageSampler.TryBuild(grid, grid.CellSet, tex, 7,
              out var perCell, out string err);
sb.AppendLine("ok=" + ok + " err=" + (err ?? "none") + " cells=" + (perCell == null ? 0 : perCell.Count)
              + " (board has " + grid.CellSet.Count + ")");

int reds = 0, blues = 0;
foreach (var kv in perCell)
{
    Color c = kv.Value[0];
    if (c.r > c.b) reds++; else blues++;
}
sb.AppendLine("left-half cells=" + reds + "  right-half cells=" + blues + "  (both must be > 0)");
return sb.ToString();
```

Expected: `ok=True`, cells equal to the board's cell count, and both halves non-zero — proving the image is actually spread across the board rather than every cell reading one pixel.

- [ ] **Step 4: Commit**

```bash
git add "Assets/Dev_/Scripts/Hex/HexImageSampler.cs"
git commit -m "feat: sample a source image across board cells"
```

---

### Task 4: HexImageImporter

**Files:**
- Create: `Assets/Dev_/Scripts/Hex/HexImageImporter.cs`

**Interfaces:**
- Consumes: `PaletteMatcher.Match`, `StackBuilder.Build`/`Validate`/`Rules`, `HexImageSampler.TryBuild`
- Produces:
  - `ImageImportSettings` (serializable; fields listed below)
  - `bool HexImageImporter.TryImport(HexGrid grid, ImageImportSettings settings, out List<StackData> result, out List<string> problems)`

- [ ] **Step 1: Write the file**

```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>Everything one import needs. Serialized so a re-import is repeatable.</summary>
    [Serializable]
    public class ImageImportSettings
    {
        [Tooltip("The image to reproduce. Must have Read/Write enabled in its import settings.")]
        public Texture2D sourceImage;

        [Header("Stacks")]
        [Tooltip("Most hexes one cell may hold.")]
        [Min(1)] public int maxStackHeight = 15;

        [Tooltip("Most colours one stack may contain, counting the image colour on top.")]
        [Min(1)] public int maxColoursPerStack = 3;

        [Tooltip("Allowed counts for the top run - the run whose colour reproduces the " +
                 "image. This also sets the room a rider can fill: room = 10 - count.")]
        public int[] topRunCounts = { 6, 9 };

        [Header("Colours")]
        [Tooltip("Palette indices matching may use. Empty means all of them.")]
        public int[] allowedColours = Array.Empty<int>();

        [Tooltip("Palette indices the hidden filler may use. Empty means the same as above.")]
        public int[] fillerColours = Array.Empty<int>();

        [Header("Background")]
        [Tooltip("Pixels below this alpha leave the cell empty.")]
        [Range(0f, 1f)] public float backgroundAlpha = 0.5f;

        [Tooltip("Also treat pixels near a chosen colour as background.")]
        public bool useColourKey;
        public Color backgroundColor = Color.black;
        [Min(0f)] public float backgroundTolerance = 0.15f;

        [Header("Sampling")]
        [Tooltip("Samples taken per cell; they vote on the palette colour.")]
        [Range(1, 19)] public int samplesPerCell = 7;

        [Tooltip("Seed for the hidden filler. 0 means a different result every import.")]
        public int seed = 20260828;
    }

    /// <summary>
    /// Joins sampling, matching and stack building into a board's worth of stacks.
    ///
    /// Returns problems rather than throwing, and never returns a partial board: a caller
    /// that got <c>false</c> must not write anything, because replacing
    /// <see cref="BoardStacks.starts"/> with a half-finished import destroys authored work.
    /// </summary>
    public static class HexImageImporter
    {
        public static bool TryImport(HexGrid grid, ImageImportSettings settings,
                                     out List<StackData> result, out List<string> problems)
        {
            result = null;
            problems = new List<string>();

            if (grid == null) { problems.Add("No HexGrid."); return false; }
            if (settings == null) { problems.Add("No import settings."); return false; }

            grid.EnsureBuilt();

            HexColorConfig palette = grid.colours;
            if (palette == null || palette.Count == 0)
            {
                problems.Add("The grid has no colour config, so there is nothing to match against.");
                return false;
            }

            List<int> allowed = Expand(settings.allowedColours, palette.Count);
            if (allowed.Count == 0)
            {
                problems.Add("No allowed colours - every cell would be background.");
                return false;
            }

            var cells = new List<HexCoord>(grid.CellSet);
            if (!HexImageSampler.TryBuild(grid, cells, settings.sourceImage,
                                          settings.samplesPerCell, out var perCell, out string error))
            {
                problems.Add(error);
                return false;
            }

            StackBuilder.Rules rules = new StackBuilder.Rules
            {
                maxStackHeight = settings.maxStackHeight,
                maxColoursPerStack = settings.maxColoursPerStack,
                topRunCounts = settings.topRunCounts,
                fillerColours = (settings.fillerColours != null && settings.fillerColours.Length > 0
                                ? new List<int>(settings.fillerColours)
                                : allowed).ToArray(),
                seed = settings.seed,
            };

            // Sorted, so the serialized list is stable and scene diffs stay readable.
            cells.Sort((a, b) => a.q != b.q ? a.q.CompareTo(b.q) : a.r.CompareTo(b.r));

            var built = new List<StackData>(cells.Count);
            int background = 0;

            foreach (HexCoord c in cells)
            {
                int colour = Vote(perCell[c], palette, allowed, settings);
                if (colour == PaletteMatcher.Background) { background++; continue; }

                HexStack stack = StackBuilder.Build(colour, c, rules);
                List<string> bad = StackBuilder.Validate(stack, rules, colour);
                if (bad.Count > 0)
                {
                    problems.Add($"cell {c}: {string.Join("; ", bad)}");
                    return false;
                }

                built.Add(new StackData(c) { stack = stack });
            }

            if (built.Count == 0)
            {
                problems.Add($"Every one of the {cells.Count} cells resolved to background. " +
                             "Check Background Alpha, or the image's alpha channel.");
                return false;
            }

            problems.Add($"{built.Count} stacks, {background} cells left empty.");
            result = built;
            return true;
        }

        /// <summary>Most frequent palette index among a cell's samples; ties go to the centre sample.</summary>
        static int Vote(Color[] samples, HexColorConfig palette, List<int> allowed,
                        ImageImportSettings s)
        {
            var tally = new Dictionary<int, int>();
            int centre = PaletteMatcher.Background;

            for (int i = 0; i < samples.Length; i++)
            {
                int id = PaletteMatcher.Match(samples[i], palette, allowed, s.backgroundAlpha,
                                              s.useColourKey, s.backgroundColor, s.backgroundTolerance);
                if (i == 0) centre = id;
                tally[id] = tally.TryGetValue(id, out int n) ? n + 1 : 1;
            }

            int best = centre, bestCount = -1;
            foreach (var kv in tally)
            {
                if (kv.Value > bestCount || (kv.Value == bestCount && kv.Key == centre))
                {
                    best = kv.Key;
                    bestCount = kv.Value;
                }
            }
            return best;
        }

        static List<int> Expand(int[] chosen, int paletteCount)
        {
            var list = new List<int>();
            if (chosen == null || chosen.Length == 0)
            {
                for (int i = 0; i < paletteCount; i++) list.Add(i);
                return list;
            }
            foreach (int i in chosen) if (i >= 0 && i < paletteCount && !list.Contains(i)) list.Add(i);
            return list;
        }
    }
}
```

- [ ] **Step 2: Compile**

`refresh_unity` then `read_console`. Expected: zero errors.

- [ ] **Step 3: Verify a full import end to end, without writing the board**

```csharp
var sb = new System.Text.StringBuilder();
var grid = UnityEngine.Object.FindFirstObjectByType<HexaGlide.HexGrid>();

var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
for (int y = 0; y < 64; y++)
for (int x = 0; x < 64; x++) tex.SetPixel(x, y, x < 32 ? Color.green : Color.blue);
tex.Apply();

var s = new HexaGlide.ImageImportSettings { sourceImage = tex, seed = 7 };
bool ok = HexaGlide.HexImageImporter.TryImport(grid, s, out var stacks, out var problems);
sb.AppendLine("ok=" + ok);
foreach (var p in problems) sb.AppendLine("  " + p);

if (ok)
{
    var rules = new HexaGlide.StackBuilder.Rules {
        maxStackHeight = s.maxStackHeight, maxColoursPerStack = s.maxColoursPerStack,
        topRunCounts = s.topRunCounts, fillerColours = new[]{0,1,2,3}, seed = s.seed };
    int bad = 0, maxH = 0, maxRuns = 0;
    foreach (var sd in stacks)
    {
        sd.stack.TryTop(out var top);
        if (HexaGlide.StackBuilder.Validate(sd.stack, rules, top.colourId).Count > 0) bad++;
        maxH = Mathf.Max(maxH, sd.stack.Height);
        maxRuns = Mathf.Max(maxRuns, sd.stack.SegmentCount);
    }
    sb.AppendLine("stacks=" + stacks.Count + " invalid=" + bad + " maxHeight=" + maxH + " maxRuns=" + maxRuns);

    // Determinism: a second identical import must produce the same list.
    HexaGlide.HexImageImporter.TryImport(grid, s, out var again, out _);
    bool same = again.Count == stacks.Count;
    for (int i = 0; same && i < again.Count; i++)
        same = again[i].coord.Equals(stacks[i].coord) && again[i].stack.ToString() == stacks[i].stack.ToString();
    sb.AppendLine("deterministic=" + same);
}
return sb.ToString();
```

Expected: `ok=True`, `invalid=0`, `maxHeight ≤ 15`, `maxRuns ≤ 3`, `deterministic=True`.

- [ ] **Step 4: Commit**

```bash
git add "Assets/Dev_/Scripts/Hex/HexImageImporter.cs"
git commit -m "feat: image to board importer"
```

---

### Task 5: Editor section and apply

**Files:**
- Modify: `Assets/Dev_/Editor/BoardPaintTool.cs`
- Modify: `Assets/Dev_/Scripts/Hex/HexaGlideBoardAdapter.cs` (add the settings field)

**Interfaces:**
- Consumes: `ImageImportSettings`, `HexImageImporter.TryImport`
- Produces: `public ImageImportSettings imageImport` on `HexaGlideBoardAdapter`

- [ ] **Step 1: Add the settings field to the adapter**

Add to `HexaGlideBoardAdapter`, so settings survive a domain reload — a value held only in an editor window would not:

```csharp
[Header("Image import")]
[Tooltip("Settings for painting the board from an image. See Docs/HexaGlide-ImageImport-Design.md.")]
public ImageImportSettings imageImport = new ImageImportSettings();
```

- [ ] **Step 2: Add the section to BoardPaintTool.OnInspectorGUI**

Call `DrawImageImport(adapter)` from `OnInspectorGUI`, and add:

```csharp
bool _imageFoldout;

void DrawImageImport(HexaGlideBoardAdapter adapter)
{
    _imageFoldout = EditorGUILayout.Foldout(_imageFoldout, "Paint From Image", true);
    if (!_imageFoldout) return;

    SerializedObject so = new SerializedObject(adapter);
    SerializedProperty prop = so.FindProperty("imageImport");
    EditorGUILayout.PropertyField(prop, true);
    so.ApplyModifiedProperties();

    EditorGUILayout.Space();
    using (new EditorGUILayout.HorizontalScope())
    {
        if (GUILayout.Button("Preview"))  RunImport(adapter, false);
        if (GUILayout.Button("Apply"))    RunImport(adapter, true);
    }
}

/// <summary>
/// Preview reports what an import would do; Apply writes it. Nothing is written unless
/// the import fully succeeded - a partial board would overwrite authored work.
/// </summary>
void RunImport(HexaGlideBoardAdapter adapter, bool apply)
{
    HexGrid grid = adapter != null ? adapter.Grid : null;
    BoardStacks stacks = adapter != null ? adapter.Stacks : null;
    if (grid == null || stacks == null)
    {
        Debug.LogWarning("[ImageImport] No grid or stacks on this adapter.", adapter);
        return;
    }

    if (!HexImageImporter.TryImport(grid, adapter.imageImport, out var built, out var problems))
    {
        Debug.LogWarning("[ImageImport] " + string.Join("\n", problems), adapter);
        return;
    }

    Debug.Log("[ImageImport] " + string.Join("\n", problems), adapter);
    if (!apply) return;

    Undo.RecordObject(stacks, "Paint Board From Image");
    stacks.starts = built;
    stacks.InvalidateIndex();
    EditorUtility.SetDirty(stacks);
    stacks.Rebuild();
}
```

- [ ] **Step 3: Compile**

`refresh_unity` then `read_console`. Expected: zero errors.

- [ ] **Step 4: Verify Apply writes and undoes cleanly**

Take a real image, Apply from the inspector, then check via `execute_code`:

```csharp
var stacks = UnityEngine.Object.FindFirstObjectByType<HexaGlide.BoardStacks>();
var root = stacks.transform.Find("Stacks");
return "starts=" + stacks.starts.Count + "  drawn=" + (root == null ? -1 : root.childCount);
```

Expected: `starts` matches `drawn`. Then Ctrl+Z in the editor and confirm the previous board returns.

- [ ] **Step 5: Commit**

```bash
git add "Assets/Dev_/Editor/BoardPaintTool.cs" "Assets/Dev_/Scripts/Hex/HexaGlideBoardAdapter.cs"
git commit -m "feat: Paint From Image section in the board tool"
```

---

### Task 6: Visual confirmation

**Files:** none — this task only verifies.

- [ ] **Step 1: Import a real image and look at the board**

Apply an image, then render the board and compare it against the source by eye:

```csharp
var cam = Camera.main;
int W = 1240, H = 2200;
var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
var tex = new Texture2D(W, 1400, TextureFormat.RGB24, false);
tex.ReadPixels(new Rect(0, 800, W, 1400), 0, 0); tex.Apply();
cam.targetTexture = null; RenderTexture.active = null;
System.IO.File.WriteAllBytes(@"<scratchpad>\import_result.png", tex.EncodeToPNG());
return "captured";
```

Requires `safety_checks:false` for the file write. Then `Read` the PNG.

Expected: the board reads as the source image. If it reads as noise, the likely cause is the palette collapsing distinct art colours onto one entry — measure with `PaletteMatcher.Distance` before changing anything else.

- [ ] **Step 2: Commit the spec and plan**

```bash
git add Docs/HexaGlide-ImageImport-Design.md Docs/HexaGlide-ImageImport-Plan.md
git commit -m "docs: image import design and plan"
```

---

## Self-review

**Spec coverage.** §3 architecture → Tasks 1–5; §4 sampling and voting → Task 3 plus `Vote` in Task 4; §5 matching, allow-list, background → Task 1 and settings in Task 4; §6 generation and invariants → Task 2; §6.1 determinism → Task 2 `RngFor`, checked in Tasks 2 and 4; §7 configuration → `ImageImportSettings` in Task 4; §8 failures → `TryBuild`'s readability check, `TryImport`'s guards, Task 5's refusal to write on failure; §10 verification → the verify steps in every task plus Task 6.

**Known gap, deliberate.** §9 (the `HexaGlideLevel` asset) has no task. It is explicitly out of scope and needs its own spec.

**Type consistency.** `PaletteMatcher.Background` is `-1` throughout. `StackBuilder.Rules.fillerColours` is `int[]` in both definition and use. `TryImport` returns `List<StackData>` and Task 5 assigns it straight to `BoardStacks.starts`, which is `List<StackData>`. `HexImageSampler.TryBuild` takes `IEnumerable<HexCoord>` and is called with `List<HexCoord>` and `HashSet<HexCoord>`, both valid.

**Assumption checked.** `HexaGlideBoardAdapter` exposes `public HexGrid Grid` (line 65) and `public BoardStacks Stacks` (line 84), both lazily resolved. Task 5's usage is correct as written; no new properties are needed.
