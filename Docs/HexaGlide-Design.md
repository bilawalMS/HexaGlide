# HexaGlide — Game Design

> **Status:** implemented and playing. Rules below describe the game as it actually runs,
> revised 2026-08-27 after playtesting.
> **Deliverable:** a complete playable game.
> **Engine:** Unity 6000.3.5f2, URP, portrait.

> **Four rules changed during implementation**, each because playing it showed the
> original read worse. They are recorded here rather than as exceptions elsewhere:
>
> | Was | Now |
> | --- | --- |
> | A stack is one colour | A stack is ordered **coloured runs**; the number shown is the **top run's** |
> | A rider does one delivery, then parks | A rider **never stops**, firing at whatever it passes for a whole orbit |
> | A stack reaching 10 pops and empties the cell | The **run** pops, revealing whatever was beneath |
> | The deck loops forever | The designer authors the **opening 9**, then supply is **generated from the board** |
>
> Both the multi-colour and never-stop changes are reversible in code:
> `GameRules.matching`, `GameRules.popping` and `GameRules.oneDeliveryPerRide`.

---

## 1. What the game is

A stack of coloured hexes rides a conveyor belt around the outside of a hex board.
As it passes a stack whose top run is its own colour, it fires hexes onto it.
A board stack that reaches **10** pops and disappears.

Clear every stack off the board to win. Jam all 5 tray slots and you lose.

```
   tap a stack at the bottom
              |
              v
          [ RIDE ]  <----------------------+
              |                            |
    first same-colour stack                |
              |                            |
          [ THROW ]  -- stack hits 10 --> POP
              |                            |
        +-----+-----+                      |
        |           |                      |
     empty?     leftovers?                 |
        |           |                      |
      GONE      [ TRAY ] -- you tap it ----+
```

---

## 2. Screen layout (portrait)

| Zone | What it is |
| --- | --- |
| **Grid** | Hex cells, arbitrary shape. Some start with stacks on them. |
| **Belt** | A hexagonal conveyor ringing the grid. Animated chevrons sell the motion. |
| **Waiting tray** | 5 hex slots in the middle, between grid and deck. Parking for leftover riders. |
| **Deck** | 9 stacks in a 3x3 layout at the bottom. Front row reads as next-playable. |
| **Counter** | `x/5` — how many riders are parked in the tray. The danger meter. |

**Win:** clear every stack off the grid.  **Lose:** all 5 tray slots fill up.

---

## 3. Rules

### Stacks
- A stack is an ordered list of **coloured runs**, bottom first — "2 red, 3 green,
  1 yellow" is one stack of six hexes. A single-colour stack is just one run.
- The number drawn on a stack is its **top run's** count, not its total. The top run is
  what a rider meets, so it is the number that matters.
- A run holds **1 to 10**; reaching 10 pops it.
- Board cells hold stacks. Cleared cells become empty and **stay empty forever**.

### Riding
- Tap a stack in the deck, and it hops onto the belt and rides.
- **Every rider joins the belt at the same fixed point** (bottom of the ring) and always
  travels the same direction. The player does not aim.
- **A rider never stops.** It keeps moving and fires as it goes, so one lap can feed
  several different stacks. It only leaves the belt when it empties or its orbit ends.
- A rider matches on the **top run** of a board stack. As its own top run empties, the
  colour beneath becomes what it is hunting for.
- Player skill is *which* stack to send and *when* — because every pop reshapes the
  board and changes what the next rider will meet first.

### Reach — what a rider can see
- From its position on the belt, a rider fires along a **straight hex line inward**.
- It can only hit the **first stack on that line**. Stacks behind it are blocked.
- Consequence: **the board peels from the outside in.** A buried stack becomes
  reachable only once the stack in front of it clears.
- This is what makes grid shape and colour placement strategic rather than decorative.

```
        belt
         v
       [ R ][ a ][ b ][ c ]
             \____________/
        R fires down the line and hits 'a'.
        'b' and 'c' are blocked until 'a' clears.
```

### Targeting
- Travelling the belt, the rider stops at the **first same-colour stack it can reach**.
- No cleverness. It does not look ahead for a better fit or compare options.
- **Empty cells are never a target.** A rider can only ever add to an existing stack
  of its own colour. New stacks are never created during play.

### Throwing
- The rider stops next to that stack and throws in as many hexes as fit,
  **never going over 10**:

```
thrown = min(rider count, 10 - stack count)
```

- Hexes fly across as individual projectiles, one at a time.

