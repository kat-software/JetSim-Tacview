
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// A window over the whole tablet that plots one value over the last few seconds, a line per aircraft: anything a label
    /// can show, the advantage, or (KE + PE) / mass, which it starts with, for comparing two aircraft's energy through a
    /// fight. Its list has every aircraft, and the ones ticked in it have a line, up to 16; with none ticked, the aircraft
    /// in the two focus slots do. Its right edge is the clock's time, and it covers a span the viewer picks at its top, 20 seconds at first.
    /// Under it are the playback controls, the focus slots and a bar with the advantage between what's in them. It works
    /// the same in live.
    /// </summary>
    /// <remarks>
    /// Only for the local player, and only while it's open: the behaviour starts turned off, and turns itself off again once
    /// the window closes. Like Udonity's graphs, Udon only works out numbers: they go in a float texture, four lines to a
    /// row of pixels, and TV_Graph.shader draws every line from it in one pass on a RawImage. The list copies a row for each
    /// aircraft, so however many there are, they're all in it.
    /// The points are on a grid of times a 255th of the span apart, and each one's pixel column is its place on the grid,
    /// wrapped around the texture, so as the clock moves only the points that come into view are worked out, and the shader
    /// is told which column is the oldest and how far past the newest point the clock is. Opening it, picking another value,
    /// aircraft or span, or a jump further than the span works them all out again, one line a frame.
    /// Each line has its side's colour, like the rest of the UI. A second line of one side gets a colour of its own, so
    /// the two can be told apart. The colours go to the shader in the texture too.
    /// The playback buttons under it send their events to TV_PlaybackControls itself, so they're the same buttons as the
    /// table's, and its timeline seeks through it, so a shared replay seeks for everyone.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Graph")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_Graph : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        [SerializeField] private TV_Player player;
        [Tooltip("Seeking and the slots go through these, so a shared replay seeks for everyone, as the timeline does.")]
        [SerializeField] private TV_PlaybackControls controls;
        [Tooltip("The window, off until _OpenGraph opens it. Point its close button at _Close.")]
        [SerializeField] private GameObject window;
        [Tooltip("Where the lines go: a RawImage with TV_Graph's material, which gets the data texture.")]
        [SerializeField] private RawImage plot;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI topText;
        [SerializeField] private TextMeshProUGUI bottomText;
        [Tooltip("Where 0 is, when it's in view. A child of the plot, which is moved up and down it by its anchors.")]
        [SerializeField] private TextMeshProUGUI zeroText;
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
        [Tooltip("Copied for each aircraft, after the values. An inactive object in the list's content with a TV_ListRow, whose button calls its _Click.")]
        [SerializeField] private TV_ListRow planeRowTemplate;

        [Header("Playback (optional)")]
        [Tooltip("A timeline like the table's, from 0 to 1. Point its On Value Changed at _OnTimeline. The buttons beside it send their events to TV_PlaybackControls.")]
        [SerializeField] private Slider timeline;
        [SerializeField] private TextMeshProUGUI timeText;
        [Tooltip("The play button's icon, which shows what a click does.")]
        [SerializeField] private RawImage playIcon;
        [Tooltip("The focus slots' buttons, which send _OpenSlot0 and _OpenSlot1 to TV_PlaybackControls.")]
        [SerializeField] private Selectable slot0Button;
        [SerializeField] private TextMeshProUGUI slot0Text;
        [SerializeField] private Selectable slot1Button;
        [SerializeField] private TextMeshProUGUI slot1Text;

        [Header("Advantage Bar (optional)")]
        [Tooltip("The bar's left half, in slot 1's colour, and its right half, in slot 2's.")]
        [SerializeField] private Graphic advantageLeft;
        [SerializeField] private Graphic advantageRight;
        [Tooltip("Stretched from the middle to the advantage, in the colour of whoever has it, by its anchors.")]
        [SerializeField] private Graphic advantageFill;
        [Tooltip("A line at the advantage, moved by its anchors.")]
        [SerializeField] private RectTransform advantageMarker;
        [SerializeField] private TextMeshProUGUI advantageText;

        private const int _SAMPLES = 256; // Points a line, about two pixels apart on the chart.
        private const int _PLANES = 16; // Lines at most: four rows of four channels.
        private const int _ROWS = 5; // And one for what the shader needs to know.
        private const int _COLORS = 2; // The last row's pixel where the lines' colours start.
        private const float _MARGIN = 0.05f; // Of the range, above and below the lines.
        private const float _ZERO_ROOM = 0.07f; // Of the plot's height: closer to its top or bottom, 0 isn't written, as the numbers there are.
        private const int _STEP_MOST = 8; // New points a frame, as the clock moves.
        private const float _RANGE_INTERVAL = 0.25f; // Seconds between working out the range and the names again.
        private const float _CONTROLS_INTERVAL = 0.1f; // Seconds between writing the time and the slots again.
        private const int _USUAL_SPAN = 2; // 20 seconds.
        private const float _CLOSE_COLOR = 0.35f; // How far apart, adding up red, green and blue, two lines' colours have to be.

        // In TV_Player's _GRAPH_ order.
        private readonly string[] _NAMES = { "(KE + PE) / Mass", "IAS", "TAS", "Mach", "Altitude", "Vertical Speed", "AoA", "G", "Turn Rate", "Turn Radius", "KE", "PE", "SE", "Fuel", "HP", "Distance to Bandit", "Advantage" };
        private readonly string[] _UNITS = { "kJ/kg", "kn", "kn", "", "ft", "ft/min", "°", "g", "°/s", "ft", "ft", "ft", "ft", "%", "%", "nm", "%" };
        private readonly string[] _FORMATS = { "0.0", "0", "0", "0.00", "0", "0", "0.0", "0.0", "0.0", "0", "0", "0", "0", "0", "0", "0.0", "0" };
        private readonly float[] _SPANS = { 5f, 10f, 20f, 30f, 60f, 120f, 300f, 600f }; // Seconds.
        private readonly string[] _SPAN_NAMES = { "5 s", "10 s", "20 s", "30 s", "1 min", "2 min", "5 min", "10 min" };

        // For a second line of a side, the first of these that isn't close to a colour already used.
        private readonly Color[] _PALETTE =
        {
            new Color(0.35f, 0.75f, 1f), new Color(1f, 0.8f, 0.25f), new Color(0.5f, 0.9f, 0.4f), new Color(0.8f, 0.5f, 1f),
            new Color(1f, 0.45f, 0.35f), new Color(0.3f, 0.95f, 0.85f), new Color(1f, 0.55f, 0.8f), new Color(0.95f, 0.95f, 0.95f),
            new Color(0.2f, 0.45f, 1f), new Color(0.9f, 0.25f, 0.2f), new Color(0.25f, 0.65f, 0.25f), new Color(0.85f, 0.6f, 0.1f),
            new Color(0.55f, 0.3f, 0.85f), new Color(0.15f, 0.7f, 0.65f), new Color(0.85f, 0.3f, 0.55f), new Color(0.6f, 0.6f, 0.6f),
        };

        private int _value = TV_Player._GRAPH_ENERGY;
        private int _span = _USUAL_SPAN;
        private int _vehicles; // The recording's, as last looked at.
        private int[] _aircraft = new int[0]; // The vehicles in the list, in its order.
        private int _aircraftCount;
        private TV_ListRow[] _planeRows = new TV_ListRow[0];
        private bool[] _picked = new bool[0]; // By vehicle: ticked in the list.
        private int _pickedCount;
        private int[] _lines = new int[_PLANES]; // The vehicle each line is for.
        private int _lineCount;
        private int _slotFirst = TV_Player._NO_TARGET; // The slots the lines are for, with nothing ticked.
        private int _slotSecond = TV_Player._NO_TARGET;
        private float[] _values = new float[_PLANES * _SAMPLES]; // A row of _SAMPLES per line, by column.
        private Color[] _pixels = new Color[_SAMPLES * _ROWS];
        private Color[] _colors = new Color[_PLANES]; // Each line's, and its name's.
        private string[] _hex = new string[_PLANES];
        private Texture2D _texture;
        private float _step; // Seconds between points: a 255th of the span.
        private int _newest; // The newest point's place on the grid; its time is that many steps.
        private int _next = -1; // The next vehicle to work out when starting over, or -1.
        private float _low; // The range the shader draws.
        private float _high;
        private bool _ready; // Every point in view is worked out.
        private bool _changed; // Points that aren't in the texture yet.
        private float _rangeWait;
        private float _controlsWait;
        private bool _live;
        private int _frames; // The recording's, as last looked at, to tell another one apart from live growing.
        private float _first;
        private float _last;
        private float _advantageShown = -2f; // Where the bar's marker is, from -1 to 1, or -2 for none.
        private int _barFirst = -1; // Whose colours the bar has.
        private int _barSecond = -1;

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
            UpdateControls();
            if (Follow()) return;
            if (_pickedCount == 0 && (player.GetSlot(0) != _slotFirst || player.GetSlot(1) != _slotSecond)) LinesChanged();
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
            _controlsWait = 0f;
            _advantageShown = -2f;
            UpdateControls();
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
            if (!menu) return;
            menu.SetActive(!menu.activeSelf);
            if (menu.activeSelf) UpdateNames(); // The rows' names aren't kept up while it's shut.
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Shorter() => ChooseSpan(_span - 1);

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Longer() => ChooseSpan(_span + 1);

        /// <summary>Dragging or clicking the timeline seeks, as the table's does. The graph sets it without a notify.</summary>
        /// <remarks>Public for a UI slider. Don't call this.</remarks>
        public void _OnTimeline()
        {
            if (!timeline) return;
            controls._SeekShare(timeline.value);
            timeline.SetValueWithoutNotify(controls._TimelineShare()); // Back where it was, for someone who can't seek.
        }

        private void ChooseValue(int value)
        {
            if (menu) menu.SetActive(false); // Picked. Aircraft are ticked with it open.
            if (value == _value) return;
            _value = value;
            UpdateChecks();
            StartOver();
        }

        /// <remarks>Called by TV_ListRow when one of the aircraft's rows is clicked.</remarks>
        internal void _ClickRow(int row)
        {
            if (row < 0 || row >= _aircraftCount) return;
            int vehicle = _aircraft[row];
            if (!_picked[vehicle] && _pickedCount >= _PLANES) return; // It's full: one has to go first.
            _picked[vehicle] = !_picked[vehicle];
            _pickedCount += _picked[vehicle] ? 1 : -1;
            LinesChanged();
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

        /// <summary>
        /// Opened, or the recording changed: which aircraft are in it, and every point again. Another recording starts with
        /// none ticked. Live keeps them as it grows, since its vehicles keep their numbers.
        /// </summary>
        private void Refresh()
        {
            int vehicles = player._GetVehicleCount();
            bool live = player._IsLive();
            bool same = live && _live ? vehicles >= _vehicles : vehicles == _vehicles && player._GetFrameCount() == _frames && (_frames < 2 || player._GetFrameTime(0) == _first);
            if (!same || _picked.Length < vehicles)
            {
                var picked = new bool[vehicles];
                if (same) _picked.CopyTo(picked, 0);
                _picked = picked;
            }
            _vehicles = vehicles;
            if (_aircraft.Length < vehicles) _aircraft = new int[vehicles];
            _aircraftCount = 0;
            _pickedCount = 0;
            for (int v = 0; v < vehicles; v++)
            {
                if (!player._IsAircraft(v))
                {
                    _picked[v] = false;
                    continue;
                }
                _aircraft[_aircraftCount++] = v;
                if (_picked[v]) _pickedCount++;
            }
            ShowPlaneRows();
            LinesChanged();
        }

        /// <summary>Copies the template until there's a row for each aircraft, and shows only those.</summary>
        private void ShowPlaneRows()
        {
            if (!planeRowTemplate) return;
            int had = _planeRows.Length;
            if (had < _aircraftCount)
            {
                var rows = new TV_ListRow[_aircraftCount];
                _planeRows.CopyTo(rows, 0);
                Transform content = planeRowTemplate.transform.parent;
                for (int r = had; r < _aircraftCount; r++)
                {
                    GameObject row = Instantiate(planeRowTemplate.gameObject, content, false);
                    row.name = "Aircraft " + r;
                    rows[r] = row.GetComponent<TV_ListRow>();
                }
                _planeRows = rows;
            }
            int count = _planeRows.Length;
            for (int r = 0; r < count; r++)
            {
                GameObject row = _planeRows[r].gameObject;
                bool shown = r < _aircraftCount;
                if (row.activeSelf != shown) row.SetActive(shown);
            }
        }

        /// <summary>Which aircraft have a line, their colours, and every point again.</summary>
        private void LinesChanged()
        {
            ChooseLines();
            PickColors();
            _barFirst = -1; // Its colours too.
            _advantageShown = -2f;
            UpdateChecks();
            StartOver();
        }

        /// <summary>The ticked aircraft, in the list's order, or else what's in the focus slots, if they're vehicles.</summary>
        private void ChooseLines()
        {
            _slotFirst = player.GetSlot(0);
            _slotSecond = player.GetSlot(1);
            int count = 0;
            if (_pickedCount > 0)
            {
                for (int a = 0; a < _aircraftCount && count < _PLANES; a++)
                    if (_picked[_aircraft[a]]) _lines[count++] = _aircraft[a];
            }
            else
            {
                if (IsVehicle(_slotFirst)) _lines[count++] = _slotFirst;
                if (IsVehicle(_slotSecond) && _slotSecond != _slotFirst) _lines[count++] = _slotSecond;
            }
            _lineCount = count;
        }

        /// <summary>Whether a slot's target is a vehicle, rather than a weapon or nothing.</summary>
        private bool IsVehicle(int target) => target >= 0 && target < _vehicles;

        /// <summary>
        /// Each line's colour: its side's, like the rest of the UI. Another of a side that already has one gets the first
        /// colour from the palette that isn't close to one taken already.
        /// </summary>
        private void PickColors()
        {
            for (int l = 0; l < _lineCount; l++)
            {
                int vehicle = _lines[l];
                string side = player._SideOf(vehicle);
                bool again = false;
                for (int u = 0; u < l; u++)
                    if (player._SideOf(_lines[u]) == side) again = true;
                Color color = player._TargetColor(vehicle);
                if (again)
                {
                    color = _PALETTE[l % _PLANES];
                    int count = _PALETTE.Length;
                    for (int p = 0; p < count; p++)
                    {
                        if (IsTaken(_PALETTE[p], l)) continue;
                        color = _PALETTE[p];
                        break;
                    }
                }
                color.a = 1f;
                _colors[l] = color;
                _hex[l] = HexColor(color);
                _pixels[4 * _SAMPLES + _COLORS + l] = color;
            }
            _changed = true;
        }

        /// <summary>Whether a colour is close to one of the first lines'.</summary>
        private bool IsTaken(Color color, int before)
        {
            for (int u = 0; u < before; u++)
            {
                Color taken = _colors[u];
                if (Mathf.Abs(color.r - taken.r) + Mathf.Abs(color.g - taken.g) + Mathf.Abs(color.b - taken.b) < _CLOSE_COLOR) return true;
            }
            return false;
        }

        /// <summary>A vehicle's line's colour, or its side's without one.</summary>
        private Color ColorOf(int vehicle)
        {
            for (int l = 0; l < _lineCount; l++)
                if (_lines[l] == vehicle) return _colors[l];
            Color color = player._TargetColor(vehicle);
            color.a = 1f;
            return color;
        }

        private static string HexColor(Color color) => Hex(color.r) + Hex(color.g) + Hex(color.b);

        private static string Hex(float channel) => Mathf.RoundToInt(Mathf.Clamp01(channel) * 255f).ToString("X2");

        /// <summary>Every point in view worked out again, one line a frame, with the clock's time as the newest.</summary>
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

        /// <summary>One line's points, then the lines once they're all done.</summary>
        private void WorkOutNext()
        {
            if (_next >= _lineCount)
            {
                _next = -1;
                _ready = true;
                _changed = true;
                _rangeWait = 0f;
                return;
            }
            int oldest = _newest - (_SAMPLES - 1);
            for (int point = oldest; point <= _newest; point++) Work(_next, point, PointFrame(point));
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
                int frame = PointFrame(point); // Once for all the lines.
                for (int l = 0; l < _lineCount; l++) Work(l, point, frame);
            }
            _changed = true;
        }

        /// <summary>A point's column in the texture: its place on the grid, wrapped around.</summary>
        private int Column(int point)
        {
            int column = point % _SAMPLES;
            return column < 0 ? column + _SAMPLES : column;
        }

        /// <summary>The frame a point is at, or -1 outside the recording.</summary>
        private int PointFrame(int point)
        {
            float time = point * _step;
            return time < _first || time > _last ? -1 : player._FrameAt(time);
        }

        private void Work(int line, int point, int frame)
        {
            float value = frame < 0 ? float.NaN : player._GraphValue(_value, _lines[line], frame);
            int column = Column(point);
            _values[line * _SAMPLES + column] = value;
            int index = (line / 4) * _SAMPLES + column;
            Color pixel = _pixels[index];
            int channel = line % 4;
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
            int vehicles = player._GetVehicleCount();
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

        /// <summary>
        /// The lowest and highest point in view, with a little room above and below, and the names, which change with the
        /// pilots. The advantage always goes from -100% to 100%, so its middle is neutral.
        /// </summary>
        private void WorkOutRange()
        {
            _rangeWait = _RANGE_INTERVAL;
            float low = float.PositiveInfinity;
            float high = float.NegativeInfinity;
            bool any;
            if (_value == TV_Player._GRAPH_ADVANTAGE)
            {
                // Its range is set, so all that counts is whether there's a value, and an advantage is never infinite.
                any = AnyValue();
                low = -100f;
                high = 100f;
            }
            else
            {
                for (int l = 0; l < _lineCount; l++)
                {
                    int row = l * _SAMPLES;
                    for (int k = 0; k < _SAMPLES; k++)
                    {
                        float value = _values[row + k];
                        if (value < low) low = value; // NaN isn't less or more than anything.
                        if (value > high) high = value;
                    }
                }
                any = low <= high && !float.IsInfinity(low) && !float.IsInfinity(high);
                if (!any)
                {
                    low = 0f;
                    high = 1f;
                }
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
                PlaceZero(any);
            }
            UpdateNames();
        }

        /// <summary>Whether any line has a value, rather than only NaN.</summary>
        private bool AnyValue()
        {
            int count = _lineCount * _SAMPLES;
            for (int k = 0; k < count; k++)
                if (!float.IsNaN(_values[k])) return true;
            return false;
        }

        /// <summary>A 0 on the left where the grid's line at 0 is, when it's in view and clear of the top and bottom numbers.</summary>
        private void PlaceZero(bool any)
        {
            if (!zeroText) return;
            float share = (0f - _low) / (_high - _low);
            bool shown = any && share > _ZERO_ROOM && share < 1f - _ZERO_ROOM;
            if (zeroText.gameObject.activeSelf != shown) zeroText.gameObject.SetActive(shown);
            if (!shown) return;
            RectTransform place = (RectTransform)zeroText.transform;
            place.anchorMin = new Vector2(0f, share);
            place.anchorMax = new Vector2(0f, share);
        }

        /// <summary>
        /// The texture, with what the shader needs in the last row: how many points, the range and which aircraft have a line,
        /// then the oldest point's column, how many steps the clock is past the newest point, the step and the newest point's
        /// place, then each aircraft's colour.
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
            for (int l = 0; l < _lineCount; l++) mask |= 1 << l;
            _pixels[4 * _SAMPLES] = new Color(_SAMPLES, _low, _high, mask);
            _pixels[4 * _SAMPLES + 1] = where;
            _texture.SetPixels(_pixels);
            _texture.Apply(false);
            _changed = false;
        }

        /// <summary>No lines, with nothing loaded.</summary>
        private void ClearPlot()
        {
            if (zeroText) zeroText.gameObject.SetActive(false);
            if (topText) topText.text = "";
            if (bottomText) bottomText.text = "";
            if (!_texture) return;
            _pixels[4 * _SAMPLES] = Color.clear;
            _texture.SetPixels(_pixels);
            _texture.Apply(false);
        }

        private void UpdateChecks()
        {
            int values = valueChecks.Length;
            for (int i = 0; i < values; i++) valueChecks[i].SetActive(i == _value);
            UpdateNames();
        }

        /// <summary>
        /// Each line's aircraft by who flies it now, in its colour under the plot, and, while the menu is open, each row in
        /// the list with its callsign and type, ticked or not. While 16 are ticked, the others can't be until one isn't.
        /// </summary>
        private void UpdateNames()
        {
            string legend = "";
            for (int l = 0; l < _lineCount; l++)
                legend += (legend.Length > 0 ? "    " : "") + "<color=#" + _hex[l] + "><noparse>" + player._PilotName(_lines[l]) + "</noparse></color>";
            if (_lineCount == 0 && _vehicles > 0) legend = "<color=#FFFFFF99>Tick aircraft in Values and Aircraft, or put them in the slots</color>";
            if (legendText && legendText.text != legend) legendText.text = legend;
            if (!menu || !menu.activeSelf) return;

            bool full = _pickedCount >= _PLANES;
            int rows = Mathf.Min(_aircraftCount, _planeRows.Length);
            for (int r = 0; r < rows; r++)
            {
                int vehicle = _aircraft[r];
                Color color = ColorOf(vehicle);
                string row = "<color=#" + HexColor(color) + "><noparse>" + player._PilotName(vehicle) + "</noparse></color>  <color=#FFFFFF99><noparse>" + player._CallsignAndType(vehicle) + "</noparse></color>";
                bool picked = _picked[vehicle];
                _planeRows[r]._Show(r, row, color, true, picked, picked || !full);
            }
        }

        #endregion // DRAWING

        #region PLAYBACK AND ADVANTAGE

        /// <summary>
        /// The timeline and the advantage every frame, so they move smoothly, and the time, the play icon and the slots' names
        /// a few times a second.
        /// </summary>
        private void UpdateControls()
        {
            if (timeline) timeline.SetValueWithoutNotify(controls._TimelineShare());
            UpdateAdvantage();
            _controlsWait -= Time.deltaTime;
            if (_controlsWait > 0f) return;
            _controlsWait = _CONTROLS_INTERVAL;
            if (timeText)
            {
                string time = controls._TimeText() + "   " + controls._SpeedText();
                if (timeText.text != time) timeText.text = time;
            }
            if (playIcon) playIcon.uvRect = TV_Utils.IconRect(player.IsPlaying && player.Speed != 0f ? TV_UIIcons._PAUSE : TV_UIIcons._PLAY);
            bool can = controls._CanPickSlots();
            if (slot0Button) TV_Utils.SetInteractable(slot0Button, can);
            if (slot1Button) TV_Utils.SetInteractable(slot1Button, can);
            SetSlotText(slot0Text, 0);
            SetSlotText(slot1Text, 1);
        }

        private void SetSlotText(TextMeshProUGUI text, int slot)
        {
            if (!text) return;
            string name = player._TargetShortName(player.GetSlot(slot));
            string shown = "Slot " + (slot + 1) + "\n<noparse>" + (name != "" ? name : "None") + "</noparse>";
            if (text.text != shown) text.text = shown;
        }

        /// <summary>
        /// The bar between the two slots: from the middle towards slot 1's end when slot 1 has the advantage, and towards slot
        /// 2's when slot 2 has it, in the colour of whoever has it. Empty unless both slots have an aircraft.
        /// </summary>
        private void UpdateAdvantage()
        {
            if (!advantageFill) return;
            int first = player.GetSlot(0);
            int second = player.GetSlot(1);
            bool both = player.IsLoaded && IsVehicle(first) && IsVehicle(second) && first != second;
            float advantage = both ? player._AdvantageBetweenNow(first, second) : float.NaN;
            if (float.IsNaN(advantage)) advantage = both ? 0f : -2f;
            if (Mathf.Abs(advantage - _advantageShown) < 0.005f) return;
            bool wasShown = _advantageShown > -2f;
            _advantageShown = advantage;
            bool shown = advantage > -2f;
            if (shown != wasShown || shown && (first != _barFirst || second != _barSecond)) ColorBar(first, second, shown);

            // Slot 1's end is the left.
            float at = shown ? 0.5f - advantage * 0.5f : 0.5f;
            RectTransform fill = (RectTransform)advantageFill.transform;
            fill.anchorMin = new Vector2(Mathf.Min(at, 0.5f), 0f);
            fill.anchorMax = new Vector2(Mathf.Max(at, 0.5f), 1f);
            advantageFill.color = advantage > 0f ? ColorOf(first) : shown ? ColorOf(second) : Color.clear;
            if (advantageMarker)
            {
                advantageMarker.gameObject.SetActive(shown);
                advantageMarker.anchorMin = new Vector2(at, 0f);
                advantageMarker.anchorMax = new Vector2(at, 1f);
            }
            if (!advantageText) return;
            string text;
            if (!shown) text = "Put an aircraft in each slot to see who has the advantage";
            else if (advantage >= TV_Player._CLEAR_ADVANTAGE) text = "<noparse>" + player._TargetShortName(first) + "</noparse> offensive " + (advantage * 100f).ToString("0") + "%";
            else if (advantage <= -TV_Player._CLEAR_ADVANTAGE) text = "<noparse>" + player._TargetShortName(second) + "</noparse> offensive " + (-advantage * 100f).ToString("0") + "%";
            else text = "Neutral";
            if (advantageText.text != text) advantageText.text = text;
        }

        /// <summary>The bar's halves in the slots' colours, faint, or grey with an empty slot.</summary>
        private void ColorBar(int first, int second, bool shown)
        {
            _barFirst = shown ? first : -1;
            _barSecond = shown ? second : -1;
            Color left = shown ? ColorOf(first) : Color.gray;
            Color right = shown ? ColorOf(second) : Color.gray;
            left.a = 0.3f;
            right.a = 0.3f;
            if (advantageLeft) advantageLeft.color = left;
            if (advantageRight) advantageRight.color = right;
        }

        #endregion // PLAYBACK AND ADVANTAGE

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
        public void _Value16() => ChooseValue(16);


        #endregion // EVENTS
    }
}
