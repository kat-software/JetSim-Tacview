
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Who has the advantage between two aircraft, from where each one points and where the other is, as in a dogfight's
    /// usual picture. Behind the other one and pointing at its tail is offensive. The other one pointing at you is defensive,
    /// whatever you're doing: from behind, head-on or at your side. Anything else, side by side or tail to tail, is neutral.
    /// Each aircraft's is against the other focus slot's, when it's in one, or else the nearest one of another side.
    /// </remarks>
    public partial class TV_Player
    {
        #region ADVANTAGE

        private const float _AIMED = 30f; // Degrees off a nose or a tail that still count all the way.
        private const float _ABEAM = 90f; // And from where they don't count at all.

        /// <summary>
        /// Who an aircraft's advantage is against at a frame: the other focus slot's aircraft, when it's in one and that
        /// has an aircraft, or else the nearest one of another side. -1 for nobody.
        /// </summary>
        private int AdversaryAt(int vehicle, int frame)
        {
            int n = _vehicleCount;
            int other = vehicle == _slot0 ? _slot1 : vehicle == _slot1 ? _slot0 : _NO_TARGET;
            if (other >= 0 && other < n && other != vehicle) return other;
            int row = frame * n;
            string side = _colorNames[vehicle];
            Vector3 here = _positions[row + vehicle];
            int nearest = -1;
            float least = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                if (i == vehicle || _colorNames[i] == side) continue;
                float distance = (_positions[row + i] - here).sqrMagnitude;
                if (distance >= least) continue;
                least = distance;
                nearest = i;
            }
            return nearest;
        }

        /// <summary>
        /// How an aircraft stands against another at a frame: 1 all offensive, 0 neutral, -1 all defensive. NaN with no
        /// other, or with both in one place.
        /// </summary>
        private float AdvantageAt(int vehicle, int other, int frame)
        {
            if (other < 0 || other == vehicle) return float.NaN;
            int row = frame * _vehicleCount;
            Vector3 line = _positions[row + other] - _positions[row + vehicle];
            if (line.sqrMagnitude < 1e-4f) return float.NaN;
            Vector3 nose = Nose(row + vehicle);
            Vector3 theirs = Nose(row + other);
            // Pointing at it, with its nose away from us, so we're at its tail.
            float offensive = Counts(Vector3.Angle(nose, line)) * Counts(Vector3.Angle(theirs, line));
            float defensive = Counts(Vector3.Angle(theirs, -line));
            return offensive - defensive;
        }

        /// <summary>The advantage between two aircraft as one number: 1 the first all offensive, -1 the second.</summary>
        /// <remarks>Called by TV_Graph.</remarks>
        internal float _AdvantageBetween(int first, int second, int frame) =>
            (AdvantageAt(first, second, frame) - AdvantageAt(second, first, frame)) * 0.5f;

        /// <summary>How much an angle off a nose or a tail counts: all of it near, none from abeam.</summary>
        private static float Counts(float degrees) => Mathf.Clamp01((_ABEAM - degrees) / (_ABEAM - _AIMED));

        private Vector3 Nose(int slot)
        {
            Vector4 turn = _rotations[slot];
            return new Quaternion(turn.x, turn.y, turn.z, turn.w) * Vector3.forward;
        }

        /// <summary>
        /// A label's advantage line, over a bar from its middle: how much, below 0 when defensive, then offensive, neutral
        /// or defensive, as in "-40% (Defensive)". With no one to be against, "?% (None)".
        /// </summary>
        private void AddAdvantage(int vehicle)
        {
            float advantage = AdvantageAt(vehicle, AdversaryAt(vehicle, _pair), _pair);
            if (float.IsNaN(advantage))
            {
                AddLabelLine("?% (None)");
                return;
            }
            string state = advantage >= _CLEAR_ADVANTAGE ? "Offensive" : advantage <= -_CLEAR_ADVANTAGE ? "Defensive" : "Neutral";
            _barAdvantage = Mathf.Clamp(advantage, -1f, 1f);
            _barAdvantageLine = _labelLines;
            // Adding 0 makes a -0 that rounds from just under it 0, so it doesn't read -0%.
            AddBarLine((Mathf.Round(advantage * 100f) + 0f).ToString("0") + "% (" + state + ")");
        }

        /// <summary>From here on, it's more than neutral.</summary>
        public const float _CLEAR_ADVANTAGE = 0.25f;

        #endregion // ADVANTAGE
    }
}