### After the throw
- Rider **empty** — it disappears.
- Rider has **hexes left when its orbit ends** — it moves into the **waiting tray**. Tap
  it to send it out again.
- Rider completes a **full lap with no match** — it also goes to the tray.

### Popping
- A **run** reaching **10** pops and clears. Whatever was under it is revealed and
  becomes the new top; a stack only empties its cell when its last run goes.
- The run leaves one hex at a time, bottom of the run upward, rather than blinking out.

### The deck — 3 columns, front row tappable
- The deck is **3 columns of 3**. Only the **front stack of each column** can be tapped,
  so the player has **3 real choices** per turn and can see 2 moves ahead per column.
- Tapping a column's front stack promotes that column and pulls the next stack off
  the deck into the back of it.

```
SUPPLY:  G4  B2  G6  B9  G1  G7  B3  G4  B2 | then generated from the board
         \_________________________________/
                          |
     [ G4 ][ B2 ][ G6 ]   <- tappable, and the FIRST authored cards
     [ B9 ][ G1 ][ G7 ]
     [ B3 ][ G4 ][ B2 ]   <- refilled from behind
```

### Supply
- The designer authors the **opening 9** explicitly — those are the cards dealt at the
  start, in the order written, with entry 0 tappable first. Deck order is the designer's
  main difficulty dial. See *Level design*.
- Authored cards are dealt **exactly as written** — never adjusted. They are the
  designer's opening, and the one part of supply that is deliberately hand-placed.
- **Everything after them is built from the board**:
  - the colour is one currently **on top** of some stack, because a colour buried under
    another run cannot be delivered into yet;
  - the count **exactly fills** the room left in one of those stacks
    (`room = 10 − count`), so the send pops a run and empties the rider together.
- Built per draw, not once, so supply tracks the board as it changes: a board of 9s
  deals 1s, and the moment a 2 appears it deals an 8.
- The reason is one rule, not two: a rider that cannot empty is not a harder card, it is
  a rider that rides a lap, parks, and takes a tray slot out of play permanently. Supply
  is endless, so a level is never lost on running out of hexes, only on jamming the tray.

### Stuck riders
- A rider parked in the tray whose colours are **all gone from the board** vanishes for
  free and releases its slot. Levels can never become unwinnable this way.

### Winning
- **Every stack cleared off the grid** — level won.
- No timer. No move limit.

### Losing
- All **5 tray slots full** — jammed — game over.

---

## 4. Worked examples

| Rider has | Stack at | Room | Throws | Result |
| --- | --- | --- | --- | --- |
| 3 | 2 | 8 | 3 | Stack goes to 5. No pop. Rider empty, gone. |
| 9 | 4 | 6 | 6 | Stack hits **10, POP**. Rider has 3 left, goes to tray. |
| 3 | 7 | 3 | 3 | Stack hits **10, POP**. Rider empty, gone. |
| 9 | 9 | 1 | 1 | Stack hits **10, POP**. Rider has 8 left, goes to tray. |
| 5 | no match | — | 0 | Full lap, nothing found, goes to tray. |

---

## 5. What this means for level design

These rules have consequences that levels must respect.

**A rider only empties cleanly if the first matching stack it meets has enough room.**
`room = 10 - count`. So a 9-hex rider needs a stack sitting at 1 or less.

**High boards grind, low boards flow.**
A board of all 9s gives every rider room for exactly 1. Each send pops one stack and
returns the rider to the tray with one fewer hex. That is still progress — a 9-hex
rider will clear 9 stacks across 9 sends — but the tray stays permanently loaded and
the level plays slowly and tensely.

A board with a **spread of counts** (2s, 4s, 7s alongside 9s) lets riders empty in one
go, keeps the tray clear, and plays fast and loose.

**Difficulty levers, roughly in order of strength:**

| Lever | Effect |
| --- | --- |
| Starting counts | All-high is a tense grind. Mixed flows. The single biggest lever. |
| Number of colours | More colours means a rider passes more non-matching stacks before finding its own. |
| Colour placement | Scattering one colour around the ring changes which stack a rider meets first. |
| Grid shape | Controls how much of the board actually touches the belt. |
| Stack count | Total work to clear. |

**Viable win strategy to design against:** let the tray fill to 4, then stop tapping the
hand and only re-send parked riders. Each send guarantees a pop and the tray never
reaches 5. Levels should not be trivially beaten this way — mixed counts and multiple
colours are what stop it.

---

## 6. Reference measurements

From `Assets/HexaGlide-2026-08-24-...webm` (12s, 30fps, 410x718 portrait), traced frame
by frame. Tuning targets, not gospel.

