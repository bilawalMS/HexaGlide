# HexaGlide — Image to Hex Board

*Design, 2026-08-28. Status: **implemented**. Section 5 was corrected after testing — see the note there.*

Turn a source image into a level's starting stacks. Each board cell's **top run** takes
the image's colour at that cell's position; the hexes underneath are generated filler.
The result is written to `BoardStacks.starts` so it can be hand-corrected with the
existing painter.

---

## 1. Scope

**In.** Sampling an image across the board's cells, matching to the authored palette,
generating legal stacks, and writing them into the scene with one undo step.

**Out — and deliberately so.** The `HexaGlideLevel` asset. Saving levels is a separate
subsystem with its own design; see §9.

**The board layout is an input, not an output.** This tool never touches
`HexGrid.customCells`, `shape` or `radius`. Bilawal designs the board; the image is
painted onto whatever cells exist. A board of 61 cells yields a 61-tile picture.

---

## 2. What the existing model already decides

These are not choices this design gets to make.

| Constraint | Source | Consequence |
| --- | --- | --- |
| `HexStack.PopAt = 10` | `StackData.cs` | a run of 10 has already popped |
| `HexStack.MaxAuthored = 9` | `StackData.cs` | **no generated run may exceed 9** |
| `Append` merges adjacent same-colour runs | `HexStack.Append` | **adjacent runs must differ in colour**, or two runs silently fuse into one oversized run |
| Segments are stored bottom-first | `HexStack.segments` | the image colour is the **last** segment |
| The number drawn on a stack is the top run's count | `StackView` | the count the player reads is the image run's count |
| `room = PopAt − topCount` | `BoardDeck.ReachableRooms` | the top run's count decides what the deck generates for that cell |

The last row matters more than it looks: choosing top-run counts is choosing what supply
the level deals. A board where every top run is 9 is a board whose deck deals nothing but
1s.

### Bilawal's rules

- A stack holds at most **15** hexes.
- A stack contains at most **3** colours.
- The top run is the image colour, at **6 or 9**.
- Everything below is a different colour.

---

## 3. Architecture

Four units. The first three are pure — no `UnityEditor` types, no scene access — so the
runtime in-game editor planned in `HexaGlide-LevelEditor-Design.md` §2 can drive the same
core rather than growing a second copy.

```
Assets/Dev_/Scripts/Hex/     HexImageSampler.cs   board cells + texture -> Color per cell
                             PaletteMatcher.cs    Color -> colourId, or "background"
                             StackBuilder.cs      colourId + seed -> HexStack
                             HexImageImporter.cs  orchestrates the three
Assets/Dev_/Editor/          BoardPaintTool.cs    "Paint From Image" section (modified)
```

**Runtime-assembly, not `Editor/`.** Putting the mapper behind an editor-only assembly
would block the runtime canvas from ever reusing it, which the level-editor design
explicitly calls for: *"When the runtime canvas lands, both drive the same core."*

### Data flow

```
Texture2D ──┐
            ├─→ HexImageSampler ──→ Color per cell
board cells ┘                          │
                                       ▼
                            PaletteMatcher ──→ colourId | Background
                                       │
                                       ▼  (Background: no stack, cell left empty)
                            StackBuilder(seed) ──→ HexStack
                                       │
                                       ▼
                     List<StackData> ──→ BoardStacks.starts   (single Undo group)
```

---

## 4. Sampling

Each cell's world position is mapped into image UV space through the board's world
bounding box, computed from the cells themselves. The board's aspect is preserved: the
image is fitted (letterboxed), never stretched, so a square image on a wide board leaves
margins rather than distorting the picture.

**Cells vote on a palette index; they do not average colours.** For each cell, take a
small ring of sample points across the hex's footprint, match *each* to the palette, and
use the most frequent result.

Averaging is wrong for this input. A hex straddling the boundary between two solid
colours averages to a third colour that appears nowhere in the source, and pixel art is
all boundaries. Voting always returns a colour that is actually present.

A tie is broken by the sample nearest the hex centre.

---

## 5. Palette matching

Distance is weighted Euclidean RGB, weights `(2, 4, 3)`, which approximates perceived
difference far better than raw RGB at negligible cost.

**Corrected 2026-08-28.** This section originally said to match against
`HexColorConfig.Entry.tint`, on the reasoning that a material's colour may live under any
property name. The difficulty was real; the conclusion was wrong.

