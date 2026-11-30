
using TMPro;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Each label has what the viewer's preferences say, a line each, with Tacview's names and no units, like Tacview's.
    /// The flight data is worked out from the frames around the clock, so it's the same for every kind of recording. A
    /// label's text is rebuilt once per frame pair, one label a frame, since each rebuild makes a new text mesh.
    /// Positions in compact recordings are in whole metres, so what's worked out from them is averaged over 2 seconds, like
    /// Tacview does.
    /// </remarks>
    public partial class TV_Player
    {
        #region LABEL TEXTS

        private const string _UNOCCUPIED = "Unoccupied";
        private const float _DATA_WINDOW = 1f; // Seconds to either side, as Tacview.
        private const float _KNOTS = 1.943844f; // From m/s.
        private const float _FEET = 3.28084f; // From metres.
        private const float _FEET_PER_MINUTE = 196.8504f; // From m/s.
        private const float _NAUTICAL_MILE = 1852f; // Metres.
        private const float _GRAVITY = 9.80665f;
        private const float _SEA_LEVEL_SOUND = 340.294f; // m/s.
        private const float _CHARACTER_WIDTH = 0.0051f; // In map units, at the size of the prefab's text.
        private const float _LINE_HEIGHT = 0.0098f;
        private const float _PANEL_PADDING = 0.008f;
        private const int _LEAST_WIDTH = 8; // Characters.
        private const float _SLOW = 15f; // m/s. Below it, angles mean nothing.
        private const float _STRAIGHT = 0.5f; // Degrees a second. Below it, there's no turn to have a radius.
        private const float _MAX_ACCELERATION = 400f; // m/s². Beyond it, it's a teleport.
        private const float _POUNDS = 2.204623f; // From kg.
        private const int _ANY_LABEL = (TV_Preferences._BANDIT_DISTANCE << 1) - 1 | TV_Preferences._FUEL | TV_Preferences._HEALTH;
        private const int _ANY_DATA = _ANY_LABEL & ~(TV_Preferences._PILOT | TV_Preferences._CALLSIGN);
        private const int _ANY_MOTION = TV_Preferences._VERTICAL_SPEED | TV_Preferences._ANGLE_OF_ATTACK | TV_Preferences._G_FORCE | TV_Preferences._TURN_RATE | TV_Preferences._TURN_RADIUS;

        private int _shown = TV_Preferences._DEFAULT; // The viewer's preferences, a bit each.
        private float[] _speeds;
        private float[] _verticalGs; // Null when the recording has none.
        private float[] _fuels; // Parts of a full tank. NaN where it isn't known, and none at all in older recordings.
        private float[] _healths; // From 0 to 1, like the fuels.
        private float[] _fullFuels; // In kg, 0 where it isn't known.
        private float _seaLevel;
        private int[] _labelPairs = new int[0]; // The frame pair each label's text is for.
        private Transform[] _labelPanels = new Transform[0];
        private Transform[] _labelTextPlaces = new Transform[0];
        private Renderer[] _labelPanelRenderers = new Renderer[0];
        private Vector2[] _labelSizes = new Vector2[0]; // Characters and lines each panel is sized for.
        private int _labelCursor;

        // The text being put together.
        private string _labelText = "";
        private int _labelLines;
        private int _labelWidest;

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetShown(int settings)
        {
            if (settings == _shown) return;
            bool hadLabels = ShowsLabels();
            _shown = settings;
            ApplyLines();
            if (!_isLoaded) return;
            int count = _labelPairs.Length;
            for (int i = 0; i < count; i++) _labelPairs[i] = _UNWRITTEN;
            for (int i = 0; i < _vehicleCount; i++)
                if (_visible[i] && _labels[i])
                {
                    if (ShowsLabels()) SetLabelText(i);
                    if (hadLabels != ShowsLabels()) _labels[i].gameObject.SetActive(ShowsLabels());
                }
            if (ShowsLabels()) UpdateEnabled();
            if (!_isPlaying) ApplyTime(); // Labels that were off are somewhere else.
        }

        private bool ShowsLabels() => (_shown & _ANY_LABEL) != 0;

        private const int _UNWRITTEN = -2; // Not any pair.

        /// <summary>Rebuilds the text of the next label that's out of date, if there is one.</summary>
        private void UpdateNextLabel()
        {
            int n = _vehicleCount;
            int stamp = (_shown & _ANY_DATA) != 0 ? _pair : 0;
            for (int step = 0; step < n; step++)
            {
                _labelCursor = _labelCursor + 1 < n ? _labelCursor + 1 : 0;
                int i = _labelCursor;
                if (!_visible[i] || _labelPairs[i] == stamp) continue;
                SetLabelText(i);
                return;
            }
        }

        private void SetLabelText(int vehicle)
        {
            TextMeshPro text = _labelTexts[vehicle];
            _labelPairs[vehicle] = (_shown & _ANY_DATA) != 0 ? _pair : 0;
            _labelPilots[vehicle] = _currentPilots[vehicle];
            if (!text) return;

            _labelText = "";
            _labelLines = 0;
            _labelWidest = _LEAST_WIDTH;
            if ((_shown & TV_Preferences._PILOT) != 0)
            {
                string pilot = _currentPilots[vehicle];
                AddLabelLine(string.IsNullOrEmpty(pilot) ? _UNOCCUPIED : pilot);
            }
            if ((_shown & TV_Preferences._CALLSIGN) != 0) AddLabelLine(_callsigns[vehicle] + "  " + _vehicleTypes[vehicle]);
            if (_pair >= 0 && (_shown & _ANY_DATA) != 0) AddFlightData(vehicle);
            text.text = _labelText;

            // The panel is about as big as the text needs. Udon can't ask the text itself.
            Transform panel = _labelPanels[vehicle];
            Vector2 size = new Vector2(_labelWidest, _labelLines);
            if (!panel || _labelSizes[vehicle] == size) return;
            _labelSizes[vehicle] = size;
            float height = _labelLines * _LINE_HEIGHT + _PANEL_PADDING;
            Vector3 middle = new Vector3(0f, height * 0.5f, 0f);
            panel.localScale = new Vector3(_labelWidest * _CHARACTER_WIDTH + _PANEL_PADDING, height, 1f);
            panel.localPosition = middle + new Vector3(0f, 0f, 0.0005f);
            if (_labelTextPlaces[vehicle]) _labelTextPlaces[vehicle].localPosition = middle;
        }

        private void AddLabelLine(string line)
        {
            _labelText = _labelLines > 0 ? _labelText + "\n" + line : line;
            _labelLines++;
            if (line.Length > _labelWidest) _labelWidest = line.Length;
        }

        /// <summary>A line for each thing that's on, in the preferences' order.</summary>
        private void AddFlightData(int vehicle)
        {
            int shown = _shown;
            int slot = _pair * _vehicleCount + vehicle;
            Vector3 here = _positions[slot];
            float airSpeed = _speeds[slot];
            float altitude = here.y - _seaLevel;

            // The standard atmosphere.
            float kelvin = Mathf.Max(288.15f - 0.0065f * altitude, 216.65f);
            float mach = airSpeed / (20.0468f * Mathf.Sqrt(kelvin));
            if ((shown & (TV_Preferences._IAS | TV_Preferences._CAS)) != 0)
            {
                // What an airspeed indicator shows without errors of its own, which is the calibrated airspeed.
                string calibrated = (CalibratedAirspeed(mach, altitude) * _KNOTS).ToString("0");
                if ((shown & TV_Preferences._IAS) != 0) AddLabelLine("IAS " + calibrated);
                if ((shown & TV_Preferences._CAS) != 0) AddLabelLine("CAS " + calibrated);
            }
            if ((shown & TV_Preferences._TAS) != 0) AddLabelLine("TAS " + (airSpeed * _KNOTS).ToString("0"));
            if ((shown & TV_Preferences._MACH) != 0) AddLabelLine("Mach " + mach.ToString("0.00"));
            if ((shown & _ANY_MOTION) != 0) AddMotion(vehicle, slot, here);

            // Per weight, so as heights: what the speed, the height and both are worth.
            float kinetic = airSpeed * airSpeed / (2f * _GRAVITY);
            if ((shown & TV_Preferences._KINETIC_ENERGY) != 0) AddLabelLine("KE " + (kinetic * _FEET).ToString("0"));
            if ((shown & TV_Preferences._POTENTIAL_ENERGY) != 0) AddLabelLine("PE " + (altitude * _FEET).ToString("0"));
            if ((shown & TV_Preferences._SPECIFIC_ENERGY) != 0) AddLabelLine("SE " + ((altitude + kinetic) * _FEET).ToString("0"));
            if ((shown & TV_Preferences._FUEL) != 0) AddFuel(vehicle, slot);
            if ((shown & TV_Preferences._HEALTH) != 0) AddHealth(slot);
            if ((shown & TV_Preferences._BANDIT_DISTANCE) == 0) return;
            float distance = BanditDistance(vehicle, here);
            AddLabelLine("DTB " + (distance >= 0f ? (distance / _NAUTICAL_MILE).ToString("0.0") : "–"));
        }

        /// <summary>In pounds, as Tacview shows it, or percent where a full tank's weight isn't known. Nothing where the fuel isn't.</summary>
        private void AddFuel(int vehicle, int slot)
        {
            if (slot >= _fuels.Length) return;
            float fuel = _fuels[slot];
            if (float.IsNaN(fuel)) return;
            float full = _fullFuels[vehicle];
            AddLabelLine(full > 0f ? "Fuel " + (fuel * full * _POUNDS).ToString("0") : "Fuel " + (fuel * 100f).ToString("0") + "%");
        }

        /// <summary>In percent, and only 0% when there's none left. Nothing where it isn't known.</summary>
        private void AddHealth(int slot)
        {
            if (slot >= _healths.Length) return;
            float health = _healths[slot];
            if (float.IsNaN(health)) return;
            float percent = health * 100f;
            if (percent > 0f && percent < 1f) percent = 1f;
            AddLabelLine("HP " + percent.ToString("0") + "%");
        }

        private void AddMotion(int vehicle, int slot, Vector3 here)
        {
            int shown = _shown;
            int n = _vehicleCount;
            int last = _frameCount - 1;
            int now = _pair;
            float time = _frameTimes[now];
            int before = now;
            while (before > 0 && time - _frameTimes[before] < _DATA_WINDOW) before--;
            int after = now;
            while (after < last && _frameTimes[after] - time < _DATA_WINDOW) after++;

            float spanBefore = time - _frameTimes[before];
            float spanAfter = _frameTimes[after] - time;
            Vector3 velocityBefore = spanBefore > 0f ? (here - _positions[before * n + vehicle]) / spanBefore : Vector3.zero;
            Vector3 velocityAfter = spanAfter > 0f ? (_positions[after * n + vehicle] - here) / spanAfter : velocityBefore;
            if (spanBefore <= 0f) velocityBefore = velocityAfter;
            float span = (spanBefore + spanAfter) * 0.5f;
            Vector3 acceleration = span > 0f ? (velocityAfter - velocityBefore) / span : Vector3.zero;
            if (acceleration.sqrMagnitude > _MAX_ACCELERATION * _MAX_ACCELERATION)
            {
                acceleration = Vector3.zero;
                velocityBefore = velocityAfter;
            }
            Vector3 velocity = (velocityBefore + velocityAfter) * 0.5f;
            float speed = velocity.magnitude;
            if ((shown & TV_Preferences._VERTICAL_SPEED) != 0) AddLabelLine("VS " + (velocity.y * _FEET_PER_MINUTE).ToString("+0;-0;0"));

            // Parked, these lines stay, so a label doesn't change its size.
            bool flying = speed >= _SLOW;
            Quaternion rotation = _rotations[slot];
            if ((shown & TV_Preferences._ANGLE_OF_ATTACK) != 0)
            {
                Vector3 flow = Quaternion.Inverse(rotation) * velocity;
                AddLabelLine("AoA " + (flying ? (Mathf.Atan2(-flow.y, flow.z) * Mathf.Rad2Deg).ToString("0.0") : "–"));
            }
            if ((shown & TV_Preferences._G_FORCE) != 0)
            {
                float recordedG = _verticalGs != null ? _verticalGs[slot] : float.NaN;
                float g = float.IsNaN(recordedG) ? Vector3.Dot(acceleration + new Vector3(0f, _GRAVITY, 0f), rotation * Vector3.up) / _GRAVITY : recordedG;
                AddLabelLine("G " + g.ToString("0.0"));
            }
            if ((shown & (TV_Preferences._TURN_RATE | TV_Preferences._TURN_RADIUS)) == 0) return;
            float turn = flying ? Vector3.Cross(velocity, acceleration).magnitude / (speed * speed) : 0f; // rad/s
            float turnDegrees = turn * Mathf.Rad2Deg;
            if ((shown & TV_Preferences._TURN_RATE) != 0) AddLabelLine("TRT " + (flying ? turnDegrees.ToString("0.0") : "–"));
            if ((shown & TV_Preferences._TURN_RADIUS) != 0) AddLabelLine("TRD " + (turnDegrees < _STRAIGHT ? "–" : (speed / turn * _FEET).ToString("0")));
        }

        /// <summary>In m/s, from the Mach number and altitude, with the formula Tacview documents: the pressure the aircraft's speed adds, at sea level's.</summary>
        private static float CalibratedAirspeed(float mach, float altitude)
        {
            float pressure = altitude < 11000f ? Mathf.Pow(1f - 2.25577e-5f * altitude, 5.25588f) : 0.223361f * Mathf.Exp((11000f - altitude) / 6341.62f); // Of sea level's.
            float added = pressure * (Mathf.Pow(1f + 0.2f * mach * mach, 3.5f) - 1f);
            return _SEA_LEVEL_SOUND * Mathf.Sqrt(5f * (Mathf.Pow(added + 1f, 2f / 7f) - 1f));
        }

        /// <summary>To the nearest aircraft of another side that's there and alive, or -1 if there's none.</summary>
        private float BanditDistance(int vehicle, Vector3 here)
        {
            int n = _vehicleCount;
            int row = _pair * n;
            float nearest = float.PositiveInfinity;
            string side = _colorNames[vehicle];
            for (int i = 0; i < n; i++)
            {
                if (_colorNames[i] == side || !_present[i] || _planeAlpha[i] <= 0f) continue;
                nearest = Mathf.Min(nearest, (_positions[row + i] - here).sqrMagnitude);
            }
            return float.IsInfinity(nearest) ? -1f : Mathf.Sqrt(nearest);
        }

        #endregion // LABEL TEXTS
    }
}