| What | Value |
| --- | --- |
| Board size | **61 cells**, flat-top, hexagon radius 4 |
| Belt | **30 positions**, counter-clockwise |
| Full belt lap | **~4.5 seconds** (brown rider, 3.00s to 7.50s, counter-clockwise) |
| Starting board | 24 green stacks all sitting at 9 |
| Hand | 9 stacks, 3x3 |
| Tray | 5 slots |
| Pop threshold | 10 |

Observed throwing, which confirms the partial-fill rule:

```
 9.35s   rider brown 6   |  board brown 4
 9.55s   rider brown 5   |  board brown 5     <- threw 1
 9.45s   rider blue  9   |  board blue  2
 9.75s   rider blue  9   |  board blue  3     <- threw 1
10.05s   rider blue  6   |  board blue  4     <- threw more
```

Observed popping: green cells read `10`, flash white, and the cluster visibly shrinks
between 4.20s and 4.60s.

> **One intentional departure from the reference.** The video also shows riders creating
> *new* stacks on empty cells — blue appearing where green had been. HexaGlide does not
> do this. Empty cells stay empty. See Targeting.

---

## 7. Art assets

| Asset | Notes |
| --- | --- |
| **Colour materials** | `Assets/Art/Material/0-red` … `9-pink`, ten as of 2026-08-28. A level uses a subset. The colour that renders is the material's **`_Colour_1`** (`ChipGradientEffect`), *not* `HexColorConfig.Entry.tint` — the tint is a stale editor swatch and the two disagree. |
| **Cell.prefab** | `Assets/Art/Prefab/Cell.prefab` — one empty board cell. |
| **Hexes.prefab** | `Assets/Art/Prefab/Hexes.prefab` — one hex disc with a TMP count label on top. |
| **Cell.mat / DeadCell.mat** | Board cell and belt materials. |
| Mesh | `Assets/Art/Model/hexa_025.fbx` — flat-top, 2.129 x 0.250 x 1.932. |

Measured from the authored mesh: circumradius **1.1155**, disc thickness **0.25**.
Both are read off the prefabs at build time, so rescaling the art needs no code change.

---

## 7a. Sound

Added 2026-08-28. Every sound lives in one asset, for the same reason the animation
timings do: audio is retuned far more often than logic, and retuning it should not mean
editing a component in a scene.

| Piece | Where |
| --- | --- |
| `SoundConfig` | `Assets/Configs/SoundConfig.asset` — the clips and levels |
| `GameSound` | component on `Board`, the only thing that touches an `AudioSource` |

**Four events**, each a `Cue` with a clip **list**, volume, pitch and pitch jitter:

| Cue | Fires |
| --- | --- |
| `click` | a tap that is accepted — `SendFromHand` / `SendFromTray`, after the checks, so a tap that cannot send stays silent |
| `stackToBelt` | the stack arcing onto the belt — hooked in `Launch`, which both the hand and the tray board through |
| `hexShot` | one hex leaving a rider, in `FlyHex` |
| `merge` | a run popping, in `MergeAway` |

Three decisions worth not re-litigating:

- **Clips is a list, not one field.** A throw fires hex after hex, so a single shot sample
  becomes obvious within seconds. Several clips plus a little pitch jitter is what stops it
  sounding mechanical. One clip in the list behaves exactly like a single-clip field.
- **Merge plays once per merge, not once per hex.** `MergeOne` runs per disc on a 0.05s
  stagger; a sound there fires nine times in half a second.
- **An empty clip list is deliberately silent**, which is how the overlap between `click`
  and `stackToBelt` is settled — they fire at the same instant on a successful tap, so fill
  in whichever you want and leave the other empty. No code change either way.

Audio cannot break the game: no config, no clips, or no component at all is silence.

---

## 8. Tools to build

### Grid Maker (editor tool)

Author levels without hand-placing objects.

- Draw **any grid shape**, not just the diamond in the reference
- Paint per-cell starting stacks: colour and count
- Choose which colours the level uses
- Save and load a level as data

---

## 9. Still to tune

- [ ] Belt speed and lap time (reference: ~4.5s)
- [ ] Throw cadence — how fast hexes fly across, one by one
- [ ] How many colours per level, and how difficulty ramps across the level set
- [ ] What the player sees on win and on loss
- [ ] Whether the hand's 9 slots show upcoming stacks in a fixed order or purely random

---

*Design owner: Bilawal Baig · Studio: Mindstorm*
