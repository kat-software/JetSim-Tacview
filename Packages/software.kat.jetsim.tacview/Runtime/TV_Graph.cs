
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// A window on the table that plots one value over the recording, a line per aircraft: anything a label can show, or
    /// (KE + PE) / mass, which it starts with, for comparing two aircraft's energy through a fight. In live it follows the
    /// capture as it grows.
    /// </summary>
    /// <remarks>
    /// Only for the local player, and only while it's open: the behaviour starts turned off, and turns itself off again once
    /// the window closes. Like Udonity's graphs, Udon only works out numbers: they go in a float texture, four aircraft to a
    /// row of pixels, and TV_Graph.shader draws every line from it in one pass on a RawImage. The points are evenly apart in
    /// time. Opening it, or picking another value or aircraft, works them all out again, one aircraft a frame. In live, only
    /// the new points are worked out as the capture grows; when there's no room left, every other point goes and they're
    /// twice as far apart, and the oldest go as the capture drops its oldest part.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Graph")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_Graph : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        [SerializeField] private TV_Player player;
        [Tooltip("Seeking goes through these, so a shared replay seeks for everyone, as the timeline does.")]
        [SerializeField] private TV_PlaybackControls controls;
        [Tooltip("The window, off until _OpenGraph opens it. Point its close buttons at _Close.")]
        [SerializeField] private GameObject window;
        [Tooltip("Where the lines go: a RawImage with TV_Graph's material, which gets the data texture.")]
        [SerializeField] private RawImage plot;
        [Tooltip("Moved along the plot to the clock's time.")]
        [SerializeField] private RectTransform cursor;
        [Tooltip("A see-through slider over the plot. Point its On Value Changed at _OnSeek.")]
        [SerializeField] private Slider seekSlider;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI topText;
        [SerializeField] private TextMeshProUGUI bottomText;
        [SerializeField] private TextMeshProUGUI startText;
        [SerializeField] private TextMeshProUGUI endText;
        [Tooltip("Which line is which: each aircraft's name in its line's colour.")]
        [SerializeField] private TextMeshProUGUI legendText;
        [Tooltip("The dropdown with the values and the aircraft, off until its button opens it. Point the button at _Menu.")]
        [SerializeField] private GameObject menu;
        [Tooltip("A check per value, in TV_Player's _GRAPH_ order. Row i's On Click is _Value followed by i.")]
        [SerializeField] private GameObject[] valueChecks = System.Array.Empty<GameObject>();
        [Tooltip("A row per aircraft. Row i's On Click is _Plane followed by i.")]
        [SerializeField] private GameObject[] planeRows = System.Array.Empty<GameObject>();
        [SerializeField] private TextMeshProUGUI[] planeTexts = System.Array.Empty<TextMeshProUGUI>();
        [SerializeField] private GameObject[] planeChecks = System.Array.Empty<GameObject>();
        [SerializeField] private Graphic[] planeSwatches = System.Array.Empty<Graphic>();

        private const int _SAMPLES = 256; // Points a line, about two pixels apart on the chart.
        private const int _PLANES = 16; // Four rows of four channels.
        private const int _ROWS = 5; // And one for what the shader needs to know.
        private const float _LEAST_STEP = 0.1f; // Seconds between points, at most this close.
        private const float _MARGIN = 0.05f; // Of the range, above and below the lines.
        private const int _APPEND_MOST = 8; // New points a frame, in live.
        private const float _UPLOAD_INTERVAL = 0.25f; // Seconds between sending new points to the texture.

        // In TV_Player's _GRAPH_ order.
        private readonly string[] _NAMES = { "(KE + PE) / Mass", "IAS", "TAS", "Mach", "Altitude", "Vertical Speed", "AoA", "G", "Turn Rate", "Turn Radius", "KE", "PE", "SE", "Fuel", "HP", "Distance to Bandit" };
        private readonly string[] _UNITS = { "kJ/kg", "kn", "kn", "", "ft", "ft/min", "°", "g", "°/s", "ft", "ft", "ft", "ft", "%", "%", "nm" };
        private readonly string[] _HEX =
        {
            "59BFFF", "FF7359", "80E666", "FFCC40", "CC80FF", "4CF2D9", "FF8CCC", "F2F2F2",
            "3373FF", "E64033", "40A640", "D9991A", "8C4CD9", "26B2A6", "D94C8C", "999999",
        };
        private readonly string[] _FORMATS = { "0.0", "0", "0", "0.00", "0", "0", "0.0", "0.0", "0.0", "0", "0", "0", "0", "0", "0", "0.0" };

        // A colour each, so two aircraft on the same side can be told apart. TV_Graph.shader has the same, and the aircraft list shows them.
        private readonly Color[] _PALETTE =
        {
            new Color(0.35f, 0.75f, 1f), new Color(1f, 0.45f, 0.35f), new Color(0.5f, 0.9f, 0.4f), new Color(1f, 0.8f, 0.25f),
            new Color(0.8f, 0.5f, 1f), new Color(0.3f, 0.95f, 0.85f), new Color(1f, 0.55f, 0.8f), new Color(0.95f, 0.95f, 0.95f),
            new Color(0.2f, 0.45f, 1f), new Color(0.9f, 0.25f, 0.2f), new Color(0.25f, 0.65f, 0.25f), new Color(0.85f, 0.6f, 0.1f),
            new Color(0.55f, 0.3f, 0.85f), new Color(0.15f, 0.7f, 0.65f), new Color(0.85f, 0.3f, 0.55f), new Color(0.6f, 0.6f, 0.6f),
        };

        private int _value = TV_Player._GRAPH_ENERGY;
        private bool[] _selected = new bool[0];
        private float[] _values = new float[_PLANES * _SAMPLES]; // A row of _SAMPLES per vehicle.
        private Color[] _pixels = new Color[_SAMPLES * _ROWS];
        private Texture2D _texture;
        private int _vehicles;
        private float _start; // The first point's time.
        private float _step; // Seconds between points.
        private int _count; // Points worked out for every selected aircraft.
        private int _next = -1; // The next vehicle to work out when starting over, or -1.
        private float _low = float.PositiveInfinity; // What the lines reach.
        private float _high = float.NegativeInfinity;
        private bool _changed; // Points that aren't in the texture yet.
        private float _uploadWait;
        private bool _live;
        private int _frames; // The recording's, as last looked at, to tell another one apart from live growing.
        private float _first;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void Update()
        {
            if (!window || !window.activeInHierarchy)
            {
                enabled = false;
                return;
            }
            if (_next >= 0) WorkOutNext();
            else Follow();
            _uploadWait -= Time.deltaTime;
            if (_changed && _uploadWait <= 0f) Upload();
            PlaceCursor();
        }

        #endregion // UNITY

        #region UI EVENTS

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _OpenGraph()
        {
            if (!window) return;
            window.SetActive(true);
            Refresh();
            enabled = true;
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Close()
        {
            if (menu) menu.SetActive(false);
            if (window) window.SetActive(false);
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Menu()
        {
            if (menu) menu.SetActive(!menu.activeSelf);
        }

        /// <remarks>Public for a UI slider. Don't call this.</remarks>
        public void _OnSeek()
        {
            if (!seekSlider || _count < 2) return;
            controls.Seek(Mathf.Lerp(_start, LastTime(), seekSlider.value));
        }

        private void ChooseValue(int value)
        {
            if (menu) menu.SetActive(false); // Picked. Aircraft are ticked with it open.
            if (value == _value) return;
            _value = value;
            UpdateChecks();
            StartOver();
        }

        private void TogglePlane(int vehicle)
        {
            if (vehicle >= _selected.Length) return;
            _selected[vehicle] = !_selected[vehicle];
            UpdateChecks();
            StartOver();
        }

        #endregion // UI EVENTS

        #region WORKING OUT

        /// <summary>Opened, or the recording changed: what's in it, and every point again.</summary>
        private void Refresh()
        {
            int vehicles = Mathf.Min(player._GetVehicleCount(), _PLANES);
            if (vehicles != _vehicles || _selected.Length < vehicles)
            {
                // Every aircraft, until some are turned off.
                var selected = new bool[vehicles];
                for (int i = 0; i < vehicles; i++) selected[i] = i >= _selected.Length || _selected[i];
                _selected = selected;
            }
            _vehicles = vehicles;
            int rows = planeRows.Length;
            for (int r = 0; r < rows; r++)
            {
                bool shown = r < vehicles;
                planeRows[r].SetActive(shown);
                if (!shown) continue;
                if (r < planeTexts.Length && planeTexts[r]) planeTexts[r].text = "<noparse>" + player._TargetName(r) + "</noparse>";
                if (r < planeSwatches.Length && planeSwatches[r]) planeSwatches[r].color = _PALETTE[r];
            }
            UpdateChecks();
            StartOver();
        }

        /// <summary>Points evenly apart over what's recorded now, each worked out again, one aircraft a frame.</summary>
        private void StartOver()
        {
            _frames = player._GetFrameCount();
            _live = player._IsLive();
            _count = 0;
            _low = float.PositiveInfinity;
            _high = float.NegativeInfinity;
            if (_frames < 2)
            {
                _next = -1;
                _changed = true;
                return;
            }
            _first = player._GetFrameTime(0);
            _start = _first;
            float span = player._GetFrameTime(_frames - 1) - _start;
            _step = Mathf.Max(span / (_SAMPLES - 1), _LEAST_STEP);
            if (titleText) titleText.text = _NAMES[_value] + (_UNITS[_value] != "" ? " (" + _UNITS[_value] + ")" : "");
            _next = 0;
            enabled = true;
            WorkOutNext();
        }

        /// <summary>One selected vehicle's points, then the lines once they're all done.</summary>
        private void WorkOutNext()
        {
            while (_next < _vehicles && !_selected[_next]) _next++;
            int points = PointsUpTo(player._GetFrameTime(_frames - 1));
            if (_next >= _vehicles)
            {
                _next = -1;
                _count = points;
                _changed = true;
                _uploadWait = 0f;
                return;
            }
            for (int k = 0; k < points; k++) Work(_next, k);
            _next++;
        }

        /// <summary>How many points there are from the start up to a time, as many as fit.</summary>
        private int PointsUpTo(float time) => Mathf.Clamp(Mathf.FloorToInt((time - _start) / _step + 1e-4f) + 1, 0, _SAMPLES);

        private void Work(int vehicle, int point)
        {
            float value = player._GraphValue(_value, vehicle, player._FrameAt(_start + point * _step));
            _values[vehicle * _SAMPLES + point] = value;
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            if (value < _low) _low = value;
            if (value > _high) _high = value;
        }

        /// <summary>
        /// Keeps up with the recording: another one starts over, and live's growing adds points, a few a frame, and drops the
        /// oldest as the capture does.
        /// </summary>
        private void Follow()
        {
            int frames = player._GetFrameCount();
            int vehicles = Mathf.Min(player._GetVehicleCount(), _PLANES);
            bool live = player._IsLive();
            if (vehicles != _vehicles || live != _live)
            {
                Refresh();
                return;
            }
            if (frames == _frames && (frames < 2 || player._GetFrameTime(0) == _first)) return;
            if (!live || frames < 2)
            {
                Refresh();
                return;
            }
            _frames = frames;
            _first = player._GetFrameTime(0);
            if (_count < 2)
            {
                StartOver();
                return;
            }
            // The capture dropped its oldest part.
            int dropped = Mathf.FloorToInt((_first - _start) / _step);
            if (dropped > 0) Drop(Mathf.Min(dropped, _count));
            float last = player._GetFrameTime(frames - 1);
            for (int added = 0; added < _APPEND_MOST; added++)
            {
                if (_start + _count * _step > last) break;
                if (_count == _SAMPLES) Halve();
                for (int v = 0; v < _vehicles; v++)
                    if (_selected[v]) Work(v, _count);
                _count++;
                _changed = true;
            }
        }

        /// <summary>Every other point goes, so the rest are twice as far apart and there's room for as many again.</summary>
        private void Halve()
        {
            int kept = (_count + 1) / 2;
            for (int v = 0; v < _vehicles; v++)
            {
                int row = v * _SAMPLES;
                for (int k = 1; k < kept; k++) _values[row + k] = _values[row + k * 2];
            }
            _count = kept;
            _step *= 2f;
        }

        private void Drop(int count)
        {
            for (int v = 0; v < _vehicles; v++)
            {
                int row = v * _SAMPLES;
                System.Array.Copy(_values, row + count, _values, row, _count - count);
            }
            _count -= count;
            _start += count * _step;
            _changed = true;
        }

        #endregion // WORKING OUT

        #region DRAWING

        /// <summary>The points, the range with a little room above and below, and which aircraft have a line, into the texture.</summary>
        private void Upload()
        {
            _changed = false;
            _uploadWait = _UPLOAD_INTERVAL;
            if (!_texture)
            {
                _texture = new Texture2D(_SAMPLES, _ROWS, TextureFormat.RGBAFloat, false, true);
                _texture.filterMode = FilterMode.Point;
                _texture.wrapMode = TextureWrapMode.Clamp;
                if (plot) plot.texture = _texture;
            }
            int count = _count;
            int mask = 0;
            for (int v = 0; v < _vehicles; v++)
            {
                if (!_selected[v]) continue;
                mask |= 1 << v;
                int row = v * _SAMPLES;
                int channel = v % 4;
                int pixelRow = (v / 4) * _SAMPLES;
                for (int k = 0; k < count; k++)
                {
                    Color pixel = _pixels[pixelRow + k];
                    float value = _values[row + k];
                    if (channel == 0) pixel.r = value;
                    else if (channel == 1) pixel.g = value;
                    else if (channel == 2) pixel.b = value;
                    else pixel.a = value;
                    _pixels[pixelRow + k] = pixel;
                }
            }
            bool any = _low <= _high && count >= 2;
            float low = any ? _low : 0f;
            float high = any ? _high : 1f;
            float room = Mathf.Max((high - low) * _MARGIN, 1e-3f);
            low -= room;
            high += room;
            _pixels[4 * _SAMPLES] = new Color(any ? count : 0, low, high, mask);
            _texture.SetPixels(_pixels);
            _texture.Apply(false);

            if (topText) topText.text = any ? high.ToString(_FORMATS[_value]) : "";
            if (bottomText) bottomText.text = any ? low.ToString(_FORMATS[_value]) : "";
            if (startText) startText.text = count >= 2 ? TV_Utils.FormatTime(_start) : "";
            if (endText) endText.text = count >= 2 ? TV_Utils.FormatTime(LastTime()) : "";
        }

        private float LastTime() => _start + Mathf.Max(_count - 1, 1) * _step;

        private void PlaceCursor()
        {
            if (!cursor || _count < 2) return;
            float share = Mathf.Clamp01((player.CurrentTime - _start) / Mathf.Max(LastTime() - _start, 1e-3f));
            Rect rect = ((RectTransform)plot.transform).rect;
            Vector2 at = cursor.anchoredPosition;
            at.x = rect.width * (share - 0.5f);
            cursor.anchoredPosition = at;
            if (seekSlider) seekSlider.SetValueWithoutNotify(share);
        }

        private void UpdateChecks()
        {
            int values = valueChecks.Length;
            for (int i = 0; i < values; i++) valueChecks[i].SetActive(i == _value);
            int planes = Mathf.Min(planeChecks.Length, _selected.Length);
            for (int i = 0; i < planes; i++) planeChecks[i].SetActive(_selected[i]);
            if (!legendText) return;
            string legend = "";
            for (int v = 0; v < _vehicles; v++)
            {
                if (!_selected[v]) continue;
                legend += (legend.Length > 0 ? "    " : "") + "<color=#" + _HEX[v] + "><b>—</b> <noparse>" + player._TargetShortName(v) + "</noparse></color>";
            }
            legendText.text = legend;
        }

        #endregion // DRAWING

        #region EVENTS

        // One per row, as a button can only send an event's name.
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value0() => ChooseValue(0);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value1() => ChooseValue(1);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value2() => ChooseValue(2);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value3() => ChooseValue(3);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value4() => ChooseValue(4);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value5() => ChooseValue(5);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value6() => ChooseValue(6);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value7() => ChooseValue(7);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value8() => ChooseValue(8);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value9() => ChooseValue(9);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value10() => ChooseValue(10);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value11() => ChooseValue(11);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value12() => ChooseValue(12);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value13() => ChooseValue(13);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value14() => ChooseValue(14);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Value15() => ChooseValue(15);

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane0() => TogglePlane(0);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane1() => TogglePlane(1);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane2() => TogglePlane(2);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane3() => TogglePlane(3);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane4() => TogglePlane(4);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane5() => TogglePlane(5);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane6() => TogglePlane(6);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane7() => TogglePlane(7);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane8() => TogglePlane(8);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane9() => TogglePlane(9);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane10() => TogglePlane(10);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane11() => TogglePlane(11);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane12() => TogglePlane(12);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane13() => TogglePlane(13);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane14() => TogglePlane(14);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Plane15() => TogglePlane(15);

        #endregion // EVENTS
    }
}
