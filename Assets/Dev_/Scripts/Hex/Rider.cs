using System;
using System.Collections;
using UnityEngine;
using HexKit;

namespace HexaGlide
{
    /// <summary>
    /// A stack riding the belt, firing hexes at whatever it matches as it goes.
    ///
    /// Every rider joins at the same fixed entry and travels the same direction - the
    /// player does not aim. All the skill is in <i>which</i> stack to send and <i>when</i>,
    /// because every pop reshapes what the next rider will meet.
    ///
    /// It never stops. Each hex finds its own target as the rider passes, so one ride can
    /// feed several different stacks, and the rider keeps going until it empties or the
    /// lap runs out. Targets are looked up per shot rather than planned in advance, so a
    /// stack that pops mid-ride correctly stops being one.
    /// </summary>
    public class Rider : MonoBehaviour
    {
        /// <summary>Where a rider ended up.</summary>
        public enum Outcome
        {
            /// <summary>Hopping from the hand or tray onto the belt.</summary>
            Boarding,

            /// <summary>Travelling and firing.</summary>
            Riding,

            /// <summary>Emptied completely. Gone for good.</summary>
            Delivered,

            /// <summary>Lap ran out with hexes still aboard. Needs a tray slot.</summary>
            Leftover,

            /// <summary>Full lap, nothing matched at all. Needs a tray slot.</summary>
            NoMatch,
        }

        public HexStack Cargo { get; private set; }
        public Outcome State { get; private set; } = Outcome.Boarding;

        /// <summary>How many hexes this rider has landed, across every stack it fed.</summary>
        public int Delivered { get; private set; }

        /// <summary>How many distinct stacks it has fed.</summary>
        public int StacksFed { get; private set; }

        /// <summary>Raised once, when the rider stops for good.</summary>
        public event Action<Rider> Finished;

        HexaGlideGame _game;
        BeltPath _path;
        float _distance;
        float _travelled;
        int _lastNode = -1;
        float _nextShotAt;
        HexCoord _lastFedCell;
        bool _hasFed;

        public bool HasFinished => State == Outcome.Delivered || State == Outcome.Leftover
                                                             || State == Outcome.NoMatch;

        /// <summary>
        /// Belt speed in world units per second. Read fresh every frame from the animation
        /// config rather than cached at launch, so tuning the belt dials moves the riders
        /// that are already orbiting instead of only the next one to board.
        /// </summary>
        float BeltSpeed
        {
            get
            {
                if (_game == null || _path == null || !_path.IsValid) return 0f;
                float lap = _game.Anim.BeltLapScaled();
                return lap > 0.01f ? _path.Length / lap : 0f;
            }
        }

        /// <summary>The belt cell the rider is currently alongside.</summary>
        public int CurrentNode => _lastNode;

        /// <summary>Where the rider is on the loop.</summary>
        public float Distance => _distance;

        /// <summary>
        /// Start a ride.
        ///
        /// <paramref name="from"/> is where it hops on from - a hand or tray slot - so the
        /// stack visibly travels from the thing that was tapped rather than appearing on
        /// the belt.
        /// </summary>
        public void Launch(HexaGlideGame game, HexStack cargo, BeltPath path,
                           float startDistance, Vector3 from)
        {
            _game = game;
            Cargo = cargo;
            _path = path;
            _distance = startDistance;
            _travelled = 0f;
            _lastNode = -1;
            _nextShotAt = 0f;
            _hasFed = false;
            State = Outcome.Boarding;

            StartCoroutine(Board(from));
        }

        /// <summary>
        /// The hop from the hand or the tray onto the belt.
        ///
        /// The stack does not travel as a block. Its discs leave one at a time and string
        /// out along a shared arc, turning onto their edges through the middle of it and
        /// piling back up on arrival. Shared with the spent rider parking back into the
        /// tray, so a stack behaves the same whichever way it is travelling.
        /// </summary>
        IEnumerator Board(Vector3 from)
        {
            Vector3 to = BeltPoint();

            PourProfile pour = _game != null ? _game.Anim.boardingPour : null;

            transform.position = from;
            yield return StackPour.Play(transform, from, to, pour);

            State = Outcome.Riding;
        }

        Vector3 BeltPoint()
        {
            if (_path == null || !_path.IsValid) return transform.position;
            _path.Sample(_distance, out Vector3 pos, out _);
            return pos;
        }

        void Update()
        {
            if (State != Outcome.Riding) return;
            if (_path == null || !_path.IsValid) return;

            float speed = BeltSpeed;
            if (speed <= 0f) return;

            // Movement is unconditional. Firing happens alongside it rather than
            // interrupting it, so the belt never visibly stalls.
            float step = speed * Time.deltaTime;
            _distance += step;
            _travelled += step;
            transform.position = BeltPoint();

            if (Cargo == null || Cargo.IsEmpty) { Finish(Outcome.Delivered); return; }

            TryFire();

            if (_travelled >= _path.Length)
                Finish(_hasFed ? Outcome.Leftover : Outcome.NoMatch);
        }

        /// <summary>
        /// Fire one hex if this belt cell reaches a match and the last shot has had time
        /// to clear.
        ///
        /// Checked per belt cell because reach is defined per belt position, and paced by
        /// a cooldown so a fast rider does not empty itself into one stack in a frame.
        /// </summary>
        void TryFire()
        {
            if (_game == null || _path == null || _path.NodeCount == 0) return;
            if (Time.time < _nextShotAt) return;

            int node = NodeAt(_distance);
            bool newCell = node != _lastNode;
            _lastNode = node;

            // One shot per belt cell at most, so passing a stack fires a steady stream
            // rather than a burst from a single position.
            if (!newCell) return;

            if (!_game.TryFireOne(this, node, out HexCoord fed)) return;

            _nextShotAt = Time.time + _game.Scaled(_game.Anim.betweenHexSeconds);
            Delivered++;

            if (!_hasFed || fed != _lastFedCell) StacksFed++;
            _lastFedCell = fed;
            _hasFed = true;

            // The documented rule, kept available: stop after feeding one stack.
            if (_game.Rules != null && _game.Rules.oneDeliveryPerRide && !Cargo.IsEmpty)
                Finish(Outcome.Leftover);
        }

        /// <summary>Which original belt cell a distance corresponds to.</summary>
        int NodeAt(float distance)
        {
            int n = _path.NodeCount;
            if (n == 0) return 0;

            float d = Mathf.Repeat(distance, _path.Length);

            // Node distances ascend, so the node in play is the last one at or before d.
            int best = 0;
            for (int i = 0; i < n; i++)
                if (_path.DistanceOfNode(i) <= d) best = i; else break;

            return best;
        }

        /// <summary>Where a thrown hex leaves from - the top of the rider's own stack.</summary>
        public Vector3 MuzzlePoint(float discThickness)
        {
            int height = Cargo?.Height ?? 0;
            return transform.position + new Vector3(0f, Mathf.Max(0, height - 1) * discThickness, 0f);
        }

        void Finish(Outcome outcome)
        {
            if (HasFinished) return;
            State = outcome;
            Finished?.Invoke(this);
        }

        /// <summary>Stop a rider early, without it counting as a delivery.</summary>
        public void Abort() => Finish(Outcome.NoMatch);
    }
}
