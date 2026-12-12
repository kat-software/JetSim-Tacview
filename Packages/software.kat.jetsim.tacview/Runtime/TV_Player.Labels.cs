
using TMPro;
using UnityEngine;
using VRC.SDKBase;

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
        private const float _LABEL_INTERVAL = 1f / 30f; // Seconds between texts while playing, since TextMeshPro takes long to lay one out.
        private const float _DATA_WINDOW = 1f; // Seconds to either side, as Tacview.
        private const float _KNOTS = 1.943844f; // From m/s.
        private const float _FEET = 3.28084f; // From metres.
        private const float _FEET_PER_MINUTE = 196.8504f; // From m/s.
        private const float _NAUTICAL_MILE = 1852f; // Metres.
        private const float _GRAVITY = 9.80665f;
        private const float _SEA_LEVEL_SOUND = 340.294f; // m/s.
        private const float _CHARACTER_WIDTH = 0.0051f; // In map units, at the size of the prefab's text.
        private const float _LINE_HEIGHT = 0.0098f;
        // Every line is _LINE_HEIGHT apart, in a 3D text's tenths. Left to itself, TextMeshPro spaces a line by its tallest
        // glyph, so a name with a glyph from a taller fallback font, as ｜ is, would push the lines off their bars.
        private const string _LINE_HEIGHT_TAG = "<line-height=0.098>";
        private const float _TEXT_MIDDLE = 0.00295f; // A line's middle over its baseline, at the prefab's text size: Liberation Sans' (ascent + descent) / 2.
        private const float _PANEL_PADDING = 0.008f;
        private const int _LEAST_WIDTH = 8; // Characters.
        private const float _RIGHT_GAP = 0.006f; // From the label's place to a top-right label's left edge, at the size of the prefab's text.

        private bool _labelsRight; // To the top right of the aircraft, like Tacview's.
        private bool _labelEverything; // Ground units and ships too, not only aircraft.
        private bool _namesOutsideFocus; // While anything's in focus, the rest only have their names.
        private bool[] _labelled = new bool[0]; // Whether each vehicle is an aircraft, or anything when the recording doesn't say.
        private bool _labelTextLeft; // Lines start on the left, like Tacview's, wherever the label is.
        private const float _SLOW = 15f; // m/s. Below it, angles mean nothing.
        private const float _STRAIGHT = 0.5f; // Degrees a second. Below it, there's no turn to have a radius.
        private const float _MAX_ACCELERATION = 400f; // m/s². Beyond it, it's a teleport.
        private const float _POUNDS = 2.204623f; // From kg.
        private const int _ANY_LABEL = TV_Preferences._BANDIT_DISTANCE - 1 | TV_Preferences._FUEL_PERCENT | TV_Preferences._FUEL_POUNDS | TV_Preferences._HEALTH | TV_Preferences._ALTITUDE | TV_Preferences._ADVANTAGE;
        private const int _ANY_DATA = _ANY_LABEL & ~(TV_Preferences._PILOT | TV_Preferences._CALLSIGN);
        private const int _ANY_MOTION = TV_Preferences._VERTICAL_SPEED | TV_Preferences._ANGLE_OF_ATTACK | TV_Preferences._G_FORCE | TV_Preferences._TURN_RATE | TV_Preferences._TURN_RADIUS;

        private int _shown = TV_Preferences._DEFAULT; // The viewer's preferences, a bit each.
        private float[] _speeds;
        private float[] _verticalGs; // Null when the recording has none.
        private float[] _fuels; // Parts of a full tank. NaN where it isn't known.
        private float[] _healths; // From 0 to 1, like the fuels.
        private float[] _fullFuels; // In kg, 0 where it isn't known.
        private float _seaLevel;
        private int[] _labelPairs = new int[0]; // The frame pair each label's text is for.
        private Transform[] _labelPanels = new Transform[0];
        private Transform[] _labelTextPlaces = new Transform[0];
        private Renderer[] _labelPanelRenderers = new Renderer[0];
        private Vector2[] _labelSizes = new Vector2[0]; // Characters and lines each panel is sized for.
        private readonly Vector4 _NO_BARS = new Vector4(-1f, 0f, -1f, 0f);
        private Vector4[] _labelBars = new Vector4[0]; // Each one's health and fuel, and where those bars are.
        private float[] _labelBarHalves = new float[0];
        private readonly Vector4 _NO_ADVANTAGE_BAR = new Vector4(0f, -1f, 0f, 0f);
        private Vector4[] _labelAdvantageBars = new Vector4[0]; // Each one's advantage from -1 to 1, and where its bar is.
        private Material _labelMaterial; // Every panel's.
        private Color _labelFill;
        private Color _labelTextColor = Color.black;
        private float _labelOpacity = _USUAL_OPACITY; // The viewer's preferences.
        private float _textOpacity = 1f;
        private bool _textMatches; // The text has the outline's colour.
        private const float _USUAL_OPACITY = 0.65f; // From here, the outline is all there.
        public const string _SEE_THROUGH = "_Udon_TV_LabelSeeThrough"; // TV_Text's.
        private const float _BAR_SHARE = 0.44f; // Of a line's height, half a bar.
        private int _labelCursor;
        private int _labelRevision; // Goes up whenever what labels say or look like changes, but for the time, for TV_SlotLabel.
        private float _labelWait; // Seconds until the next text, while playing.

        // The text being put together.
        private string _labelText = "";
        private int _labelLines;
        private int _labelWidest;
        private float _barHealth; // Or -1.
        private float _barFuel;
        private int _barHealthLine;
        private int _barFuelLine;
        private float _barAdvantage;
        private int _barAdvantageLine; // Or -1.

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetShown(int settings)
        {
            if (settings == _shown) return;
            bool hadLabels = ShowsLabels();
            bool hadLinks = ShowsLinks();
            _shown = settings;
            _labelRevision++;
            ApplyLines();
            if (!_isLoaded) return;
            int count = _labelPairs.Length;
            for (int i = 0; i < count; i++) _labelPairs[i] = _UNWRITTEN;
            for (int i = 0; i < _vehicleCount; i++)
                if (_visible[i] && _labels[i])
                {
                    if (ShowsOwnLabel(i)) SetLabelText(i);
                    if (hadLabels != ShowsLabels()) _labels[i].gameObject.SetActive(ShowsOwnLabel(i));
                }
            if (hadLinks && !ShowsLinks()) HideLinks();
            if (FacesViewer()) UpdateEnabled();
            if (!_isPlaying) ApplyTime(); // Labels that were off are somewhere else.
        }

        private bool ShowsLabels() => (_shown & _ANY_LABEL) != 0;

        /// <summary>Whether a vehicle has a label: an aircraft, or anything when the viewer wants every label.</summary>
        private bool HasLabel(int vehicle) => ShowsLabels() && (_labelEverything || _labelled[vehicle]);

        /// <summary>Only a name, as something else is in focus.</summary>
        private bool NameOnly(int vehicle) => _namesOutsideFocus && vehicle != _slot0 && vehicle != _slot1 && HasSlots();

        /// <summary>What a label's text is for: the frame pair, or 0 when it has no flight data, so it's only written once.</summary>
        private int LabelStamp(int vehicle) => (_shown & _ANY_DATA) != 0 && !NameOnly(vehicle) ? _pair : 0;

        /// <summary>Whether a vehicle is an aircraft by its object type, like Tacview's "Air+FixedWing". No type counts as one.</summary>
        private static bool IsAircraftType(string objectType) => string.IsNullOrEmpty(objectType) || ("+" + objectType + "+").Contains("+Air+");

        private bool FacesViewer() => labelPrefab && (ShowsLabels() || ShowsLinks());

        private const int _UNWRITTEN = -2; // Not any pair.

        /// <summary>Rebuilds the text of the next label that's out of date, if there is one.</summary>
        private void UpdateNextLabel()
        {
            if (!ShowsLabels()) return; // None has one, and the cursor would come round to where it is.
            int n = _vehicleCount;
            // ShowsOwnLabel and LabelStamp, with what's the same for every vehicle worked out once, as this runs every frame.
            bool everything = _labelEverything;
            int dataStamp = (_shown & _ANY_DATA) != 0 ? _pair : 0;
            bool namesOnly = _namesOutsideFocus && HasSlots();
            int slot0 = _slot0;
            int slot1 = _slot1;
            for (int step = 0; step < n; step++)
            {
                _labelCursor = _labelCursor + 1 < n ? _labelCursor + 1 : 0;
                int i = _labelCursor;
                if (!_visible[i] || !(everything || _labelled[i])) continue;
                int lead = _groupOf[i];
                if (lead != _NO_GROUP && lead != i) continue;
                if (_labelPairs[i] == (namesOnly && i != slot0 && i != slot1 ? 0 : dataStamp)) continue;
                SetLabelText(i);
                _labelWait = _LABEL_INTERVAL;
                return;
            }
        }

        /// <summary>
        /// The labels of the aircraft in the focus slots, every frame the clock moves, ahead of the others, which take turns.
        /// They're the ones being looked at.
        /// </summary>
        private void WriteSlotLabels()
        {
            WriteSlotLabel(_slot0);
            if (_slot1 != _slot0) WriteSlotLabel(_slot1);
        }

        private void WriteSlotLabel(int vehicle)
        {
            if (vehicle < 0 || vehicle >= _vehicleCount || !_visible[vehicle] || !ShowsOwnLabel(vehicle)) return;
            SetLabelText(vehicle);
        }

        private void SetLabelText(int vehicle)
        {
            TextMeshPro text = _labelTexts[vehicle];
            _labelPairs[vehicle] = LabelStamp(vehicle);
            _labelPilots[vehicle] = _currentPilots[vehicle];
            if (!text) return;

            ComposeLabel(vehicle);
            _labelAdversaries[vehicle] = _addedAdversary;
            _labelPercents[vehicle] = _addedPercent;
            string written = WrittenLabel();
            if (text.text != written) text.text = written; // TextMeshPro lays it out again even when it's the same.
            SetBars(vehicle);

            // The panel is about as big as the text needs. Udon can't ask the text itself.
            Transform panel = _labelPanels[vehicle];
            Vector2 size = new Vector2(_labelWidest, _labelLines);
            if (!panel || _labelSizes[vehicle] == size) return;
            _labelSizes[vehicle] = size;
            Transform place = _labelTextPlaces[vehicle];
            if (_labelsRight) SizePanelRight(panel, place, _labelWidest, _labelLines);
            else SizePanel(panel, place, _labelWidest, _labelLines);
        }

        /// <summary>The text for a label's TextMeshPro, with how its lines are laid out.</summary>
        private string WrittenLabel() => _labelTextLeft ? "<align=left>" + _LINE_HEIGHT_TAG + _labelText : _LINE_HEIGHT_TAG + _labelText;

        /// <summary>Puts a label's lines together in _labelText, with the bars behind them.</summary>
        private void ComposeLabel(int vehicle)
        {
            _labelText = "";
            _labelLines = 0;
            _labelWidest = _LEAST_WIDTH;
            _barHealth = -1f;
            _barFuel = -1f;
            _barAdvantageLine = -1;
            _addedAdversary = -1;
            _addedPercent = float.NaN;
            bool nameOnly = NameOnly(vehicle);
            if ((_shown & TV_Preferences._PILOT) != 0)
            {
                string pilot = _currentPilots[vehicle];
                AddLabelLine(string.IsNullOrEmpty(pilot) ? _UNOCCUPIED : pilot);
            }
            // With only a name, the callsign and type are it when there's no pilot line.
            if ((_shown & TV_Preferences._CALLSIGN) != 0 || (nameOnly && _labelLines == 0)) AddLabelLine(_callsigns[vehicle] + "  " + _vehicleTypes[vehicle]);
            if (_pair >= 0 && (_shown & _ANY_DATA) != 0 && !nameOnly) AddFlightData(vehicle);
            // The labels folded into it.
            if (_mergeLabels && vehicle < _groupOf.Length && _groupOf[vehicle] == vehicle && _groupSizes[vehicle] > 1)
                AddLabelLine("+" + (_groupSizes[vehicle] - 1) + " more");
        }

        /// <summary>Labels to the top right of their aircraft, like Tacview's, or above them in the middle.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetLabelsRight(bool right)
        {
            if (right == _labelsRight) return;
            _labelsRight = right;
            WriteLabelsAgain();
        }

        /// <summary>Labels' lines start on the left, like Tacview's, or each in the middle.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetLabelTextLeft(bool left)
        {
            if (left == _labelTextLeft) return;
            _labelTextLeft = left;
            WriteLabelsAgain();
        }

        /// <summary>Ground units and ships get labels too, or only aircraft.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetLabelEverything(bool everything)
        {
            if (everything == _labelEverything) return;
            _labelEverything = everything;
            _labelRevision++;
            if (!_isLoaded) return;
            for (int i = 0; i < _vehicleCount; i++)
            {
                if (!_labels[i] || !_visible[i] || _labelled[i]) continue;
                bool shows = ShowsOwnLabel(i);
                if (shows) SetLabelText(i);
                _labels[i].gameObject.SetActive(shows);
            }
        }

        /// <summary>While anything's in focus, the rest of the labels only have names.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetNamesOutsideFocus(bool names)
        {
            if (names == _namesOutsideFocus) return;
            _namesOutsideFocus = names;
            if (HasSlots()) WriteLabelsAgain();
        }

        private void WriteLabelsAgain()
        {
            _labelRevision++;
            int count = _labelPairs.Length;
            for (int i = 0; i < count; i++)
            {
                if (!_labels[i]) continue;
                _labelPairs[i] = _UNWRITTEN;
                _labelSizes[i] = Vector2.zero; // So it's laid out again.
                if (_isLoaded && i < _vehicleCount && _visible[i] && ShowsOwnLabel(i)) SetLabelText(i);
            }
        }

        /// <summary>
        /// The text's first baseline, from the middle of the panel. The text is on its baseline rather than in the middle,
        /// which TextMeshPro would work out from the tallest glyphs, so its lines stay where the bars are.
        /// </summary>
        private static Vector3 TextBaseline(int lines) => new Vector3(0f, (lines - 1) * 0.5f * _LINE_HEIGHT - _TEXT_MIDDLE, 0f);

        /// <summary>The panel and text with their bottom left a little right of the label's place, the text as wide as the panel.</summary>
        private static void SizePanelRight(Transform panel, Transform text, int characters, int lines)
        {
            float height = lines * _LINE_HEIGHT + _PANEL_PADDING;
            float width = characters * _CHARACTER_WIDTH + _PANEL_PADDING;
            Vector3 middle = new Vector3(_RIGHT_GAP + width * 0.5f, height * 0.5f, 0f);
            if (text)
            {
                text.localPosition = middle + TextBaseline(lines);
                ((RectTransform)text).sizeDelta = new Vector2(width - _PANEL_PADDING, height);
            }
            panel.localScale = new Vector3(width, height, 1f);
            panel.localPosition = middle + new Vector3(0f, 0f, 0.0005f);
        }

        /// <summary>The viewer's preferences for what labels look like.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetLabelLook(float opacity, float textOpacity, bool textMatches)
        {
            if (opacity == _labelOpacity && textOpacity == _textOpacity && textMatches == _textMatches) return;
            _labelOpacity = opacity;
            _textOpacity = textOpacity;
            _textMatches = textMatches;
            _labelRevision++;
            ApplyLabelMaterial();
            int count = _labelPairs.Length;
            for (int i = 0; i < count; i++)
            {
                if (!_labels[i]) continue;
                if (i < _vehicleCount) ApplyLabel(i);
            }
            ApplyLinkLooks();
        }

        /// <summary>A panel's renderer, with the material every panel shares.</summary>
        private Renderer LabelRenderer(Transform panel)
        {
            Renderer panelRenderer = panel.GetComponent<Renderer>();
            if (!_labelMaterial)
            {
                _labelMaterial = panelRenderer.material;
                _labelFill = _labelMaterial.GetColor("_Fill");
                TextMeshPro text = labelPrefab.GetComponentInChildren<TextMeshPro>(true);
                if (text) _labelTextColor = text.color;
                ApplyLabelMaterial();
            }
            panelRenderer.sharedMaterial = _labelMaterial;
            return panelRenderer;
        }

        private void ApplyLabelMaterial()
        {
            if (!_labelMaterial) return;
            Color fill = _labelFill;
            fill.a = _labelOpacity;
            _labelMaterial.SetColor("_Fill", fill);
            _labelMaterial.SetFloat("_BarOpacity", _textOpacity);
            VRCShader.SetGlobalFloat(VRCShader.PropertyToID(_SEE_THROUGH), 1f - _labelOpacity); // For the text of a label behind it.
        }

        /// <summary>The outline is as strong as the background gets, sooner.</summary>
        private float OutlineOpacity() => Mathf.Min(_labelOpacity / _USUAL_OPACITY, 1f);

        /// <summary>A label's colours, and how much of it shows.</summary>
        private void ApplyLabel(int vehicle)
        {
            Color outline = _iconColors[vehicle];
            if (_labelTexts[vehicle])
            {
                Color color = _textMatches ? outline : _labelTextColor;
                color.a = _textOpacity;
                if (_labelTexts[vehicle].color != color) _labelTexts[vehicle].color = color;
            }
            Renderer panelRenderer = _labelPanelRenderers[vehicle];
            if (!panelRenderer) return;
            outline.a = OutlineOpacity();
            _propertyBlock.Clear();
            _propertyBlock.SetColor("_Color", outline);
            _propertyBlock.SetVector("_Bars", _labelBars[vehicle]);
            _propertyBlock.SetFloat("_BarHalf", _labelBarHalves[vehicle]);
            _propertyBlock.SetVector("_AdvantageBar", _labelAdvantageBars[vehicle]);
            _propertyBlock.SetFloat(_vehicleId, vehicle);
            _propertyBlock.SetFloat(_riseId, _labelRises[vehicle]);
            panelRenderer.SetPropertyBlock(_propertyBlock);
            _propertyBlock.Clear();
        }

        /// <summary>Where the bars behind the text that was just put together are.</summary>
        private void SetBars(int vehicle)
        {
            Vector4 bars;
            float half;
            Vector4 advantage;
            ComposeBars(out bars, out half, out advantage);
            if (bars == _labelBars[vehicle] && half == _labelBarHalves[vehicle] && advantage == _labelAdvantageBars[vehicle]) return;
            _labelBars[vehicle] = bars;
            _labelBarHalves[vehicle] = half;
            _labelAdvantageBars[vehicle] = advantage;
            ApplyLabel(vehicle);
        }

        private void ComposeBars(out Vector4 bars, out float half, out Vector4 advantage)
        {
            bars = _NO_BARS;
            half = 0f;
            advantage = _NO_ADVANTAGE_BAR;
            if (_barHealth < 0f && _barFuel < 0f && _barAdvantageLine < 0) return;
            float height = _labelLines * _LINE_HEIGHT + _PANEL_PADDING;
            half = _BAR_SHARE * _LINE_HEIGHT / height;
            bars = new Vector4(_barHealth, BarMiddle(_barHealthLine, height), _barFuel, BarMiddle(_barFuelLine, height));
            if (_barAdvantageLine >= 0) advantage = new Vector4(_barAdvantage, BarMiddle(_barAdvantageLine, height), 0f, 0f);
        }

        /// <summary>The middle of a line, from the bottom, of the panel's height.</summary>
        private float BarMiddle(int line, float height) => (_PANEL_PADDING * 0.5f + (_labelLines - line - 0.5f) * _LINE_HEIGHT) / height;

        private static void SizePanel(Transform panel, Transform text, int characters, int lines)
        {
            float height = lines * _LINE_HEIGHT + _PANEL_PADDING;
            Vector3 middle = new Vector3(0f, height * 0.5f, 0f);
            if (text)
            {
                text.localPosition = middle + TextBaseline(lines);
                // As wide as the panel, so text on the left starts at its edge.
                ((RectTransform)text).sizeDelta = new Vector2(characters * _CHARACTER_WIDTH, height);
            }
            if (!panel) return;
            panel.localScale = new Vector3(characters * _CHARACTER_WIDTH + _PANEL_PADDING, height, 1f);
            panel.localPosition = middle + new Vector3(0f, 0f, 0.0005f);
        }

        private void AddLabelLine(string line)
        {
            _labelText = _labelLines > 0 ? _labelText + "\n" + line : line;
            _labelLines++;
            if (line.Length > _labelWidest) _labelWidest = line.Length;
        }

        /// <summary>A line in white, over a bar.</summary>
        private void AddBarLine(string line)
        {
            string text = "<color=#FFFFFF>" + line + "</color>";
            _labelText = _labelLines > 0 ? _labelText + "\n" + text : text;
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
                string calibrated = (TV_Flight.CalibratedAirspeed(mach, altitude) * _KNOTS).ToString("0");
                if ((shown & TV_Preferences._IAS) != 0) AddLabelLine("IAS " + calibrated);
                if ((shown & TV_Preferences._CAS) != 0) AddLabelLine("CAS " + calibrated);
            }
            if ((shown & TV_Preferences._TAS) != 0) AddLabelLine("TAS " + (airSpeed * _KNOTS).ToString("0"));
            if ((shown & TV_Preferences._MACH) != 0) AddLabelLine("Mach " + mach.ToString("0.00"));
            if ((shown & TV_Preferences._ALTITUDE) != 0) AddLabelLine("ALT " + (altitude * _FEET).ToString("0"));
            if ((shown & _ANY_MOTION) != 0) AddMotion(vehicle, slot, here);

            // Per weight, so as heights: what the speed, the height and both are worth.
            float kinetic = airSpeed * airSpeed / (2f * _GRAVITY);
            if ((shown & TV_Preferences._KINETIC_ENERGY) != 0) AddLabelLine("KE " + (kinetic * _FEET).ToString("0"));
            if ((shown & TV_Preferences._POTENTIAL_ENERGY) != 0) AddLabelLine("PE " + (altitude * _FEET).ToString("0"));
            if ((shown & TV_Preferences._SPECIFIC_ENERGY) != 0) AddLabelLine("SE " + ((altitude + kinetic) * _FEET).ToString("0"));
            if ((shown & (TV_Preferences._FUEL_PERCENT | TV_Preferences._FUEL_POUNDS)) != 0) AddFuel(vehicle, slot);
            if ((shown & TV_Preferences._HEALTH) != 0) AddHealth(slot);
            if ((shown & TV_Preferences._ADVANTAGE) != 0) AddAdvantage(vehicle);
        }

        /// <summary>
        /// Over a bar, in pounds, as Tacview shows it, or in percent, or both. Pounds are percent where a full tank's weight
        /// isn't known. Nothing where the fuel isn't.
        /// </summary>
        private void AddFuel(int vehicle, int slot)
        {
            float fuel = _fuels[slot];
            if (float.IsNaN(fuel)) return;
            float full = _fullFuels[vehicle];
            bool pounds = full > 0f && (_shown & TV_Preferences._FUEL_POUNDS) != 0;
            _barFuel = Mathf.Clamp01(fuel);
            _barFuelLine = _labelLines;
            string percent = (fuel * 100f).ToString("0") + "%";
            string weight = pounds ? (fuel * full * _POUNDS).ToString("0") : "";
            AddBarLine("Fuel " + (!pounds ? percent : (_shown & TV_Preferences._FUEL_PERCENT) == 0 ? weight : weight + ", " + percent));
        }

        /// <summary>Over a bar, in percent, and only 0% when there's none left. Nothing where it isn't known.</summary>
        private void AddHealth(int slot)
        {
            float health = _healths[slot];
            if (float.IsNaN(health)) return;
            float percent = health * 100f;
            if (percent > 0f && percent < 1f) percent = 1f;
            _barHealth = Mathf.Clamp01(health);
            _barHealthLine = _labelLines;
            AddBarLine("HP " + percent.ToString("0") + "%");
        }

        private void AddMotion(int vehicle, int slot, Vector3 here)
        {
            int shown = _shown;
            Vector3 velocity;
            Vector3 acceleration;
            MotionAt(vehicle, _pair, out velocity, out acceleration);
            float speed = velocity.magnitude;
            if ((shown & TV_Preferences._VERTICAL_SPEED) != 0) AddLabelLine("VS " + (velocity.y * _FEET_PER_MINUTE).ToString("+0;-0;0"));

            // Parked, these lines stay, so a label doesn't change its size.
            bool flying = speed >= _SLOW;
            Vector4 turn = _rotations[slot];
            Quaternion rotation = new Quaternion(turn.x, turn.y, turn.z, turn.w);
            if ((shown & TV_Preferences._ANGLE_OF_ATTACK) != 0)
                AddLabelLine("AoA " + (flying ? TV_Flight.AngleOfAttack(velocity, rotation).ToString("0.0") : "–"));
            if ((shown & TV_Preferences._G_FORCE) != 0)
            {
                float recordedG = _verticalGs != null ? _verticalGs[slot] : float.NaN;
                float g = float.IsNaN(recordedG) ? TV_Flight.LoadFactor(acceleration, rotation) : recordedG;
                AddLabelLine("G " + g.ToString("0.0"));
            }
            if ((shown & (TV_Preferences._TURN_RATE | TV_Preferences._TURN_RADIUS)) == 0) return;
            float turnDegrees = TV_Flight.TurnRate(velocity, acceleration);
            if ((shown & TV_Preferences._TURN_RATE) != 0) AddLabelLine("TRT " + (flying ? turnDegrees.ToString("0.0") : "–"));
            float radius = TV_Flight.TurnRadius(velocity, acceleration);
            if ((shown & TV_Preferences._TURN_RADIUS) != 0) AddLabelLine("TRD " + (float.IsNaN(radius) ? "–" : (radius * _FEET).ToString("0")));
        }

        /// <summary>
        /// A vehicle's velocity and acceleration at a frame, from the frames within a second to either side, as Tacview works
        /// them out. A jump faster than any aircraft accelerates, such as a respawn, counts as none.
        /// </summary>
        private void MotionAt(int vehicle, int frame, out Vector3 velocity, out Vector3 acceleration)
        {
            int n = _vehicleCount;
            int last = _frameCount - 1;
            int now = frame;
            Vector3 here = _positions[now * n + vehicle];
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
            acceleration = span > 0f ? (velocityAfter - velocityBefore) / span : Vector3.zero;
            if (acceleration.sqrMagnitude > _MAX_ACCELERATION * _MAX_ACCELERATION)
            {
                acceleration = Vector3.zero;
                velocityBefore = velocityAfter;
            }
            velocity = (velocityBefore + velocityAfter) * 0.5f;
        }

        #endregion // LABEL TEXTS

        #region SLOT LABELS

        /// <summary>What labels are written for: the frame pair, or -1 with nothing loaded.</summary>
        /// <remarks>Called by TV_SlotLabel.</remarks>
        internal int _GetLabelPair() => _isLoaded ? _pair : -1;

        /// <summary>Goes up whenever what labels say or look like changes, but for the time.</summary>
        /// <remarks>Called by TV_SlotLabel.</remarks>
        internal int _GetLabelRevision() => _labelRevision;

        /// <summary>Whether labels show the advantage, which changes every frame the clock moves, not only with the pair.</summary>
        /// <remarks>Called by TV_SlotLabel.</remarks>
        internal bool _LabelsShowAdvantage() => (_shown & TV_Preferences._ADVANTAGE) != 0;

        /// <summary>
        /// An aircraft's label, as this table's is now, on a TV_SlotLabel's own: the same lines, layout, colours and bars, all
        /// of it there. Hidden when it's not an aircraft, or the table has no label for it now.
        /// </summary>
        /// <remarks>Called by TV_SlotLabel.</remarks>
        internal void _WriteSlotLabel(int vehicle, GameObject label, TextMeshPro text, Transform textPlace, Transform panel, Renderer panelRenderer)
        {
            bool shows = _isLoaded && vehicle >= 0 && vehicle < _vehicleCount && _visible[vehicle] && labelPrefab && ShowsLabels();
            if (label.activeSelf != shows) label.SetActive(shows);
            if (!shows) return;

            ComposeLabel(vehicle);
            string written = WrittenLabel();
            if (text.text != written) text.text = written;
            if (_labelsRight) SizePanelRight(panel, textPlace, _labelWidest, _labelLines);
            else SizePanel(panel, textPlace, _labelWidest, _labelLines);

            Color outline = _iconColors[vehicle];
            Color color = _textMatches ? outline : _labelTextColor;
            color.a = _textOpacity;
            text.color = color;
            if (!_labelMaterial) LabelRenderer(panel); // No label on the table yet.
            if (panelRenderer.sharedMaterial != _labelMaterial) panelRenderer.sharedMaterial = _labelMaterial;
            Vector4 bars;
            float half;
            Vector4 advantage;
            ComposeBars(out bars, out half, out advantage);
            outline.a = OutlineOpacity();
            _propertyBlock.Clear();
            _propertyBlock.SetColor("_Color", outline);
            _propertyBlock.SetVector("_Bars", bars);
            _propertyBlock.SetFloat("_BarHalf", half);
            _propertyBlock.SetVector("_AdvantageBar", advantage);
            panelRenderer.SetPropertyBlock(_propertyBlock);
            _propertyBlock.Clear();
        }

        #endregion // SLOT LABELS
    }
}
