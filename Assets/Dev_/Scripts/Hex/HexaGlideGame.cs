using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// The game loop: send a stack, ride the belt, throw, pop, park, win or lose.
    ///
    /// Everything else in the project is a piece of the board or a piece of authoring.
    /// This is the only class that knows the order those pieces act in.
    /// </summary>
    public class HexaGlideGame : MonoBehaviour
    {
        public enum Status { Playing, Won, Lost }

        [Header("Pieces")]
        public HexGrid grid;
        public BoardStacks stacks;
        public BoardDeck deck;
        public PlayerDeck playerDeck;
        public WaitingTray waitingTray;

        [Tooltip("Plays the sound effects. Optional - without one the game is silent.")]
        public GameSound sound;

        [Tooltip("Keeps the score. Optional - without one no score is kept.")]
        public GameScore score;

        [Header("Rules")]
        public GameRules rules = new GameRules();

        [Header("Riding")]
        [Tooltip("Belt cell riders join at. The reference enters at the bottom of the ring.")]
        [Min(0)] public int entryNode = 0;

        [Tooltip("Height riders float above the belt.")]
        public float riderHeight = 0.35f;

        [Tooltip("Smoothing for the ride path. Matches the belt arrows so they agree.")]
        [Min(1)] public int pathSmoothing = 8;

        [Header("Animation")]
        [Tooltip("Every timing, curve and asset the animation uses. Lives in an asset " +
                 "rather than on this component because feel is tuned far more often than " +
                 "logic. Without one, built-in defaults are used.")]
        public AnimationConfig animationConfig;

        AnimationConfig _defaultAnimation;

        /// <summary>
        /// The animation settings in force. Falls back to a throwaway instance carrying the
        /// defaults, so an unassigned config degrades to sensible motion rather than to
        /// zero-length animations that look like nothing is happening.
        /// </summary>
        public AnimationConfig Anim
        {
            get
            {
                if (animationConfig != null) return animationConfig;
                if (_defaultAnimation == null) _defaultAnimation = ScriptableObject.CreateInstance<AnimationConfig>();
                return _defaultAnimation;
            }
        }

        /// <summary>A duration under the master animation speed.</summary>
        public float Scaled(float seconds) => Anim.Scaled(seconds);

        [Header("State")]
        [SerializeField] Status _status = Status.Playing;

        public Status State => _status;
        public GameRules Rules => rules;
        public bool IsPlaying => _status == Status.Playing;

        /// <summary>Raised when the level is won or lost.</summary>
        public event Action<Status> Ended;

        /// <summary>Raised after any board change, so UI can refresh.</summary>
        public event Action Changed;

        BeltPath _path;
        readonly List<Rider> _riders = new List<Rider>();

        /// <summary>
        /// Cells whose pop has been applied to the data but not yet animated, because the
        /// hex that caused it is still in the air.
        ///
        /// A rider fires one hex per belt cell - a shot every
        /// <see cref="AnimationConfig.betweenHexSeconds"/> against a flight that takes far
        /// longer - so several hexes are always airborne at once. Each hex applies its data
        /// change when it is <b>fired</b> and refreshes the stack's visual when it
        /// <b>lands</b>, and those are different moments for different hexes. Without this,
        /// an earlier hex landing after the final hex was fired rebuilds the cell from
        /// already-popped data and wipes the stack off the board, leaving it missing for the
        /// whole of the last hex's flight and reappearing only when the merge spawns its
        /// stand-ins. That is exactly the "stack disappears then comes back as 10" bug.
        /// </summary>
        readonly HashSet<HexCoord> _pendingMerge = new HashSet<HexCoord>();

        /// <summary>
        /// Hexes fired at a cell that have not landed yet.
        ///
        /// The same fire-now, land-later split the set above guards against also froze the
        /// count. A hex is applied to the data when it is fired, so by the time the first
        /// one of a volley lands the data already holds every hex still in the air - the
        /// refresh drew the finished total, and the three that landed after it changed
        /// nothing. The stack jumped 4 -> 7 and then sat there while hexes visibly piled
        /// onto it.
        ///
        /// Counted rather than flagged: several hexes are always airborne at once, so what
        /// the picture has to hide is a number, not a yes/no.
        /// </summary>
        readonly Dictionary<HexCoord, int> _inFlight = new Dictionary<HexCoord, int>();

        /// <summary>
        /// The cell as it looked before a volley's pop erased the run, held for as long as
        /// hexes of that volley are still arriving.
        ///
        /// Trimming the live data works right up until a later hex pops the run: from then
        /// on the data no longer contains the discs the earlier hexes are still flying
        /// towards, and there is nothing left to count up. This is the picture they land
        /// into. Dropped the moment the volley is over, so it can never go stale.
        /// </summary>
        readonly Dictionary<HexCoord, HexStack> _volleyView = new Dictionary<HexCoord, HexStack>();

        public const string RiderRootName = "Riders";

        /// <summary>
        /// Merging hexes live outside the stack roots. They represent discs the data has
        /// already discarded, so a stack rebuild must not sweep them mid-animation.
        /// </summary>
        public const string MergeRootName = "Merging";

        void Awake() => Bind();

        void OnEnable()
        {
            Bind();
            RebuildPath();
        }

        // Every play session starts a clean round: a fresh hand off the deck, an empty
        // tray, no riders left over from whatever the editor was last showing.
        void Start()
        {
            if (Application.isPlaying) Restart();
        }

        void Bind()
        {
            // The grid lives on its own GameObject now, so it is found by search rather
            // than assumed to be a sibling.
            if (grid == null) grid = GetComponentInChildren<HexGrid>();
            if (grid == null) grid = GetComponentInParent<HexGrid>();
#if UNITY_2023_1_OR_NEWER
            if (grid == null) grid = FindFirstObjectByType<HexGrid>();
#else
            if (grid == null) grid = FindObjectOfType<HexGrid>();
#endif

            if (stacks == null) stacks = GetComponent<BoardStacks>();
            if (deck == null) deck = GetComponent<BoardDeck>();
            if (playerDeck == null) playerDeck = GetComponentInChildren<PlayerDeck>();
            if (waitingTray == null) waitingTray = GetComponentInChildren<WaitingTray>();

            if (sound == null) sound = GetComponent<GameSound>();
            if (sound == null) sound = GetComponentInChildren<GameSound>();

            if (score == null) score = GetComponent<GameScore>();
            if (score == null) score = GetComponentInChildren<GameScore>();

            // The deck animates at the game's pace, not its own, so the config goes across
            // rather than the deck keeping a separate copy of the timings.
            if (playerDeck != null) playerDeck.anim = Anim;
        }

        // ------------------------------------------------------------------
        // Setup
        // ------------------------------------------------------------------

        [ContextMenu("Rebuild Path")]
        public void RebuildPath()
        {
            if (grid == null) return;
            _path = BeltPath.FromGrid(grid, riderHeight, pathSmoothing);
        }

        /// <summary>Deal a fresh hand, empty the tray, and start playing.</summary>
        [ContextMenu("Restart")]
        public void Restart()
        {
            Bind();
            RebuildPath();

            ClearRiders();
            _pendingMerge.Clear();
            _inFlight.Clear();
            _volleyView.Clear();
            waitingTray?.Clear();
            playerDeck?.Deal();

            score?.ResetScore();

            _status = Status.Playing;
            Changed?.Invoke();
        }

        // ------------------------------------------------------------------
        // Sending
        // ------------------------------------------------------------------

        /// <summary>
        /// Send the front stack of a hand column. The column promotes and refills behind it.
        /// </summary>
        public bool SendFromHand(int column)
        {
            if (!IsPlaying || playerDeck == null) return false;

            // Where it hops on from, read before Take promotes the column and the slot
            // stops meaning what it did.
            Vector3 from = playerDeck.transform.TransformPoint(playerDeck.PositionOf(column, 0));

            HexStack cargo = playerDeck.Take(column);
            if (cargo == null || cargo.IsEmpty) return false;

            // After the checks, so a tap that cannot send stays silent.
            if (sound != null) sound.PlayClick();

            Launch(cargo, from);
            return true;
        }

        /// <summary>
        /// Send a parked rider round again. This is free - it costs no hand card - and is
        /// deliberately so, being the loophole levels are designed against.
        /// </summary>
        public bool SendFromTray(int slot)
        {
            if (!IsPlaying || waitingTray == null) return false;

            Vector3 from = waitingTray.transform.TransformPoint(waitingTray.PositionOf(slot));

            HexStack cargo = waitingTray.Take(slot);
            if (cargo == null || cargo.IsEmpty) return false;

            // After the checks, so a tap on an empty slot stays silent. Launch adds the
            // pour sound, so a tray tap is heard the same way a hand tap is.
            if (sound != null) sound.PlayClick();

            Launch(cargo, from);
            return true;
        }

        void Launch(HexStack cargo, Vector3 from)
        {
            if (_path == null || !_path.IsValid) RebuildPath();
            if (_path == null || !_path.IsValid) return;

            // Here rather than in the callers: both the hand and the tray board through
            // Launch, and the sound belongs to the arc, not to which slot it came from.
            if (sound != null) sound.PlayStackToBelt();

            Transform root = StackView.Root(transform, RiderRootName);

            var go = new GameObject($"Rider [{cargo}]");
            go.transform.SetParent(root, false);
            go.transform.position = from;

            var rider = go.AddComponent<Rider>();
            rider.Finished += OnRiderFinished;

            BuildRiderVisual(go.transform, cargo);

            rider.Launch(this, cargo, _path, _path.DistanceOfNode(entryNode), from);
            _riders.Add(rider);
        }

        void BuildRiderVisual(Transform parent, HexStack cargo)
        {
            if (grid == null || grid.hexPrefab == null) return;
            if (!StackView.TryMeasure(null, grid.hexPrefab, 0f, grid.discGap,
                                      out StackView.Metrics metrics)) return;

            StackView.Build(cargo, parent, grid.hexPrefab, grid.colours, metrics);
        }

        /// <summary>Redraw a rider after its cargo changed.</summary>
        void RefreshRiderVisual(Rider rider)
        {
            if (rider == null) return;
            StackView.ClearChildren(rider.transform);
            if (rider.Cargo != null && !rider.Cargo.IsEmpty)
                BuildRiderVisual(rider.transform, rider.Cargo);
        }

        // ------------------------------------------------------------------
        // Resolution
        // ------------------------------------------------------------------

        /// <summary>
        /// Called by a rider as it passes each belt cell. Finds a target from there and,
        /// if there is one, throws into it.
        ///
        /// The rider asks rather than deciding, so the board is read at the moment of the
        /// throw - a stack that popped while this rider was in flight is correctly gone.
        /// </summary>
        /// <summary>
        /// Fire a single hex from a rider at whatever the current belt cell reaches.
        ///
        /// Returns immediately: the data change is applied now and the flight animates
        /// afterwards, so the rider is never blocked waiting for its own hex to land. That
        /// is what lets it keep moving and feed several stacks in one lap.
        /// </summary>
        public bool TryFireOne(Rider rider, int beltNode, out HexCoord fed)
        {
            fed = default;
            if (!IsPlaying || grid == null || stacks == null || rider == null) return false;
            if (rider.Cargo == null || !rider.Cargo.TryTop(out StackSegment top)) return false;

            HexCoord beltCell = BeltCellAt(beltNode);

            if (!BoardRules.TryFindTarget(beltCell, grid.CellSet, stacks, top.colourId, rules,
                                          out HexCoord targetCoord, out int direction)) return false;
            if (!stacks.TryGet(targetCoord, out StackData target)) return false;
            if (!BoardRules.TryFindRunIndex(target.stack, top.colourId, rules, out int runIndex)) return false;

            float thickness = (grid.hexThickness > 0.0001f ? grid.hexThickness : 0.25f)
                            + grid.discGap;
            Vector3 muzzle = rider.MuzzlePoint(thickness);

            // What the stack looks like now, captured before the pop erases it. The merge
            // animation has to show hexes the data has already thrown away.
            bool topRun = runIndex == target.stack.segments.Count - 1;
            var before = new List<int>(target.stack.Discs());

            // Taken before the data moves, and only for the first hex of a volley: this is
            // the cell as the player last saw it, which is what the hexes now in the air
            // have to land onto one at a time.
            HexStack opening = _inFlight.ContainsKey(targetCoord) ? null : target.stack.Clone();

            // Applied before the flight, not after: the rider's stack visibly shrinks as it
            // fires, and two shots in quick succession cannot both claim the same room.
            if (!BoardRules.ApplyOne(rider.Cargo, target, runIndex, stacks, rules,
                                     out bool popped, out bool emptied)) return false;

            // Committed only now the shot is real - a refused ApplyOne would otherwise
            // leave a snapshot behind with no arrivals coming to clear it.
            if (opening != null) _volleyView[targetCoord] = opening;

            // The hex is spoken for in the data but not on screen yet. Held back from the
            // drawn stack until it lands, so the count climbs with the arrivals.
            _inFlight[targetCoord] = InFlight(targetCoord) + 1;
            if (_volleyView.TryGetValue(targetCoord, out HexStack volley))
                GrowVolleyView(volley, runIndex, top.colourId);

            RefreshRiderVisual(rider);

            List<int> merging = null;
            int mergeFrom = 0;

            // Only when the run that popped was the top one. With AnyRun matching a buried
            // run can pop, and the hexes that vanish are not the ones on top - rather than
            // animate the wrong discs, that case simply clears instantly.
            if ((popped || emptied) && topRun)
            {
                var after = new List<int>();
                if (stacks.TryGet(targetCoord, out StackData remaining) && !remaining.IsEmpty)
                    after.AddRange(remaining.stack.Discs());

                var full = new List<int>(before) { top.colourId };
                mergeFrom = after.Count;

                if (full.Count > mergeFrom)
                    merging = full.GetRange(mergeFrom, full.Count - mergeFrom);
            }

            // The pop is in the data from here on, but must not reach the screen until the
            // hex that caused it arrives. Anything else landing on this cell meanwhile
            // leaves the discs alone.
            if (merging != null && merging.Count > 0) _pendingMerge.Add(targetCoord);

            List<HexCoord> line = BoardRules.LineTo(beltCell, direction, targetCoord);
            StartCoroutine(FlyHex(top.colourId, muzzle, Waypoints(line, before.Count),
                                  targetCoord, merging, mergeFrom, emptied));

            fed = targetCoord;
            return true;
        }

        /// <summary>
        /// Add the hex just fired to the picture the volley is landing into, in the run it
        /// was actually aimed at.
        ///
        /// By index, not on top: under <see cref="MatchMode.AnyRun"/> a rider can feed a run
        /// buried under another, and appending would grow the wrong band. Falls back to
        /// appending if the indices have drifted - a pop mid-volley removes a run from the
        /// data without touching this copy - which is the top-run case anyway.
        /// </summary>
        static void GrowVolleyView(HexStack view, int runIndex, int colourId)
        {
            if (view?.segments == null) return;

            if (runIndex >= 0 && runIndex < view.segments.Count
                && view.segments[runIndex].colourId == colourId)
            {
                StackSegment run = view.segments[runIndex];
                run.count++;
                view.segments[runIndex] = run;
                return;
            }

            view.Append(new StackSegment(colourId, 1));
        }

        /// <summary>How many hexes fired at a cell have not landed yet.</summary>
        int InFlight(HexCoord coord) => _inFlight.TryGetValue(coord, out int n) ? n : 0;

        /// <summary>
        /// Book one arrival in. Returns how many of that cell's hexes are still in the air,
        /// which is exactly how many the redrawn stack must leave off the top.
        /// </summary>
        int LandOne(HexCoord coord)
        {
            int left = Mathf.Max(0, InFlight(coord) - 1);

            if (left > 0) { _inFlight[coord] = left; return left; }

            // Volley over: the data and the picture agree again, so the stand-in goes.
            _inFlight.Remove(coord);
            _volleyView.Remove(coord);
            return 0;
        }

        HexCoord BeltCellAt(int node)
        {
            if (grid?.Belt == null || grid.Belt.Count == 0) return default;
            return grid.Belt[((node % grid.Belt.Count) + grid.Belt.Count) % grid.Belt.Count];
        }

        /// <summary>
        /// Fly the throw across, one hex at a time, applying each as it lands.
        ///
        /// The count was fixed when the plan was made, so the animation cannot overfill a
        /// run or land a hex after the pop it caused - the data and the picture advance
        /// together rather than one racing the other.
        /// </summary>
        /// <summary>
        /// One hex crossing the board: tumbling cell by cell along the line it was fired
        /// down, then landing on the stack.
        ///
        /// The board is updated when the hex <i>lands</i>, not when it is fired, so the
        /// count on a stack changes at the moment something visibly hits it.
        /// </summary>
        IEnumerator FlyHex(int colourId, Vector3 from, List<Vector3> waypoints,
                           HexCoord target, List<int> merging, int mergeFrom, bool cleared)
        {
            if (grid == null || grid.hexPrefab == null) yield break;

            Transform root = StackView.Root(transform, RiderRootName);
            GameObject hex = Instantiate(grid.hexPrefab, from, Quaternion.identity, root);
            hex.name = "Thrown Hex";

            Material mat = grid.colours != null ? grid.colours.MaterialFor(colourId) : null;
            if (mat != null) StackView.Recolour(hex, mat);
            StackView.SetLabel(hex, null);   // a hex in flight is one hex, not a count

            // One multiplier over both, so speeding the throw up keeps the rhythm of
            // hop-and-settle rather than turning it into a slide with pauses.
            float speed = Mathf.Max(0.01f, Anim.hexSpeed);

            // Sounded per cell rather than once at launch, so a hex crossing four cells is
            // heard for the whole crossing and a long reach reads as further than a short
            // one. The pitch climbs with each cell, which turns the repeats into a rising
            // run instead of the same sample stuttering.
            yield return HexTween.TumbleAlong(hex.transform, waypoints, Anim.hexHopArc,
                                              Scaled(Anim.hexHopSeconds) / speed, Anim.hexSpinDegrees,
                                              Scaled(Anim.hexCellDwellSeconds) / speed,
                                              step => { if (sound != null) sound.PlayHexShot(step); });

            // Hidden immediately rather than merely destroyed: the thrown hex sits exactly
            // where the merge stand-ins are about to be spawned, and a deferred Destroy
            // would leave it drawing over the top of them for a frame.
            StackView.Discard(hex);

            // Arrived, so it stops being hidden from the count.
            int stillFlying = LandOne(target);

            // This hex is the one that popped the run, so the cell's visual may catch up now
            // - and must, before the stand-ins go in over the top of it.
            bool causesMerge = merging != null && merging.Count > 0;
            if (causesMerge) _pendingMerge.Remove(target);

            Transform hit = null;
            if (stacks != null)
            {
                if (causesMerge)
                {
                    // The pop is the picture now. Draw the post-pop data straight, and let
                    // the stand-ins the merge is about to spawn show what left.
                    //
                    // The in-flight count goes with it. Hexes land in fire order only when
                    // the rider fires them from the same belt cell; from further round the
                    // belt the flights are different lengths and a straggler can arrive
                    // after the hex that popped. Holding discs back from post-pop data on
                    // its behalf would hide discs that are already standing there.
                    _volleyView.Remove(target);
                    _inFlight.Remove(target);
                    hit = stacks.RefreshStack(target);
                }
                else if (_volleyView.TryGetValue(target, out HexStack view))
                {
                    // Everything fired at this cell so far, minus whatever is still in the
                    // air. Held separately from the data because a later hex may already
                    // have popped the run these are landing on.
                    hit = stacks.RefreshStack(target, view, stillFlying);
                }
                else if (!_pendingMerge.Contains(target))
                {
                    hit = stacks.RefreshStack(target, stillFlying);
                }
            }

            if (causesMerge)
            {
                // Not awaited: the merge plays out on its own while riders keep moving and
                // the win check runs. A pop should never stall the belt.
                StartCoroutine(MergeAway(target, merging, mergeFrom, cleared));
            }
            else if (hit != null)
            {
                StartCoroutine(HexTween.Nudge(hit, 0.12f, 0.12f));
            }

            AfterBoardChanged();
        }

        /// <summary>
        /// The merge: a completed run leaves one hex at a time instead of blinking out.
        ///
        /// Stand-in hexes are spawned where the real ones were, because the data has
        /// already dropped them - the stack was rebuilt without them a moment ago. Each
        /// flashes, then shrinks away, and the run empties from the <b>bottom upward</b>,
        /// which reads as the stack collapsing into itself rather than being deleted.
        /// </summary>
        IEnumerator MergeAway(HexCoord coord, List<int> colours, int fromIndex, bool cleared)
        {
            if (grid == null || grid.hexPrefab == null) yield break;

            float lift = stacks != null ? stacks.baseLift : 0f;
            if (!StackView.TryMeasure(grid.cellPrefab, grid.hexPrefab, lift, grid.discGap,
                                      out StackView.Metrics metrics)) yield break;

            Transform root = StackView.Root(transform, MergeRootName);
            Vector3 basePos = grid.Layout.ToWorld(coord);

            for (int i = 0; i < colours.Count; i++)
            {
                GameObject disc = Instantiate(grid.hexPrefab, root);
                disc.name = $"Merging {coord} {i}";
                disc.transform.localPosition = basePos + new Vector3(0f, metrics.YFor(fromIndex + i), 0f);
                disc.transform.localRotation = Quaternion.identity;

                Material mat = grid.colours != null ? grid.colours.MaterialFor(colours[i]) : null;
                if (mat != null) StackView.Recolour(disc, mat);

                // The count stays on the top hex, which is also the last to leave - so the
                // number the run completed on is readable right through the collapse.
                bool top = i == colours.Count - 1;
                StackView.SetLabel(disc, top ? colours.Count.ToString() : null);

                // Lowest hex of the run goes first, so the stack falls in on itself. The
                // index rides along so each pop is pitched a step above the last.
                StartCoroutine(MergeOne(disc, Anim.MergeScaled(Anim.mergeStagger) * (i + 1), i));
            }

            if (!cleared) yield break;

            // Wait out the last disc before sounding the clear, so it reads as the payoff
            // to the run of pops rather than another one inside it. The last disc starts
            // its turn after the full stagger, then flashes and collapses.
            float last = Anim.MergeScaled(Anim.mergeStagger) * colours.Count
                       + Anim.MergeScaled(Anim.mergeFlashSeconds)
                       + Anim.MergeScaled(Anim.mergeShrinkSeconds);

            yield return HexTween.Pause(last);

            if (sound != null) sound.PlayStackCleared();
            if (score != null) score.AddStackCleared();
        }

        /// <summary>
        /// One hex merging: wait its turn, sound, flash, swell, then give way.
        ///
        /// The swell is what stops it reading as a plain scale-down. It grows against the
        /// flash - as if it were about to burst - and the exponential collapse that follows
        /// holds that size before letting go all at once.
        /// </summary>
        IEnumerator MergeOne(GameObject disc, float delay, int step)
        {
            yield return HexTween.Pause(delay);
            if (disc == null) yield break;

            // The config wins if it names one, so a "fast"/"flashy" variant can swap the
            // flash without touching the palette every level shares.
            Material flash = Anim.mergeMaterial != null
                ? Anim.mergeMaterial
                : (grid != null && grid.colours != null ? grid.colours.mergeMaterial : null);
            if (flash != null) StackView.Recolour(disc, flash);

            float hold = Anim.MergeScaled(Anim.mergeFlashSeconds);
            var swollen = Vector3.one * Anim.mergePunchScale;

            if (Anim.mergePunchScale > 1.001f && hold > 0f)
                yield return HexTween.ScaleTo(disc.transform, Vector3.one, swollen, hold,
                                              HexTween.EaseOutExpo);
            else
                yield return HexTween.Pause(hold);

            if (disc == null) yield break;

            // Sounded on the collapse, not when the disc's turn came up. The turn begins a
            // whole flash earlier, so playing it there put every pop ahead of the tile it
            // belonged to and the run read as a detached loop. Tied to the scale, each pop
            // lands with its own tile, and a run of them is what makes the merge sound
            // continuous.
            if (sound != null) sound.PlayMerge(step);
            if (score != null) score.AddMerge(step);

            yield return HexTween.ScaleTo(disc.transform, disc.transform.localScale, Vector3.zero,
                                          Anim.MergeScaled(Anim.mergeShrinkSeconds), HexTween.EaseInExpo);

            if (disc != null) Destroy(disc);
        }

        /// <summary>
        /// The path a thrown hex flies, cell by cell.
        ///
        /// Heights are not constant, and that is the whole point. The final waypoint is the
        /// slot the hex is about to occupy on top of the target stack; every waypoint before
        /// it clears whatever is standing on that cell. Flying the whole line at
        /// <see cref="riderHeight"/> put the hex 0.35 above the board while a full stack
        /// reaches nearly 5, so it passed through the stacks instead of landing on them.
        ///
        /// <paramref name="landingIndex"/> is the stack's height <b>before</b> this hex
        /// lands, which is exactly the index of the slot it will fill. The visible stack is
        /// not rebuilt until the flight ends, so this lands the hex on what is on screen.
        /// </summary>
        List<Vector3> Waypoints(List<HexCoord> line, int landingIndex)
        {
            var points = new List<Vector3>(line == null ? 0 : line.Count);
            if (line == null || line.Count == 0) return points;

            float lift = stacks != null ? stacks.baseLift : 0f;

            // Cruise altitude. A waypoint sits the hex's underside flat on whatever it is
            // passing over, and the hex is tumbling, so its corners sweep below that and cut
            // into the cell. Only the waypoints in transit get it; the landing one has to
            // stay exact or the hex settles above the stack it just joined.
            float cruise = Anim != null ? Mathf.Max(0f, Anim.hexFlightLift) : 0f;

            if (!StackView.TryMeasure(grid.cellPrefab, grid.hexPrefab, lift, grid.discGap,
                                      out StackView.Metrics metrics))
            {
                // Nothing measurable to land on - fly flat rather than not at all.
                foreach (HexCoord c in line)
                    points.Add(grid.WorldOf(c) + new Vector3(0f, riderHeight + cruise, 0f));
                return points;
            }

            for (int i = 0; i < line.Count; i++)
            {
                HexCoord c = line[i];
                float y;

                if (i == line.Count - 1)
                {
                    y = metrics.YFor(Mathf.Max(0, landingIndex));
                }
                else
                {
                    // YFor(height) is where the next disc would sit, so it already clears
                    // the stack standing here by exactly one slot.
                    int standingHeight = 0;
                    if (stacks != null && stacks.TryGet(c, out StackData standing) && standing != null)
                        standingHeight = standing.stack.Height;

                    y = Mathf.Max(riderHeight, metrics.YFor(standingHeight)) + cruise;
                }

                points.Add(grid.WorldOf(c) + new Vector3(0f, y, 0f));
            }

            return points;
        }

        void OnRiderFinished(Rider rider)
        {
            rider.Finished -= OnRiderFinished;
            _riders.Remove(rider);
            StartCoroutine(RetireRider(rider));
        }

        /// <summary>
        /// See a spent rider off: empty ones shrink away, leftovers hop into their tray
        /// slot so it is obvious where they went and why the counter moved.
        /// </summary>
        IEnumerator RetireRider(Rider rider)
        {
            HexStack leftover = rider != null ? rider.Cargo : null;

            if (leftover == null || leftover.IsEmpty)
            {
                if (rider != null)
                    yield return HexTween.ScaleTo(rider.transform, Vector3.one, Vector3.zero,
                                                  Scaled(Anim.leavingSeconds) * 0.6f);

                DestroyRider(rider);
                AfterBoardChanged();
                yield break;
            }

            // The slot has to be reserved before the hop, or two riders retiring at once
            // would animate into the same place.
            int slot = waitingTray != null ? waitingTray.FirstFreeSlot() : -1;
            if (slot < 0 || waitingTray == null)
            {
                DestroyRider(rider);
                End(Status.Lost);
                yield break;
            }

            // Suppressed before parking, so the stack is never drawn at the destination
            // while the rider carrying it is still in the air.
            waitingTray.SuppressSlot(slot);

            if (!waitingTray.Park(leftover))
            {
                waitingTray.RevealSlot(slot);
                DestroyRider(rider);
                End(Status.Lost);
                yield break;
            }

            if (rider != null)
            {
                Vector3 to = waitingTray.transform.TransformPoint(waitingTray.PositionOf(slot));

                // The same pour as boarding, so a stack behaves the same whether it is
                // joining the belt or parking off it - but its own sound, because the tray
                // filling up is bad news and should not sound like setting off.
                if (sound != null) sound.PlayStackToTray();

                yield return StackPour.Play(rider.transform, rider.transform.position, to,
                                            Anim.boardingPour);
            }

            // Reveal before destroying the rider, so there is never a frame with neither.
            Transform parked = waitingTray.RevealSlot(slot);
            DestroyRider(rider);

            // The arrival lands with a little weight, so a filling tray is felt rather
            // than just noticed - it is the danger meter, and the lose condition.
            if (parked != null)
                yield return HexTween.ScaleTo(parked, Vector3.one * Anim.trayLandScale, Vector3.one,
                                              Scaled(Anim.trayLandSeconds), back: true);

            AfterBoardChanged();
        }

        /// <summary>
        /// Housekeeping after anything changes the board: release riders that can no
        /// longer be useful, then test the win condition.
        /// </summary>
        void AfterBoardChanged()
        {
            if (!IsPlaying) return;

            // A parked rider whose colours are all gone vanishes for free and frees its
            // slot. Without this a tray could jam on riders with nowhere to go, and the
            // level would be unwinnable rather than merely hard.
            waitingTray?.ReleaseStuck(BoardRules.ColoursOnBoard(stacks));

            Changed?.Invoke();

            if (stacks == null || stacks.starts == null || stacks.starts.Count == 0)
                End(Status.Won);
        }

        void End(Status status)
        {
            if (!IsPlaying) return;
            _status = status;

            ClearRiders();
            Changed?.Invoke();
            Ended?.Invoke(status);

            Debug.Log($"[HexaGlide] {status}.", this);
        }

        // ------------------------------------------------------------------

        void ClearRiders()
        {
            foreach (Rider r in new List<Rider>(_riders))
            {
                if (r == null) continue;
                r.Finished -= OnRiderFinished;
                DestroyRider(r);
            }
            _riders.Clear();

            StackView.ClearChildren(transform.Find(RiderRootName));

            // Killing riders mid-retire would otherwise strand their slots suppressed,
            // leaving parked stacks that exist in data but are never drawn.
            waitingTray?.RevealAll();
        }

        static void DestroyRider(Rider rider)
        {
            if (rider == null) return;
            if (Application.isPlaying) Destroy(rider.gameObject);
            else DestroyImmediate(rider.gameObject);
        }

        /// <summary>How many riders are in flight. Used by UI and by tests.</summary>
        public int RidersInFlight => _riders.Count;
    }
}
