# HexaGlide — Levels & Grid Maker

> Companion to `HexaGlide-Design.md`. That file holds the rules; this one holds how
> levels are made.

---

## 1. What a level actually is

A level is pure data. No hand-placed objects in a scene.

| Part | Authored? | What it is |
| --- | --- | --- |
| **Shape** | yes | Which hex cells exist. Any shape. A list of coordinates. |
| **Start** | yes | Per cell: an ordered list of coloured runs, bottom first, or empty |
| **Colours** | yes | Which of the 8 colours this level uses |
| **Deck** | yes | Ordered stacks, and the **whole** supply. The first `HandSize` are the opening deal; the rest is filled by *Top Up* so the deck exactly clears the board. |
| **Entry & direction** | yes | Where riders join the belt, and which way it runs |
| **Belt** | **derived** | Generated from the shape. Never drawn by hand. |
| **Speeds** | yes | Belt lap and throw cadence — on the `AnimationConfig` asset, not the scene |

### The reference board, measured

| | |
| --- | --- |
| Orientation | Flat-top |
| Shape | Hexagon, radius 4 |
| Board cells | **61** |
| Belt positions | **30** |
| Direction | Counter-clockwise (chevrons point up on the right, down on the left) |

---

## 2. Coordinates

Hex cells use **axial coordinates** `(q, r)`, lying in the XZ plane with +Y up.

**Orientation is FLAT-TOP.** Measured off the reference, not guessed: the column step
is 35.4px and the within-column step is 39.2px, a ratio of **1.107**. Flat-top predicts
1.155, pointy-top predicts 0.866. Cells therefore have a flat edge top and bottom and a
vertex left and right, and they stack directly above one another within a column.

Note the board's *silhouette* is rotated 30 degrees from its cells: flat-top cells
arranged in a hexagon produce a diamond outline with a point at the top and bottom.
That is exactly what the reference shows.

The six directions, in order, are the standard axial neighbours. The belt and the reach
lines both depend on this ordering, so it is fixed once and shared.

---

## 3. The belt is generated, not drawn

The designer draws the grid. The belt wraps it automatically.

```
1. G = the set of cells the designer drew
2. R = every cell touching G from outside that is not itself in G
3. keep only the OUTER boundary component (ignore holes inside the shape)
4. walk R into a single ordered loop
5. mark one position as the entry, and a direction
```

Result: any grid shape gets a correct belt for free. Change the shape, the belt
re-generates.

**Holes.** If the designer draws a shape with a hole in the middle, the hole's inner
ring is discarded — riders only travel the outside. Cells facing only a hole are
unreachable, and validation will flag them.

---

## 4. Reach lines

From each belt position, a rider fires along **straight hex lines inward**.

```
for each belt cell b:
    for each of the 6 directions d:
        if (b + d) is inside the grid:
            that is an inward line
            walk b+d, b+2d, b+3d ... and take the FIRST occupied cell
            that cell is what this line can hit
```

A belt cell typically has **1 to 3 inward lines**. A rider stops if *any* of its lines
hits a stack of its own colour. If two lines both match, it takes the **nearer** one.

Because only the first stack on a line can be hit, **the board peels from the outside
in.** This is the single most important thing to hold in mind when designing a grid.

---

## 5. Level data asset

Stored as a `ScriptableObject` so levels are assets you can duplicate and version.

```
HexaGlideLevel
    id                  string
    displayName         string

    cells               [ (q, r) ]
    starts              [ (q, r, [ (colourId, count) ]) ]   // runs, bottom first
    colours             [ colourId ]              // subset of the 8

    deck                [ [ (colourId, count) ] ] // first 9 are the opening deal
    beltEntryIndex      int
    beltDirection       CW | CCW

    beltSpeed           float                     // reference: full lap ~4.5s
    throwCadence        float                     // seconds between flying hexes
```

### Text format (optional, for fast authoring)

The same data can be written as plain text, which is quicker to type, easy to diff, and
easy to generate in bulk:

```
colours: G=green B=blue
deck:    G4 B2 G6 B9 G1 G7 B3
belt:    entry=S dir=CCW speed=4.5

 .  .  G9 G9 .
 .  G9 B4 G9 .
 .  .  G9 .  .
```

`.` is a cell that exists but is empty. A blank is no cell at all.

---

## 6. Grid Maker — editor tool

