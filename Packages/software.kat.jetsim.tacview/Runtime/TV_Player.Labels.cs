
using TMPro;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Each label has the aircraft's callsign, type and pilot, and what it's doing, like Tacview's. The flight data is worked
    /// out from the frames around the clock, so it's the same for every kind of recording. A label's text is rebuilt once
    /// per frame pair, one label a frame, since each rebuild makes a new text mesh.
    /// Positions in compact recordings are in whole metres, so what's worked out from them is averaged over 2 seconds, like Tacview does.
    /// </remarks>
    public partial class TV_Player
    {
        #region LABEL TEXTS

        private const string _UNOCCUPIED = "Unoccupied";
        private const float _DATA_WINDOW = 1f; // Seconds to either side, as Tacview.
        private const float _KNOTS = 1.943844f; // From m/s.
        private const float _FEET = 3.28084f; // From metres.
        private const float _FEET_PER_MINUTE = 196.8504f; // From m/s.
        private const float _GRAVITY = 9.80665f;
        private const float _CHARACTER_WIDTH = 0.0051f; // In map units, at the size of the prefab's text.
        private const float _PANEL_PADDING = 0.01f;
        private const float _SLOW = 15f; // m/s. Below it, angles mean nothing.
        private const float _STRAIGHT = 0.5f; // Degrees a second. Below it, there's no turn to have a radius.
        private const float _MAX_ACCELERATION = 400f; // m/s². Beyond it, it's a teleport.

        private float[] _speeds;
        private float[] _verticalGs; // Null when the recording has none.
        private float _seaLevel;
        private int[] _labelPairs = new int[0]; // The frame pair each label's text is for.
        private Transform[] _labelPanels = new Transform[0];
        private Renderer[] _labelPanelRenderers = new Renderer[0];
        private Vector3[] _labelPanelSizes = new Vector3[0];
        private bool[] _labelSized = new bool[0]; // Whether the panel fits the names.
        private int _labelCursor;

        /// <summary>Rebuilds the text of the next label that's out of date, if there is one.</summary>
        private void UpdateNextLabel()
        {
            int n = _vehicleCount;
            int stamp = showFlightData ? _pair : 0;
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
            _labelPairs[vehicle] = showFlightData ? _pair : 0;
            TextMeshPro text = _labelTexts[vehicle];
            if (!text) return;
            string pilot = _currentPilots[vehicle];
            string shownPilot = string.IsNullOrEmpty(pilot) ? _UNOCCUPIED : pilot;
            string header = "<b>" + _callsigns[vehicle] + "</b>  " + _vehicleTypes[vehicle] + "\n" + shownPilot;
            text.text = _pair < 0 || !showFlightData ? header : header + "\n" + FlightData(vehicle);
            if (_labelPilots[vehicle] == pilot && _labelSized[vehicle]) return;

            // The panel is about as wide as the names need, and no narrower than the prefab's. Udon can't ask the text itself.
            _labelPilots[vehicle] = pilot;
            _labelSized[vehicle] = true;
            Transform panel = _labelPanels[vehicle];
            if (!panel) return;
            Vector3 size = _labelPanelSizes[vehicle];
            size.x = Mathf.Max(size.x, Mathf.Max(_callsigns[vehicle].Length + _vehicleTypes[vehicle].Length + 2, shownPilot.Length) * _CHARACTER_WIDTH + _PANEL_PADDING);
            panel.localScale = size;
        }

        private string FlightData(int vehicle)
        {
            int n = _vehicleCount;
            int last = _frameCount - 1;
            int now = _pair;
            float time = _frameTimes[now];
            int before = now;
            while (before > 0 && time - _frameTimes[before] < _DATA_WINDOW) before--;
            int after = now;
            while (after < last && _frameTimes[after] - time < _DATA_WINDOW) after++;

            int slot = now * n + vehicle;
            Vector3 here = _positions[slot];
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
            float airSpeed = _speeds[slot];
            float altitude = here.y - _seaLevel;

            // The speed of sound in the standard atmosphere.
            float kelvin = Mathf.Max(288.15f - 0.0065f * altitude, 216.65f);
            float mach = airSpeed / (20.0468f * Mathf.Sqrt(kelvin));
            float energy = altitude + airSpeed * airSpeed / (2f * _GRAVITY);

            string text = "TAS " + (airSpeed * _KNOTS).ToString("0") + " kts  M " + mach.ToString("0.00")
                + "\nVS " + (velocity.y * _FEET_PER_MINUTE).ToString("+0;-0;0") + " ft/min";

            Quaternion rotation = _rotations[slot];
            if (speed < _SLOW) return text + "\nEM " + (energy * _FEET).ToString("0") + " ft";

            Vector3 flow = Quaternion.Inverse(rotation) * velocity;
            float angleOfAttack = Mathf.Atan2(-flow.y, flow.z) * Mathf.Rad2Deg;
            float recordedG = _verticalGs != null ? _verticalGs[slot] : float.NaN;
            float g = float.IsNaN(recordedG) ? Vector3.Dot(acceleration + new Vector3(0f, _GRAVITY, 0f), rotation * Vector3.up) / _GRAVITY : recordedG;
            float turn = Vector3.Cross(velocity, acceleration).magnitude / (speed * speed); // rad/s
            float turnDegrees = turn * Mathf.Rad2Deg;
            return text + "\nAoA " + angleOfAttack.ToString("0.0") + "°  G " + g.ToString("0.0")
                + "\nTRT " + turnDegrees.ToString("0.0") + "°/s  TRD " + (turnDegrees < _STRAIGHT ? "–" : (speed / turn * _FEET).ToString("0") + " ft")
                + "\nEM " + (energy * _FEET).ToString("0") + " ft";
        }

        #endregion // LABEL TEXTS
    }
}
