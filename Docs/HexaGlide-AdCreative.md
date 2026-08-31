# HexaGlide — Ad Creative & Capture

*Written 2026-08-31. Status: **in use**. Companion to `HexaGlide-Design.md` (the rules).*

How the playable-ad capture rig works: the on-screen hand, recording and replaying a run,
the score indicators, and getting frames out of Unity with alpha.

---

## 1. Two scenes, and they are not interchangeable

| Scene | What it is |
| --- | --- |
| `Assets/Scenes/Gameplay.unity` | the game |
| `Assets/Scenes/Gameplay 1.unity` | **the ad creative** — this is the one being worked on |

The ad scene carries the same `Board` (`HexaGlideGame`, `GameSound`, `GameScore`,
`BoardDeck`, `BoardStacks`) plus:

- `Recorder` — `ReplayManager`
- `Canvas/Hand` — `MouseCreative`, the hand sprite
- `Canvas/Square` — `SpriteClickColor`, the indicator sprites

Everything ad-specific lives in `Assets/AdCreative/`. It depends on `HexaGlide`; **nothing
in `Assets/Dev_/` depends on it**, so the game still builds with the whole folder deleted.

---

## 2. Recording and replaying a run

`ReplayManager` writes mouse position and clicks per frame to JSON in `Assets/Replays/`,
then plays them back so a captured run re-renders identically.

**Record.** Mode = Record (or the Start Recording button in Play mode), play the level,
stop. The file is saved and imported as a `TextAsset`.

**Playback.** Mode = Playback, drag the `.json` into `PlaybackSource`, enter Play mode.

### The part that is easy to get wrong

**Playback feeds the cursor and the game by two separate routes, and both are needed.**

- The **hand sprite** reads `ReplayManager`'s static accessors (`GetMousePosition`,
  `GetMouseButtonDown`, `GetMousePressed`, `GetRightMouseButtonDown`).
- The **game** reads `HexaGlide.TapInput`, which knows nothing about `ReplayManager`.

Wire only the first and replay *looks* broken in a very specific way: the hand glides
correctly over a board that never receives a click. The fix is a seam on the game side —
`TapInput.TapSource`, a `static Func<Vector2?>` returning the screen point of a press on
the frame it happens and null otherwise. `ReplayManager.InstallTapSource` assigns it on
entering playback; `ClearTapSource` removes it on **every** exit (Stop Playback, Start
Recording, `OnDestroy`).

While it is set the device is ignored completely, so nobody can disturb a capture by
touching the real mouse. **Leaving it installed kills live input** — it reports "no tap"
for ever — which is why every exit path clears it.

Ordering is already right: `ReplayManager` is `[DefaultExecutionOrder(-500)]`, so the
frame's recorded values are in place before `TapInput` asks for them.

### Known limitation

Recordings store **raw screen pixels**; `ReplayData` carries no resolution. Record and play
back at the same Game-view size, or the taps land in the wrong place while the hand still
looks roughly right.

---

## 3. Indicator sprites

`SpriteClickColor` drives two sprites — green while the mouse is held, and green just
after the score moves, red when idle. The score half subscribes to `GameScore.Changed`
rather than polling a label, so it reacts on the exact frame a merge scores.

It falls back to watching a `TMP_Text` if no `GameScore` is assigned, which is only there
so a scene wired before the score system existed keeps working.

---

## 4. Capturing frames with alpha

Unity Recorder 5.1.7. The rig renders `Main Camera` into
`Assets/New Render Texture.renderTexture` (1080×1920, `R16G16B16A16_UNorm`).

**The camera's background colour alpha must be 0.** This is the setting that catches
everyone: clear flags `Solid Color` and post-processing off are both necessary but not
sufficient — an opaque clear colour writes alpha 1 over the whole frame and there is
nothing transparent to save.

Verified on this project: with background alpha 1 the output is 0% transparent; with it at
0, 46.5% of the frame is fully transparent and the rest fully opaque.

**HDR is not the problem here.** The URP asset has HDR on at 32-bit precision, which uses
a packed format with no alpha channel and normally breaks this. It made no measurable
difference — because post-processing is off, URP renders straight into the ARGB target and
never allocates that buffer. Leave HDR alone.

Watch out for `Editor/HexaGlideSetup.cs`, which sets the camera background from a stored
value: re-running it puts the opaque colour back.

There are **no partial-alpha pixels**, because the render texture's anti-aliasing is None.
Raise it to 2× or 4× if soft edges are wanted in the matte.

### Which output format

Read out of the installed Recorder rather than assumed:

| Output | Alpha | Audio |
| --- | --- | --- |
| Image sequence, PNG / EXR | yes | no (use a second Audio recorder) |
| Movie — MP4 (H.264) | **no** | yes |
| Movie — WebM (VP8) | yes | yes |
| Movie — ProRes 4444 / 4444 XQ | yes | yes |
| Movie — ProRes 422 and below | no | yes |
| GIF | yes | no |

**Alpha and audio in one file: WebM or ProRes 4444.** ProRes 4444 is the right handoff to
After Effects or Premiere, which read its alpha natively; WebM is much smaller but its
alpha is poorly supported by editors. For an editing pipeline the most robust route is
still a PNG sequence plus a separate Audio recorder (WAV) in the same session — Recorder
runs several recorders at once, so both come from one take, in sync.

`Include Alpha` stays greyed out while the recorder's Source is `Game View`. Use
`Targeted Camera` or `Render Texture Asset`.

Audio is enabled project-wide (`m_DisableAudio: 0`). `SoundConfig` currently has clips for
`hexShot`, `merge` and `stackCleared`; the remaining cues are silent until clips are added.