**The tint is an editor swatch, and nobody kept it in sync with the materials.** Entry 7
is named *Black* with a tint of `#464646`, a grey — but its material draws `#432D24`, a
brown. Matching on tints picks colours the board does not show, and an imported picture
comes out in the wrong palette. Measured on a real portrait: 39% of the board resolved to
"Black" and rendered brown, with no readable face.

So matching resolves the **material's** colour via `PaletteMatcher.DisplayColourOf`:
`_Colour_1` first (this project's `ChipGradientEffect`), then `_BaseColor`, `_Color`,
`_MainColor`, `_Tint`, then the first colour property the shader declares, and only then
the tint, for an entry with no material at all. `PaletteMatcher.ResolveColours` does this
once per import rather than per sample.

Anything else reading palette colours should go through the same helper. The tints are
decoration.

**Allow-list.** Each palette index can be excluded per import. A level that should read
in three colours matches against three, instead of scattering near-misses across all
eight.

**Background.** A cell is background — and gets **no stack at all** — when the sampled
pixel's alpha is below `backgroundAlpha`, or when its distance to `backgroundColor`
is below `backgroundTolerance`. Both default off; alpha is the usual route for pixel art
on transparency.

Known limitation. The palette has no skin tone. Before the correction above, hair
(`#FDBD0F`) and skin (`#F8C871`) both collapsed onto Yellow and the face vanished into the
hair. Matching on rendered colours separates them — skin now resolves to *White* — but a
grey-white face is a workaround, not a likeness. One entry near `#F0C08A` fixes it
outright. Set the **material's `_Colour_1`**, not the tint, or matching will not see it.

---

## 6. Stack generation

`StackBuilder` takes the matched `colourId` and a seeded RNG and returns a `HexStack`
satisfying every invariant in §2 simultaneously.

**Algorithm.**

1. Pick the top run count from `topRunCounts` (default `[6, 9]`).
2. `budget = maxStackHeight − topCount`.
3. While `budget > 0` and the stack has fewer than `maxColoursPerStack` runs: emit a
   filler run of `1..min(HexStack.MaxAuthored, budget)` hexes, in a colour drawn from the
   allowed set **excluding the colour of the run directly above it**; subtract from
   `budget`.
4. Reverse into bottom-first order and return.

`maxStackHeight` is a ceiling, not a target. A stack that reaches the 3-run limit with
budget left over simply stops — 15 is the most a cell may hold, not the amount it must.
Filler is skipped entirely when `budget` reaches 0, which a top run of 9 with
`maxStackHeight` 9 would produce; the result is a legal single-colour stack.

**Invariants**, all checkable and all worth checking:

- `Height ≤ maxStackHeight` (15)
- `SegmentCount ≤ maxColoursPerStack` (3)
- every `count` in `1..HexStack.MaxAuthored` (1..9)
- no two adjacent segments share a `colourId`
- the last segment's colour is the sampled image colour
- the last segment's count is one of `topRunCounts`

The exclusion rule in step 3 is not cosmetic. Without it `Append` merges the filler into
the top run, producing a run above 9 that the game treats as already popped.

### 6.1 Determinism

`HexGrid.CellSet` is a `HashSet`, whose iteration order is not guaranteed. A single RNG
consumed cell by cell would therefore hand different stacks to different cells between
runs, and "same seed, same result" would quietly be false.

So the RNG is **seeded per cell** from `(seed, coord.q, coord.r)` rather than drawn from
one shared sequence. Each cell's filler depends only on its own coordinate, so the result
is identical regardless of iteration order, and editing one cell by hand never shifts
another. Cells are also written to `starts` in a sorted order, so the serialized list is
stable and scene diffs stay readable.

**A consequence to be aware of, not a bug:** when a top run pops, the filler beneath is
revealed and the picture changes. Random filler means it degrades to noise on the first
merge. If the image should survive play, set the allow-list so filler is a single dark
colour and the picture decays into a silhouette instead. This design exposes the choice
rather than making it.

---

## 7. Configuration

Serialized on `HexaGlideBoardAdapter`, so an import is repeatable and survives a domain
reload — a plain editor-window field would not.

| Field | Default | Meaning |
| --- | --- | --- |
| `sourceImage` | none | the `Texture2D` to read |
| `maxStackHeight` | 15 | hexes per cell, total |
| `maxColoursPerStack` | 3 | runs per cell |
| `topRunCounts` | `[6, 9]` | allowed counts for the image run |
| `allowedColours` | all | palette indices matching may use |
| `backgroundAlpha` | 0.5 | below this alpha, no stack |
| `backgroundColor` / `backgroundTolerance` | off | colour-keyed background |
| `seed` | 20260828 | filler RNG; 0 means time-based |
| | | *(see §6.1 — the seed is combined per cell, not consumed in sequence)* |
| `samplesPerCell` | 7 | votes per cell |

---

## 8. Failure handling

Every one of these reports what to do, and none writes a partial board.

- **`Texture2D.isReadable == false`.** The failure this will actually hit. `GetPixels`
  throws on a normally-imported texture. Detected before any work, with a one-click fix
  that sets `isReadable` on the importer and retries.
- **Non-power-of-two or compressed formats** are fine once readable; no constraint on
  size or aspect.
- **No cells** — the grid has not been built. Refuse, and point at
  `HexGrid.EnsureBuilt()`.
- **Empty `allowedColours`** — refuse; every cell would be background.
- **Every cell resolves to background** — refuse rather than silently clearing the board.
  This is what a wrong `backgroundAlpha` looks like, and clearing the board is
  destructive.
- **Apply is one `Undo.RecordObject` group** on `BoardStacks`, so a bad import is one
  Ctrl+Z. `starts` is replaced wholesale, not merged.

---

## 9. What this does not do

**Saving levels.** `HexaGlideLevel` is a separate subsystem, already planned in
`HexaGlide-LevelEditor-Design.md` §3 and §6, with two decisions recorded there that stand:
the belt is never saved but re-derived by `HexShapes.BeltLoop`, and belt entry is stored
as a `HexCoord` rather than an index.

One requirement for that design falls out of this one and should not be lost:

> **A level must store the resulting stacks, not merely the image and its settings.**
> Bilawal hand-corrects the board after importing. A level that regenerated itself from
> the image on load would discard every one of those edits. The image and this
> configuration belong in the level as *provenance* — enough to deliberately re-run an
> import — but the authored stacks are the truth.

Also out: preview window, dithering or error diffusion, automatic palette extension,
and any change to board shape.

---

## 9a. Board size, learned in testing

The importer reproduces the image onto whatever cells exist, so the board's cell count
*is* the picture's resolution. This is the first thing to check when an import looks wrong.

A source that is itself a hex mosaic ~30 tiles across carries roughly 700 tiles of detail.
Onto a radius-4 board of 61 cells that is an 11:1 reduction, and no import setting recovers
it — the result is honest mush. The same image on a radius-15 board of 721 cells reads
clearly.

| radius | cells |
| --- | --- |
| 4 | 61 |
| 10 | 331 |
| 15 | 721 |

Two things follow, and neither is obvious:

- **`BoardCamera` already solves the framing.** It fits every board and belt cell corner
  into `viewportRect`, so a bigger board renders smaller tiles in the same screen area —
  "more tiles, scaled down" needs no new feature. It is off by default so it never fights a
  hand-tuned camera; run **HexaGlide > Debug > Auto-Frame Camera (one shot)**.
- **Keep picture stacks short.** 721 cells at 15 tall is ~10,800 disc objects. The picture
  is only the *top* disc, so `Max Stack Height` of 1-3 gives the same image at a fraction of
  the cost. Also set `BoardStacks.showCounts = false`: a number stamped on every one of 663
  tiles buries the image.

---

## 10. Verification

There is no test assembly for `Assembly-CSharp`, and this project has a history of test
runs reporting zero tests as success. So verification is explicit rather than implied:

1. Run the importer across every cell and assert all six invariants in §6, reporting
   counts — not a spot check.
2. Confirm cell count in equals stacks out, minus background cells.
3. Confirm determinism: the same seed and image produce an identical `starts` list.
4. Render the board to a PNG and compare it against the source image by eye. Appearance
   is directly checkable via `Camera.Render()`, so "it looks right" is a real check here,
   not something to hand off.

Invariant breaches are the dangerous class: an oversized run or a merged filler looks
fine on screen and surfaces later as a level the deck cannot supply.

---

## 11. Open

- The palette cannot currently separate a skin tone from an amber (§5). Bilawal adds
  entries if the art needs them; each new entry is a new *playable* colour and changes
  how the deck generates.
- Top-run counts of 6 and 9 leave rooms of 4 and 1. Whether that produces a level the
  deck can actually supply is a playtest question, and interacts with the open deck
  generation bias — the generator currently picks a colour uniformly regardless of how
  many rooms exist.
