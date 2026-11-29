
using System;
using UdonSharp;
using UnityEngine;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>How the compact format codes its values. The header says which, so a reader handles both.</summary>
    public enum TV_CompactCoder
    {
        /// <summary>The smallest. The default.</summary>
        Range = 0,
        /// <summary>About 8% bigger, and about twice as fast to decode.</summary>
        Huffman = 1,
    }

    /// <summary>How the compact format stores bullets. The header says which, so a reader handles both.</summary>
    public enum TV_BulletDetail
    {
        /// <summary>When each gun fired and where it aimed, and bullets made up from that. About half the size of a gunfight. The default.</summary>
        Bursts = 0,
        /// <summary>Every recorded bullet, and the hits.</summary>
        All = 1,
    }

    /// <summary>
    /// Writes the recorder's last recording in the compact format, version 5, for sharing, saving and exporting.
    /// </summary>
    /// <remarks>
    /// Follows the converter's Compact and CompactCoding classes, the reference implementation, value for value. See
    /// Docs/Playback.md, "Compact format", for the layout.
    /// </remarks>
    [Singleton]
    [AddComponentMenu("/")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_CompactWriter : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector] private TV_Recorder recorder_Singleton;

        #endregion // VRRefAssist

        #region PUBLIC FIELDS

        [Tooltip("Range is the smallest. Huffman is about 8% bigger and decodes about twice as fast.")]
        [SerializeField] private TV_CompactCoder coder;
        [Tooltip("Bursts stores when each gun fired and makes tracers up from that, for about half the size of a gunfight. All stores every recorded bullet. The log export always has every one.")]
        [SerializeField] private TV_BulletDetail bulletDetail;

        #endregion // PUBLIC FIELDS

        #region PRIVATE FIELDS

        private const int _VERSION = 5;
        private const float _POSITION_TOLERANCE = 2f; // Metres.
        private const float _ROTATION_TOLERANCE = 2f; // Degrees.
        private const int _MAX_GAP = 32;
        private const int _MAX_PASSES = 16;
        private const float _REPEAT_WINDOW = 2f; // Seconds back to look for a bullet found twice.
        private const int _STEPS = 512; // Rotation steps per turn.
        private const float _DEGREES_PER_STEP = 360f / _STEPS;
        private const float _STEPS_PER_DEGREE = _STEPS / 360f;
        private const float _SPEED_UNIT = 2f;
        private const float _BULLET_POSITION_UNIT = 2f;
        private const float _BULLET_VELOCITY_UNIT = 4f;
        private const float _HIT_POSITION_UNIT = 4f;
        private const float _HIT_TIME_STEPS = 20f;
        private const int _CHANNELS = 7; // Position x, y, z; yaw, pitch, roll; speed.
        private const int _WEAPON_CHANNELS = 6; // No speed.
        private const int _FUEL_INTERVAL = 1000; // Hundredths of a second between looks at the fuel, which changes slowly.
        private const int _FUEL_JUMP = 5; // Percent of change that's stored at once, like refuelling.
        private const int _WEAPON_BOMB = 1;
        private const float _DRAG_SCALE = 100000f; // Drag in hundred-thousandths.
        private const float _STEP_SCALE = 1000000f; // The fixed timestep in microseconds.

        // Contexts, as CompactCoding numbers them.
        private const int _COUNT = 0;
        private const int _FRAME_TIME = 1;
        private const int _KEPT_GAP = 2;
        private const int _YAW = 3;
        private const int _SPEED = 6;
        private const int _POSITION_X = 7;
        private const int _BULLET_SAMPLE = 10;
        private const int _BULLET_AGE = 11;
        private const int _BULLET_LIFE = 12;
        private const int _BULLET_X = 13;
        private const int _BULLET_VELOCITY_X = 16;
        private const int _BULLET_GRAVITY = 19;
        private const int _HIT_TIME = 20;
        private const int _HIT_X = 21;
        private const int _HIT_RADIUS = 24;
        private const int _EVENT_TIME = 25;
        private const int _EVENT_KIND = 26;
        private const int _EVENT_VEHICLE = 27;
        private const int _EVENT_OTHER = 28;
        private const int _TEXT = 29;
        private const int _WEAPON_FIELD = 30;
        private const int _WEAPON_TIME = 31;
        private const int _WEAPON_GAP = 32;
        private const int _WEAPON_YAW = 33;
        private const int _WEAPON_X = 36;
        private const int _GUN_FIELD = 39;
        private const int _BURST_START = 40;
        private const int _BURST_LENGTH = 41;
        private const int _BURST_GUN = 42;
        private const int _BURST_COUNT = 43;
        private const int _BURST_LIFE = 44;
        private const int _AIM_CODE = 45;
        private const int _AIM_YAW = 46;
        private const int _AIM_PITCH = 47;
        private const int _HEALTH_GAP = 48;
        private const int _HEALTH_VALUE = 49;
        private const int _FUEL_GAP = 50;
        private const int _FUEL_VALUE = 51;
        private const int _CONTEXTS = 52;

        // Bursts, as CompactBursts in the converter.
        private const int _AIM_STEPS = 2048; // Per turn.
        private const int _MAX_AIM_CODE = 6;
        private const int _MAX_AIMS = 33;
        private const int _GUN_FIELDS = 7; // Vehicle, offset x, y, z in decimetres, speed, spread in 1/1000 rad, gravity scale in 1/1000.
        private const float _AIM_STEPS_PER_RADIAN = _AIM_STEPS / (2f * Mathf.PI);
        private const float _BURST_GAP = 1f; // Seconds between a gun's shots that start a new burst.
        private const float _SAME_BULLET_GAP = 0.1f; // Seconds within which a gun's bullet with the same ID is the same bullet.
        private const float _GOOD_FIT = 5f; // Aim steps of error, rms, that are good enough without another aim.
        private const int _BURST_DATA = 7; // Start, length, gun, bullets, life, first aim, aim code.

        // The range coder, as CompactCoding.RangeCode.
        private const int _ADAPTIVE_BITS = 2;
        private const uint _TOP = 16777216u;
        private const uint _FREQUENCY_STEP = 24u;
        private const uint _FREQUENCY_LIMIT = 65536u;
        private const int _MAX_CODE = 15;

        // Event kinds, as TV_Recorder stores them.
        private const int _EVENT_PILOT = 0;
        private const int _EVENT_DESTROYED = 1;
        private const int _EVENT_LEFT = 4;
        private const int _EVENT_RETURNED = 5;
        private const int _EVENT_RESPAWNED = 6;

        /// <summary>A quarter of a sine wave in 1/16384 units, for steps 0 to 128, the same as CompactCoding's.</summary>
        private readonly int[] _quarterSine =
        {
            0, 201, 402, 603, 804, 1005, 1205, 1406, 1606, 1806, 2006, 2205, 2404, 2603, 2801, 2999, 3196, 3393, 3590, 3786, 3981, 4176,
            4370, 4563, 4756, 4948, 5139, 5330, 5520, 5708, 5897, 6084, 6270, 6455, 6639, 6823, 7005, 7186, 7366, 7545, 7723, 7900, 8076,
            8250, 8423, 8595, 8765, 8935, 9102, 9269, 9434, 9598, 9760, 9921, 10080, 10238, 10394, 10549, 10702, 10853, 11003, 11151, 11297,
            11442, 11585, 11727, 11866, 12004, 12140, 12274, 12406, 12537, 12665, 12792, 12916, 13039, 13160, 13279, 13395, 13510, 13623,
            13733, 13842, 13949, 14053, 14155, 14256, 14354, 14449, 14543, 14635, 14724, 14811, 14896, 14978, 15059, 15137, 15213, 15286,
            15357, 15426, 15493, 15557, 15619, 15679, 15736, 15791, 15843, 15893, 15941, 15986, 16029, 16069, 16107, 16143, 16176, 16207,
            16235, 16261, 16284, 16305, 16324, 16340, 16353, 16364, 16373, 16379, 16383, 16384,
        };

        // The output: the header in plain bits, then the coded values.
        private byte[] _buffer = new byte[0];
        private int _length;
        private ulong _bits;
        private int _bitCount;

        // Every value in the order a reader reads them, with its context, coded once they're all in.
        private int[] _valueData = new int[0];
        private byte[] _valueContexts = new byte[0];
        private int _valueCount;
        private bool _huffman;

        // The range coder's state, per context: bit length frequencies and their totals, then the adaptive bits.
        private ulong _low;
        private uint _range;
        private int _cache;
        private int _cacheSize;
        private uint[] _frequencies = new uint[0];
        private uint[] _totals = new uint[0];
        private uint[] _probs = new uint[0];

        // Huffman: bit length counts per context, then each length's code, bits reversed to write lowest first, and length.
        private int[] _histogram = new int[0];
        private int[] _codes = new int[0];
        private int[] _codeLengths = new int[0];

        // One track's quantized values on every frame, by channel: position x, y, z, yaw, pitch, roll, speed. Positions and
        // rotations as a reader rebuilds them, for the tolerance checks. Then its kept frames, their values, and how far the
        // nose moves into each.
        private int[][] _track = new int[0][];
        private Vector3[] _trackPositions = new Vector3[0];
        private Quaternion[] _trackRotations = new Quaternion[0];
        private bool[] _keep = new bool[0];
        private int[] _kept = new int[0];
        private int _keptCount;
        private int[] _keptTimes = new int[0];
        private int[][] _keptValues = new int[0][];
        private int[][] _noseSteps = new int[0][];
        private int[] _times = new int[0];
        private int _startCount;

        // Bullets and hits by field, before they're written.
        private int[][] _fields = new int[0][];
        private int[] _order = new int[0];
        private int _bulletCount;

        // Bursts. One source's shots in spawn order, with their aims, then one gun's of those, and sums per gun.
        private const int _SHOT_ORDER = 0;
        private const int _SHOT_AIM = 1;
        private const int _SHOT_GUN = 2;
        private const int _SHOT_BURST = 3;
        private const int _SHOT_SORT = 4;
        private const int _SHOT_GUNS = 5;
        private const int _SHOT_WRITE = 6;
        private const int _ORDER_CHUNK = 64;
        private const int _AIM_CHUNK = 16;
        private const int _SORT_CHUNK = 8;
        private const int _WRITE_CHUNK = 32;
        private bool _bursts;
        private int _shotSource;
        private int _shotStage;
        private int _shotIndex;
        private int _shotGun;
        private int _shotCount;
        private int[] _shots = new int[0]; // Bullet indices in the source.
        private float[] _shotYaws = new float[0];
        private float[] _shotPitches = new float[0];
        private int _gunShotCount;
        private int[] _gunShots = new int[0]; // Into the shots.
        private Vector3[] _gunOffsets = new Vector3[0];
        private float[] _gunSpeeds = new float[0];
        private int[] _gunTotals = new int[0];
        private float _gunError;
        private int _gunCount;
        private int[] _gunFields = new int[0];
        private int _burstCount;
        private int[] _burstData = new int[0];
        private int[] _burstOrder = new int[0];
        private int _aimCount;
        private int[] _aimYaws = new int[0];
        private int[] _aimPitches = new int[0];
        private readonly float[] _fitYaws = new float[_MAX_AIMS];
        private readonly float[] _fitPitches = new float[_MAX_AIMS];
        private readonly float[] _fitOwn = new float[_MAX_AIMS];
        private readonly float[] _fitShared = new float[_MAX_AIMS];
        private readonly int[] _tryYaws = new int[_MAX_AIMS];
        private readonly int[] _tryPitches = new int[_MAX_AIMS];
        private readonly int[] _bestYaws = new int[_MAX_AIMS];
        private readonly int[] _bestPitches = new int[_MAX_AIMS];
        private int _bestCode;
        private float _bestError;
        private int[] _lastLives = new int[0];
        private int[] _lastYaws = new int[0];
        private int[] _lastPitches = new int[0];
        private int _lastStart;
        private int _poseFrame;
        private Vector3 _posePosition;
        private Quaternion _poseRotation;
        private Vector3 _poseVelocity;

        // Encoding runs in slices over several frames. This is where it's got to.
        private const float _STEP_MILLISECONDS = 2f;
        private const int _QUANTIZE_CHUNK = 256;
        private const int _CODE_CHUNK = 512;
        private const int _PHASE_IDLE = 0;
        private const int _PHASE_VEHICLES = 1;
        private const int _PHASE_BULLETS = 2;
        private const int _PHASE_REST = 3;
        private const int _PHASE_WEAPONS = 4;
        private const int _PHASE_CODE = 5;
        private const int _PHASE_BURSTS = 6; // Instead of bullets.
        private const int _PHASE_LEVELS = 7; // Health and fuel.
        private const int _STAGE_QUANTIZE = 0;
        private const int _STAGE_GREEDY = 1;
        private const int _STAGE_VERIFY = 2;
        private const int _STAGE_WRITE = 3;
        private const int _LAST_PART = 7; // Writing a track: the gaps, then yaw, pitch, roll, speed, nose steps, x, y, z.

        private System.Diagnostics.Stopwatch _watch;
        private int _phase;
        private int _vehicle;
        private int _stage;
        private int _cursor;
        private int _pass;
        private bool _added;
        private int _first;
        private int _frameCount;
        private int _count; // How many frames or samples the current series has.

        // Weapons: the tracks in the range, the one being written, and a guided one's samples.
        private bool _seriesIsWeapon;
        private int[] _weaponTracks = new int[0];
        private int _weaponTrackCount;
        private int _weaponIndex;
        private int[] _seriesSamples = new int[0];
        private float _shift;
        private float _end;
        private UdonSharpBehaviour _listener;
        private string _doneEvent;
        private byte[] _encoded = new byte[0];

        // What's being encoded: the recorder's last recording, or a decoded one when _sourceReader is set. Read once at
        // the start, so the stages don't go back to the other behaviour for every value.
        private TV_CompactReader _sourceReader;
        private bool[] _srcFrameKept; // A decoded recording's kept frames, or null for the recorder's.
        private double _srcReferenceLatitude;
        private double _srcReferenceLongitude;
        private float _srcSeaLevel;
        private DateTime _srcStartUtc;
        private Vector3 _srcGravity;
        private string _srcRecordedBy = "";
        private int _srcVehicleCount;
        private string[] _srcVehicleNames = new string[0];
        private string[] _srcVehicleObjectTypes = new string[0];
        private string[] _srcVehicleColors = new string[0];
        private string[] _srcVehicleCallsigns = new string[0];
        private string[] _srcVehiclePilots = new string[0];
        private int _srcFrameCount;
        private float[] _srcFrameTimes = new float[0];
        private Vector3[] _srcPositions = new Vector3[0];
        private Quaternion[] _srcRotations = new Quaternion[0];
        private float[] _srcSpeeds = new float[0];
        private float[] _srcHealths = new float[0];
        private float[] _srcFuels = new float[0];
        private float[] _srcFullFuels = new float[0];

        // Health or fuel: which, its changes so far, and its last percent.
        private int _level;
        private int _levelCount;
        private int _levelLast;
        private int _levelLook; // When to look at it next.
        private int[] _levelFrames = new int[0];
        private int[] _levelPercents = new int[0];

        private int _srcEventCount;
        private float[] _srcEventTimes = new float[0];
        private int[] _srcEventKinds = new int[0];
        private int[] _srcEventVehicles = new int[0];
        private int[] _srcEventOthers = new int[0];
        private string[] _srcEventTexts = new string[0];
        private int _srcTrackCount;
        private int[] _srcTrackKinds = new int[0];
        private string[] _srcTrackNames = new string[0];
        private int[] _srcTrackLaunchers = new int[0];
        private float[] _srcTrackStarts = new float[0];
        private float[] _srcTrackEnds = new float[0];
        private bool[] _srcTrackExploded = new bool[0];
        private Vector3[] _srcTrackEndPositions = new Vector3[0];
        private float[] _srcTrackReleaseTimes = new float[0];
        private Vector3[] _srcTrackReleasePositions = new Vector3[0];
        private Vector3[] _srcTrackReleaseVelocities = new Vector3[0];
        private float[] _srcTrackDrags = new float[0];
        private float[] _srcTrackFixedSteps = new float[0];
        private int _srcWeaponSampleCount;
        private float[] _srcWeaponSampleTimes = new float[0];
        private int[] _srcWeaponSampleTracks = new int[0];
        private Vector3[] _srcWeaponSamplePositions = new Vector3[0];
        private Quaternion[] _srcWeaponSampleRotations = new Quaternion[0];

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void Update()
        {
            if (_phase == _PHASE_IDLE)
            {
                enabled = false;
                return;
            }
            if (!Step(true)) return;

            Finish();
            enabled = false;
            if (_listener) _listener.SendCustomEvent(_doneEvent);
        }

        #endregion // UNITY

        #region ENCODING

        /// <summary>
        /// Starts encoding the part of the last recording between two times, over the next frames at about 2 ms a frame.
        /// When it's done, the listener gets the event, and Encoded holds the result. Returns false while it's busy.
        /// </summary>
        [JetBrains.Annotations.PublicAPI]
        public bool StartEncode(float trimStart, float trimEnd, UdonSharpBehaviour listener, string doneEvent)
        {
            if (_phase != _PHASE_IDLE) return false;
            LoadSource(null);
            Begin(trimStart, trimEnd);
            _listener = listener;
            _doneEvent = doneEvent;
            enabled = true;
            return true;
        }

        /// <summary>
        /// Encodes the part of the last recording between two times in one go. Frames bracketing the range are kept, and
        /// times start at the first one. A long recording takes a while, so prefer StartEncode.
        /// </summary>
        [JetBrains.Annotations.PublicAPI]
        public byte[] Encode(float trimStart, float trimEnd)
        {
            if (_phase != _PHASE_IDLE) return new byte[0];
            LoadSource(null);
            Begin(trimStart, trimEnd);
            while (!Step(false)) { }
            Finish();
            return _encoded;
        }

        /// <summary>
        /// Like StartEncode, but encodes a recording a reader decoded, such as a saved one, to trim it. Frames it dropped
        /// stay dropped: it keeps the frames the reader kept, and only adds one where the trim changes the curve too much.
        /// </summary>
        [JetBrains.Annotations.PublicAPI]
        public bool StartEncodeDecoded(TV_CompactReader reader, float trimStart, float trimEnd, UdonSharpBehaviour listener, string doneEvent)
        {
            if (_phase != _PHASE_IDLE || !reader.HasRecording) return false;
            LoadSource(reader);
            Begin(trimStart, trimEnd);
            _listener = listener;
            _doneEvent = doneEvent;
            enabled = true;
            return true;
        }

        /// <summary>Like Encode, for a recording a reader decoded.</summary>
        [JetBrains.Annotations.PublicAPI]
        public byte[] EncodeDecoded(TV_CompactReader reader, float trimStart, float trimEnd)
        {
            if (_phase != _PHASE_IDLE || !reader.HasRecording) return new byte[0];
            LoadSource(reader);
            Begin(trimStart, trimEnd);
            while (!Step(false)) { }
            Finish();
            return _encoded;
        }

        /// <summary>How the next encodings code their values.</summary>
        [JetBrains.Annotations.PublicAPI]
        public TV_CompactCoder Coder
        {
            get => coder;
            set => coder = value;
        }

        /// <summary>How the next encodings of the recorder's recording store bullets. A decoded recording keeps how it came.</summary>
        [JetBrains.Annotations.PublicAPI]
        public TV_BulletDetail BulletDetail
        {
            get => bulletDetail;
            set => bulletDetail = value;
        }

        /// <summary>Reads what's being encoded into the source fields: the recorder's last recording, or the reader's.</summary>
        private void LoadSource(TV_CompactReader reader)
        {
            _sourceReader = reader;
            if (reader)
            {
                _srcFrameKept = reader.FrameKept;
                _srcReferenceLatitude = reader.ReferenceLatitude;
                _srcReferenceLongitude = reader.ReferenceLongitude;
                _srcSeaLevel = reader.SeaLevel;
                _srcStartUtc = reader.StartUtc;
                _srcGravity = reader.Gravity;
                _srcRecordedBy = reader.RecordedBy;
                _srcVehicleCount = reader.VehicleCount;
                _srcVehicleNames = reader.VehicleNames;
                _srcVehicleObjectTypes = reader.VehicleObjectTypes;
                _srcVehicleColors = reader.VehicleColors;
                _srcVehicleCallsigns = reader.VehicleCallsigns;
                _srcVehiclePilots = reader.VehiclePilots;
                _srcFrameCount = reader.FrameCount;
                _srcFrameTimes = reader.FrameTimes;
                _srcPositions = reader.Positions;
                _srcRotations = reader.Rotations;
                _srcSpeeds = reader.Speeds;
                _srcHealths = reader.Healths;
                _srcFuels = reader.Fuels;
                _srcFullFuels = reader.VehicleFullFuels;
                _srcEventCount = reader.EventCount;
                _srcEventTimes = reader.EventTimes;
                _srcEventKinds = reader.EventKinds;
                _srcEventVehicles = reader.EventVehicles;
                _srcEventOthers = reader.EventOthers;
                _srcEventTexts = reader.EventTexts;
                _srcTrackCount = reader.TrackCount;
                _srcTrackKinds = reader.TrackKinds;
                _srcTrackNames = reader.TrackNames;
                _srcTrackLaunchers = reader.TrackLaunchers;
                _srcTrackStarts = reader.TrackStarts;
                _srcTrackEnds = reader.TrackEnds;
                _srcTrackExploded = reader.TrackExploded;
                _srcTrackEndPositions = reader.TrackEndPositions;
                _srcTrackReleaseTimes = reader.TrackReleaseTimes;
                _srcTrackReleasePositions = reader.TrackReleasePositions;
                _srcTrackReleaseVelocities = reader.TrackReleaseVelocities;
                _srcTrackDrags = reader.TrackDrags;
                _srcTrackFixedSteps = reader.TrackFixedSteps;
                _srcWeaponSampleCount = reader.WeaponSampleCount;
                _srcWeaponSampleTimes = reader.WeaponSampleTimes;
                _srcWeaponSampleTracks = reader.WeaponSampleTracks;
                _srcWeaponSamplePositions = reader.WeaponSamplePositions;
                _srcWeaponSampleRotations = reader.WeaponSampleRotations;
                return;
            }

            TV_Recorder r = recorder_Singleton;
            _srcFrameKept = null;
            _srcReferenceLatitude = r.ReferenceLatitude;
            _srcReferenceLongitude = r.ReferenceLongitude;
            _srcSeaLevel = r.SeaLevel;
            _srcStartUtc = r.StartUtc;
            _srcGravity = Physics.gravity;
            _srcRecordedBy = r.RecordedBy;
            _srcVehicleCount = r.VehicleCount;
            _srcVehicleNames = r.VehicleNames;
            _srcVehicleObjectTypes = r.VehicleObjectTypes;
            _srcVehicleColors = r.VehicleColors;
            _srcVehicleCallsigns = r.VehicleCallsigns;
            _srcVehiclePilots = r.VehiclePilots;
            _srcFrameCount = r.FrameCount;
            _srcFrameTimes = r.FrameTimes;
            _srcPositions = r.Positions;
            _srcRotations = r.Rotations;
            _srcSpeeds = r.Speeds;
            _srcHealths = r.Healths;
            _srcFuels = r.Fuels;
            _srcFullFuels = r.VehicleFullFuels;
            _srcEventCount = r.EventCount;
            _srcEventTimes = r.EventTimes;
            _srcEventKinds = r.EventKinds;
            _srcEventVehicles = r.EventVehicles;
            _srcEventOthers = r.EventOthers;
            _srcEventTexts = r.EventTexts;
            _srcTrackCount = r.TrackCount;
            _srcTrackKinds = r.TrackKinds;
            _srcTrackNames = r.TrackNames;
            _srcTrackLaunchers = r.TrackLaunchers;
            _srcTrackStarts = r.TrackStarts;
            _srcTrackEnds = r.TrackEnds;
            _srcTrackExploded = r.TrackExploded;
            _srcTrackEndPositions = r.TrackEndPositions;
            _srcTrackReleaseTimes = r.TrackReleaseTimes;
            _srcTrackReleasePositions = r.TrackReleasePositions;
            _srcTrackReleaseVelocities = r.TrackReleaseVelocities;
            _srcTrackDrags = r.TrackDrags;
            _srcTrackFixedSteps = r.TrackFixedSteps;
            _srcWeaponSampleCount = r.WeaponSampleCount;
            _srcWeaponSampleTimes = r.WeaponSampleTimes;
            _srcWeaponSampleTracks = r.WeaponSampleTracks;
            _srcWeaponSamplePositions = r.WeaponSamplePositions;
            _srcWeaponSampleRotations = r.WeaponSampleRotations;
        }

        [JetBrains.Annotations.PublicAPI]
        public bool IsEncoding => _phase != _PHASE_IDLE;

        /// <summary>How far the encoding has got, from 0 to 1, for a progress bar. 1 while it isn't encoding.</summary>
        [JetBrains.Annotations.PublicAPI]
        public float Progress
        {
            get
            {
                if (_phase == _PHASE_IDLE) return 1f;
                if (_phase == _PHASE_CODE) return 0.8f + 0.2f * (_valueCount > 0 ? (float)_cursor / _valueCount : 1f);
                if (_phase != _PHASE_VEHICLES) return 0.8f; // Bullets and weapons are a small part.
                int vehicles = _srcVehicleCount;
                if (vehicles == 0) return 0.8f;

                // Within a vehicle: quantizing about a tenth, picking frames about half, checking them most of the rest.
                float count = _frameCount > 0 ? _frameCount : 1f;
                float within;
                if (_stage == _STAGE_QUANTIZE) within = 0.1f * _cursor / count;
                else if (_stage == _STAGE_GREEDY) within = 0.1f + 0.5f * _cursor / count;
                else if (_stage == _STAGE_VERIFY) within = 0.6f + 0.3f * (_keptCount > 1 ? (float)_cursor / (_keptCount - 1) : 1f);
                else within = 0.9f + 0.1f * (_cursor + 1) / (_LAST_PART + 2);
                return 0.8f * Mathf.Clamp01((_vehicle + within) / vehicles);
            }
        }

        /// <summary>The last finished encoding. Empty, never null, before the first.</summary>
        [JetBrains.Annotations.PublicAPI]
        public byte[] Encoded => _encoded;

        private void Begin(float trimStart, float trimEnd)
        {
            int n = _srcVehicleCount;
            int allFrames = _srcFrameCount;
            float[] frameTimes = _srcFrameTimes;

            int first = 0;
            while (first + 1 < allFrames && frameTimes[first + 1] <= trimStart) first++;
            int last = allFrames - 1;
            while (last - 1 > first && frameTimes[last - 1] >= trimEnd) last--;
            _first = first;
            _shift = allFrames > 0 ? frameTimes[first] : 0f;
            _end = allFrames > 0 ? frameTimes[last] : 0f;
            _frameCount = allFrames > 0 ? last - first + 1 : 0;
            _huffman = (int)coder == (int)TV_CompactCoder.Huffman;
            // Bursts can't be turned back into the bullets they came from, and a decoded bullet doesn't say which gun fired it.
            _bursts = _sourceReader ? _sourceReader.HasBursts : (int)bulletDetail == (int)TV_BulletDetail.Bursts;
            _shotSource = 0;
            _shotStage = _SHOT_ORDER;
            _shotIndex = 0;
            _shotCount = 0;
            _gunCount = 0;
            _burstCount = 0;
            _aimCount = 0;
            _poseFrame = 0;

            _length = 0;
            _bits = 0;
            _bitCount = 0;
            _valueCount = 0;
            if (_buffer.Length < 1024) _buffer = new byte[1024];
            if (_valueData.Length < 4096)
            {
                _valueData = new int[4096];
                _valueContexts = new byte[4096];
            }
            Allocate(_frameCount);
            if (_watch == null) _watch = new System.Diagnostics.Stopwatch();

            // The header, in plain bits, so a list of saved recordings can read it without decoding. "JSTC" first.
            Bits(74u, 8);
            Bits(83u, 8);
            Bits(84u, 8);
            Bits(67u, 8);
            UInt(_VERSION);
            UInt(_huffman ? 1 : 0);
            UInt(_bursts ? 1 : 0);
            Int((int)Math.Round(_srcReferenceLatitude * 1e7));
            Int((int)Math.Round(_srcReferenceLongitude * 1e7));
            Int((int)Math.Round(_srcSeaLevel * 1000.0));
            DateTime start = _srcStartUtc.AddSeconds(_shift);
            long startMs = (long)Math.Round((start - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds);
            long startSeconds = startMs / 1000;
            UInt((int)startSeconds);
            UInt((int)(startMs - startSeconds * 1000)); // Udon has no long remainder.
            UInt(_frameCount > 0 ? Cs(_end - _shift) : 0);
            Vector3 gravity = _srcGravity;
            Int(Mm(gravity.x));
            Int(Mm(gravity.y));
            Int(Mm(gravity.z));
            Text(_srcRecordedBy);

            string[] names = _srcVehicleNames;
            string[] objectTypes = _srcVehicleObjectTypes;
            string[] colors = _srcVehicleColors;
            string[] callsigns = _srcVehicleCallsigns;
            UInt(n);
            for (int v = 0; v < n; v++)
            {
                Text(names[v]);
                Text(objectTypes[v]);
                Text(colors[v]);
                Text(callsigns[v]);
                Text(PilotAt(v, _shift));
                UInt(Mathf.RoundToInt(_srcFullFuels[v]));
            }
            // The coded values start on a whole byte.
            if (_bitCount > 0) Push((byte)(_bits & 0xFF));
            _bits = 0;
            _bitCount = 0;

            // Frame times in hundredths of a second, on a straight line through the two before.
            int frameCount = _frameCount;
            int[] times = _times;
            for (int f = 0; f < frameCount; f++) times[f] = Cs(frameTimes[first + f] - _shift);
            Write(_COUNT, frameCount);
            for (int f = 0; f < frameCount; f++) Write(_FRAME_TIME, times[f] - Linear(times, f));

            _phase = n > 0 ? _PHASE_VEHICLES : _bursts ? _PHASE_BURSTS : _PHASE_BULLETS;
            _count = frameCount;
            _seriesIsWeapon = false;
            _vehicle = 0;
            _stage = _STAGE_QUANTIZE;
            _cursor = n > 0 ? 0 : -1;
        }

        /// <summary>Does the next pieces of work. Budgeted, it stops after about 2 ms. Returns true when it's all done.</summary>
        private bool Step(bool budgeted)
        {
            _watch.Restart();
            while (_phase != _PHASE_IDLE)
            {
                if (_phase == _PHASE_VEHICLES || _phase == _PHASE_WEAPONS) StepVehicle();
                else if (_phase == _PHASE_BULLETS) StepBullets();
                else if (_phase == _PHASE_BURSTS) StepBursts();
                else if (_phase == _PHASE_LEVELS) StepLevels();
                else if (_phase == _PHASE_REST)
                {
                    // Bursts have no hits.
                    if (!_bursts && _sourceReader) WriteDecodedHits(_shift, _end);
                    else if (!_bursts) WriteHits(recorder_Singleton.BulletSources, _shift, _end);
                    WriteEvents(_shift, _end);
                    BeginWeapons();
                }
                else StepCode();
                // Done beats out of time, or Update would find it idle and never send the event.
                if (budgeted && _phase != _PHASE_IDLE && _watch.Elapsed.TotalMilliseconds > _STEP_MILLISECONDS) return false;
            }
            return true;
        }

        /// <summary>
        /// One piece of the current vehicle or weapon: a chunk of frames to quantize, one kept frame to pick, one segment to
        /// check, or one field to write.
        /// </summary>
        private void StepVehicle()
        {
            int count = _count;
            if (_stage == _STAGE_QUANTIZE)
            {
                int stop = _cursor + _QUANTIZE_CHUNK < count ? _cursor + _QUANTIZE_CHUNK : count;
                if (_seriesIsWeapon) QuantizeWeapon(_cursor, stop);
                else Quantize(_vehicle, _cursor, stop);
                _cursor = stop;
                if (_cursor < count) return;

                if (count <= 2)
                {
                    for (int f = 0; f < count; f++) _kept[f] = f;
                    _keptCount = count;
                    _stage = _STAGE_WRITE;
                    _cursor = -1;
                    return;
                }
                for (int f = 0; f < count; f++) _keep[f] = false;
                _keep[0] = true;
                _keep[count - 1] = true;

                // A decoded recording keeps the frames it kept, so dropped ones stay dropped. Checking still adds any the
                // trim moved too far, near the cuts, where the curve's tangents change.
                if (_srcFrameKept != null && !_seriesIsWeapon)
                {
                    int n = _srcVehicleCount;
                    for (int f = 1; f < count - 1; f++) _keep[f] = _srcFrameKept[(_first + f) * n + _vehicle];
                    CollectKept(count);
                    _stage = _STAGE_VERIFY;
                    _cursor = 0;
                    _pass = 0;
                    _added = false;
                    return;
                }
                _stage = _STAGE_GREEDY;
                _cursor = 0;
                return;
            }

            if (_stage == _STAGE_GREEDY)
            {
                // Skips ahead from the last kept frame. While every frame since is the same, like a parked aircraft, there's
                // nothing to check and no cap. After that, at most _MAX_GAP frames, and only as far as the guessed curve fits.
                int a = _cursor;
                int b = a + 1;
                bool still = Same(a, b);
                while (b + 1 < count)
                {
                    still = still && Same(a, b + 1);
                    if (!still && (b + 1 - a > _MAX_GAP || !Fits(a, b + 1, count))) break;
                    b++;
                }
                _keep[b] = true;
                _cursor = b;
                if (_cursor < count - 1) return;

                CollectKept(count);
                _stage = _STAGE_VERIFY;
                _cursor = 0;
                _pass = 0;
                _added = false;
                return;
            }

            if (_stage == _STAGE_VERIFY)
            {
                // Rebuilds one segment as a reader would, and keeps any frame in it that misses. Then the next pass, until none do.
                if (_cursor < _keptCount - 1)
                {
                    if (KeepMisses(_cursor)) _added = true;
                    _cursor++;
                    return;
                }
                CollectKept(count);
                if (_added && ++_pass < _MAX_PASSES)
                {
                    _cursor = 0;
                    _added = false;
                    return;
                }
                _stage = _STAGE_WRITE;
                _cursor = -1;
                return;
            }

            WriteTrackPart(_cursor);
            _cursor++;
            if (_cursor <= _LAST_PART) return;

            if (_seriesIsWeapon)
            {
                _weaponIndex++;
                StartWeaponTrack();
                return;
            }
            _vehicle++;
            _stage = _STAGE_QUANTIZE;
            _cursor = 0;
            if (_vehicle < _srcVehicleCount) return;
            _phase = _PHASE_LEVELS;
            _vehicle = 0;
            _level = 0;
            BeginLevel();
        }

        /// <summary>
        /// One part of the current track's kept frames, as Compact.WriteTrack writes them: the count and gaps, then yaw,
        /// pitch and roll by time, then speed by time, then positions along the nose, or by time without a speed.
        /// </summary>
        private void WriteTrackPart(int part)
        {
            bool weapon = _seriesIsWeapon;
            int k = _keptCount;
            int[] kept = _kept;
            int[] keptTimes = _keptTimes;
            if (part < 0)
            {
                Write(_COUNT, k);
                int gapContext = weapon ? _WEAPON_GAP : _KEPT_GAP;
                int[] times = _times;
                for (int i = 0; i < k; i++)
                {
                    Write(gapContext, i == 0 ? kept[0] : kept[i] - kept[i - 1] - 1);
                    keptTimes[i] = times[kept[i]];
                }
                int channels = weapon ? _WEAPON_CHANNELS : _CHANNELS;
                for (int c = 0; c < channels; c++)
                {
                    int[] from = _track[c];
                    int[] to = _keptValues[c];
                    for (int i = 0; i < k; i++) to[i] = from[kept[i]];
                }
                return;
            }
            if (part <= 2)
            {
                int[] values = _keptValues[3 + part];
                int context = (weapon ? _WEAPON_YAW : _YAW) + part;
                for (int i = 0; i < k; i++) Write(context, values[i] - ByTime(values, keptTimes, i));
                return;
            }
            if (part == 3)
            {
                if (weapon) return;
                int[] speeds = _keptValues[6];
                for (int i = 0; i < k; i++) Write(_SPEED, speeds[i] - ByTime(speeds, keptTimes, i));
                return;
            }
            if (part == 4)
            {
                if (weapon) return;
                if (k > 0)
                {
                    _noseSteps[0][0] = 0;
                    _noseSteps[1][0] = 0;
                    _noseSteps[2][0] = 0;
                }
                for (int i = 1; i < k; i++) NoseStep(i);
                return;
            }

            int axis = part - 5;
            int[] positions = _keptValues[axis];
            if (weapon)
            {
                int weaponContext = _WEAPON_X + axis;
                for (int i = 0; i < k; i++) Write(weaponContext, positions[i] - ByTime(positions, keptTimes, i));
                return;
            }
            int context2 = _POSITION_X + axis;
            int[] steps = _noseSteps[axis];
            for (int i = 0; i < k; i++) Write(context2, positions[i] - (i == 0 ? 0 : positions[i - 1] + steps[i]));
        }

        /// <summary>
        /// How far the nose moves a vehicle into kept frame i from the one before, along the average of their noses at their
        /// speeds, in whole metres, as CompactCoding.NoseStep works it out.
        /// </summary>
        private void NoseStep(int i)
        {
            int[] yaws = _keptValues[3];
            int[] pitches = _keptValues[4];
            int[] speeds = _keptValues[6];
            long c0 = Cosine(pitches[i - 1]);
            long c1 = Cosine(pitches[i]);
            long s0 = speeds[i - 1];
            long s1 = speeds[i];
            long fx = Sine(yaws[i - 1]) * c0 * s0 + Sine(yaws[i]) * c1 * s1;
            long fy = -(Sine(pitches[i - 1]) * 16384L * s0) - Sine(pitches[i]) * 16384L * s1;
            long fz = Cosine(yaws[i - 1]) * c0 * s0 + Cosine(yaws[i]) * c1 * s1;
            long dt = _keptTimes[i] - _keptTimes[i - 1];
            const long divisor = 100L * 16384L * 16384L;
            _noseSteps[0][i] = (int)RoundDiv(fx * dt, divisor);
            _noseSteps[1][i] = (int)RoundDiv(fy * dt, divisor);
            _noseSteps[2][i] = (int)RoundDiv(fz * dt, divisor);
        }

        /// <summary>The weapons flying at some point in the range, then the first one's start. As in Compact.WriteWeapons.</summary>
        private void BeginWeapons()
        {
            int tracks = _srcTrackCount;
            float[] starts = _srcTrackStarts;
            float[] ends = _srcTrackEnds;
            if (_weaponTracks.Length < tracks) _weaponTracks = new int[tracks];
            _weaponTrackCount = 0;
            for (int t = 0; t < tracks; t++)
                if (ends[t] >= _shift && starts[t] <= _end) _weaponTracks[_weaponTrackCount++] = t;

            Write(_COUNT, _weaponTrackCount);
            _phase = _PHASE_WEAPONS;
            _seriesIsWeapon = true;
            _weaponIndex = 0;
            StartWeaponTrack();
        }

        /// <summary>
        /// Writes the next weapon's fields. A bomb is done with that, so it goes on to the next. A guided one gets its sample
        /// times written, and its samples go through the same stages as a vehicle's frames.
        /// </summary>
        private void StartWeaponTrack()
        {
            while (_weaponIndex < _weaponTrackCount)
            {
                int t = _weaponTracks[_weaponIndex];
                int kind = _srcTrackKinds[t];
                Write(_WEAPON_FIELD, kind);
                Write(_WEAPON_FIELD, _srcTrackLaunchers[t]);
                int start = Cs(_srcTrackStarts[t] - _shift);
                Write(_WEAPON_FIELD, start);
                int length = Cs(_srcTrackEnds[t] - _shift) - start;
                Write(_WEAPON_FIELD, length > 0 ? length : 0);
                Write(_WEAPON_FIELD, _srcTrackExploded[t] ? 1 : 0);
                Vector3 end = _srcTrackEndPositions[t];
                Write(_WEAPON_FIELD, Mathf.RoundToInt(end.x));
                Write(_WEAPON_FIELD, Mathf.RoundToInt(end.y));
                Write(_WEAPON_FIELD, Mathf.RoundToInt(end.z));
                WriteText(_srcTrackNames[t]);

                if (kind == _WEAPON_BOMB)
                {
                    Vector3 release = _srcTrackReleasePositions[t];
                    Vector3 velocity = _srcTrackReleaseVelocities[t];
                    Write(_WEAPON_FIELD, Cs(_srcTrackReleaseTimes[t] - _shift));
                    Write(_WEAPON_FIELD, Mathf.RoundToInt(release.x));
                    Write(_WEAPON_FIELD, Mathf.RoundToInt(release.y));
                    Write(_WEAPON_FIELD, Mathf.RoundToInt(release.z));
                    Write(_WEAPON_FIELD, Dm(velocity.x));
                    Write(_WEAPON_FIELD, Dm(velocity.y));
                    Write(_WEAPON_FIELD, Dm(velocity.z));
                    Write(_WEAPON_FIELD, Mathf.RoundToInt(_srcTrackDrags[t] * _DRAG_SCALE));
                    Write(_WEAPON_FIELD, Mathf.RoundToInt(_srcTrackFixedSteps[t] * _STEP_SCALE));
                    _weaponIndex++;
                    continue;
                }

                // Its samples, which are in time order among everyone's.
                int sampleCount = _srcWeaponSampleCount;
                int[] sampleTracks = _srcWeaponSampleTracks;
                float[] sampleTimes = _srcWeaponSampleTimes;
                if (_seriesSamples.Length < sampleCount) _seriesSamples = new int[sampleCount];
                int n = 0;
                for (int i = 0; i < sampleCount; i++)
                    if (sampleTracks[i] == t) _seriesSamples[n++] = i;

                Allocate(n);
                int[] times = _times;
                for (int f = 0; f < n; f++) times[f] = Cs(sampleTimes[_seriesSamples[f]] - _shift);
                Write(_COUNT, n);
                for (int f = 0; f < n; f++) Write(_WEAPON_TIME, times[f] - Linear(times, f));
                _count = n;
                _stage = _STAGE_QUANTIZE;
                _cursor = 0;
                return;
            }
            _phase = _PHASE_CODE;
            _stage = 0;
            _cursor = 0;
        }

        private void Finish()
        {
            _encoded = new byte[_length];
            Array.Copy(_buffer, _encoded, _length);
        }

        private void Allocate(int frameCount)
        {
            if (_times.Length >= frameCount) return;
            _times = new int[frameCount];
            _keep = new bool[frameCount];
            _kept = new int[frameCount];
            _keptTimes = new int[frameCount];
            _trackPositions = new Vector3[frameCount];
            _trackRotations = new Quaternion[frameCount];
            _track = new int[_CHANNELS][];
            _keptValues = new int[_CHANNELS][];
            for (int c = 0; c < _CHANNELS; c++)
            {
                _track[c] = new int[frameCount];
                _keptValues[c] = new int[frameCount];
            }
            _noseSteps = new int[3][];
            for (int c = 0; c < 3; c++) _noseSteps[c] = new int[frameCount];
        }

        /// <summary>Quantizes one vehicle's frames from one index up to another.</summary>
        private void Quantize(int vehicle, int from, int to)
        {
            int n = _srcVehicleCount;
            Vector3[] positions = _srcPositions;
            Quaternion[] rotations = _srcRotations;
            float[] speeds = _srcSpeeds;
            int[] speed = _track[6];
            for (int f = from; f < to; f++)
            {
                int slot = (_first + f) * n + vehicle;
                QuantizeFrame(f, positions[slot], rotations[slot]);
                speed[f] = Mathf.RoundToInt(speeds[slot] / _SPEED_UNIT);
            }
        }

        /// <summary>Quantizes a guided weapon's samples, like Quantize does a vehicle's frames.</summary>
        private void QuantizeWeapon(int from, int to)
        {
            Vector3[] positions = _srcWeaponSamplePositions;
            Quaternion[] rotations = _srcWeaponSampleRotations;
            for (int f = from; f < to; f++)
            {
                int sample = _seriesSamples[f];
                QuantizeFrame(f, positions[sample], rotations[sample]);
            }
        }

        /// <summary>
        /// A frame's position in whole metres, and its rotation as yaw, pitch and roll in steps, each a whole number of turns
        /// from where it's nearest the last frame's, so turning past 180° doesn't jump. Also the position and rotation a
        /// reader rebuilds from them.
        /// </summary>
        private void QuantizeFrame(int f, Vector3 position, Quaternion rotation)
        {
            int x = Mathf.RoundToInt(position.x);
            int y = Mathf.RoundToInt(position.y);
            int z = Mathf.RoundToInt(position.z);
            _track[0][f] = x;
            _track[1][f] = y;
            _track[2][f] = z;
            _trackPositions[f] = new Vector3(x, y, z);

            // Unity's euler angles are the order Quaternion.Euler takes, the same as Compact.FromSteps.
            Vector3 euler = rotation.eulerAngles;
            int[] yaws = _track[3];
            int[] pitches = _track[4];
            int[] rolls = _track[5];
            int yaw = Mathf.RoundToInt(euler.y * _STEPS_PER_DEGREE);
            int pitch = Mathf.RoundToInt(euler.x * _STEPS_PER_DEGREE);
            int roll = Mathf.RoundToInt(euler.z * _STEPS_PER_DEGREE);
            yaw = Unwrap(yaw, f > 0 ? yaws[f - 1] : 0);
            pitch = Unwrap(pitch, f > 0 ? pitches[f - 1] : 0);
            roll = Unwrap(roll, f > 0 ? rolls[f - 1] : 0);
            yaws[f] = yaw;
            pitches[f] = pitch;
            rolls[f] = roll;
            _trackRotations[f] = Quaternion.Euler(pitch * _DEGREES_PER_STEP, yaw * _DEGREES_PER_STEP, roll * _DEGREES_PER_STEP);
        }

        /// <summary>The angle a whole number of turns from the given one that's nearest the last.</summary>
        private static int Unwrap(int angle, int last)
        {
            int delta = ((angle - last) % _STEPS + _STEPS) % _STEPS;
            if (delta > _STEPS / 2) delta -= _STEPS;
            return last + delta;
        }

        /// <summary>Whether two frames have the same quantized values in every channel the series uses.</summary>
        private bool Same(int a, int b)
        {
            int channels = _seriesIsWeapon ? _WEAPON_CHANNELS : _CHANNELS;
            for (int c = 0; c < channels; c++)
                if (_track[c][a] != _track[c][b]) return false;
            return true;
        }

        private void CollectKept(int count)
        {
            _keptCount = 0;
            for (int f = 0; f < count; f++)
                if (_keep[f]) _kept[_keptCount++] = f;
        }

        /// <summary>Whether skipping from frame a to frame b keeps every frame between within tolerance, with guessed tangents.</summary>
        private bool Fits(int a, int b, int count)
        {
            Vector3[] positions = _trackPositions;
            Quaternion[] rotations = _trackRotations;
            int[] times = _times;
            int before = a > 0 ? a - 1 : 0;
            int after = b + 1 < count ? b + 1 : count - 1;
            Vector3 p0 = positions[a];
            Vector3 p1 = positions[b];
            float length = times[b] - times[a];
            Vector3 m0 = Tangent(positions[before], p1, times[before], times[b], length);
            Vector3 m1 = Tangent(p0, positions[after], times[a], times[after], length);
            Quaternion q0 = rotations[a];
            Quaternion q1 = rotations[b];
            for (int f = a + 1; f < b; f++)
            {
                float s = (times[f] - times[a]) / length;
                if (Vector3.Distance(Hermite(p0, p1, m0, m1, s), positions[f]) > _POSITION_TOLERANCE) return false;
                if (Angle(Quaternion.Slerp(q0, q1, s), rotations[f]) > _ROTATION_TOLERANCE) return false;
            }
            return true;
        }

        /// <summary>Rebuilds the frames between kept frames k and k + 1 as a reader would, and keeps any that misses. Returns whether any did.</summary>
        private bool KeepMisses(int k)
        {
            int last = _keptCount - 1;
            int f0 = _kept[k];
            int f1 = _kept[k + 1];
            if (f1 - f0 < 2) return false;

            Vector3[] positions = _trackPositions;
            Quaternion[] rotations = _trackRotations;
            int[] times = _times;
            int before = _kept[k > 0 ? k - 1 : 0];
            int after = _kept[k + 2 < last ? k + 2 : last];
            int t0 = times[f0];
            int t1 = times[f1];
            float length = t1 - t0;
            Vector3 p0 = positions[f0];
            Vector3 p1 = positions[f1];
            Vector3 m0 = Tangent(positions[before], p1, times[before], t1, length);
            Vector3 m1 = Tangent(p0, positions[after], t0, times[after], length);
            Quaternion q0 = rotations[f0];
            Quaternion q1 = rotations[f1];
            bool added = false;
            for (int f = f0 + 1; f < f1; f++)
            {
                float s = length > 0f ? (times[f] - t0) / length : 0f;
                if (Vector3.Distance(Hermite(p0, p1, m0, m1, s), positions[f]) > _POSITION_TOLERANCE
                    || Angle(Quaternion.Slerp(q0, q1, s), rotations[f]) > _ROTATION_TOLERANCE)
                {
                    _keep[f] = true;
                    added = true;
                }
            }
            return added;
        }

        #endregion // ENCODING

        #region HEALTH AND FUEL

        private void BeginLevel()
        {
            _cursor = 0;
            _levelCount = 0;
            _levelLast = -1;
            _levelLook = 0;
            if (_levelFrames.Length >= _frameCount) return;
            _levelFrames = new int[_frameCount];
            _levelPercents = new int[_frameCount];
        }

        /// <summary>
        /// A chunk of one vehicle's health or fuel, as Compact.WriteLevel writes it: the frames where it changes, in whole
        /// percent, with -1 for unknown. The fuel is looked at on the first frame, then on the first frame at least an
        /// interval after the last look, or at once when it jumps, runs out, or becomes known or unknown.
        /// </summary>
        private void StepLevels()
        {
            bool fuel = _level == 1;
            float[] values = fuel ? _srcFuels : _srcHealths;
            int frameCount = _frameCount;
            // A decoded recording from before version 5 has none.
            int end = values.Length == 0 ? frameCount : _cursor + _QUANTIZE_CHUNK < frameCount ? _cursor + _QUANTIZE_CHUNK : frameCount;
            if (values.Length > 0)
            {
                int n = _srcVehicleCount;
                int[] times = _times;
                // A decoded recording has its fuel at that rate already. Looking at it that rarely again would make it late twice.
                int interval = fuel && !_sourceReader ? _FUEL_INTERVAL : 0;
                for (int f = _cursor; f < end; f++)
                {
                    int time = times[f];
                    float value = values[(_first + f) * n + _vehicle];
                    // Anything above nothing is at least 1%, so a plane on its last bit of health doesn't look dead.
                    int percent = float.IsNaN(value) ? -1 : value <= 0f ? 0 : Mathf.Max(Mathf.RoundToInt(value * 100f), 1);
                    // Between looks, only a jump, running out, or becoming known or unknown.
                    int last = _levelLast;
                    if (time < _levelLook && Mathf.Abs(percent - last) < _FUEL_JUMP && (percent == 0) == (last == 0) && (percent < 0) == (last < 0)) continue;
                    _levelLook = time + interval;
                    if (percent == last) continue;
                    _levelLast = percent;
                    _levelFrames[_levelCount] = f;
                    _levelPercents[_levelCount] = percent;
                    _levelCount++;
                }
            }
            _cursor = end;
            if (_cursor < frameCount) return;

            int count = _levelCount;
            int gapContext = fuel ? _FUEL_GAP : _HEALTH_GAP;
            int valueContext = fuel ? _FUEL_VALUE : _HEALTH_VALUE;
            Write(_COUNT, count);
            int frame = 0;
            int gap = 0;
            int lastPercent = 0;
            for (int i = 0; i < count; i++)
            {
                int next = _levelFrames[i] - frame;
                Write(gapContext, next - gap);
                gap = next;
                frame = _levelFrames[i];
                Write(valueContext, _levelPercents[i] - lastPercent);
                lastPercent = _levelPercents[i];
            }

            _level++;
            if (_level == 2)
            {
                _level = 0;
                _vehicle++;
            }
            if (_vehicle < _srcVehicleCount)
            {
                BeginLevel();
                return;
            }
            _phase = _bursts ? _PHASE_BURSTS : _PHASE_BULLETS;
            _cursor = -1;
        }

        #endregion // HEALTH AND FUEL

        #region BULLETS AND HITS

        /// <summary>
        /// Bullets one field at a time, as Compact.WriteBullets writes them: first gathered from the recorder or the reader,
        /// sorted by sample time and then age, then their sample times, ages, lives, positions on the line through the two
        /// before in the same check, velocities and gravity scales.
        /// </summary>
        private void StepBullets()
        {
            if (_cursor < 0)
            {
                if (_sourceReader) GatherDecodedBullets(_shift, _end);
                else GatherBullets(recorder_Singleton.BulletSources, _shift, _end);
                SortBullets();
                Write(_COUNT, _bulletCount);
                _cursor = 0;
                return;
            }

            int count = _bulletCount;
            int field = _cursor;
            int[] sample = _fields[0];
            int[] age = _fields[1];
            if (field == 0)
                for (int i = 0; i < count; i++) Write(_BULLET_SAMPLE, sample[i] - (i > 0 ? sample[i - 1] : 0));
            else if (field == 1)
                for (int i = 0; i < count; i++) Write(_BULLET_AGE, age[i] - (i > 0 && sample[i] == sample[i - 1] ? age[i - 1] : 0));
            else if (field == 2)
            {
                int[] life = _fields[2];
                for (int i = 0; i < count; i++) Write(_BULLET_LIFE, life[i] - (i > 0 ? life[i - 1] : 0));
            }
            else if (field <= 5)
            {
                int[] axis = _fields[field];
                int context = _BULLET_X + field - 3;
                for (int i = 0; i < count; i++) Write(context, axis[i] - BulletPrediction(axis, sample, age, i));
            }
            else
            {
                int[] values = _fields[field];
                int context = field <= 8 ? _BULLET_VELOCITY_X + field - 6 : _BULLET_GRAVITY;
                for (int i = 0; i < count; i++) Write(context, values[i] - (i > 0 ? values[i - 1] : 0));
            }
            _cursor++;
            if (_cursor < 10) return;
            _phase = _PHASE_REST;
        }

        /// <summary>On the line through the two bullets before, by age, when all three are from one check; else the last one.</summary>
        private static int BulletPrediction(int[] values, int[] sample, int[] age, int i)
        {
            if (i == 0) return 0;
            if (i >= 2 && sample[i] == sample[i - 1] && sample[i - 1] == sample[i - 2] && age[i - 1] != age[i - 2])
                return values[i - 1] + (int)RoundDiv((long)(values[i - 1] - values[i - 2]) * (age[i] - age[i - 1]), age[i - 1] - age[i - 2]);
            return values[i - 1];
        }

        /// <summary>
        /// Bullets alive in the range, merged from every source by sample time without repeats, into the fields: sample time
        /// in ms, age and life in hundredths, position in 2 m, velocity in 4 m/s and gravity scale in thousandths.
        /// </summary>
        private void GatherBullets(TV_BulletSource[] sources, float shift, float end)
        {
            int sourceCount = sources.Length;
            int total = 0;
            for (int s = 0; s < sourceCount; s++)
            {
                TV_BulletSource source = sources[s];
                float[] spawns = source.SpawnTimes;
                float[] deaths = source.DeathTimes;
                int spawnCount = source.SpawnCount;
                for (int i = 0; i < spawnCount; i++)
                    if (deaths[i] >= shift && spawns[i] <= end) total++;
            }

            int[] order = MergeOrder(sources, total, shift, end, true);
            int count = DropRepeats(sources, order, total);
            Fields(10, count);
            for (int i = 0; i < count; i++)
            {
                TV_BulletSource source = sources[order[2 * i]];
                int b = order[2 * i + 1];
                float sample = source.SpawnSampleTimes[b];
                float spawn = source.SpawnTimes[b];
                SetBullet(i, sample, spawn, source.DeathTimes[b], source.SpawnPositions[b], source.SpawnVelocities[b], source.SpawnGravityScales[b], shift);
            }
            _bulletCount = count;
        }

        /// <summary>A decoded recording's bullets alive in the range. They're without repeats already.</summary>
        private void GatherDecodedBullets(float shift, float end)
        {
            TV_CompactReader d = _sourceReader;
            int total = d.BulletCount;
            float[] samples = d.BulletSampleTimes;
            float[] spawns = d.BulletSpawnTimes;
            float[] deaths = d.BulletDeathTimes;
            Vector3[] positions = d.BulletPositions;
            Vector3[] velocities = d.BulletVelocities;
            float[] gravityScales = d.BulletGravityScales;
            int count = 0;
            for (int i = 0; i < total; i++)
                if (deaths[i] >= shift && spawns[i] <= end) count++;
            Fields(10, count);
            int next = 0;
            for (int i = 0; i < total; i++)
                if (deaths[i] >= shift && spawns[i] <= end) SetBullet(next++, samples[i], spawns[i], deaths[i], positions[i], velocities[i], gravityScales[i], shift);
            _bulletCount = count;
        }

        private void SetBullet(int i, float sample, float spawn, float death, Vector3 position, Vector3 velocity, float gravityScale, float shift)
        {
            _fields[0][i] = Ms(sample - shift);
            _fields[1][i] = Cs(sample - spawn);
            _fields[2][i] = Cs(death - spawn);
            _fields[3][i] = Mathf.RoundToInt(position.x / _BULLET_POSITION_UNIT);
            _fields[4][i] = Mathf.RoundToInt(position.y / _BULLET_POSITION_UNIT);
            _fields[5][i] = Mathf.RoundToInt(position.z / _BULLET_POSITION_UNIT);
            _fields[6][i] = Mathf.RoundToInt(velocity.x / _BULLET_VELOCITY_UNIT);
            _fields[7][i] = Mathf.RoundToInt(velocity.y / _BULLET_VELOCITY_UNIT);
            _fields[8][i] = Mathf.RoundToInt(velocity.z / _BULLET_VELOCITY_UNIT);
            _fields[9][i] = Mm(gravityScale);
        }

        /// <summary>
        /// Sorts the bullets by sample time and then age, keeping the order of ties. They come in sample time order, so it's
        /// an insertion sort that only moves bullets within a check.
        /// </summary>
        private void SortBullets()
        {
            int count = _bulletCount;
            int[] sample = _fields[0];
            int[] age = _fields[1];
            for (int i = 1; i < count; i++)
            {
                int s = sample[i];
                int a = age[i];
                int j = i;
                while (j > 0 && (sample[j - 1] > s || (sample[j - 1] == s && age[j - 1] > a))) j--;
                if (j == i) continue;
                for (int f = 0; f < 10; f++)
                {
                    int[] values = _fields[f];
                    int moved = values[i];
                    Array.Copy(values, j, values, j + 1, i - j);
                    values[j] = moved;
                }
            }
        }

        /// <summary>
        /// Drops bullets found twice, as Compact.WithoutRepeats does: one with the same ID as an earlier one, spawned within
        /// a second of it. Only the last 2 seconds of samples are searched. Compacts the order in place and returns the count.
        /// </summary>
        private int DropRepeats(TV_BulletSource[] sources, int[] order, int total)
        {
            int count = 0;
            for (int i = 0; i < total; i++)
            {
                TV_BulletSource source = sources[order[2 * i]];
                int b = order[2 * i + 1];
                uint id = source.SpawnIds[b];
                float sample = source.SpawnSampleTimes[b];
                float spawn = source.SpawnTimes[b];

                bool repeat = false;
                for (int k = count - 1; k >= 0; k--)
                {
                    TV_BulletSource keptSource = sources[order[2 * k]];
                    int kept = order[2 * k + 1];
                    if (keptSource.SpawnSampleTimes[kept] <= sample - _REPEAT_WINDOW) break;
                    if (keptSource.SpawnIds[kept] == id && Mathf.Abs(spawn - keptSource.SpawnTimes[kept]) < 1f)
                    {
                        repeat = true;
                        break;
                    }
                }
                if (repeat) continue;

                order[2 * count] = order[2 * i];
                order[2 * count + 1] = b;
                count++;
            }
            return count;
        }

        /// <summary>A decoded recording's hits in the range, in time order already.</summary>
        private void WriteDecodedHits(float shift, float end)
        {
            TV_CompactReader d = _sourceReader;
            int total = d.HitCount;
            float[] times = d.HitTimes;
            Vector3[] positions = d.HitPositions;
            float[] radii = d.HitRadii;
            int count = 0;
            for (int i = 0; i < total; i++)
                if (times[i] >= shift && times[i] <= end) count++;
            Fields(5, count);
            int next = 0;
            for (int i = 0; i < total; i++)
                if (times[i] >= shift && times[i] <= end) SetHit(next++, times[i], positions[i], radii[i], shift);
            WriteHitFields(count);
        }

        private void WriteHits(TV_BulletSource[] sources, float shift, float end)
        {
            int total = 0;
            int sourceCount = sources.Length;
            for (int s = 0; s < sourceCount; s++)
            {
                float[] times = sources[s].HitTimes;
                int hitCount = sources[s].HitCount;
                for (int i = 0; i < hitCount; i++)
                    if (times[i] >= shift && times[i] <= end) total++;
            }

            int[] order = MergeOrder(sources, total, shift, end, false);
            Fields(5, total);
            for (int i = 0; i < total; i++)
            {
                TV_BulletSource source = sources[order[2 * i]];
                int h = order[2 * i + 1];
                SetHit(i, source.HitTimes[h], source.HitPositions[h], source.HitRadii[h], shift);
            }
            WriteHitFields(total);
        }

        /// <summary>A hit's time in twentieths of a second, position in 4 m and radius in metres.</summary>
        private void SetHit(int i, float time, Vector3 position, float radius, float shift)
        {
            _fields[0][i] = Mathf.RoundToInt((time - shift) * _HIT_TIME_STEPS);
            _fields[1][i] = Mathf.RoundToInt(position.x / _HIT_POSITION_UNIT);
            _fields[2][i] = Mathf.RoundToInt(position.y / _HIT_POSITION_UNIT);
            _fields[3][i] = Mathf.RoundToInt(position.z / _HIT_POSITION_UNIT);
            _fields[4][i] = Mathf.RoundToInt(radius);
        }

        private void WriteHitFields(int count)
        {
            Write(_COUNT, count);
            for (int field = 0; field < 4; field++)
            {
                int[] values = _fields[field];
                int context = field == 0 ? _HIT_TIME : _HIT_X + field - 1;
                for (int i = 0; i < count; i++) Write(context, values[i] - (i > 0 ? values[i - 1] : 0));
            }
            int[] radii = _fields[4];
            for (int i = 0; i < count; i++) Write(_HIT_RADIUS, radii[i]);
        }

        /// <summary>Scratch arrays for a section's fields, at least this many values each.</summary>
        private void Fields(int fields, int count)
        {
            if (_fields.Length < fields)
            {
                var grown = new int[fields][];
                Array.Copy(_fields, grown, _fields.Length);
                _fields = grown;
            }
            for (int f = 0; f < fields; f++)
                if (_fields[f] == null || _fields[f].Length < count) _fields[f] = new int[count];
        }

        /// <summary>
        /// The bullets or hits in the range, as (source, index) pairs in time order. Each source's are in time order already,
        /// so it merges them, taking the lower source on a tie like a stable sort would.
        /// </summary>
        private int[] MergeOrder(TV_BulletSource[] sources, int total, float shift, float end, bool bullets)
        {
            int sourceCount = sources.Length;
            var next = new int[sourceCount];
            if (_order.Length < 2 * total) _order = new int[2 * total];
            int[] order = _order;
            for (int i = 0; i < total; i++)
            {
                int bestSource = -1;
                float bestTime = 0f;
                for (int s = 0; s < sourceCount; s++)
                {
                    TV_BulletSource source = sources[s];
                    int count = bullets ? source.SpawnCount : source.HitCount;
                    while (next[s] < count && !InRange(source, next[s], shift, end, bullets)) next[s]++;
                    if (next[s] == count) continue;
                    float time = bullets ? source.SpawnSampleTimes[next[s]] : source.HitTimes[next[s]];
                    if (bestSource < 0 || time < bestTime)
                    {
                        bestSource = s;
                        bestTime = time;
                    }
                }
                order[2 * i] = bestSource;
                order[2 * i + 1] = next[bestSource];
                next[bestSource]++;
            }
            return order;
        }

        private static bool InRange(TV_BulletSource source, int i, float shift, float end, bool bullets)
        {
            if (bullets) return source.DeathTimes[i] >= shift && source.SpawnTimes[i] <= end;
            float time = source.HitTimes[i];
            return time >= shift && time <= end;
        }

        #endregion // BULLETS AND HITS

        #region BURSTS

        /// <summary>
        /// A piece of the bursts. From the recorder: each source's shots in the range in spawn order, each shot's aim, then
        /// each gun's bursts. From a decoded recording: its bursts, cut to the range. Then they're sorted by start and
        /// written, as Compact.WriteBursts does.
        /// </summary>
        private void StepBursts()
        {
            if (_shotStage == _SHOT_SORT) StepBurstSort();
            else if (_shotStage == _SHOT_GUNS) WriteGuns();
            else if (_shotStage == _SHOT_WRITE) StepBurstWrite();
            else if (_sourceReader) StepDecodedBursts();
            else
            {
                TV_BulletSource[] sources = recorder_Singleton.BulletSources;
                if (_shotSource >= sources.Length) BeginBurstSort();
                else if (_shotStage == _SHOT_ORDER) StepShotOrder(sources[_shotSource]);
                else if (_shotStage == _SHOT_AIM) StepShotAims(sources[_shotSource]);
                else if (_shotStage == _SHOT_GUN) BeginGun(sources[_shotSource]);
                else StepGunBurst(sources[_shotSource]);
            }
        }

        /// <summary>Puts a chunk of the source's bullets that spawned in the range in spawn order, without the ones found twice.</summary>
        private void StepShotOrder(TV_BulletSource source)
        {
            int total = source.SpawnCount;
            float[] spawns = source.SpawnTimes;
            uint[] ids = source.SpawnIds;
            int[] guns = source.SpawnGuns;
            if (_shotIndex == 0)
            {
                _shotCount = 0;
                if (_shots.Length < total)
                {
                    _shots = new int[total];
                    _gunShots = new int[total];
                    _shotYaws = new float[total];
                    _shotPitches = new float[total];
                }
            }
            int[] shots = _shots;
            int end = _shotIndex + _ORDER_CHUNK < total ? _shotIndex + _ORDER_CHUNK : total;
            for (int b = _shotIndex; b < end; b++)
            {
                float spawn = spawns[b];
                if (spawn < _shift || spawn > _end) continue;

                // Bullets come nearly in order, so the place is close to the end, and so is the same bullet found before.
                int at = _shotCount;
                while (at > 0 && spawns[shots[at - 1]] > spawn) at--;
                bool repeat = false;
                for (int k = at - 1; k >= 0 && spawn - spawns[shots[k]] < _SAME_BULLET_GAP && !repeat; k--)
                    repeat = ids[shots[k]] == ids[b] && guns[shots[k]] == guns[b];
                for (int k = at; k < _shotCount && spawns[shots[k]] - spawn < _SAME_BULLET_GAP && !repeat; k++)
                    repeat = ids[shots[k]] == ids[b] && guns[shots[k]] == guns[b];
                if (repeat) continue;

                if (at < _shotCount) Array.Copy(shots, at, shots, at + 1, _shotCount - at);
                shots[at] = b;
                _shotCount++;
            }
            _shotIndex = end;
            if (_shotIndex < total) return;

            int gunCount = source.GunCount;
            _gunOffsets = new Vector3[gunCount];
            _gunSpeeds = new float[gunCount];
            _gunTotals = new int[gunCount];
            _shotStage = _SHOT_AIM;
            _shotIndex = 0;
            _poseFrame = 0;
        }

        /// <summary>A chunk of shots' aims relative to the vehicle, and what they say about their guns' offsets and speeds.</summary>
        private void StepShotAims(TV_BulletSource source)
        {
            int vehicle = source.VehicleIndex;
            float[] samples = source.SpawnSampleTimes;
            float[] spawns = source.SpawnTimes;
            Vector3[] positions = source.SpawnPositions;
            Vector3[] velocities = source.SpawnVelocities;
            float[] scales = source.SpawnGravityScales;
            int[] guns = source.SpawnGuns;
            int end = _shotIndex + _AIM_CHUNK < _shotCount ? _shotIndex + _AIM_CHUNK : _shotCount;
            for (int i = _shotIndex; i < end; i++)
            {
                int b = _shots[i];
                int gun = guns[b];
                float age = samples[b] - spawns[b];
                Vector3 fall = _srcGravity * scales[b];
                Vector3 velocity = velocities[b] - fall * age;
                Vector3 position = positions[b] - velocity * age - fall * (0.5f * age * age);
                Pose(vehicle, spawns[b]);
                Quaternion inverse = Quaternion.Inverse(_poseRotation);
                _gunOffsets[gun] += inverse * (position - _posePosition);
                Vector3 relative = inverse * (velocity - _poseVelocity);
                float speed = relative.magnitude;
                _gunSpeeds[gun] += speed;
                _gunTotals[gun]++;
                bool moving = speed >= 0.01f;
                _shotYaws[i] = moving ? Mathf.Atan2(relative.x, relative.z) * _AIM_STEPS_PER_RADIAN : 0f;
                _shotPitches[i] = moving ? -Mathf.Asin(Mathf.Clamp(relative.y / speed, -1f, 1f)) * _AIM_STEPS_PER_RADIAN : 0f;
            }
            _shotIndex = end;
            if (_shotIndex < _shotCount) return;
            _shotStage = _SHOT_GUN;
            _shotGun = 0;
        }

        /// <summary>Collects the next gun's shots, or goes on to the next source.</summary>
        private void BeginGun(TV_BulletSource source)
        {
            while (_shotGun < _gunTotals.Length && _gunTotals[_shotGun] == 0) _shotGun++;
            if (_shotGun >= _gunTotals.Length)
            {
                _shotSource++;
                _shotStage = _SHOT_ORDER;
                _shotIndex = 0;
                return;
            }

            int[] guns = source.SpawnGuns;
            _gunShotCount = 0;
            int count = _shotCount;
            for (int i = 0; i < count; i++)
                if (guns[_shots[i]] == _shotGun) _gunShots[_gunShotCount++] = i;
            _gunError = 0f;
            _shotIndex = 0;
            _shotStage = _SHOT_BURST;
        }

        /// <summary>The gun's next burst, and after the last one, the gun.</summary>
        private void StepGunBurst(TV_BulletSource source)
        {
            float[] spawns = source.SpawnTimes;
            float[] deaths = source.DeathTimes;
            int first = _shotIndex;
            int past = first;
            float lifeSum = 0f;
            float last = 0f;
            while (past < _gunShotCount)
            {
                int shot = _gunShots[past];
                int b = _shots[shot];
                float spawn = spawns[b];
                if (past > first)
                {
                    if (spawn - last > _BURST_GAP) break;
                    // Yaw a whole number of turns from the shot before's, so turning past behind doesn't jump.
                    float before = _shotYaws[_gunShots[past - 1]];
                    _shotYaws[shot] -= Mathf.Round((_shotYaws[shot] - before) / _AIM_STEPS) * _AIM_STEPS;
                }
                last = spawn;
                lifeSum += deaths[b] - spawn;
                past++;
            }

            int count = past - first;
            FitAims(first, count);
            _gunError += _bestError;
            int start = Cs(spawns[_shots[_gunShots[first]]] - _shift);
            int life = Cs(lifeSum / count);
            AddBurst(start, Cs(last - _shift) - start, _gunCount, count, life > 0 ? life : 1);
            _shotIndex = past;
            if (_shotIndex < _gunShotCount) return;

            int total = _gunTotals[_shotGun];
            Vector3 offset = _gunOffsets[_shotGun] * (10f / total);
            int fields = AddGun();
            _gunFields[fields] = source.VehicleIndex;
            _gunFields[fields + 1] = Mathf.RoundToInt(offset.x);
            _gunFields[fields + 2] = Mathf.RoundToInt(offset.y);
            _gunFields[fields + 3] = Mathf.RoundToInt(offset.z);
            _gunFields[fields + 4] = Mathf.RoundToInt(_gunSpeeds[_shotGun] / total);
            _gunFields[fields + 5] = Mathf.RoundToInt(Mathf.Sqrt(_gunError / (2 * total)) / _AIM_STEPS_PER_RADIAN * 1000f);
            _gunFields[fields + 6] = Mm(source.SpawnGravityScales[_shots[_gunShots[0]]]);
            _shotGun++;
            _shotStage = _SHOT_GUN;
        }

        /// <summary>The fewest evenly spaced aims that follow a burst's shots about as well as more would, into the best fields. As CompactBursts.Fit.</summary>
        private void FitAims(int first, int count)
        {
            _bestError = float.MaxValue;
            _bestCode = 0;
            for (int code = 0; code <= _MAX_AIM_CODE; code++)
            {
                int n = AimCount(code);
                if (code > 0 && n * 2 > count) break;
                for (int k = 0; k < n; k++)
                {
                    _fitYaws[k] = 0f;
                    _fitPitches[k] = 0f;
                    _fitOwn[k] = 0f;
                    _fitShared[k] = 0f;
                }
                // Least squares: each shot is a blend of two neighbouring aims, so the equations only tie neighbours
                // together, and one pass down and one back up solves them.
                float scale = n > 1 ? (float)(n - 1) / (count - 1) : 0f;
                for (int i = 0; i < count; i++)
                {
                    int shot = _gunShots[first + i];
                    float yaw = _shotYaws[shot];
                    float pitch = _shotPitches[shot];
                    float u = i * scale;
                    int k = Mathf.Min((int)u, n - 1);
                    float s = u - k;
                    float w = 1f - s;
                    _fitYaws[k] += yaw * w;
                    _fitPitches[k] += pitch * w;
                    _fitOwn[k] += w * w;
                    if (k + 1 >= n) continue;
                    _fitYaws[k + 1] += yaw * s;
                    _fitPitches[k + 1] += pitch * s;
                    _fitOwn[k + 1] += s * s;
                    _fitShared[k] += s * w;
                }
                for (int k = 1; k < n; k++)
                {
                    float factor = _fitShared[k - 1] / _fitOwn[k - 1];
                    _fitOwn[k] -= factor * _fitShared[k - 1];
                    _fitYaws[k] -= _fitYaws[k - 1] * factor;
                    _fitPitches[k] -= _fitPitches[k - 1] * factor;
                }
                for (int k = n - 1; k >= 0; k--)
                {
                    if (k + 1 < n)
                    {
                        _fitYaws[k] -= _fitYaws[k + 1] * _fitShared[k];
                        _fitPitches[k] -= _fitPitches[k + 1] * _fitShared[k];
                    }
                    _fitYaws[k] /= _fitOwn[k];
                    _fitPitches[k] /= _fitOwn[k];
                    _tryYaws[k] = Mathf.RoundToInt(_fitYaws[k]);
                    _tryPitches[k] = Mathf.RoundToInt(_fitPitches[k]);
                }
                float error = 0f;
                for (int i = 0; i < count; i++)
                {
                    int shot = _gunShots[first + i];
                    float u = i * scale;
                    int k = Mathf.Min((int)u, n - 1);
                    int next = k + 1 < n ? k + 1 : k;
                    float s = u - k;
                    float yaw = _shotYaws[shot] - (_tryYaws[k] + (_tryYaws[next] - _tryYaws[k]) * s);
                    float pitch = _shotPitches[shot] - (_tryPitches[k] + (_tryPitches[next] - _tryPitches[k]) * s);
                    error += yaw * yaw + pitch * pitch;
                }
                // More aims have to be clearly better, or they're only following the gun's spread.
                if (error < _bestError * 0.5f)
                {
                    Array.Copy(_tryYaws, _bestYaws, n);
                    Array.Copy(_tryPitches, _bestPitches, n);
                    _bestCode = code;
                    _bestError = error;
                }
                if (_bestError <= _GOOD_FIT * _GOOD_FIT * 2 * count) break;
            }
        }

        /// <summary>Adds a burst with the aims in the best fields.</summary>
        private void AddBurst(int start, int length, int gun, int count, int life)
        {
            int at = _burstCount * _BURST_DATA;
            if (at + _BURST_DATA > _burstData.Length) _burstData = GrowInts(_burstData, at, at + _BURST_DATA);
            int aims = AimCount(_bestCode);
            if (_aimCount + aims > _aimYaws.Length)
            {
                _aimYaws = GrowInts(_aimYaws, _aimCount, _aimCount + aims);
                _aimPitches = GrowInts(_aimPitches, _aimCount, _aimCount + aims);
            }
            _burstData[at] = start;
            _burstData[at + 1] = length;
            _burstData[at + 2] = gun;
            _burstData[at + 3] = count;
            _burstData[at + 4] = life;
            _burstData[at + 5] = _aimCount;
            _burstData[at + 6] = _bestCode;
            Array.Copy(_bestYaws, 0, _aimYaws, _aimCount, aims);
            Array.Copy(_bestPitches, 0, _aimPitches, _aimCount, aims);
            _aimCount += aims;
            _burstCount++;
        }

        /// <summary>Makes room for a gun, and returns where its fields start.</summary>
        private int AddGun()
        {
            int at = _gunCount * _GUN_FIELDS;
            if (at + _GUN_FIELDS > _gunFields.Length) _gunFields = GrowInts(_gunFields, at, at + _GUN_FIELDS);
            _gunCount++;
            return at;
        }

        private static int[] GrowInts(int[] values, int count, int needed)
        {
            var grown = new int[Mathf.Max(needed, 64, values.Length * 2)];
            Array.Copy(values, grown, count);
            return grown;
        }

        /// <summary>A decoded recording's next burst, cut to the bullets that spawn in the range.</summary>
        private void StepDecodedBursts()
        {
            TV_CompactReader d = _sourceReader;
            if (_shotIndex == 0)
            {
                _gunCount = d.GunCount;
                _gunFields = d.GunFields;
            }
            if (_shotIndex >= d.BurstCount)
            {
                BeginBurstSort();
                return;
            }

            int burst = _shotIndex++;
            int start = d.BurstStarts[burst];
            int count = d.BurstBullets[burst];
            float step = count > 1 ? (float)d.BurstLengths[burst] / (count - 1) : 0f;
            int from = Cs(_shift);
            int to = Cs(_end);
            int first = 0;
            int last = count - 1;
            if (step > 0f)
            {
                first = Mathf.Max(Mathf.CeilToInt((from - start) / step - 0.001f), 0);
                last = Mathf.Min(Mathf.FloorToInt((to - start) / step + 0.001f), count - 1);
            }
            else if (start < from || start > to) return;
            int kept = last - first + 1;
            if (kept < 1) return;

            // The aims at the kept bullets, at most one for every two.
            int aims = AimCount(d.BurstAimCodes[burst]);
            int aimStart = d.BurstAimStarts[burst];
            int[] yaws = d.AimYaws;
            int[] pitches = d.AimPitches;
            _bestCode = d.BurstAimCodes[burst];
            if (kept < count)
                while (_bestCode > 0 && AimCount(_bestCode) * 2 > kept) _bestCode--;
            int keptAims = AimCount(_bestCode);
            for (int k = 0; k < keptAims; k++)
            {
                float bullet = first + (keptAims > 1 ? (float)k * (kept - 1) / (keptAims - 1) : 0.5f * (kept - 1));
                float u = count > 1 ? bullet * (aims - 1) / (count - 1) : 0f;
                int a = Mathf.Min((int)u, aims - 1);
                int next = a + 1 < aims ? a + 1 : a;
                _bestYaws[k] = Mathf.RoundToInt(Mathf.Lerp(yaws[aimStart + a], yaws[aimStart + next], u - a));
                _bestPitches[k] = Mathf.RoundToInt(Mathf.Lerp(pitches[aimStart + a], pitches[aimStart + next], u - a));
            }
            AddBurst(Mathf.RoundToInt(start + step * first) - from, Mathf.RoundToInt(step * (kept - 1)), d.BurstGuns[burst], kept, d.BurstLives[burst]);
        }

        private void BeginBurstSort()
        {
            if (_burstOrder.Length < _burstCount) _burstOrder = new int[_burstCount];
            _shotIndex = 0;
            _shotStage = _SHOT_SORT;
        }

        /// <summary>A chunk of an insertion sort of the bursts by start, keeping the order of ties.</summary>
        private void StepBurstSort()
        {
            int end = _shotIndex + _SORT_CHUNK < _burstCount ? _shotIndex + _SORT_CHUNK : _burstCount;
            for (int b = _shotIndex; b < end; b++)
            {
                int start = _burstData[b * _BURST_DATA];
                int at = b;
                while (at > 0 && _burstData[_burstOrder[at - 1] * _BURST_DATA] > start) at--;
                if (at < b) Array.Copy(_burstOrder, at, _burstOrder, at + 1, b - at);
                _burstOrder[at] = b;
            }
            _shotIndex = end;
            if (_shotIndex == _burstCount) _shotStage = _SHOT_GUNS;
        }

        private void WriteGuns()
        {
            int guns = _gunCount;
            Write(_COUNT, guns);
            int fieldCount = guns * _GUN_FIELDS;
            for (int i = 0; i < fieldCount; i++) Write(_GUN_FIELD, _gunFields[i]);
            if (_sourceReader) _gunFields = new int[0]; // It was the reader's own.
            Write(_COUNT, _burstCount);
            _lastLives = new int[guns];
            _lastYaws = new int[guns];
            _lastPitches = new int[guns];
            _lastStart = 0;
            _shotIndex = 0;
            _shotStage = _SHOT_WRITE;
        }

        private void StepBurstWrite()
        {
            int end = _shotIndex + _WRITE_CHUNK < _burstCount ? _shotIndex + _WRITE_CHUNK : _burstCount;
            for (int i = _shotIndex; i < end; i++)
            {
                int at = _burstOrder[i] * _BURST_DATA;
                int gun = _burstData[at + 2];
                Write(_BURST_START, _burstData[at] - _lastStart);
                _lastStart = _burstData[at];
                Write(_BURST_LENGTH, _burstData[at + 1]);
                Write(_BURST_GUN, gun);
                Write(_BURST_COUNT, _burstData[at + 3]);
                Write(_BURST_LIFE, _burstData[at + 4] - _lastLives[gun]);
                _lastLives[gun] = _burstData[at + 4];
                int code = _burstData[at + 6];
                Write(_AIM_CODE, code);
                int aim = _burstData[at + 5];
                int aimEnd = aim + AimCount(code);
                for (; aim < aimEnd; aim++)
                {
                    Write(_AIM_YAW, _aimYaws[aim] - _lastYaws[gun]);
                    Write(_AIM_PITCH, _aimPitches[aim] - _lastPitches[gun]);
                    _lastYaws[gun] = _aimYaws[aim];
                    _lastPitches[gun] = _aimPitches[aim];
                }
            }
            _shotIndex = end;
            if (_shotIndex == _burstCount) _phase = _PHASE_REST;
        }

        /// <summary>How many aims a code stands for: 1, 2, 3, 5, 9, 17 or 33.</summary>
        private static int AimCount(int code) => code == 0 ? 1 : (1 << (code - 1)) + 1;

        /// <summary>
        /// A vehicle's position, rotation and velocity between frames, into the pose fields. Velocity is the frames' central
        /// differences. A vehicle of -1 is the world.
        /// </summary>
        private void Pose(int vehicle, float time)
        {
            if (vehicle < 0)
            {
                _posePosition = Vector3.zero;
                _poseRotation = Quaternion.identity;
                _poseVelocity = Vector3.zero;
                return;
            }
            int n = _srcVehicleCount;
            int last = _srcFrameCount - 1;
            float[] times = _srcFrameTimes;
            if (last <= 0)
            {
                _posePosition = _srcPositions[vehicle];
                _poseRotation = _srcRotations[vehicle];
                _poseVelocity = Vector3.zero;
                return;
            }

            // Times asked for are nearly in order, so the frame is close to the last one found.
            int a = _poseFrame < last ? _poseFrame : last - 1;
            while (a > 0 && times[a] > time) a--;
            while (a + 2 <= last && times[a + 1] <= time) a++;
            _poseFrame = a;

            float length = times[a + 1] - times[a];
            float s = length > 0f ? Mathf.Clamp01((time - times[a]) / length) : 0f;
            int slot = a * n + vehicle;
            _posePosition = Vector3.Lerp(_srcPositions[slot], _srcPositions[slot + n], s);
            _poseRotation = Quaternion.Slerp(_srcRotations[slot], _srcRotations[slot + n], s);
            _poseVelocity = Vector3.Lerp(FrameVelocity(a, vehicle, last), FrameVelocity(a + 1, vehicle, last), s);
        }

        private Vector3 FrameVelocity(int frame, int vehicle, int last)
        {
            int before = frame > 0 ? frame - 1 : 0;
            int after = frame < last ? frame + 1 : last;
            float span = _srcFrameTimes[after] - _srcFrameTimes[before];
            int n = _srcVehicleCount;
            return span > 0f ? (_srcPositions[after * n + vehicle] - _srcPositions[before * n + vehicle]) / span : Vector3.zero;
        }

        #endregion // BURSTS

        #region EVENTS

        private string PilotAt(int vehicle, float time)
        {
            string pilot = _srcVehiclePilots[vehicle];
            float[] times = _srcEventTimes;
            int[] kinds = _srcEventKinds;
            int[] vehicles = _srcEventVehicles;
            string[] texts = _srcEventTexts;
            int eventCount = _srcEventCount;
            for (int e = 0; e < eventCount; e++)
                if (kinds[e] == _EVENT_PILOT && vehicles[e] == vehicle && times[e] <= time) pilot = texts[e];
            return pilot;
        }

        /// <summary>
        /// The events in the range, after what the range starts with: a Left event at the start for a vehicle that's left,
        /// and the Destroyed event of one that's still destroyed, at its time before the start.
        /// </summary>
        private void WriteEvents(float shift, float end)
        {
            int eventCount = _srcEventCount;
            float[] times = _srcEventTimes;
            int[] kinds = _srcEventKinds;
            int[] vehicles = _srcEventVehicles;
            int n = _srcVehicleCount;

            // Starting state: up to two events per vehicle, as indices into the recorder's events, with the Left ones
            // marked so they're written at the start.
            var startEvents = new int[2 * n];
            var startTimes = new float[2 * n];
            _startCount = 0;
            for (int v = 0; v < n; v++)
            {
                int presence = -1;
                int death = -1;
                for (int e = 0; e < eventCount; e++)
                {
                    if (vehicles[e] != v || times[e] > shift) continue;
                    int kind = kinds[e];
                    if (kind == _EVENT_LEFT || kind == _EVENT_RETURNED) presence = e;
                    if (kind == _EVENT_DESTROYED) death = e;
                    if (kind == _EVENT_RESPAWNED || kind == _EVENT_RETURNED) death = -1;
                }
                if (presence >= 0 && kinds[presence] == _EVENT_LEFT) Insert(startEvents, startTimes, presence, shift);
                if (death >= 0) Insert(startEvents, startTimes, death, times[death]);
            }

            int inRange = 0;
            for (int e = 0; e < eventCount; e++)
                if (times[e] > shift && times[e] <= end) inRange++;

            Write(_COUNT, _startCount + inRange);
            int lastTime = 0;
            int startCount = _startCount;
            for (int i = 0; i < startCount; i++) lastTime = WriteEvent(startEvents[i], startTimes[i], shift, lastTime);
            for (int e = 0; e < eventCount; e++)
                if (times[e] > shift && times[e] <= end) lastTime = WriteEvent(e, times[e], shift, lastTime);
        }

        /// <summary>Inserts in time order, after any at the same time, like a stable sort.</summary>
        private void Insert(int[] events, float[] times, int e, float time)
        {
            int i = _startCount;
            while (i > 0 && times[i - 1] > time)
            {
                events[i] = events[i - 1];
                times[i] = times[i - 1];
                i--;
            }
            events[i] = e;
            times[i] = time;
            _startCount++;
        }

        private int WriteEvent(int e, float time, float shift, int lastTime)
        {
            int ms = Ms(time - shift);
            Write(_EVENT_TIME, ms - lastTime);
            Write(_EVENT_KIND, _srcEventKinds[e]);
            Write(_EVENT_VEHICLE, _srcEventVehicles[e]);
            Write(_EVENT_OTHER, _srcEventOthers[e]);
            WriteText(_srcEventTexts[e]);
            return ms;
        }

        #endregion // EVENTS

        #region PREDICTION

        /// <summary>A straight line through the two values before, by index.</summary>
        private static int Linear(int[] values, int i) => i >= 2 ? 2 * values[i - 1] - values[i - 2] : i == 1 ? values[0] : 0;

        /// <summary>A straight line through the two values before, by their times, rounded in whole numbers.</summary>
        private static int ByTime(int[] values, int[] times, int i)
        {
            if (i == 0) return 0;
            if (i == 1) return values[0];
            int span = times[i - 1] - times[i - 2];
            if (span <= 0) return values[i - 1];
            return values[i - 1] + (int)RoundDiv((long)(values[i - 1] - values[i - 2]) * (times[i] - times[i - 1]), span);
        }

        /// <summary>A division rounded to the nearest, halves away from zero, for a positive divisor.</summary>
        private static long RoundDiv(long value, long divisor) => value >= 0 ? (value + divisor / 2) / divisor : -((-value + divisor / 2) / divisor);

        private int Sine(int step)
        {
            int k = ((step % _STEPS) + _STEPS) % _STEPS;
            if (k <= 128) return _quarterSine[k];
            if (k <= 256) return _quarterSine[256 - k];
            if (k <= 384) return -_quarterSine[k - 256];
            return -_quarterSine[512 - k];
        }

        private int Cosine(int step) => Sine(step + 128);

        #endregion // PREDICTION

        #region CURVE

        private static Vector3 Tangent(Vector3 from, Vector3 to, float fromTime, float toTime, float pairLength)
        {
            float span = toTime - fromTime;
            return span > 0f ? (to - from) * (pairLength / span) : Vector3.zero;
        }

        private static Vector3 Hermite(Vector3 p0, Vector3 p1, Vector3 m0, Vector3 m1, float s)
        {
            float s2 = s * s;
            float s3 = s2 * s;
            return (2f * s3 - 3f * s2 + 1f) * p0 + (s3 - 2f * s2 + s) * m0 + (3f * s2 - 2f * s3) * p1 + (s3 - s2) * m1;
        }

        private static float Angle(Quaternion a, Quaternion b) => 2f * Mathf.Acos(Mathf.Min(1f, Mathf.Abs(Quaternion.Dot(a, b)))) * Mathf.Rad2Deg;

        #endregion // CURVE

        #region VALUES

        private void Write(int context, int value)
        {
            if (_valueCount == _valueData.Length)
            {
                var data = new int[_valueCount * 2];
                var contexts = new byte[_valueCount * 2];
                Array.Copy(_valueData, data, _valueCount);
                Array.Copy(_valueContexts, contexts, _valueCount);
                _valueData = data;
                _valueContexts = contexts;
            }
            _valueData[_valueCount] = value;
            _valueContexts[_valueCount] = (byte)context;
            _valueCount++;
        }

        /// <summary>A text as values: its UTF-8 length, then its bytes.</summary>
        private void WriteText(string text)
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(text);
            Write(_TEXT, utf8.Length);
            foreach (byte b in utf8) Write(_TEXT, b);
        }

        #endregion // VALUES

        #region CODING

        /// <summary>A chunk of the coding: the range coder's values, or Huffman's counts, tables and codes.</summary>
        private void StepCode()
        {
            if (_stage == 0)
            {
                if (_huffman) StartHuffman();
                else StartRange();
                _stage = 1;
                _cursor = 0;
                return;
            }

            int count = _valueCount;
            int end = _cursor + _CODE_CHUNK < count ? _cursor + _CODE_CHUNK : count;
            int[] data = _valueData;
            byte[] contexts = _valueContexts;
            if (!_huffman)
            {
                for (int i = _cursor; i < end; i++) EncodeRange(contexts[i], data[i]);
                _cursor = end;
                if (_cursor < count) return;
                for (int i = 0; i < 5; i++) ShiftLow();
                _phase = _PHASE_IDLE;
                return;
            }

            if (_stage == 1)
            {
                int[] histogram = _histogram;
                for (int i = _cursor; i < end; i++) histogram[contexts[i] * 33 + BitLength(Zigzag(data[i]))]++;
                _cursor = end;
                if (_cursor < count) return;
                WriteHuffmanTables();
                _stage = 2;
                _cursor = 0;
                return;
            }

            int[] codes = _codes;
            int[] lengths = _codeLengths;
            for (int i = _cursor; i < end; i++)
            {
                uint u = Zigzag(data[i]);
                int n = BitLength(u);
                int symbol = contexts[i] * 33 + n;
                Bits((uint)codes[symbol], lengths[symbol]);
                if (n > 1) Bits(u & ((1u << (n - 1)) - 1u), n - 1);
            }
            _cursor = end;
            if (_cursor < count) return;
            if (_bitCount > 0) Push((byte)(_bits & 0xFF));
            _phase = _PHASE_IDLE;
        }

        private void StartRange()
        {
            int frequencyCount = _CONTEXTS * 33;
            if (_frequencies.Length != frequencyCount)
            {
                _frequencies = new uint[frequencyCount];
                _totals = new uint[_CONTEXTS];
                _probs = new uint[frequencyCount * _ADAPTIVE_BITS];
            }
            for (int i = 0; i < frequencyCount; i++) _frequencies[i] = 1u;
            for (int i = 0; i < _CONTEXTS; i++) _totals[i] = 33u;
            int probCount = _probs.Length;
            for (int i = 0; i < probCount; i++) _probs[i] = 1024u;
            _low = 0UL;
            _range = 0xFFFFFFFF;
            _cache = 0;
            _cacheSize = 1;
        }

        /// <summary>One value, as CompactCoding.RangeCode codes it.</summary>
        private void EncodeRange(int context, int value)
        {
            uint u = Zigzag(value);
            int n = BitLength(u);
            int table = context * 33;

            // The bit length, as its slice of the context's frequency table.
            uint cumulative = 0u;
            for (int s = 0; s < n; s++) cumulative += _frequencies[table + s];
            uint total = _totals[context];
            uint r = _range / total;
            uint frequency = _frequencies[table + n];
            _low += (ulong)r * cumulative;
            _range = r * frequency;
            while (_range < _TOP)
            {
                _range <<= 8;
                ShiftLow();
            }
            _frequencies[table + n] = frequency + _FREQUENCY_STEP;
            total += _FREQUENCY_STEP;
            if (total > _FREQUENCY_LIMIT)
            {
                total = 0u;
                for (int s = 0; s < 33; s++)
                {
                    uint halved = (_frequencies[table + s] + 1u) >> 1;
                    _frequencies[table + s] = halved;
                    total += halved;
                }
            }
            _totals[context] = total;
            if (n == 0) return;

            // The two bits under the leading one, adaptive, then the rest plain in groups of up to 16.
            int adaptive = n - 1 < _ADAPTIVE_BITS ? n - 1 : _ADAPTIVE_BITS;
            int probBase = (table + n) * _ADAPTIVE_BITS;
            for (int j = 0; j < adaptive; j++)
            {
                int index = probBase + j;
                uint probability = _probs[index];
                uint bound = (_range >> 11) * probability;
                if (((u >> (n - 2 - j)) & 1u) == 0u)
                {
                    _range = bound;
                    _probs[index] = probability + ((2048u - probability) >> 5);
                }
                else
                {
                    _low += bound;
                    _range -= bound;
                    _probs[index] = probability - (probability >> 5);
                }
                while (_range < _TOP)
                {
                    _range <<= 8;
                    ShiftLow();
                }
            }
            int plain = n - 1 - adaptive;
            while (plain > 0)
            {
                int take = plain < 16 ? plain : 16;
                plain -= take;
                _range >>= take;
                _low += (ulong)((u >> plain) & ((1u << take) - 1u)) * _range;
                while (_range < _TOP)
                {
                    _range <<= 8;
                    ShiftLow();
                }
            }
        }

        /// <summary>Moves the top byte of low out, holding back 0xFF bytes until a carry can't change them.</summary>
        private void ShiftLow()
        {
            if ((_low & 0xFFFFFFFFUL) < 0xFF000000UL || (_low >> 32) != 0UL)
            {
                int carry = (int)(_low >> 32);
                int temp = _cache;
                do
                {
                    Push((byte)((temp + carry) & 0xFF));
                    temp = 0xFF;
                } while (--_cacheSize != 0);
                _cache = (int)((_low >> 24) & 0xFFUL);
            }
            _cacheSize++;
            _low = (_low & 0x00FFFFFFUL) << 8;
        }

        private void StartHuffman()
        {
            int symbols = _CONTEXTS * 33;
            if (_histogram.Length != symbols)
            {
                _histogram = new int[symbols];
                _codes = new int[symbols];
                _codeLengths = new int[symbols];
            }
            for (int i = 0; i < symbols; i++) _histogram[i] = 0;
        }

        /// <summary>
        /// Per context, a bit for whether it's used, then its highest bit length in 6 bits, then each length's code length in
        /// 4 bits. Then each code, canonical, with its bits reversed so they go out top bit first.
        /// </summary>
        private void WriteHuffmanTables()
        {
            var counts = new int[33];
            var lengths = new int[33];
            var weights = new int[66];
            var parents = new int[66];
            var alive = new bool[66];
            var leafSymbols = new int[33];
            for (int c = 0; c < _CONTEXTS; c++)
            {
                int table = c * 33;
                for (int s = 0; s < 33; s++) counts[s] = _histogram[table + s];
                CodeLengths(counts, lengths, weights, parents, alive, leafSymbols);

                int highest = -1;
                for (int s = 0; s < 33; s++)
                    if (lengths[s] > 0) highest = s;
                Bits(highest >= 0 ? 1u : 0u, 1);
                if (highest < 0) continue;
                Bits((uint)highest, 6);
                for (int s = 0; s <= highest; s++) Bits((uint)lengths[s], 4);

                int code = 0;
                for (int l = 1; l <= _MAX_CODE; l++)
                {
                    for (int s = 0; s < 33; s++)
                    {
                        if (lengths[s] != l) continue;
                        int reversed = 0;
                        for (int b = 0; b < l; b++) reversed |= ((code >> b) & 1) << (l - 1 - b);
                        _codes[table + s] = reversed;
                        _codeLengths[table + s] = l;
                        code++;
                    }
                    code <<= 1;
                }
            }
        }

        /// <summary>
        /// Huffman code lengths of at most 15 bits: a tree built from the two lightest nodes up, with the counts halved until
        /// it's shallow enough. Any lengths that make a prefix code will do, since the tables are written out.
        /// </summary>
        private static void CodeLengths(int[] counts, int[] lengths, int[] weights, int[] parents, bool[] alive, int[] leafSymbols)
        {
            while (true)
            {
                for (int s = 0; s < 33; s++) lengths[s] = 0;
                int leaves = 0;
                for (int s = 0; s < 33; s++)
                {
                    if (counts[s] <= 0) continue;
                    weights[leaves] = counts[s];
                    parents[leaves] = -1;
                    alive[leaves] = true;
                    leafSymbols[leaves] = s;
                    leaves++;
                }
                if (leaves == 0) return;
                if (leaves == 1)
                {
                    lengths[leafSymbols[0]] = 1;
                    return;
                }

                int nodes = leaves;
                for (int remaining = leaves; remaining > 1; remaining--)
                {
                    int a = -1;
                    int b = -1;
                    for (int i = 0; i < nodes; i++)
                    {
                        if (!alive[i]) continue;
                        if (a < 0 || weights[i] < weights[a])
                        {
                            b = a;
                            a = i;
                        }
                        else if (b < 0 || weights[i] < weights[b]) b = i;
                    }
                    weights[nodes] = weights[a] + weights[b];
                    parents[nodes] = -1;
                    alive[nodes] = true;
                    parents[a] = nodes;
                    parents[b] = nodes;
                    alive[a] = false;
                    alive[b] = false;
                    nodes++;
                }

                int deepest = 0;
                for (int i = 0; i < leaves; i++)
                {
                    int depth = 0;
                    for (int p = parents[i]; p >= 0; p = parents[p]) depth++;
                    lengths[leafSymbols[i]] = depth;
                    if (depth > deepest) deepest = depth;
                }
                if (deepest <= _MAX_CODE) return;
                for (int s = 0; s < 33; s++)
                    if (counts[s] > 0) counts[s] = (counts[s] + 1) / 2;
            }
        }

        private static uint Zigzag(int value) => (uint)((value << 1) ^ (value >> 31));

        private static int BitLength(uint u)
        {
            int n = 0;
            while (n < 32 && (u >> n) != 0u) n++;
            return n;
        }

        #endregion // CODING

        #region HEADER BITS

        private void Push(byte value)
        {
            if (_length == _buffer.Length)
            {
                var grown = new byte[_buffer.Length * 2];
                Array.Copy(_buffer, grown, _length);
                _buffer = grown;
            }
            _buffer[_length++] = value;
        }

        /// <summary>Writes the lowest bits of a value, lowest first. Widths up to 32.</summary>
        private void Bits(uint value, int width)
        {
            if (width == 0) return;
            _bits |= (ulong)value << _bitCount;
            _bitCount += width;
            while (_bitCount >= 8)
            {
                Push((byte)(_bits & 0xFF));
                _bits >>= 8;
                _bitCount -= 8;
            }
        }

        /// <summary>7 bits at a time, with a continue bit after each group.</summary>
        private void UInt(int value)
        {
            uint v = (uint)value;
            do
            {
                uint group = v & 127u;
                v >>= 7;
                Bits(v != 0 ? group | 128u : group, 8);
            } while (v != 0);
        }

        private void Int(int value) => UInt((int)Zigzag(value));

        private void Text(string text)
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(text);
            UInt(utf8.Length);
            foreach (byte b in utf8) Bits(b, 8);
        }

        #endregion // HEADER BITS

        #region UNITS

        private static int Ms(float seconds) => Mathf.RoundToInt(seconds * 1000f);
        private static int Cs(float seconds) => Mathf.RoundToInt(seconds * 100f);
        private static int Dm(float metres) => Mathf.RoundToInt(metres * 10f);
        private static int Mm(float units) => Mathf.RoundToInt(units * 1000f);

        #endregion // UNITS
    }
}