`Window > HexaGlide > Grid Maker`

### Panels

| Panel | Does what |
| --- | --- |
| **Canvas** | A hex grid you click. Toggles a cell on or off. This is the shape. |
| **Paint** | Pick a colour swatch and a count, then click cells to stamp stacks. Plus eyedropper and eraser. |
| **Palette** | The 8 colours. Tick which ones this level uses. |
| **Deck** | The ordered list. Add, reorder, delete, edit runs. Marks where the opening deal ends and generation takes over. |
| **Belt preview** | Overlays the generated ring, the entry marker, and a direction arrow. Updates live as you draw. |
| **Reach preview** | Hover any belt position to light up its inward lines and show exactly what a rider would hit from there. |
| **Validate** | Runs the checks below and reports problems. |

### Validation checks

| Check | Why | Built? |
| --- | --- | --- |
| Deck not empty when set to loop | An empty looping deck deadlocks | yes |
| Board has a colour to generate from | Nothing to draw against otherwise | yes |
| Fewer authored cards than the opening deal | Says how many will be generated instead | yes |
| A deck colour is not on the board | Those riders can only ever park | yes |
| Every colour on the board also appears in the deck | Only meaningful when looping — generation draws from the board by construction | yes |
| Every stack is reachable at some point during the peel | An unreachable stack makes the level unwinnable | not yet |
| Colours in `starts` are all in the level's colour set | Catches typos | not yet |
| Counts are 1–9 (a 10 would pop instantly) | Catches typos | enforced by the painter |

### Optional: the solver

`AutoPlayer` is the first step of this: it plays the level by itself, badly on purpose,
so a level it can win is comfortably winnable. It also sets `Application.runInBackground`
while running, since the Editor otherwise pauses Play mode whenever it loses focus.

**Play** is deterministic outright: the deck is a fixed list by the time the level runs,
entry and direction are fixed, and targeting takes the first match. A level's outcome
depends only on the player's sequence of choices, and there are just 3 choices per turn.
Nothing is rolled while playing.

**Authoring** has one die: `BoardDeck.deckShuffleSeed` decides the order and sizes of the
*built* cards, so a deck does not read as blocks of one colour at one size. A fixed seed
means rebuilding the same board gives the same deck, which is what keeps a level
reproducible; 0 reshuffles on every rebuild and gives that up. (The old
`BoardDeck.randomSeed` and the runtime generator it drove were removed on 2026-08-31 — this
seed replaces neither, it only orders a deck that is already exact.)

That means a search can *prove* a level is winnable and report the shortest solution.
Worth building once levels get hand-tuned; not needed on day one.

---

## 7. Difficulty dials

In order of strength.

| Dial | Effect |
| --- | --- |
| **Deck sizes** | The strongest by far. Small stacks empty cleanly and vanish. Big stacks on a tight board dump 1 and park in the tray. |
| **Starting counts** | `room = 10 - count`. All-9 boards give every rider room for 1, so they grind. Mixed counts let riders empty in one go. |
| **Deck order** | The deck loops, so the order sets the rhythm. A run of one colour when the board needs another creates real pressure. |
| **Number of colours** | More colours means a rider passes more non-matching stacks before finding its own. |
| **Colour placement** | Because the rider takes the *first* match, where a colour sits around the ring decides which stack it feeds. |
| **Depth of the shape** | Deep boards peel slowly — inner stacks stay blocked for a long time. Thin boards open up fast. |

### The loophole to design against

A player can fill the tray to 4, then stop tapping the hand and only re-send parked
riders. Each send is a guaranteed pop and the tray never reaches 5. It is slow but safe.

Counter it with **mixed counts and several colours**, so a parked rider often finds no
match on its lap and comes straight back without popping anything.

---

## 8. Authoring workflow

```
1. Draw the shape on the canvas
2. Watch the belt generate around it
3. Paint starting stacks (colour + count)
4. Tick the colours the level uses
5. Write the deck
6. Hover belt positions to sanity-check reach
7. Validate
8. Save as a level asset
9. Play it
```

---

## 9. Open items

- [ ] Whether the entry position is authored per level or always the same screen spot
- [ ] Belt speed and throw cadence defaults
- [ ] How many levels in the first set, and the difficulty curve across them
- [ ] Whether the solver ships in v1 or comes later

---

*Design owner: Bilawal Baig · Studio: Mindstorm*
