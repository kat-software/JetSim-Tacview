
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// A window on the table that plots one value over the whole recording, a line per aircraft: anything a label can show,
    /// or (KE + PE) / mass, which it starts with, for comparing two aircraft's energy through a fight.
    /// </summary>
    /// <remarks>
    /// Only for the local player, and only while it's open: the behaviour starts turned off, and turns itself off again
    /// once the window closes. Each line has up to _SAMPLES points, worked out one aircraft a
    /// frame, so opening it doesn't stall. The lines are LineRenderers in the chart's plane, drawn after the UI. A line marks
    /// the clock's time, and clicking the chart seeks there. It works the values out again when the recording changes or
    /// grows, as live does, at most every few seconds.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Graph")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_Graph : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        [SerializeField] private TV_Player player;
        [Tooltip("Seeking goes through these, so a shared replay seeks for everyone, as the timeline does.")]
        [SerializeField] private TV_PlaybackControls controls;
        [Tooltip("The window, off until _Open opens it. Point its close buttons at _Close.")]
        [SerializeField] private GameObject window;
        [Tooltip("Where the lines go: its rect, from its pivot.")]
        [SerializeField] private RectTransform chart;
        [Tooltip("A turned-off line, copied for each aircraft. In the chart's local space, lying in its plane.")]
        [SerializeField] private LineRenderer lineTemplate;
        [Tooltip("Moved along the chart to the clock's time.")]
        [SerializeField] private RectTransform cursor;
        [Tooltip("A see-through slider over the chart. Point its On Value Changed at _OnSeek.")]
        [SerializeField] private Slider seekSlider;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI topText;
        [SerializeField] private TextMeshProUGUI bottomText;
        [SerializeField] private TextMeshProUGUI startText;
        [SerializeField] private TextMeshProUGUI endText;
        [Tooltip("A check per value, in TV_Player's _GRAPH_ order. Row i's On Click is _Value followed by i.")]
        [SerializeField] private GameObject[] valueChecks = System.Array.Empty<GameObject>();
        [Tooltip("A row per aircraft. Row i's On Click is _Plane followed by i.")]
        [SerializeField] private GameObject[] planeRows = System.Array.Empty<GameObject>();
        [SerializeField] private TextMeshProUGUI[] planeTexts = System.Array.Empty<TextMeshProUGUI>();
        [SerializeField] private GameObject[] planeChecks = System.Array.Empty<GameObject>();
        [SerializeField] private Graphic[] planeSwatches = System.Array.Empty<Graphic>();

        private const int _SAMPLES = 400;
        private const float _CHECK_INTERVAL = 2f; // Seconds between looks at whether the recording changed.
        private const float _MARGIN = 0.05f; // Of the range, above and below the lines.

        // In TV_Player's _GRAPH_ order.
        private readonly string[] _NAMES = { "(KE + PE) / Mass", "IAS", "TAS", "Mach", "Altitude", "Vertical Speed", "AoA", "G", "Turn Rate", "Turn Radius", "KE", "PE", "SE", "Fuel", "HP", "Distance to Bandit" };
        private readonly string[] _UNITS = { "kJ/kg", "kn", "kn", "", "ft", "ft/min", "°", "g", "°/s", "ft", "ft", "ft", "ft", "%", "%", "nm" };
        // A colour each, so two aircraft on the same side can be told apart. The aircraft list shows them.
        private readonly Color[] _PALETTE =
        {
            new Color(0.35f, 0.75f, 1f), new Color(1f, 0.45f, 0.35f), new Color(0.5f, 0.9f, 0.4f), new Color(1f, 0.8f, 0.25f),
            new Color(0.8f, 0.5f, 1f), new Color(0.3f, 0.95f, 0.85f), new Color(1f, 0.55f, 0.8f), new Color(0.95f, 0.95f, 0.95f),
            new Color(0.2f, 0.45f, 1f), new Color(0.9f, 0.25f, 0.2f), new Color(0.25f, 0.65f, 0.25f), new Color(0.85f, 0.6f, 0.1f),
            new Color(0.55f, 0.3f, 0.85f), new Color(0.15f, 0.7f, 0.65f), new Color(0.85f, 0.3f, 0.55f), new Color(0.6f, 0.6f, 0.6f),
        };
        private readonly string[] _FORMATS = { "0.0", "0", "0", "0.00", "0", "0", "0.0", "0.0", "0.0", "0", "0", "0", "0", "0", "0", "0.0" };

        private int _value = TV_Player._GRAPH_ENERGY;
        private bool[] _selected = new bool[0];
        private LineRenderer[] _lines = new LineRenderer[0];
        private float[] _values = new float[0]; // A row of _SAMPLES per vehicle.
        private int[] _frames = new int[_SAMPLES]; // Which frame each sample is.
        private int _sampleCount;
        private int _vehicles;
        private int _frameCount; // What the values were worked out for.
        private float _firstTime;
        private float _lastTime;
        private int _next = -1; // The next vehicle to work out, or -1 when they're all done.
        private float _checkWait;
        private float _low;
        private float _high;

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
            _checkWait -= Time.deltaTime;
            if (_checkWait <= 0f)
            {
                _checkWait = _CHECK_INTERVAL;
                if (player._GetFrameCount() != _frameCount || player._GetVehicleCount() != _vehicles) Refresh();
            }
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
            if (window) window.SetActive(false);
        }

        /// <remarks>Public for a UI slider. Don't call this.</remarks>
        public void _OnSeek()
        {
            if (!seekSlider || _frameCount == 0) return;
            controls.Seek(Mathf.Lerp(_firstTime, _lastTime, seekSlider.value));
        }

        private void ChooseValue(int value)
        {
            if (value == _value) return;
            _value = value;
            UpdateChecks();
            StartWorkingOut();
        }

        private void TogglePlane(int vehicle)
        {
            if (vehicle >= _selected.Length) return;
            _selected[vehicle] = !_selected[vehicle];
            UpdateChecks();
            if (_selected[vehicle]) StartWorkingOut();
            else Draw();
        }

        #endregion // UI EVENTS

        #region WORKING OUT

        /// <summary>The recording changed, or the window opened: what's in it, and the values again.</summary>
        private void Refresh()
        {
            int vehicles = player._GetVehicleCount();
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
                if (r < planeSwatches.Length && planeSwatches[r]) planeSwatches[r].color = LineColor(r);
            }
            UpdateChecks();
            StartWorkingOut();
        }

        private void StartWorkingOut()
        {
            _frameCount = player._GetFrameCount();
            int samples = Mathf.Min(_frameCount, _SAMPLES);
            _sampleCount = samples;
            if (samples < 2)
            {
                _next = -1;
                Draw();
                return;
            }
            _firstTime = player._GetFrameTime(0);
            _lastTime = player._GetFrameTime(_frameCount - 1);
            for (int k = 0; k < samples; k++) _frames[k] = Mathf.RoundToInt((float)k * (_frameCount - 1) / (samples - 1));
            if (_values.Length < _vehicles * _SAMPLES) _values = new float[_vehicles * _SAMPLES];
            if (titleText) titleText.text = _NAMES[_value] + (_UNITS[_value] != "" ? " (" + _UNITS[_value] + ")" : "");
            if (startText) startText.text = TV_Utils.FormatTime(_firstTime);
            if (endText) endText.text = TV_Utils.FormatTime(_lastTime);
            _next = 0;
            _checkWait = _CHECK_INTERVAL;
            enabled = true;
            WorkOutNext();
        }

        /// <summary>One selected vehicle's values, then the lines once they're all done.</summary>
        private void WorkOutNext()
        {
            while (_next < _vehicles && !_selected[_next]) _next++;
            if (_next >= _vehicles)
            {
                _next = -1;
                Draw();
                return;
            }
            int row = _next * _SAMPLES;
            int samples = _sampleCount;
            for (int k = 0; k < samples; k++) _values[row + k] = player._GraphValue(_value, _next, _frames[k]);
            _next++;
        }

        #endregion // WORKING OUT

        #region DRAWING

        /// <summary>Each selected vehicle's line, all to the same scale, which fits them with a little room above and below.</summary>
        private void Draw()
        {
            int vehicles = _vehicles;
            int samples = _sampleCount;
            float low = float.PositiveInfinity;
            float high = float.NegativeInfinity;
            for (int v = 0; v < vehicles; v++)
            {
                if (!_selected[v] || samples < 2) continue;
                int row = v * _SAMPLES;
                for (int k = 0; k < samples; k++)
                {
                    float value = _values[row + k];
                    if (float.IsNaN(value) || float.IsInfinity(value)) continue;
                    if (value < low) low = value;
                    if (value > high) high = value;
                }
            }
            bool any = low <= high;
            if (!any)
            {
                low = 0f;
                high = 1f;
            }
            float room = Mathf.Max((high - low) * _MARGIN, 1e-3f);
            _low = low - room;
            _high = high + room;
            if (topText) topText.text = any ? _high.ToString(_FORMATS[_value]) : "";
            if (bottomText) bottomText.text = any ? _low.ToString(_FORMATS[_value]) : "";

            EnsureLines(vehicles);
            Rect rect = chart.rect;
            float span = Mathf.Max(_lastTime - _firstTime, 1e-3f);
            int lineCount = _lines.Length;
            for (int v = 0; v < lineCount; v++)
            {
                LineRenderer line = _lines[v];
                if (!line) continue;
                bool shown = v < vehicles && _selected[v] && samples >= 2;
                line.gameObject.SetActive(shown);
                if (!shown) continue;
                int row = v * _SAMPLES;
                int count = 0;
                for (int k = 0; k < samples; k++)
                    if (!float.IsNaN(_values[row + k]) && !float.IsInfinity(_values[row + k])) count++;
                var points = new Vector3[count];
                int p = 0;
                for (int k = 0; k < samples; k++)
                {
                    float value = _values[row + k];
                    if (float.IsNaN(value) || float.IsInfinity(value)) continue;
                    float x = rect.xMin + rect.width * (player._GetFrameTime(_frames[k]) - _firstTime) / span;
                    float y = rect.yMin + rect.height * (value - _low) / (_high - _low);
                    points[p++] = new Vector3(x, y, 0f);
                }
                line.positionCount = count;
                line.SetPositions(points);
                Color color = LineColor(v);
                line.startColor = color;
                line.endColor = color;
            }
            PlaceCursor();
        }

        /// <summary>A line per vehicle, copied from the template as they're needed, and kept.</summary>
        private void EnsureLines(int count)
        {
            if (_lines.Length >= count || !lineTemplate) return;
            var lines = new LineRenderer[count];
            _lines.CopyTo(lines, 0);
            for (int v = _lines.Length; v < count; v++)
            {
                GameObject copy = Instantiate(lineTemplate.gameObject);
                copy.name = "Graph Line " + v;
                copy.transform.SetParent(chart, false);
                lines[v] = copy.GetComponent<LineRenderer>();
            }
            _lines = lines;
        }

        private Color LineColor(int vehicle) => _PALETTE[vehicle % _PALETTE.Length];

        private void PlaceCursor()
        {
            if (!cursor || _frameCount == 0) return;
            float share = Mathf.Clamp01((player.CurrentTime - _firstTime) / Mathf.Max(_lastTime - _firstTime, 1e-3f));
            Rect rect = chart.rect;
            Vector2 at = cursor.anchoredPosition;
            at.x = rect.xMin + rect.width * share;
            cursor.anchoredPosition = at;
            if (seekSlider) seekSlider.SetValueWithoutNotify(share);
        }

        private void UpdateChecks()
        {
            int values = valueChecks.Length;
            for (int i = 0; i < values; i++) valueChecks[i].SetActive(i == _value);
            int planes = Mathf.Min(planeChecks.Length, _selected.Length);
            for (int i = 0; i < planes; i++) planeChecks[i].SetActive(_selected[i]);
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
