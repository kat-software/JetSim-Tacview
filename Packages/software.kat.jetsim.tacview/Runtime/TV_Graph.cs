
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// A window on the table that plots one value over the last few seconds, a line per aircraft: anything a label can show,
    /// or (KE + PE) / mass, which it starts with, for comparing two aircraft's energy through a fight. Its right edge is the
    /// clock's time, and it covers a span the viewer picks at its top, 20 seconds at first. It works the same in live.
    /// </summary>
    /// <remarks>
    /// Only for the local player, and only while it's open: the behaviour starts turned off, and turns itself off again once
    /// the window closes. Like Udonity's graphs, Udon only works out numbers: they go in a float texture, four aircraft to a
    /// row of pixels, and TV_Graph.shader draws every line from it in one pass on a RawImage.
    /// The points are on a grid of times a 255th of the span apart, and each one's pixel column is its place on the grid,
    /// wrapped around the texture, so as the clock moves only the points that come into view are worked out, and the shader
    /// is told which column is the oldest and how far past the newest point the clock is. Opening it, picking another value,
    /// aircraft or span, or a jump further than the span works them all out again, one aircraft a frame.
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
        [Tooltip("A see-through slider over the plot. Point its On Value Changed at _OnSeek.")]
        [SerializeField] private Slider seekSlider;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI topText;
        [SerializeField] private TextMeshProUGUI bottomText;
        [SerializeField] private TextMeshProUGUI startText;
        [SerializeField] private TextMeshProUGUI endText;
        [Tooltip("How long the plot covers. Its buttons call _Shorter and _Longer.")]
        [SerializeField] private TextMeshProUGUI spanText;
        [Tooltip("Which line is which: each aircraft's pilot in its line's colour.")]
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
        private const float _MARGIN = 0.05f; // Of the range, above and below the lines.
        private const int _STEP_MOST = 8; // New points a frame, as the clock moves.
        private const float _RANGE_INTERVAL = 0.25f; // Seconds between working out the range and the names again.
        private const int _USUAL_SPAN = 2; // 20 seconds.

        // In TV_Player's _GRAPH_ order.
        private readonly string[] _NAMES = { "(KE + PE) / Mass", "IAS", "TAS", "Mach", "Altitude", "Vertical Speed", "AoA", "G", "Turn Rate", "Turn Radius", "KE", "PE", "SE", "Fuel", "HP", "Distance to Bandit" };
        private readonly string[] _UNITS = { "kJ/kg", "kn", "kn", "", "ft", "ft/min", "°", "g", "°/s", "ft", "ft", "ft", "ft", "%", "%", "nm" };
        private readonly string[] _HEX =
        {
            "59BFFF", "FF7359", "80E666", "FFCC40", "CC80FF", "4CF2D9", "FF8CCC", "F2F2F2",
            "3373FF", "E64033", "40A640", "D9991A", "8C4CD9", "26B2A6", "D94C8C", "999999",
        };
        private readonly string[] _FORMATS = { "0.0", "0", "0", "0.00", "0", "0", "0.0", "0.0", "0.0", "0", "0", "0", "0", "0", "0", "0.0" };
        private readonly float[] _SPANS = { 5f, 10f, 20f, 30f, 60f, 120f, 300f, 600f }; // Seconds.
        private readonly string[] _SPAN_NAMES = { "5 s", "10 s", "20 s", "30 s", "1 min", "2 min", "5 min", "10 min" };

        // A colour each, so two aircraft on the same side can be told apart. TV_Graph.shader has the same, and the aircraft list shows them.
        private readonly Color[] _PALETTE =
        {
            new Color(0.35f, 0.75f, 1f), new Color(1f, 0.45f, 0.35f), new Color(0.5f, 0.9f, 0.4f), new Color(1f, 0.8f, 0.25f),
            new Color(0.8f, 0.5f, 1f), new Color(0.3f, 0.95f, 0.85f), new Color(1f, 0.55f, 0.8f), new Color(0.95f, 0.95f, 0.95f),
            new Color(0.2f, 0.45f, 1f), new Color(0.9f, 0.25f, 0.2f), new Color(0.25f, 0.65f, 0.25f), new Color(0.85f, 0.6f, 0.1f),
            new Color(0.55f, 0.3f, 0.85f), new Color(0.15f, 0.7f, 0.65f), new Color(0.85f, 0.3f, 0.55f), new Color(0.6f, 0.6f, 0.6f),
        };

        private int _value = TV_Player._GRAPH_ENERGY;
        private int _span = _USUAL_SPAN;
        private bool[] _selected = new bool[0];
        private float[] _values = new float[_PLANES * _SAMPLES]; // A row of _SAMPLES per vehicle, by column.
        private Color[] _pixels = new Color[_SAMPLES * _ROWS];
        private Texture2D _texture;
        private int _vehicles;
        private float _step; // Seconds between points: a 255th of the span.
        private int _newest; // The newest point's place on the grid; its time is that many steps.
        private int _next = -1; // The next vehicle to work out when starting over, or -1.
        private float _low; // The range the shader draws.
        private float _high;
        private bool _ready; // Every point in view is worked out.
        private bool _changed; // Points that aren't in the texture yet.
        private float _rangeWait;
        private bool _live;
        private int _frames; // The recording's, as last looked at, to tell another one apart from live growing.
        private float _first;
        private float _last;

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
            if (Follow()) return;
            if (_next >= 0) WorkOutNext();
            else Scroll();
            _rangeWait -= Time.deltaTime;
            if (_ready && _rangeWait <= 0f) WorkOutRange();
            if (_ready) Upload();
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

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Shorter() => ChooseSpan(_span - 1);

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Longer() => ChooseSpan(_span + 1);

        /// <summary>A click on the chart seeks to that time, which then becomes its right edge.</summary>
        /// <remarks>Public for a UI slider. Don't call this.</remarks>
        public void _OnSeek()
        {
            if (!seekSlider || !_ready) return;
            float value = seekSlider.value;
            seekSlider.SetValueWithoutNotify(1f);
            controls.Seek(player.CurrentTime - (1f - value) * _SPANS[_span]);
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

        private void ChooseSpan(int span)
        {
            span = Mathf.Clamp(span, 0, _SPANS.Length - 1);
            if (span == _span) return;
            _span = span;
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
                if (shown && r < planeSwatches.Length && planeSwatches[r]) planeSwatches[r].color = _PALETTE[r];
            }
            UpdateChecks();
            UpdateNames();
            StartOver();
        }

        /// <summary>Every point in view worked out again, one aircraft a frame, with the clock's time as the newest.</summary>
        private void StartOver()
        {
            _frames = player._GetFrameCount();
            _live = player._IsLive();
            _ready = false;
            _next = -1;
            if (titleText) titleText.text = _NAMES[_value] + (_UNITS[_value] != "" ? " (" + _UNITS[_value] + ")" : "");
            if (spanText) spanText.text = _SPAN_NAMES[_span];
            if (startText) startText.text = _SPAN_NAMES[_span] + " ago";
            if (endText) endText.text = "Now";
            if (_frames < 2)
            {
                ClearPlot();
                return;
            }
            _first = player._GetFrameTime(0);
            _last = player._GetFrameTime(_frames - 1);
            _step = _SPANS[_span] / (_SAMPLES - 1);
            _newest = Mathf.FloorToInt(player.CurrentTime / _step);
            _next = 0;
            enabled = true;
            WorkOutNext();
        }

        /// <summary>One selected vehicle's points, then the lines once they're all done.</summary>
        private void WorkOutNext()
        {
            while (_next < _vehicles && !_selected[_next]) _next++;
            if (_next >= _vehicles)
            {
                _next = -1;
                _ready = true;
                _changed = true;
                _rangeWait = 0f;
                return;
            }
            int oldest = _newest - (_SAMPLES - 1);
            for (int point = oldest; point <= _newest; point++) Work(_next, point);
            _next++;
        }

        /// <summary>Moves the points in view with the clock: a few new ones a frame, at whichever end they come in.</summary>
        private void Scroll()
        {
            if (!_ready) return;
            int newest = Mathf.FloorToInt(player.CurrentTime / _step);
            int moved = newest - _newest;
            if (moved == 0) return;
            if (moved >= _SAMPLES || moved <= -_SAMPLES)
            {
                StartOver(); // Jumped further than it shows.
                return;
            }
            int steps = Mathf.Min(moved > 0 ? moved : -moved, _STEP_MOST);
            for (int s = 0; s < steps; s++)
            {
                // Forwards a new newest point goes where the oldest was; backwards a new oldest one where the newest was.
                if (moved > 0) _newest++;
                else _newest--;
                int point = moved > 0 ? _newest : _newest - (_SAMPLES - 1);
                for (int v = 0; v < _vehicles; v++)
                    if (_selected[v]) Work(v, point);
            }
            _changed = true;
        }

        /// <summary>A point's column in the texture: its place on the grid, wrapped around.</summary>
        private int Column(int point)
        {
            int column = point % _SAMPLES;
            return column < 0 ? column + _SAMPLES : column;
        }

        private void Work(int vehicle, int point)
        {
            float time = point * _step;
            float value = time < _first || time > _last ? float.NaN : player._GraphValue(_value, vehicle, player._FrameAt(time));
            int column = Column(point);
            _values[vehicle * _SAMPLES + column] = value;
            int index = (vehicle / 4) * _SAMPLES + column;
            Color pixel = _pixels[index];
            int channel = vehicle % 4;
            if (channel == 0) pixel.r = value;
            else if (channel == 1) pixel.g = value;
            else if (channel == 2) pixel.b = value;
            else pixel.a = value;
            _pixels[index] = pixel;
        }

        /// <summary>
        /// Keeps up with the recording: another one starts over, and live's growing moves where its data ends. True when it
        /// started over.
        /// </summary>
        private bool Follow()
        {
            int frames = player._GetFrameCount();
            int vehicles = Mathf.Min(player._GetVehicleCount(), _PLANES);
            bool live = player._IsLive();
            if (vehicles != _vehicles || live != _live)
            {
                Refresh();
                return true;
            }
            if (frames == _frames && (frames < 2 || player._GetFrameTime(0) == _first)) return false;
            if (!live || frames < 2 || _frames < 2)
            {
                Refresh();
                return true;
            }
            // Live grew, or dropped its oldest part. What's worked out stays.
            _frames = frames;
            _first = player._GetFrameTime(0);
            _last = player._GetFrameTime(frames - 1);
            return false;
        }

        #endregion // WORKING OUT

        #region DRAWING

        /// <summary>The lowest and highest point in view, with a little room above and below, and the names, which change with the pilots.</summary>
        private void WorkOutRange()
        {
            _rangeWait = _RANGE_INTERVAL;
            float low = float.PositiveInfinity;
            float high = float.NegativeInfinity;
            for (int v = 0; v < _vehicles; v++)
            {
                if (!_selected[v]) continue;
                int row = v * _SAMPLES;
                for (int k = 0; k < _SAMPLES; k++)
                {
                    float value = _values[row + k];
                    if (value < low) low = value; // NaN isn't less or more than anything.
                    if (value > high) high = value;
                }
            }
            bool any = low <= high && !float.IsInfinity(low) && !float.IsInfinity(high);
            if (!any)
            {
                low = 0f;
                high = 1f;
            }
            float room = Mathf.Max((high - low) * _MARGIN, 1e-3f);
            low -= room;
            high += room;
            if (low != _low || high != _high)
            {
                _low = low;
                _high = high;
                _changed = true;
                if (topText) topText.text = any ? high.ToString(_FORMATS[_value]) : "";
                if (bottomText) bottomText.text = any ? low.ToString(_FORMATS[_value]) : "";
            }
            UpdateNames();
        }

        /// <summary>
        /// The texture, with what the shader needs in the last row: how many points, the range and which aircraft have a line,
        /// then the oldest point's column, how many steps the clock is past the newest point, the step and the newest point's place.
        /// </summary>
        private void Upload()
        {
            if (!_texture)
            {
                _texture = new Texture2D(_SAMPLES, _ROWS, TextureFormat.RGBAFloat, false, true);
                _texture.filterMode = FilterMode.Point;
                _texture.wrapMode = TextureWrapMode.Clamp;
                if (plot) plot.texture = _texture;
            }
            float past = Mathf.Clamp01(player.CurrentTime / _step - _newest);
            Color where = new Color(Column(_newest + 1), past, _step, _newest); // The oldest's column is the one after the newest's. The step and place give the grid its times.
            if (!_changed && _pixels[4 * _SAMPLES + 1] == where) return;
            int mask = 0;
            for (int v = 0; v < _vehicles; v++)
                if (_selected[v]) mask |= 1 << v;
            _pixels[4 * _SAMPLES] = new Color(_SAMPLES, _low, _high, mask);
            _pixels[4 * _SAMPLES + 1] = where;
            _texture.SetPixels(_pixels);
            _texture.Apply(false);
            _changed = false;
        }

        /// <summary>No lines, with nothing loaded.</summary>
        private void ClearPlot()
        {
            if (!_texture) return;
            _pixels[4 * _SAMPLES] = Color.clear;
            _texture.SetPixels(_pixels);
            _texture.Apply(false);
            if (topText) topText.text = "";
            if (bottomText) bottomText.text = "";
        }

        private void UpdateChecks()
        {
            int values = valueChecks.Length;
            for (int i = 0; i < values; i++) valueChecks[i].SetActive(i == _value);
            int planes = Mathf.Min(planeChecks.Length, _selected.Length);
            for (int i = 0; i < planes; i++) planeChecks[i].SetActive(_selected[i]);
            UpdateNames();
        }

        /// <summary>Each aircraft by who flies it now, in the list and in its line's colour under the plot.</summary>
        private void UpdateNames()
        {
            int rows = Mathf.Min(planeTexts.Length, _vehicles);
            string legend = "";
            for (int v = 0; v < rows; v++)
            {
                string name = "<noparse>" + player._PilotName(v) + "</noparse>";
                if (planeTexts[v] && planeTexts[v].text != name) planeTexts[v].text = name;
                if (_selected[v]) legend += (legend.Length > 0 ? "    " : "") + "<color=#" + _HEX[v] + ">" + name + "</color>";
            }
            if (legendText && legendText.text != legend) legendText.text = legend;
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
