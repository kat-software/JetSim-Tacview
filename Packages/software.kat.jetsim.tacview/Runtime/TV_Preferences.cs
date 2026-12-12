
using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDK3.Data;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// A window with what the local player wants to see on a table: what labels say, which lines aircraft have, and how
    /// big things are. Saved in their player data.
    /// </summary>
    /// <remarks>
    /// A declutter level is a profile: picking one sets everything else. Changing anything by itself makes the level Custom.
    /// That's one whole number, a bit per setting. How things look, which the level has nothing to do with, is two more: a
    /// bit or a step each. So saving them is a few bytes. Every table shows the same, since they hear about each other's
    /// saves through the player data.
    /// The table's view: everything that shows on the table, zoom and follow height too, is the same for everyone who
    /// hasn't turned it off, on the shared replay. Those settings are synced on the TV_PlaybackControls, and changing them
    /// changes them for everyone, if the lock lets you. The rest, such as sounds and the tablet's size, are always the
    /// player's own, and so is everything in the preview and live, which only they see.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Preferences")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_Preferences : UdonSharpBehaviour
    {
        #region SETTINGS

        // A bit each.
        public const int _PILOT = 1;
        public const int _CALLSIGN = 1 << 1;
        public const int _IAS = 1 << 2;
        public const int _CAS = 1 << 3;
        public const int _TAS = 1 << 4;
        public const int _MACH = 1 << 5;
        public const int _VERTICAL_SPEED = 1 << 6;
        public const int _ANGLE_OF_ATTACK = 1 << 7;
        public const int _G_FORCE = 1 << 8;
        public const int _TURN_RATE = 1 << 9;
        public const int _TURN_RADIUS = 1 << 10;
        public const int _KINETIC_ENERGY = 1 << 11;
        public const int _POTENTIAL_ENERGY = 1 << 12;
        public const int _SPECIFIC_ENERGY = 1 << 13;
        public const int _BANDIT_DISTANCE = 1 << 14;
        public const int _LIFT_LINE = 1 << 15;
        public const int _WING_LINE = 1 << 16; // 3-9.
        public const int _WATERLINE = 1 << 17;
        public const int _FUEL_PERCENT = 1 << 18;
        public const int _HEALTH = 1 << 19;
        public const int _FUEL_POUNDS = 1 << 20;
        public const int _ALTITUDE = 1 << 21;
        public const int _ADVANTAGE = 1 << 22; // Offensive, neutral or defensive.
        private const int _ALL = (1 << 23) - 1;

        public const int _DEFAULT = _PILOT | _CALLSIGN | _IAS | _ALTITUDE | _G_FORCE | _SPECIFIC_ENERGY | _FUEL_PERCENT | _HEALTH | _BANDIT_DISTANCE | _LIFT_LINE | _WATERLINE;
        /// <summary>For going over a fight afterwards.</summary>
        public const int _DEBRIEF = _PILOT | _CALLSIGN | _IAS | _MACH | _ANGLE_OF_ATTACK | _TURN_RATE | _TURN_RADIUS | _SPECIFIC_ENERGY | _BANDIT_DISTANCE | _ADVANTAGE | _LIFT_LINE | _WATERLINE;

        private const int _LEVEL_NONE = 0;
        private const int _LEVEL_NAMES = 1;
        private const int _LEVEL_DEFAULT = 2;
        private const int _LEVEL_CUSTOM = 3;
        private const int _LEVEL_DEBRIEF = 4; // After Custom, which was saved as 3 before there was one.
        private const int _LEVEL_MOST = _LEVEL_DEBRIEF;

        // How things look: two bits, then 4 bits for each step.
        private const int _OUTLINED = 1;
        // 2 was Enlarge When Zoomed Out, before objects always kept a least size.
        private const int _FIT_SLOTS = 4; // Zooms to fit what's in focus.
        private const int _LABELS_RIGHT = 8; // Labels to the top right of their aircraft, like Tacview's.
        private const int _STEP_MASK = 15;
        private const int _TEXT_SHIFT = 4;
        private const int _SCALE_SHIFT = 8;
        private const int _THICKNESS_SHIFT = 12;
        private const int _OPACITY_SHIFT = 16;
        public const int _SOUNDS_SHIFT = 20;
        public const int _HAPTICS_SHIFT = 24;
        private const int _USUAL_OPACITY = 3;
        private const int _USUAL_FEEDBACK = 5; // 100%.
        private const int _MOST_FEEDBACK = 9; // 200%. 1 is off.
        // How more things look, in a number of their own: 4 bits for each step, then a bit each.
        private const int _LABEL_OPACITY_SHIFT = 0;
        private const int _TEXT_OPACITY_SHIFT = 4;
        private const int _LINE_SHIFT = 8;
        // Bits 12 to 15 were the view radius, which is the table's now. LooksOf clears them in old saves, but for a radius
        // step of 1, which reads as this.
        private const int _SEPARATE_LABELS = 1 << 12; // Off is the usual: labels that overlap fold into one.
        private const int _OLD_RADIUS = 15 << 12;
        private const int _TEXT_MATCHES = 1 << 16;
        private const int _LABEL_EVERYTHING = 1 << 17; // Ground units and ships too.
        private const int _FULL_OUTSIDE_FOCUS = 1 << 18; // Off is the usual, so looks saved before it have names only outside focus.
        // Bits 17 and 18 were HP and fuel as bars, which they always are now. Old saves can still have them set.
        private const int _SIZE_SHIFT = 20;
        private const int _USUAL_SIZE = 4;
        private const int _SPEED_SHIFT = 24;
        private const int _SPEED_MASK = 7; // Its steps fit in three bits,
        private const int _TEXT_LEFT = 1 << 27; // so the fourth has labels' text on the left.
        private const int _USUAL_SPEED = 4;
        private const int _OWN_VIEW = 1 << 19; // Turned the table's view off.
        // What everyone at the table sees the same, of the display and the looks. The rest is each player's own.
        private const int _DISPLAY_VIEW = _OUTLINED | _FIT_SLOTS | _LABELS_RIGHT | _STEP_MASK << _TEXT_SHIFT | _STEP_MASK << _SCALE_SHIFT | _STEP_MASK << _THICKNESS_SHIFT | _STEP_MASK << _OPACITY_SHIFT;
        private const int _LOOKS_VIEW = _STEP_MASK << _LABEL_OPACITY_SHIFT | _STEP_MASK << _TEXT_OPACITY_SHIFT | _STEP_MASK << _LINE_SHIFT
            | _TEXT_MATCHES | _TEXT_LEFT | _LABEL_EVERYTHING | _FULL_OUTSIDE_FOCUS | _SEPARATE_LABELS;
        // Of those, what live shares too, as it decides where things are on the table: fitting the slots, which zooms.
        private const int _LIVE_DISPLAY_VIEW = _FIT_SLOTS;
        private readonly float[] _labelOpacities = { 0f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.65f, 0.7f, 0.8f, 0.9f, 1f };
        private readonly float[] _textOpacities = { 0.01f, 0.05f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1f };
        private readonly float[] _lineThicknesses = { 0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f, 2.5f, 3f, 4f, 6f, 8f };
        private readonly float[] _sizes = { 1f, 0.5f, 0.6f, 0.8f, 1f, 1.25f, 1.5f, 1.75f, 2f }; // The first is what's saved from before there was one.
        private readonly float[] _speedSteps = { 0.25f, 0.05f, 0.1f, 0.2f, 0.25f, 0.5f, 1f }; // Likewise.

        // Where things are on the table, in a number of their own: 4 bits for each step. All of it is the table's view, in live too.
        private const int _MAP_SCALE_SHIFT = 0;
        private const int _HEIGHT_SHIFT = 4;
        private const int _USUAL_MAP_SCALE = 4;
        private const int _USUAL_HEIGHT = 1;
        private const int _MAP_VIEW = _STEP_MASK << _MAP_SCALE_SHIFT | _STEP_MASK << _HEIGHT_SHIFT;
        private readonly float[] _mapScales = { 1f, 0.25f, 0.5f, 0.75f, 1f, 1.5f, 2f, 3f, 4f }; // The first is what's saved from before there was one.
        private readonly float[] _heightScales = { 1f, 1f, 1.5f, 2f, 3f, 4f, 5f }; // Likewise.

        private readonly float[] _textSizes = { 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f, 3f, 4f };
        private readonly float[] _scales = { 0.5f, 0.75f, 1f, 1.5f, 2f, 3f, 4f, 5f, 7.5f, 10f };
        private readonly float[] _thicknesses = { 0.5f, 1f, 1.5f, 2f, 2.5f, 3f, 4f, 5f, 6f, 8f };
        private readonly float[] _opacities = { 0.2f, 0f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 0.95f, 1f }; // The first is what's saved from before there was one.

        #endregion // SETTINGS

        #region PRIVATE FIELDS

        [SerializeField] private TV_Player player;
        [Tooltip("The UI these are on, if it's a tablet.")]
        [SerializeField] private TV_Tablet tablet;
        [SerializeField] private TV_PlaybackControls controls;

        [Header("World Defaults")]
        [Tooltip("Whether players see the table's view, the same for everyone, until they turn it off.")]
        [SerializeField] private bool defaultTableView = true;
        [Tooltip("What players have until they change it, and what Reset goes back to.")]
        [SerializeField] private TV_DeclutterLevel defaultLevel = TV_DeclutterLevel.Default;
        [Tooltip("In percent: 50, 75, 100, 125, 150, 175, 200, 250, 300 or 400. Another value is the nearest of those, as with the ones below.")]
        [SerializeField] private float defaultTextSize = 200f;
        [Tooltip("Off, 0, or 10 to 100 percent.")]
        [SerializeField] private float defaultTrailOpacity = 20f;
        [Tooltip("In percent: 50, 75, 100, 150, 200, 300, 400, 500, 750 or 1000.")]
        [SerializeField] private float defaultScale = 100f;
        [SerializeField] private bool defaultOutline = true;
        [Tooltip("In pixels: 0.5, 1, 1.5, 2, 2.5, 3, 4, 5, 6 or 8.")]
        [SerializeField] private float defaultOutlineThickness = 1f;
        [Tooltip("How see-through labels' backgrounds and outlines are, in percent: 0 to 100 in steps of 10, or 65.")]
        [SerializeField] private float defaultLabelOpacity = 10f;
        [Tooltip("In percent: 1, 5, or 10 to 100 in steps of 10.")]
        [SerializeField] private float defaultLabelTextOpacity = 100f;
        [Tooltip("Labels' text has their outlines' colour.")]
        [SerializeField] private bool defaultTextMatchesOutline = true;
        [Tooltip("Labels to the top right of their aircraft, like Tacview's, instead of above them in the middle.")]
        [SerializeField] private bool defaultLabelsRight;
        [Tooltip("Labels' lines start on the left, like Tacview's, instead of each in the middle.")]
        [SerializeField] private bool defaultLabelTextLeft;
        [Tooltip("Ground units and ships get labels too, not only aircraft. Recordings that don't say what each vehicle is, as SaccFlight's, label everything either way.")]
        [SerializeField] private bool defaultLabelEverything;
        [Tooltip("While anything's in focus, the other labels only have their names, so a busy area stays readable.")]
        [SerializeField] private bool defaultNamesOutsideFocus = true;
        [Tooltip("Labels that overlap on the viewer's screen fold into one, the one in focus or else the nearest, which says how many more are behind it.")]
        [SerializeField] private bool defaultMergeLabels = true;
        [Tooltip("The zoom fits what's in focus every frame: both focus slots when they're full, or else the moving aircraft. The zoom slider is relative to it. Off, it's relative to where most of the recording's aircraft fly.")]
        [SerializeField] private bool defaultFitSlots;
        [Tooltip("The lift vector's, 3-9 line's and waterline's, in percent: 25, 50, 75, 100, 125, 150, 200, 250, 300, 400, 600 or 800.")]
        [SerializeField] private float defaultLineThickness = 100f;
        [Tooltip("In percent: 50, 60, 80, 100, 125, 150, 175 or 200.")]
        [SerializeField] private float defaultTabletSize = 100f;
        [Tooltip("How big the map is drawn, times the table's own scale: 0.25, 0.5, 0.75, 1, 1.5, 2, 3 or 4. The view radius stays the table's, so a smaller map shows more of it.")]
        [SerializeField] private float defaultMapScale = 1f;
        [Tooltip("Height exaggeration: how much heights are stretched, so terrain and altitude differences stand out: 1, 1.5, 2, 3, 4 or 5 times. Models keep their shapes.")]
        [SerializeField] private float defaultHeightScale = 1f;
        [Tooltip("How much the speed buttons change the playback speed, in percent: 5, 10, 20, 25, 50 or 100.")]
        [SerializeField] private float defaultSpeedStep = 25f;
        [SerializeField] private TV_IconPack defaultIcons;
        [Tooltip("In percent, 0 to 200 in steps of 25.")]
        [SerializeField] private float defaultSounds = 100f;
        [Tooltip("In percent, 0 to 200 in steps of 25.")]
        [SerializeField] private float defaultHaptics = 100f;

        [Header("Window")]
        [SerializeField] private GameObject window;
        [Tooltip("Covers the preferences while it's shown.")]
        [SerializeField] private GameObject credits;
        [Tooltip("Closed with the window.")]
        [SerializeField] private TV_Keybinds keybinds;
        [Tooltip("The chosen declutter level.")]
        [SerializeField] private TextMeshProUGUI levelText;
        [Tooltip("The declutter levels to choose from, shown while that menu is open.")]
        [SerializeField] private GameObject[] levelOptions = new GameObject[0];
        [Tooltip("The chosen speeds.")]
        [SerializeField] private TextMeshProUGUI speedText;
        [SerializeField] private GameObject[] speedOptions = new GameObject[0];
        [Tooltip("The chosen energies.")]
        [SerializeField] private TextMeshProUGUI energyText;
        [SerializeField] private GameObject[] energyOptions = new GameObject[0];
        [Tooltip("The chosen fuel units.")]
        [SerializeField] private TextMeshProUGUI fuelText;
        [SerializeField] private GameObject[] fuelOptions = new GameObject[0];
        [Tooltip("The check mark of each setting, by its bit: pilot, callsign, IAS, CAS, TAS, Mach, VS, AoA, G, TRT, TRD, KE, PE, SE, distance, lift, 3-9, waterline, fuel in percent, HP, fuel in pounds, altitude.")]
        [SerializeField] private GameObject[] checks = new GameObject[0];
        [Tooltip("The check mark of each declutter level.")]
        [SerializeField] private GameObject[] levelChecks = new GameObject[0];
        [SerializeField] private TextMeshProUGUI textSizeText;
        [SerializeField] private TextMeshProUGUI scaleText;
        [SerializeField] private GameObject outlineCheck;
        [SerializeField] private TextMeshProUGUI thicknessText;
        [SerializeField] private TextMeshProUGUI opacityText;
        [SerializeField] private TextMeshProUGUI labelOpacityText;
        [SerializeField] private TextMeshProUGUI textOpacityText;
        [SerializeField] private TextMeshProUGUI lineText;
        [SerializeField] private TextMeshProUGUI sizeText;
        [SerializeField] private TextMeshProUGUI speedStepText;
        [SerializeField] private TextMeshProUGUI mapScaleText;
        [SerializeField] private TextMeshProUGUI heightScaleText;
        [SerializeField] private GameObject textMatchesCheck;
        [SerializeField] private GameObject fitSlotsCheck;
        [SerializeField] private GameObject labelsRightCheck;
        [SerializeField] private GameObject textLeftCheck;
        [SerializeField] private GameObject labelEverythingCheck;
        [SerializeField] private GameObject namesOutsideFocusCheck;
        [SerializeField] private GameObject mergeLabelsCheck;
        [Tooltip("Where the preferences are shown as JSON to copy, and pasted to bring them in.")]
        [SerializeField] private TMP_InputField shareField;
        [Tooltip("What exporting or importing did.")]
        [SerializeField] private TextMeshProUGUI shareText;
        [Tooltip("The chosen icons.")]
        [SerializeField] private TextMeshProUGUI iconsText;
        [SerializeField] private GameObject[] iconOptions = new GameObject[0];
        [Tooltip("The check mark of each icon pack.")]
        [SerializeField] private GameObject[] iconChecks = new GameObject[0];
        [Tooltip("The icon packs' names.")]
        [SerializeField] private string[] iconNames = new string[0];
        [SerializeField] private TextMeshProUGUI soundsText;
        [SerializeField] private TextMeshProUGUI hapticsText;
        [Tooltip("What the reset button says. It asks before it resets.")]
        [SerializeField] private TextMeshProUGUI resetText;
        [Tooltip("The check mark of Same View for Everyone.")]
        [SerializeField] private GameObject tableViewCheck;
        [Tooltip("Says whose view the settings are, and who can change it.")]
        [SerializeField] private TextMeshProUGUI tableViewText;

        [Tooltip("The table's, which hears about changes straight away. Other ones hear once they're saved.")]
        [SerializeField] private TV_UIFeedback feedback;
        [Tooltip("The table's, likewise.")]
        [SerializeField] private TV_UIIcons icons;

        public const string _ICONS_KEY = "JetSimTacview-Icons";
        private const string _LOOKS_KEY = "JetSimTacview-Looks";
        private const string _KEY = "JetSimTacview-Preferences";
        public const string _DISPLAY_KEY = "JetSimTacview-Display";
        private const string _MAP_KEY = "JetSimTacview-Map";
        private const int _VERSION_SHIFT = 28;
        private const int _VERSION = 1;
        private const int _LEVEL_SHIFT = 24;
        public const string _RESET_LABEL = "Reset to the World's Defaults";
        private const float _RESET_WAIT = 4f; // For the second click.
        private const float _SAVE_DELAY = 1f; // After the last change, so a few quick ones are one save.

        private VRCPlayerApi _localPlayer;
        private bool _restored; // Writing before that does nothing, and would lose what was saved.
        private int _settings;
        private int _level;
        private int _display;
        private int _looks;
        private int _icons;
        private int _map;
        private int _defaultSettings; // The world's, which the table's view is until someone changes it.
        private int _defaultLevel;
        private int _defaultDisplay;
        private int _defaultLooks;
        private int _defaultMap;
        // What the player was last given, so the table's view being synced again changes nothing that's the same.
        private int _appliedSettings = -1;
        private int _appliedLevel = -1;
        private int _appliedDisplay = -1;
        private int _appliedLooks = -1;
        private int _appliedMap = -1;
        private bool _unsaved;
        private VRCTweenHandle _save;
        private bool _resetting; // Asking.
        private VRCTweenHandle _reset;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void Start()
        {
            _localPlayer = Networking.LocalPlayer;
            if (window) window.SetActive(false);
            if (credits) credits.SetActive(false);
            SetMenus(false, false, false, false, false);
            SetDefaults();
            if (_restored) Load(_localPlayer);
        }

        #endregion // UNITY

        #region VRC OVERRIDES

        public override void OnPlayerRestored(VRCPlayerApi restored)
        {
            if (!restored.isLocal) return;
            _restored = true;
            if (_unsaved) SaveSoon(); // Changed before it loaded.
            else Load(restored);
        }

        /// <remarks>Another table's window may have saved.</remarks>
        public override void OnPlayerDataUpdated(VRCPlayerApi updated, PlayerData.Info[] infos)
        {
            if (updated.isLocal && _restored && !_unsaved) Load(updated);
        }

        #endregion // VRC OVERRIDES

        #region SAVING

        private void Load(VRCPlayerApi from)
        {
            LoadLevel(from);
            LoadIcons(from);
            LoadLooks(from);
            LoadMap(from);
            if (!PlayerData.TryGetInt(from, _DISPLAY_KEY, out int display)) return;
            if (display >> _VERSION_SHIFT != _VERSION) return;
            display = DisplayOf(display);
            if (display == _display) return;
            _display = display;
            ApplyDisplay();
        }

        private void LoadLooks(VRCPlayerApi from)
        {
            if (!PlayerData.TryGetInt(from, _LOOKS_KEY, out int looks)) return;
            // Fitting the focus slots was briefly bit 28 here, which the version is in, so those saves read as version 2.
            if (looks >> _VERSION_SHIFT != _VERSION && looks >> _VERSION_SHIFT != _VERSION + 1) return;
            looks = LooksOf(looks);
            if (looks == _looks) return;
            bool wanted = _WantsTableView();
            _looks = looks;
            ApplyLooks();
            if (_WantsTableView() != wanted && controls) controls._OnViewModeChanged();
        }

        private void LoadMap(VRCPlayerApi from)
        {
            if (!PlayerData.TryGetInt(from, _MAP_KEY, out int map)) return;
            if (map >> _VERSION_SHIFT != _VERSION) return;
            map = MapOf(map);
            if (map == _map) return;
            _map = map;
            ApplyMap();
        }

        private void LoadIcons(VRCPlayerApi from)
        {
            if (!PlayerData.TryGetInt(from, _ICONS_KEY, out int saved)) return;
            if (saved == _icons || saved < 0 || saved >= iconNames.Length) return;
            _icons = saved;
            ApplyIcons();
        }

        private void LoadLevel(VRCPlayerApi from)
        {
            if (!PlayerData.TryGetInt(from, _KEY, out int saved)) return;
            if (saved >> _VERSION_SHIFT != _VERSION) return;
            int settings = saved & _ALL;
            int level = Mathf.Clamp((saved >> _LEVEL_SHIFT) & 15, _LEVEL_NONE, _LEVEL_MOST);
            // A profile is what it is now, also if it was something else when it was saved.
            if (level != _LEVEL_CUSTOM) settings = Profile(level);
            if (settings == _settings && level == _level) return;
            _settings = settings;
            _level = level;
            Apply();
        }

        /// <summary>Saved display bits as they are now: steps saved as 0 from before they were there are the usual ones.</summary>
        private int DisplayOf(int display)
        {
            display &= (1 << _VERSION_SHIFT) - 1;
            if (((display >> _OPACITY_SHIFT) & _STEP_MASK) == 0) display |= _USUAL_OPACITY << _OPACITY_SHIFT;
            if (((display >> _SOUNDS_SHIFT) & _STEP_MASK) == 0) display |= _USUAL_FEEDBACK << _SOUNDS_SHIFT;
            if (((display >> _HAPTICS_SHIFT) & _STEP_MASK) == 0) display |= _USUAL_FEEDBACK << _HAPTICS_SHIFT;
            return display;
        }

        /// <summary>Saved looks bits as they are now, likewise.</summary>
        private int LooksOf(int looks)
        {
            looks &= (1 << _VERSION_SHIFT) - 1;
            if ((looks & _OLD_RADIUS & ~_SEPARATE_LABELS) != 0) looks &= ~_OLD_RADIUS;
            if (((looks >> _SIZE_SHIFT) & _STEP_MASK) == 0) looks |= _USUAL_SIZE << _SIZE_SHIFT;
            if (((looks >> _SPEED_SHIFT) & _SPEED_MASK) == 0) looks |= _USUAL_SPEED << _SPEED_SHIFT;
            return looks;
        }

        /// <summary>Saved map bits as they are now, likewise.</summary>
        private int MapOf(int map)
        {
            map &= _MAP_VIEW;
            if (((map >> _MAP_SCALE_SHIFT) & _STEP_MASK) == 0) map |= _USUAL_MAP_SCALE << _MAP_SCALE_SHIFT;
            if (((map >> _HEIGHT_SHIFT) & _STEP_MASK) == 0) map |= _USUAL_HEIGHT << _HEIGHT_SHIFT;
            return map;
        }

        private void SaveSoon()
        {
            _unsaved = true;
            _save.Kill();
            if (_restored) _save = VRCTween.DelayedCall(this, nameof(_SaveNow), _SAVE_DELAY);
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _SaveNow()
        {
            _save.Kill();
            if (!_unsaved || !_restored) return;
            _unsaved = false;
            PlayerData.SetInt(_KEY, _VERSION << _VERSION_SHIFT | _level << _LEVEL_SHIFT | _settings);
            PlayerData.SetInt(_DISPLAY_KEY, _VERSION << _VERSION_SHIFT | _display);
            PlayerData.SetInt(_LOOKS_KEY, _VERSION << _VERSION_SHIFT | _looks);
            PlayerData.SetInt(_ICONS_KEY, _icons);
            PlayerData.SetInt(_MAP_KEY, _VERSION << _VERSION_SHIFT | _map);
        }

        #endregion // SAVING

        #region SHARING

        private const string _SHARE_FORMAT = "JetSim Tacview preferences";
        private const int _SHARE_VERSION = 1;
        private const string _SHARE_BAD = "That isn't preferences text from a Tacview table.";

        /// <summary>
        /// Puts the local player's own preferences and keybinds in the share field as JSON, to copy. They're the numbers
        /// they're saved as, so a later version reads them as the saves from before it.
        /// </summary>
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _ExportPreferences()
        {
            if (!shareField) return;
            var data = new DataDictionary();
            data["format"] = _SHARE_FORMAT;
            data["version"] = _SHARE_VERSION;
            data["level"] = _level;
            data["labels"] = _settings;
            data["display"] = _display;
            data["looks"] = _looks & ~_OWN_VIEW; // Whether they see the table's view is theirs to choose.
            data["icons"] = _icons;
            data["map"] = _map;
            if (keybinds) data["keys"] = keybinds._ExportKeys();
            if (!VRCJson.TrySerializeToJson(data, JsonExportType.Minify, out DataToken json))
            {
                ShowShare("Couldn't put them into text.");
                return;
            }
            shareField.text = json.String;
            ShowShare("Copy the text above to keep your preferences, or give it to someone. Import puts it back.");
        }

        /// <summary>Reads preferences and keybinds from JSON that export made, and saves them as the local player's own.</summary>
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _ImportPreferences()
        {
            if (!shareField) return;
            if (!VRCJson.TryDeserializeFromJson(shareField.text, out DataToken token) || token.TokenType != TokenType.DataDictionary)
            {
                ShowShare(_SHARE_BAD);
                return;
            }
            DataDictionary data = token.DataDictionary;
            if (!data.TryGetValue("format", TokenType.String, out DataToken format) || format.String != _SHARE_FORMAT)
            {
                ShowShare(_SHARE_BAD);
                return;
            }
            int level = Mathf.Clamp(ReadShared(data, "level", _level), _LEVEL_NONE, _LEVEL_MOST);
            int settings = ReadShared(data, "labels", _settings) & _ALL;
            _settings = level == _LEVEL_CUSTOM ? settings : Profile(level);
            _level = level;
            _display = DisplayOf(ReadShared(data, "display", _display));
            _looks = (LooksOf(ReadShared(data, "looks", _looks)) & ~_OWN_VIEW) | (_looks & _OWN_VIEW);
            int icons = ReadShared(data, "icons", _icons);
            if (icons >= 0 && icons < iconNames.Length) _icons = icons;
            _map = MapOf(ReadShared(data, "map", _map));
            if (keybinds && data.TryGetValue("keys", TokenType.DataDictionary, out DataToken keys)) keybinds._ImportKeys(keys.DataDictionary);
            Apply();
            ApplyDisplay();
            ApplyLooks();
            ApplyIcons();
            ApplyMap();
            SaveSoon();
            ShowShare("Imported, and saved as yours.");
        }

        /// <summary>A whole number from the JSON, which has them as doubles, or what it is now.</summary>
        private int ReadShared(DataDictionary data, string name, int now) =>
            data.TryGetValue(name, TokenType.Double, out DataToken value) ? (int)value.Double : now;

        private void ShowShare(string text)
        {
            if (shareText) shareText.text = text;
        }

        #endregion // SHARING

        #region DEFAULTS

        /// <summary>What the world has, for a player who hasn't changed anything.</summary>
        private void SetDefaults()
        {
            _defaultLevel = (int)defaultLevel;
            _defaultSettings = Profile(_defaultLevel);
            _defaultDisplay = (defaultOutline ? _OUTLINED : 0)
                | (defaultFitSlots ? _FIT_SLOTS : 0) | (defaultLabelsRight ? _LABELS_RIGHT : 0)
                | Nearest(_textSizes, 0, defaultTextSize / 100f) << _TEXT_SHIFT
                | Nearest(_scales, 0, defaultScale / 100f) << _SCALE_SHIFT
                | Nearest(_thicknesses, 0, defaultOutlineThickness) << _THICKNESS_SHIFT
                | Nearest(_opacities, 1, defaultTrailOpacity / 100f) << _OPACITY_SHIFT
                | FeedbackStep(defaultSounds) << _SOUNDS_SHIFT
                | FeedbackStep(defaultHaptics) << _HAPTICS_SHIFT;
            _defaultLooks = Nearest(_labelOpacities, 0, defaultLabelOpacity / 100f) << _LABEL_OPACITY_SHIFT
                | Nearest(_textOpacities, 0, defaultLabelTextOpacity / 100f) << _TEXT_OPACITY_SHIFT
                | Nearest(_lineThicknesses, 0, defaultLineThickness / 100f) << _LINE_SHIFT
                | Nearest(_sizes, 1, defaultTabletSize / 100f) << _SIZE_SHIFT
                | Nearest(_speedSteps, 1, defaultSpeedStep / 100f) << _SPEED_SHIFT
                | (defaultTextMatchesOutline ? _TEXT_MATCHES : 0)
                | (defaultTableView ? 0 : _OWN_VIEW) | (defaultLabelTextLeft ? _TEXT_LEFT : 0)
                | (defaultLabelEverything ? _LABEL_EVERYTHING : 0) | (defaultNamesOutsideFocus ? 0 : _FULL_OUTSIDE_FOCUS)
                | (defaultMergeLabels ? 0 : _SEPARATE_LABELS);
            _level = _defaultLevel;
            _settings = _defaultSettings;
            _display = _defaultDisplay;
            _defaultMap = Nearest(_mapScales, 1, defaultMapScale) << _MAP_SCALE_SHIFT | Nearest(_heightScales, 1, defaultHeightScale) << _HEIGHT_SHIFT;
            _looks = _defaultLooks;
            _map = _defaultMap;
            _icons = (int)defaultIcons;
            Apply();
            ApplyDisplay();
            ApplyLooks();
            ApplyMap();
            ApplyIcons();
            ShowTableView();
        }

        #endregion // DEFAULTS

        #region TABLE VIEW

        private bool TableView() => controls && controls._IsTableView();

        /// <summary>The bits of the display that are the table's now: all of its view's in the shared replay, its placement's in live, or none.</summary>
        private int DisplayView() => TableView() ? _DISPLAY_VIEW : controls && controls._IsLiveTableView() ? _LIVE_DISPLAY_VIEW : 0;

        /// <summary>Likewise for the looks, which are only the table's in the shared replay.</summary>
        private int LooksView() => TableView() ? _LOOKS_VIEW : 0;

        private int TableLabels() => controls._HasTableView() ? controls._GetTableLabels() : _defaultLevel << _LEVEL_SHIFT | _defaultSettings;
        private int TableDisplay() => controls._HasTableView() ? controls._GetTableDisplay() : _defaultDisplay & _DISPLAY_VIEW;
        private int TableLooks() => controls._HasTableView() ? controls._GetTableLooks() : _defaultLooks & _LOOKS_VIEW;
        private int TableMap() => controls._HasTableView() ? MapOf(controls._GetTableMap()) : _defaultMap;

        /// <summary>Whether the map scale and height are the table's now: in the shared replay, and in live, as they decide where things are.</summary>
        private bool MapView() => controls && (controls._IsTableView() || controls._IsLiveTableView());

        // What shows: the table's view, with the player's own for what's theirs.
        private int Settings() => TableView() ? TableLabels() & _ALL : _settings;
        private int Level() => TableView() ? Mathf.Clamp((TableLabels() >> _LEVEL_SHIFT) & 15, _LEVEL_NONE, _LEVEL_MOST) : _level;
        private int Display()
        {
            int view = DisplayView();
            return view != 0 ? (_display & ~view) | (TableDisplay() & view) : _display;
        }

        private int Map() => MapView() ? TableMap() : _map;

        private int Looks()
        {
            int view = LooksView();
            return view != 0 ? (_looks & ~view) | (TableLooks() & view) : _looks;
        }

        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal bool _WantsTableView() => (_looks & _OWN_VIEW) == 0;

        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal int _DefaultLabels() => _defaultLevel << _LEVEL_SHIFT | _defaultSettings;

        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal int _DefaultDisplay() => _defaultDisplay & _DISPLAY_VIEW;

        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal int _DefaultLooks() => _defaultLooks & _LOOKS_VIEW;

        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal int _DefaultMap() => _defaultMap;

        /// <summary>The table's view, or the player's own, changed: shows what's different.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _OnTableView()
        {
            if (Settings() != _appliedSettings || Level() != _appliedLevel) Apply();
            if (Display() != _appliedDisplay) ApplyDisplay();
            if (Looks() != _appliedLooks) ApplyLooks();
            if (Map() != _appliedMap) ApplyMap();
            ShowTableView();
        }

        private void ShowTableView()
        {
            bool wants = _WantsTableView();
            if (tableViewCheck) tableViewCheck.SetActive(wants);
            if (!tableViewText) return;
            if (!wants) tableViewText.text = "These are only yours, and so are the zoom and Follow Height.";
            else if (controls && controls._IsLocalView()) tableViewText.text = "In the preview and live these are yours, but for fitting the slots, the map scale and the height in live, which are the table's.";
            else if (!controls || controls._MayChangeView()) tableViewText.text = "Everyone at the table sees what these show, with the same zoom. Changing them changes them for everyone.";
            else tableViewText.text = "Everyone at the table sees what these show. It's locked, so you can't change them. Turn this off to use your own.";
        }

        private void WriteLabels(int settings, int level)
        {
            if (TableView())
            {
                if (controls._MayChangeView()) controls._SetTableView(level << _LEVEL_SHIFT | settings, TableDisplay(), TableLooks(), false);
                else _OnTableView();
                return;
            }
            _settings = settings;
            _level = level;
            Apply();
            SaveSoon();
        }

        /// <summary>The table's part goes to the table, and the player's own part to them.</summary>
        private void WriteDisplay(int display)
        {
            int view = DisplayView();
            if (view != 0 && (display & view) != (TableDisplay() & view))
            {
                if (!controls._MayChangeView())
                {
                    _OnTableView();
                    return;
                }
                controls._SetTableView(TableLabels(), (TableDisplay() & ~view) | (display & view), TableLooks(), false);
            }
            int own = (_display & view) | (display & ~view);
            if (own != _display)
            {
                _display = own;
                SaveSoon();
            }
            ApplyDisplay();
        }

        private void WriteLooks(int looks)
        {
            int view = LooksView();
            if (view != 0 && (looks & view) != (TableLooks() & view))
            {
                if (!controls._MayChangeView())
                {
                    _OnTableView();
                    return;
                }
                controls._SetTableView(TableLabels(), TableDisplay(), (TableLooks() & ~view) | (looks & view), false);
            }
            int own = (_looks & view) | (looks & ~view);
            if (own != _looks)
            {
                _looks = own;
                SaveSoon();
            }
            ApplyLooks();
        }

        /// <summary>All of it is the table's while it's shared, so it goes to the table then, and to the player otherwise.</summary>
        private void WriteMap(int map)
        {
            if (MapView())
            {
                if (controls._MayChangeView()) controls._SetTableMap(map);
                else _OnTableView();
                return;
            }
            _map = map;
            SaveSoon();
            ApplyMap();
        }

        #endregion // TABLE VIEW

        #region CHANGING

        private static int Nearest(float[] values, int lowest, float value)
        {
            int nearest = lowest;
            int count = values.Length;
            for (int i = lowest + 1; i < count; i++)
                if (Mathf.Abs(values[i] - value) < Mathf.Abs(values[nearest] - value)) nearest = i;
            return nearest;
        }

        private static int FeedbackStep(float percent) => Mathf.Clamp(Mathf.RoundToInt(percent / 25f) + 1, 1, _MOST_FEEDBACK);

        private static int Profile(int level) => level == _LEVEL_NONE ? 0 : level == _LEVEL_NAMES ? _PILOT : level == _LEVEL_DEBRIEF ? _DEBRIEF : _DEFAULT;

        private void SetLevel(int level)
        {
            SetMenus(false, false, false, false, false);
            if (level == Level()) return;
            WriteLabels(level != _LEVEL_CUSTOM ? Profile(level) : Settings(), level);
        }

        private void Toggle(int setting)
        {
            int settings = Settings() ^ setting;
            if (feedback) feedback._Toggled((settings & setting) != 0);
            WriteLabels(settings, _LEVEL_CUSTOM);
        }

        private void Apply()
        {
            int settings = Settings();
            int level = Level();
            _appliedSettings = settings;
            _appliedLevel = level;
            player._SetShown(settings);

            int count = checks.Length;
            for (int i = 0; i < count; i++) checks[i].SetActive((settings & 1 << i) != 0);
            int levels = levelChecks.Length;
            for (int i = 0; i < levels; i++) levelChecks[i].SetActive(i == level);
            if (levelText) levelText.text = level == _LEVEL_NONE ? "No Labels" : level == _LEVEL_NAMES ? "Names Only" : level == _LEVEL_DEFAULT ? "Default" : level == _LEVEL_DEBRIEF ? "Debrief" : "Custom";
            if (speedText) speedText.text = Chosen(_IAS, "IAS", _CAS, "CAS", _TAS, "TAS");
            if (energyText) energyText.text = Chosen(_KINETIC_ENERGY, "KE", _POTENTIAL_ENERGY, "PE", _SPECIFIC_ENERGY, "SE");
            if (fuelText) fuelText.text = Chosen(_FUEL_PERCENT, "Percent", _FUEL_POUNDS, "Pounds", 0, "");
        }

        private void ToggleDisplay(int setting)
        {
            int display = Display() ^ setting;
            if (feedback) feedback._Toggled((display & setting) != 0);
            WriteDisplay(display);
        }

        /// <summary>Moves one of the steps up or down.</summary>
        private void Step(int shift, float[] values, int lowest, int by)
        {
            int highest = values.Length - 1;
            int step = Mathf.Clamp(StepOf(shift, values) + by, lowest, highest);
            SetStep(shift, step);
            if (feedback) feedback._Stepped(by > 0, (float)(step - lowest) / (highest - lowest));
        }

        private void StepFeedback(int shift, int by)
        {
            int step = Mathf.Clamp(((Display() >> shift) & _STEP_MASK) + by, 1, _MOST_FEEDBACK);
            SetStep(shift, step);
            if (!feedback) return;
            feedback._Stepped(by > 0, (step - 1f) / (_MOST_FEEDBACK - 1f));
            if (shift == _HAPTICS_SHIFT) feedback._Try();
        }

        private void SetStep(int shift, int step)
        {
            int display = Display() & ~(_STEP_MASK << shift) | step << shift;
            if (display == Display()) return;
            WriteDisplay(display);
        }

        private int StepOf(int shift, float[] values) => Mathf.Min((Display() >> shift) & _STEP_MASK, values.Length - 1);

        private void ApplyDisplay()
        {
            int shown = Display();
            _appliedDisplay = shown;
            float textSize = _textSizes[StepOf(_TEXT_SHIFT, _textSizes)];
            float scale = _scales[StepOf(_SCALE_SHIFT, _scales)];
            float thickness = _thicknesses[StepOf(_THICKNESS_SHIFT, _thicknesses)];
            bool outlined = (shown & _OUTLINED) != 0;
            float opacity = _opacities[StepOf(_OPACITY_SHIFT, _opacities)];
            player._SetDisplay(outlined, thickness, scale, textSize, opacity);
            bool fit = (shown & _FIT_SLOTS) != 0;
            bool right = (shown & _LABELS_RIGHT) != 0;
            player._SetFitSlots(fit);
            player._SetLabelsRight(right);
            if (fitSlotsCheck) fitSlotsCheck.SetActive(fit);
            if (labelsRightCheck) labelsRightCheck.SetActive(right);
            float sounds = TV_Utils.FeedbackStrength(_display, _SOUNDS_SHIFT); // Always the player's own.
            float haptics = TV_Utils.FeedbackStrength(_display, _HAPTICS_SHIFT);
            if (feedback) feedback._SetStrengths(sounds, haptics);

            if (outlineCheck) outlineCheck.SetActive(outlined);
            if (textSizeText) textSizeText.text = (textSize * 100f).ToString("0") + "%";
            if (scaleText) scaleText.text = (scale * 100f).ToString("0") + "%";
            if (thicknessText) thicknessText.text = thickness.ToString("0.#");
            if (opacityText) opacityText.text = opacity > 0f ? (opacity * 100f).ToString("0") + "%" : "Off";
            if (soundsText) soundsText.text = sounds > 0f ? (sounds * 100f).ToString("0") + "%" : "Off";
            if (hapticsText) hapticsText.text = haptics > 0f ? (haptics * 100f).ToString("0") + "%" : "Off";
        }

        private void ToggleLook(int setting)
        {
            int looks = Looks() ^ setting;
            if (feedback) feedback._Toggled((looks & setting) != 0);
            WriteLooks(looks);
        }

        private void StepLook(int shift, float[] values, int lowest, int by)
        {
            int highest = values.Length - 1;
            int step = Mathf.Clamp(LookStep(shift, values) + by, lowest, highest);
            int looks = Looks() & ~(MaskOf(shift) << shift) | step << shift;
            if (feedback) feedback._Stepped(by > 0, (float)(step - lowest) / (highest - lowest));
            if (looks == Looks()) return;
            WriteLooks(looks);
        }

        private int LookStep(int shift, float[] values) => Mathf.Min((Looks() >> shift) & MaskOf(shift), values.Length - 1);

        private int MaskOf(int shift) => shift == _SPEED_SHIFT ? _SPEED_MASK : _STEP_MASK;

        private void ApplyLooks()
        {
            int looks = Looks();
            _appliedLooks = looks;
            float labelOpacity = _labelOpacities[LookStep(_LABEL_OPACITY_SHIFT, _labelOpacities)];
            float textOpacity = _textOpacities[LookStep(_TEXT_OPACITY_SHIFT, _textOpacities)];
            float line = _lineThicknesses[LookStep(_LINE_SHIFT, _lineThicknesses)];
            bool textMatches = (looks & _TEXT_MATCHES) != 0;
            bool left = (looks & _TEXT_LEFT) != 0;
            player._SetLabelTextLeft(left);
            if (textLeftCheck) textLeftCheck.SetActive(left);
            bool everything = (looks & _LABEL_EVERYTHING) != 0;
            player._SetLabelEverything(everything);
            if (labelEverythingCheck) labelEverythingCheck.SetActive(everything);
            bool names = (looks & _FULL_OUTSIDE_FOCUS) == 0;
            player._SetNamesOutsideFocus(names);
            if (namesOutsideFocusCheck) namesOutsideFocusCheck.SetActive(names);
            bool merge = (looks & _SEPARATE_LABELS) == 0;
            player._SetMergeLabels(merge);
            if (mergeLabelsCheck) mergeLabelsCheck.SetActive(merge);

            player._SetLabelLook(labelOpacity, textOpacity, textMatches);
            player._SetLineThickness(line);
            float size = _sizes[LookStep(_SIZE_SHIFT, _sizes)];
            if (tablet) tablet._SetSize(size);

            if (labelOpacityText) labelOpacityText.text = labelOpacity > 0f ? (labelOpacity * 100f).ToString("0") + "%" : "Off";
            if (textOpacityText) textOpacityText.text = (textOpacity * 100f).ToString("0") + "%";
            if (lineText) lineText.text = (line * 100f).ToString("0") + "%";
            float speedStep = _speedSteps[LookStep(_SPEED_SHIFT, _speedSteps)];
            if (controls) controls._SetSpeedStep(speedStep);
            if (speedStepText) speedStepText.text = (speedStep * 100f).ToString("0") + "%";
            if (sizeText) sizeText.text = (size * 100f).ToString("0") + "%";
            if (textMatchesCheck) textMatchesCheck.SetActive(textMatches);

        }

        private void SetIcons(int pack)
        {
            SetMenus(false, false, false, false, false);
            if (pack == _icons) return;
            _icons = pack;
            ApplyIcons();
            SaveSoon();
        }

        private void ApplyIcons()
        {
            if (icons) icons._SetPack(_icons);
            if (iconsText) iconsText.text = iconNames[_icons];
            int count = iconChecks.Length;
            for (int i = 0; i < count; i++) iconChecks[i].SetActive(i == _icons);
        }

        private string Chosen(int a, string nameA, int b, string nameB, int c, string nameC)
        {
            int settings = Settings();
            string chosen = (settings & a) != 0 ? nameA : "";
            if ((settings & b) != 0) chosen += (chosen != "" ? ", " : "") + nameB;
            if ((settings & c) != 0) chosen += (chosen != "" ? ", " : "") + nameC;
            return chosen != "" ? chosen : "None";
        }

        private void SetMenus(bool levels, bool speeds, bool energies, bool fuels, bool packs)
        {
            foreach (GameObject option in levelOptions) option.SetActive(levels);
            foreach (GameObject option in speedOptions) option.SetActive(speeds);
            foreach (GameObject option in energyOptions) option.SetActive(energies);
            foreach (GameObject option in fuelOptions) option.SetActive(fuels);
            foreach (GameObject option in iconOptions) option.SetActive(packs);
        }

        private bool IsOpen(GameObject[] options) => options.Length > 0 && options[0].activeSelf;

        #endregion // CHANGING

        private void StepMap(int shift, float[] values, int by)
        {
            int highest = values.Length - 1;
            int now = Mathf.Min((Map() >> shift) & _STEP_MASK, highest);
            int step = Mathf.Clamp(now + by, 1, highest);
            if (feedback) feedback._Stepped(by > 0, (step - 1f) / (highest - 1));
            if (step == now) return;
            WriteMap(Map() & ~(_STEP_MASK << shift) | step << shift);
        }

        private float MapValue(int shift, float[] values) => values[Mathf.Min((Map() >> shift) & _STEP_MASK, values.Length - 1)];

        private void ApplyMap()
        {
            _appliedMap = Map();
            float mapScale = MapValue(_MAP_SCALE_SHIFT, _mapScales);
            float heightScale = MapValue(_HEIGHT_SHIFT, _heightScales);
            player._SetMapScales(mapScale, heightScale);
            if (mapScaleText) mapScaleText.text = mapScale.ToString("0.##") + "x";
            if (heightScaleText) heightScaleText.text = heightScale.ToString("0.#") + "x";
        }

        #region UI EVENTS

        // All public for UI buttons. Don't call them.

        public void _Open()
        {
            if (window) window.SetActive(true);
        }

        public void _Close()
        {
            SetMenus(false, false, false, false, false);
            _StopResetting();
            if (credits) credits.SetActive(false);
            if (keybinds) keybinds._KeybindsBack();
            if (window) window.SetActive(false);
            _SaveNow();
        }

        /// <summary>The first click asks, and the second one within a few seconds resets.</summary>
        public void _Reset()
        {
            SetMenus(false, false, false, false, false);
            if (!_resetting)
            {
                _resetting = true;
                if (resetText) resetText.text = "Click again to reset everything here";
                _reset.Kill();
                _reset = VRCTween.DelayedCall(this, nameof(_StopResetting), _RESET_WAIT);
                return;
            }
            _StopResetting();
            SetDefaults();
            SaveSoon();
            // The table's view too, for someone who can change it.
            if (TableView() && controls._MayChangeView()) controls._SetTableView(_DefaultLabels(), _DefaultDisplay(), _DefaultLooks(), true);
            else if (MapView() && controls._MayChangeView()) controls._SetTableMap(_defaultMap); // Live only shares the map's part.
            if (controls) controls._OnViewModeChanged();
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _StopResetting()
        {
            _reset.Kill();
            _resetting = false;
            if (resetText) resetText.text = _RESET_LABEL;
        }

        /// <summary>The table's view, or the player's own.</summary>
        public void _ToggleTableView()
        {
            _looks ^= _OWN_VIEW;
            if (feedback) feedback._Toggled(_WantsTableView());
            SaveSoon();
            if (controls) controls._OnViewModeChanged();
            else _OnTableView();
        }

        public void _Credits()
        {
            if (credits) credits.SetActive(true);
        }

        public void _CreditsBack()
        {
            if (credits) credits.SetActive(false);
        }

        public void _LevelMenu() => SetMenus(!IsOpen(levelOptions), false, false, false, false);
        public void _SpeedMenu() => SetMenus(false, !IsOpen(speedOptions), false, false, false);
        public void _EnergyMenu() => SetMenus(false, false, !IsOpen(energyOptions), false, false);
        public void _FuelMenu() => SetMenus(false, false, false, !IsOpen(fuelOptions), false);
        public void _IconsMenu() => SetMenus(false, false, false, false, !IsOpen(iconOptions));

        public void _Icons0() => SetIcons(0);
        public void _Icons1() => SetIcons(1);
        public void _Icons2() => SetIcons(2);
        public void _Icons3() => SetIcons(3);
        public void _Icons4() => SetIcons(4);

        public void _LevelNone() => SetLevel(_LEVEL_NONE);
        public void _LevelNames() => SetLevel(_LEVEL_NAMES);
        public void _LevelDefault() => SetLevel(_LEVEL_DEFAULT);
        public void _LevelCustom() => SetLevel(_LEVEL_CUSTOM);
        public void _LevelDebrief() => SetLevel(_LEVEL_DEBRIEF);

        public void _TogglePilot() => Toggle(_PILOT);
        public void _ToggleCallsign() => Toggle(_CALLSIGN);
        public void _ToggleIas() => Toggle(_IAS);
        public void _ToggleCas() => Toggle(_CAS);
        public void _ToggleTas() => Toggle(_TAS);
        public void _ToggleMach() => Toggle(_MACH);
        public void _ToggleVerticalSpeed() => Toggle(_VERTICAL_SPEED);
        public void _ToggleAngleOfAttack() => Toggle(_ANGLE_OF_ATTACK);
        public void _ToggleGForce() => Toggle(_G_FORCE);
        public void _ToggleTurnRate() => Toggle(_TURN_RATE);
        public void _ToggleTurnRadius() => Toggle(_TURN_RADIUS);
        public void _ToggleKineticEnergy() => Toggle(_KINETIC_ENERGY);
        public void _TogglePotentialEnergy() => Toggle(_POTENTIAL_ENERGY);
        public void _ToggleSpecificEnergy() => Toggle(_SPECIFIC_ENERGY);
        public void _ToggleFuelPercent() => Toggle(_FUEL_PERCENT);
        public void _ToggleFuelPounds() => Toggle(_FUEL_POUNDS);
        public void _ToggleHealth() => Toggle(_HEALTH);
        public void _ToggleBanditDistance() => Toggle(_BANDIT_DISTANCE);
        public void _ToggleAdvantage() => Toggle(_ADVANTAGE);
        public void _ToggleLiftLine() => Toggle(_LIFT_LINE);
        public void _ToggleWingLine() => Toggle(_WING_LINE);
        public void _ToggleWaterline() => Toggle(_WATERLINE);

        public void _ToggleOutline() => ToggleDisplay(_OUTLINED);
        public void _TextSmaller() => Step(_TEXT_SHIFT, _textSizes, 0, -1);
        public void _TextBigger() => Step(_TEXT_SHIFT, _textSizes, 0, 1);
        public void _ObjectsSmaller() => Step(_SCALE_SHIFT, _scales, 0, -1);
        public void _ObjectsBigger() => Step(_SCALE_SHIFT, _scales, 0, 1);
        public void _OutlineThinner() => Step(_THICKNESS_SHIFT, _thicknesses, 0, -1);
        public void _OutlineThicker() => Step(_THICKNESS_SHIFT, _thicknesses, 0, 1);
        public void _TrailsFainter() => Step(_OPACITY_SHIFT, _opacities, 1, -1);
        public void _TrailsStronger() => Step(_OPACITY_SHIFT, _opacities, 1, 1);
        public void _ToggleAltitude() => Toggle(_ALTITUDE);
        public void _ToggleTextMatches() => ToggleLook(_TEXT_MATCHES);

        public void _ToggleFitSlots() => ToggleDisplay(_FIT_SLOTS);
        public void _MapSmaller() => StepMap(_MAP_SCALE_SHIFT, _mapScales, -1);
        public void _MapBigger() => StepMap(_MAP_SCALE_SHIFT, _mapScales, 1);
        public void _HeightLower() => StepMap(_HEIGHT_SHIFT, _heightScales, -1);
        public void _HeightHigher() => StepMap(_HEIGHT_SHIFT, _heightScales, 1);
        public void _ToggleLabelsRight() => ToggleDisplay(_LABELS_RIGHT);
        public void _ToggleTextLeft() => ToggleLook(_TEXT_LEFT);
        public void _ToggleLabelEverything() => ToggleLook(_LABEL_EVERYTHING);
        public void _ToggleNamesOutsideFocus() => ToggleLook(_FULL_OUTSIDE_FOCUS);
        public void _ToggleMergeLabels() => ToggleLook(_SEPARATE_LABELS);
        public void _LabelsFainter() => StepLook(_LABEL_OPACITY_SHIFT, _labelOpacities, 0, -1);
        public void _LabelsStronger() => StepLook(_LABEL_OPACITY_SHIFT, _labelOpacities, 0, 1);
        public void _TextFainter() => StepLook(_TEXT_OPACITY_SHIFT, _textOpacities, 0, -1);
        public void _TextStronger() => StepLook(_TEXT_OPACITY_SHIFT, _textOpacities, 0, 1);
        public void _LinesThinner() => StepLook(_LINE_SHIFT, _lineThicknesses, 0, -1);
        public void _LinesThicker() => StepLook(_LINE_SHIFT, _lineThicknesses, 0, 1);
        public void _SpeedStepSmaller() => StepLook(_SPEED_SHIFT, _speedSteps, 1, -1);
        public void _SpeedStepBigger() => StepLook(_SPEED_SHIFT, _speedSteps, 1, 1);
        public void _TabletSmaller() => StepLook(_SIZE_SHIFT, _sizes, 1, -1);
        public void _TabletBigger() => StepLook(_SIZE_SHIFT, _sizes, 1, 1);
        public void _SoundsQuieter() => StepFeedback(_SOUNDS_SHIFT, -1);
        public void _SoundsLouder() => StepFeedback(_SOUNDS_SHIFT, 1);
        public void _HapticsWeaker() => StepFeedback(_HAPTICS_SHIFT, -1);
        public void _HapticsStronger() => StepFeedback(_HAPTICS_SHIFT, 1);

        #endregion // UI EVENTS
    }
}
