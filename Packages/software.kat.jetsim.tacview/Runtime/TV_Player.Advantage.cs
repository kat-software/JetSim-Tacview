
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

        private float _pairShare; // How far the clock is from the pair's first frame to its second, from 0 to 1.
        private int[] _labelAdversaries = new int[0]; // Who each label's advantage is against, or -1 when it shows none.
        private float[] _labelPercents = new float[0]; // The whole percent each label's text shows, or NaN for "?% (None)".
        private int _addedAdversary; // The label just put together's.
        private float _addedPercent;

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
            return Standing(_positions[row + other] - _positions[row + vehicle], Nose(row + vehicle), Nose(row + other));
        }

        /// <summary>
        /// The same at the clock's time, between the pair's two frames, as the models are drawn there. It's worked out every
        /// frame, so it's smooth however few frames the recording has.
        /// </summary>
        private float AdvantageNow(int vehicle, int other)
        {
            if (other < 0 || other == vehicle) return float.NaN;
            int n = _vehicleCount;
            int row = _pair * n;
            int next = _pair + 1 < _frameCount ? row + n : row;
            Vector3 line = Vector3.Lerp(_positions[row + other], _positions[next + other], _pairShare)
                - Vector3.Lerp(_positions[row + vehicle], _positions[next + vehicle], _pairShare);
            return Standing(line, NoseNow(row + vehicle, next + vehicle), NoseNow(row + other, next + other));
        }

        /// <summary>From the line to the other one and both noses. NaN with both in one place.</summary>
        private static float Standing(Vector3 line, Vector3 nose, Vector3 theirs)
        {
            if (line.sqrMagnitude < 1e-4f) return float.NaN;
            // Pointing at it, with its nose away from us, so we're at its tail.
            float offensive = Counts(Vector3.Angle(nose, line)) * Counts(Vector3.Angle(theirs, line));
            float defensive = Counts(Vector3.Angle(theirs, -line));
            return offensive - defensive;
        }

        /// <summary>The advantage between two aircraft now, as one number: 1 the first all offensive, -1 the second.</summary>
        /// <remarks>Called by TV_Graph.</remarks>
        internal float _AdvantageBetweenNow(int first, int second) =>
            _isLoaded && _pair >= 0 ? (AdvantageNow(first, second) - AdvantageNow(second, first)) * 0.5f : float.NaN;

        /// <summary>
        /// Every frame, each label's advantage as the aircraft are drawn: its bar moves, and its text is written again as
        /// soon as the whole percent changes. Who it's against is only looked for when the label is written, as that's a
        /// search through every vehicle.
        /// </summary>
        private void UpdateAdvantages()
        {
            if ((_shown & TV_Preferences._ADVANTAGE) == 0) return;
            int n = _vehicleCount;
            for (int i = 0; i < n; i++)
            {
                int other = _labelAdversaries[i];
                if (other < 0 || !_visible[i] || _labelPairs[i] == _UNWRITTEN || i == _slot0 || i == _slot1) continue; // Those are written every frame.
                float advantage = AdvantageNow(i, other);
                bool none = float.IsNaN(advantage);
                float shown = _labelPercents[i];
                if (none != float.IsNaN(shown) || (!none && Percent(advantage) != shown))
                {
                    SetLabelText(i);
                    continue;
                }
                if (none) continue;
                Vector4 bar = _labelAdvantageBars[i];
                float place = Mathf.Clamp(advantage, -1f, 1f);
                if (bar.x == place) continue;
                bar.x = place;
                _labelAdvantageBars[i] = bar;
                ApplyLabel(i);
            }
        }

        /// <summary>As a label shows it. Adding 0 makes a -0 that rounds from just under it 0, so it doesn't read -0%.</summary>
        private static float Percent(float advantage) => Mathf.Round(advantage * 100f) + 0f;

        /// <summary>How much an angle off a nose or a tail counts: all of it near, none from abeam.</summary>
        private static float Counts(float degrees) => Mathf.Clamp01((_ABEAM - degrees) / (_ABEAM - _AIMED));

        private Vector3 Nose(int slot)
        {
            Vector4 turn = _rotations[slot];
            return new Quaternion(turn.x, turn.y, turn.z, turn.w) * Vector3.forward;
        }

        private Vector3 NoseNow(int slot, int nextSlot)
        {
            Vector4 a = _rotations[slot];
            Vector4 b = _rotations[nextSlot];
            return Quaternion.Slerp(new Quaternion(a.x, a.y, a.z, a.w), new Quaternion(b.x, b.y, b.z, b.w), _pairShare) * Vector3.forward;
        }

        /// <summary>
        /// A label's advantage line, over a bar from its middle: how much, below 0 when defensive, then offensive, neutral
        /// or defensive, as in "-40% (Defensive)". With no one to be against, "?% (None)".
        /// </summary>
        private void AddAdvantage(int vehicle)
        {
            int other = AdversaryAt(vehicle, _pair);
            float advantage = AdvantageNow(vehicle, other);
            _addedAdversary = other;
            _addedPercent = float.NaN;
            if (float.IsNaN(advantage))
            {
                AddLabelLine("?% (None)");
                return;
            }
            string state = advantage >= _CLEAR_ADVANTAGE ? "Offensive" : advantage <= -_CLEAR_ADVANTAGE ? "Defensive" : "Neutral";
            _barAdvantage = Mathf.Clamp(advantage, -1f, 1f);
            _barAdvantageLine = _labelLines;
            _addedPercent = Percent(advantage);
            AddBarLine(_addedPercent.ToString("0") + "% (" + state + ")");
        }

        /// <summary>From here on, it's more than neutral.</summary>
        public const float _CLEAR_ADVANTAGE = 0.25f;

        #endregion // ADVANTAGE
    }
}
