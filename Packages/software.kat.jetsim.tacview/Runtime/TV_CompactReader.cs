
using System;
using UdonSharp;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Reads a compact recording, versions 3 to 6, into the same arrays TV_Recorder keeps, with every vehicle rebuilt on the full
    /// frame grid.
    /// </summary>
    /// <remarks>
    /// Follows the converter's Compact and CompactCoding classes, the reference implementation, value for value: a plain
    /// header, then every value predicted from the ones before it and coded with a range coder or Huffman-coded bit lengths.
    /// Frame data is indexed [frame * VehicleCount + vehicle], as in the recorder.
    /// </remarks>
    [AddComponentMenu("/")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_CompactReader : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        private const int _OLDEST_VERSION = 3;
        // 4 added bursts, 5 health and fuel, 6 the checksum, 7 the drift, texts by number and trained statistics, 8 keeps
        // rotations and positions on frames of their own, 9 where the recorded point is in each model.
        private const int _VERSION = 9;
        private const int _STEPS = 512; // Rotation steps per turn.
        private const float _DEGREES_PER_STEP = 360f / _STEPS;
        private const float _SPEED_UNIT = 2f;
        private const float _BULLET_POSITION_UNIT = 2f;
        private const float _BULLET_VELOCITY_UNIT = 4f;
        private const float _HIT_POSITION_UNIT = 4f;
        private const float _HIT_TIME_STEPS = 20f;
        private const int _WEAPON_BOMB = 1;
        private const float _DRAG_SCALE = 100000f;
        private const float _STEP_SCALE = 1000000f;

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
        private const int _TEXT_REF = 52;
        private const int _POSITION_GAP = 53;
        private const int _WEAPON_POSITION_GAP = 54;
        private const int _CONTEXTS = 55;
        private const int _CONTEXTS_IN_VERSION_7 = 53;
        private const int _CONTEXTS_IN_VERSION_5 = 52; // And 6.
        private const int _CONTEXTS_IN_VERSION_3 = 39; // Huffman's tables come one per context.
        private const int _CONTEXTS_IN_VERSION_4 = 48;
        private const int _MAX_COUNT = 1 << 22; // More of anything than a recording could hold, so garbled data can't allocate gigabytes.
        private const int _MAX_WEAPON_SAMPLES = 1 << 16; // Per weapon.
        private const int _PADDING = 64; // Zeros after the payload: more than one value can read past its end.

        // The range coder: each value's bit length from an adaptive frequency table per context, the two bits under its
        // leading one adaptive, and the rest plain in groups of up to 16.
        private const int _ADAPTIVE_BITS = 2;
        private const uint _TOP = 16777216u;
        private const uint _FREQUENCY_STEP = 24u;
        private const uint _FREQUENCY_LIMIT = 65536u;

        // Huffman codes are at most 15 bits; a 9-bit lookup table finds the common short ones at once.
        private const int _MAX_CODE = 15;
        private const int _LOOKUP_BITS = 9;
        private const int _LOOKUP = 1 << _LOOKUP_BITS;

        // Bursts, as CompactBursts in the converter.
        private const int _AIM_STEPS = 2048; // Per turn.
        private const int _MAX_AIM_CODE = 6;
        private const int _MAX_AIMS = 33;
        private const int _GUN_FIELDS = 7; // Vehicle, offset x, y, z in decimetres, speed, spread in 1/1000 rad, gravity scale in 1/1000.
        private const float _DEGREES_PER_AIM_STEP = 360f / _AIM_STEPS;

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

        // The header, read bit by bit.
        private byte[] _data;
        private int _position; // In bytes.
        private ulong _bits;
        private int _bitCount;
        private bool _failed;

        // The coded values, copied with zeros after them so reading never needs a bounds check.
        private byte[] _payload = new byte[0];
        private int _payloadLength;
        private int _in;
        private bool _huffman;
        private uint _range;
        private uint _code;
        // What the tracks' statistics usually are, which the range coder starts from: per context from 0 to 9, how often each
        // bit length from 0 to 12 comes up, then the two adaptive bits of each. The same as CompactCoding's.
        private const int _TRAINED_CONTEXTS = 10;
        private const int _TRAINED_LENGTHS = 13;
        private readonly uint[] _trainedFrequencies =
        {
            185u, 1u, 2u, 5u, 5u, 3u, 2u, 7u, 6u, 16u, 30u, 21u, 1u,
            299u, 1u, 1u, 1u, 1u, 1u, 1u, 1u, 1u, 1u, 1u, 1u, 1u,
            79u, 1u, 71u, 100u, 29u, 12u, 7u, 1u, 1u, 1u, 1u, 1u, 1u,
            70u, 37u, 59u, 53u, 43u, 24u, 8u, 2u, 1u, 2u, 1u, 1u, 1u,
            76u, 38u, 61u, 57u, 42u, 20u, 5u, 1u, 1u, 1u, 1u, 1u, 1u,
            50u, 18u, 27u, 35u, 50u, 62u, 43u, 10u, 2u, 1u, 1u, 1u, 1u,
            60u, 47u, 75u, 76u, 31u, 7u, 2u, 1u, 1u, 1u, 1u, 1u, 1u,
            44u, 37u, 61u, 71u, 54u, 24u, 6u, 1u, 1u, 1u, 1u, 1u, 1u,
            56u, 40u, 67u, 65u, 45u, 21u, 3u, 1u, 1u, 1u, 1u, 1u, 1u,
            44u, 38u, 63u, 72u, 51u, 24u, 5u, 1u, 1u, 1u, 1u, 1u, 1u,
        };
        private readonly uint[] _trainedBits =
        {
            1024u, 1024u, 1024u, 1024u, 1025u, 1024u, 1024u, 1029u, 1026u, 1026u, 1024u, 1027u, 1022u, 1024u, 1018u, 1016u, 1023u, 1018u, 1014u, 1019u, 1051u, 1046u, 1055u, 995u, 1024u, 1024u,
            1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 992u, 1056u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u,
            1024u, 1024u, 1024u, 1024u, 1920u, 1024u, 1343u, 1920u, 1355u, 1228u, 1085u, 1027u, 1100u, 1073u, 1025u, 1027u, 1025u, 1023u, 1025u, 1025u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u,
            1024u, 1024u, 1024u, 1024u, 1297u, 1024u, 1250u, 1223u, 1220u, 1149u, 1288u, 1189u, 1174u, 1111u, 1092u, 1070u, 1024u, 1016u, 1068u, 1043u, 1027u, 1026u, 1024u, 1024u, 1024u, 1024u,
            1024u, 1024u, 1024u, 1024u, 1277u, 1024u, 1229u, 1237u, 1306u, 1145u, 1283u, 1181u, 1185u, 1108u, 1049u, 1040u, 1021u, 1032u, 1025u, 1023u, 1024u, 1024u, 1024u, 1024u, 1024u, 1024u,
            1024u, 1024u, 1024u, 1024u, 1184u, 1024u, 1112u, 1145u, 1101u, 1078u, 1198u, 1075u, 1418u, 1222u, 1261u, 1187u, 1061u, 1047u, 1043u, 1035u, 984u, 988u, 1037u, 1037u, 1024u, 1024u,
            1024u, 1024u, 1024u, 1024u, 1204u, 1024u, 1287u, 1341u, 1421u, 1240u, 1172u, 1106u, 1060u, 1045u, 1027u, 1024u, 1001u, 1026u, 1055u, 1041u, 1026u, 1022u, 1024u, 1024u, 1024u, 1024u,
            1024u, 1024u, 1024u, 1024u, 1181u, 1024u, 1183u, 1230u, 1315u, 1216u, 1381u, 1195u, 1169u, 1103u, 1062u, 1036u, 1035u, 1033u, 1027u, 1024u, 1024u, 1026u, 1024u, 1024u, 1023u, 1025u,
            1024u, 1024u, 1024u, 1024u, 1272u, 1024u, 1234u, 1287u, 1292u, 1132u, 1317u, 1199u, 1149u, 1101u, 1039u, 1037u, 1030u, 1023u, 1027u, 1028u, 1025u, 1023u, 1033u, 1031u, 1031u, 1019u,
            1024u, 1024u, 1024u, 1024u, 1193u, 1024u, 1205u, 1198u, 1314u, 1192u, 1358u, 1212u, 1136u, 1100u, 1055u, 1042u, 1032u, 1025u, 1023u, 1030u, 1027u, 1027u, 1026u, 1026u, 1022u, 1024u,
        };
        private uint[] _frequencies = new uint[0];
        private uint[] _totals = new uint[0];
        private uint[] _probs = new uint[0];
        private int[] _lookup = new int[0]; // Per context: the symbol and its code length times 64, or 0 for a longer code.
        private int[] _lengthCounts = new int[0]; // Per context and code length, how many codes.
        private int[] _firstCodes = new int[0];
        private int[] _firstIndices = new int[0];
        private int[] _symbols = new int[0]; // Per context, in canonical order.
        private bool[] _hasTable = new bool[0];

        // Where the reading has got to: the section, the field within it, and the value within the field.
        private const float _STEP_MILLISECONDS = 2f;
        private const int _CHUNK = 64; // Values between clock checks.
        private const int _NOSE_CHUNK = 16; // Nose steps take longer than a value.
        private const int _EVENT_CHUNK = 4;
        private const int _SEGMENTS_PER_CHECK = 8;
        private const int _FRAMES_PER_CALL = 32; // Frames to rebuild at once. A parked vehicle's segment can be a whole recording.
        private const int _TRACK_FIELDS = 11; // What StepTrack reads, then a vehicle's kept flags and the frames before the first.
        private const int _SECTION_TIMES = 0;
        private const int _SECTION_VEHICLES = 1;
        private const int _SECTION_BULLETS = 2;
        private const int _SECTION_HITS = 3;
        private const int _SECTION_EVENTS = 4;
        private const int _SECTION_WEAPONS = 5;
        private const int _SECTION_DONE = 6;
        private const int _SECTION_BURSTS = 7; // Instead of bullets and hits.
        private const int _SECTION_LEVELS = 8; // Health and fuel.
        private const int _SECTION_TABLES = 9; // Before the times, for Huffman.
        private const int _SECTION_CHECK = 10; // The first, from version 6.
        private const int _CHECK_CHUNK = 128; // Words of 8 bytes.
        private const int _CHECKSUM_BYTES = 4;
        private ulong _checksum;
        private int _dataLength; // Without the checksum.
        private const int _BURST_CHUNK = 4;
        private const int _BULLET_CHUNK = 16; // Bullets to make up between clock checks.
        private System.Diagnostics.Stopwatch _watch;
        private bool _decoding;
        private int _section;
        private int _field;
        private int _cursor;
        private int _vehicle;
        private int _segment; // While rebuilding a vehicle's frames, the kept frame it's got to.
        private int _filled; // Frames after it that are already rebuilt.
        private int[] _codeLengths = new int[33];
        private UdonSharpBehaviour _listener;
        private string _doneEvent;

        // One track's kept rotations and its kept positions, with speeds, which before version 8 are on the same frames:
        // their frame indices and times, and values by channel: position x, y, z, yaw, pitch, roll, speed. Then how far the
        // nose moves into each kept position, by axis.
        private int[] _times = new int[0];
        private int[] _kept = new int[0]; // The positions'. One of the next two.
        private int[] _keptTimes = new int[0];
        private int _keptCount;
        private int[] _moved = new int[0];
        private int[] _movedTimes = new int[0];
        private int[] _turned = new int[0];
        private int[] _turnedTimes = new int[0];
        private int _turnedCount;
        private int[][] _channels = new int[0][];
        private int[][] _noseSteps = new int[0][];
        private int _noseTurn; // Which kept rotation the nose has got to, and where it pointed at the last kept position.
        private int _noseYaw;
        private int _nosePitch;

        // Rebuilding: the turn between two kept rotations, and the frame it ends on.
        private int _turn;
        private int _turnEnd;
        private Quaternion _turnFrom;
        private Quaternion _turnTo;
        private int _turnStart;
        private float _turnLength;

        // Bullets and hits as they're read, before they become times and vectors.
        private int[][] _fields = new int[0][];

        // Bursts while they're read and made into bullets: each gun's last life and aim, and where it's got to.
        private int[] _gunLives = new int[0];
        private int[] _gunYaws = new int[0];
        private int[] _gunPitches = new int[0];
        private int _burst;
        // Health or fuel: which, its changes, and the one it's filling up to.
        private int _level;
        private int _levelCount;
        private int _levelNext;
        private int _levelHeld;
        private int[] _levelFrames = new int[0];
        private int[] _levelPercents = new int[0];
        private int _aimCount;
        private int _poseFrame;
        private Vector3 _posePosition;
        private Quaternion _poseRotation;
        private Vector3 _poseVelocity;

        private const int _WEAPON_FIELDS = 0;
        private const int _WEAPON_TIMES = 1;
        private const int _WEAPON_TRACK = 2;
        private const int _WEAPON_START = 3;
        private const int _WEAPON_SEGMENTS = 4;
        private int _weaponIndex; // -1 until the weapon count is read.
        private int _weaponStage;
        private int _weaponCount; // The current one's samples.
        private int _eventTime; // In milliseconds, as events add up their gaps.

        #endregion // PRIVATE FIELDS

        #region DECODED

        private bool _hasRecording;
        private double _referenceLatitude;
        private double _referenceLongitude;
        private float _seaLevel;
        private DateTime _startUtc;
        private float _length;
        private string _recordedBy = "";
        private double _peekReferenceLatitude;
        private double _peekReferenceLongitude;
        private float _peekSeaLevel;
        private DateTime _peekStartUtc;
        private float _peekLength;
        private Vector3 _peekGravity;
        private string _peekRecordedBy = "";
        private bool _peekHuffman;
        private bool _peekBursts;
        private int _contexts;
        private int _peekVersion;
        private int _version;
        private string[] _texts = new string[16]; // From version 7, the texts so far. After the first time, each is its number.
        private int _textCount;
        private Vector3 _gravity;

        private int _vehicleCount;
        private string[] _vehicleNames = new string[0];
        private string[] _vehicleObjectTypes = new string[0];
        private string[] _vehicleColors = new string[0];
        private string[] _vehicleCallsigns = new string[0];
        private string[] _vehiclePilots = new string[0];
        private float[] _vehicleFullFuels = new float[0];
        private Vector3[] _vehicleCentres = new Vector3[0];

        private int _frameCount;
        private float[] _frameTimes = new float[0];
        private Vector3[] _positions = new Vector3[0];
        private Quaternion[] _rotations = new Quaternion[0];
        private float[] _speeds = new float[0];
        private bool[] _frameKept = new bool[0];
        private bool[] _rotationKept = new bool[0];
        private float[] _healths = new float[0]; // Empty before version 5, like the fuels.
        private float[] _fuels = new float[0];

        private int _bulletCount;
        private float[] _bulletSampleTimes = new float[0];
        private float[] _bulletSpawnTimes = new float[0];
        private float[] _bulletDeathTimes = new float[0];
        private uint[] _bulletIds = new uint[0];
        private Vector3[] _bulletPositions = new Vector3[0];
        private Vector3[] _bulletVelocities = new Vector3[0];
        private float[] _bulletGravityScales = new float[0];

        // How bullets came: as bursts they were made up from, or every one.
        private bool _hasBursts;
        private int _gunCount;
        private int[] _gunFields = new int[0]; // [gun * _GUN_FIELDS + field]
        private int _burstCount;
        private int[] _burstStarts = new int[0]; // In hundredths of a second, like the lengths and lives.
        private int[] _burstLengths = new int[0];
        private int[] _burstGuns = new int[0];
        private int[] _burstCounts = new int[0];
        private int[] _burstLives = new int[0];
        private int[] _burstAimStarts = new int[0];
        private int[] _burstAimCodes = new int[0];
        private int[] _aimYaws = new int[0];
        private int[] _aimPitches = new int[0];

        private int _hitCount;
        private float[] _hitTimes = new float[0];
        private Vector3[] _hitPositions = new Vector3[0];
        private float[] _hitRadii = new float[0];

        // Missiles and bombs, one track per flight. A guided weapon's samples are grouped by track, from its sample start.
        private int _trackCount;
        private int[] _trackKinds = new int[0];
        private string[] _trackNames = new string[0];
        private int[] _trackLaunchers = new int[0];
        private float[] _trackStarts = new float[0];
        private float[] _trackEnds = new float[0];
        private bool[] _trackExploded = new bool[0];
        private Vector3[] _trackEndPositions = new Vector3[0];
        private float[] _trackReleaseTimes = new float[0];
        private Vector3[] _trackReleasePositions = new Vector3[0];
        private Vector3[] _trackReleaseVelocities = new Vector3[0];
        private float[] _trackDrags = new float[0];
        private float[] _trackFixedSteps = new float[0];
        private int[] _trackSampleStarts = new int[0];
        private int[] _trackSampleCounts = new int[0];
        private int _weaponSampleCount;
        private float[] _weaponSampleTimes = new float[0];
        private int[] _weaponSampleTracks = new int[0];
        private Vector3[] _weaponSamplePositions = new Vector3[0];
        private Quaternion[] _weaponSampleRotations = new Quaternion[0];

        private int _eventCount;
        private float[] _eventTimes = new float[0];
        private int[] _eventKinds = new int[0];
        private int[] _eventVehicles = new int[0];
        private int[] _eventOthers = new int[0];
        private string[] _eventTexts = new string[0];

        #endregion // DECODED

        ////////////////

        #region UNITY

        private void Update()
        {
            if (!_decoding)
            {
                enabled = false;
                return;
            }
            if (!Step(true)) return;

            enabled = false;
            if (_listener) _listener.SendCustomEvent(_doneEvent);
        }

        #endregion // UNITY

        #region DECODING

        /// <summary>
        /// Starts reading a compact recording over the next frames, at about 2 ms a frame. When it's done, the listener gets
        /// the event, and HasRecording says whether it read. Returns false while it's busy.
        /// </summary>
        [JetBrains.Annotations.PublicAPI]
        public bool StartDecode(byte[] data, UdonSharpBehaviour listener, string doneEvent)
        {
            if (_decoding) return false;
            _listener = listener;
            _doneEvent = doneEvent;
            if (!Begin(data))
            {
                if (listener) listener.SendCustomEvent(doneEvent);
                return true;
            }
            enabled = true;
            return true;
        }

        /// <summary>Reads a compact recording in one go. Returns false if it isn't one, or is from another version, or ends early.</summary>
        [JetBrains.Annotations.PublicAPI]
        public bool Decode(byte[] data)
        {
            if (_decoding || !Begin(data)) return false;
            while (!Step(false)) { }
            return _hasRecording;
        }

        [JetBrains.Annotations.PublicAPI]
        public bool IsDecoding => _decoding;

        /// <summary>How far the decoding has got, from 0 to 1, for a progress bar. 1 while it isn't decoding.</summary>
        [JetBrains.Annotations.PublicAPI]
        public float Progress
        {
            get
            {
                if (!_decoding) return 1f;
                if (_section == _SECTION_TIMES || _section == _SECTION_TABLES || _section == _SECTION_CHECK) return 0f;
                if (_section > _SECTION_VEHICLES || _vehicleCount == 0) return 0.95f;
                float within = _segment < 0 ? 0f : 0.5f + 0.5f * (_keptCount > 1 ? (float)_segment / (_keptCount - 1) : 1f);
                return 0.95f * Mathf.Clamp01((_vehicle + within) / _vehicleCount);
            }
        }

        /// <summary>Reads the header and gets the coder ready. Returns false if that fails.</summary>
        private bool Begin(byte[] data)
        {
            if (data == null) return false;
            _data = data;
            _position = 0;
            _bits = 0;
            _bitCount = 0;
            _failed = false;
            _hasRecording = false;
            if (_watch == null) _watch = new System.Diagnostics.Stopwatch();
            if (_channels.Length == 0)
            {
                _channels = new int[7][];
                for (int c = 0; c < 7; c++) _channels[c] = new int[0];
                _noseSteps = new int[3][];
            }

            if (!Header()) return false;
            _referenceLatitude = _peekReferenceLatitude;
            _referenceLongitude = _peekReferenceLongitude;
            _seaLevel = _peekSeaLevel;
            _startUtc = _peekStartUtc;
            _length = _peekLength;
            _gravity = _peekGravity;
            _recordedBy = _peekRecordedBy;
            _huffman = _peekHuffman;
            _hasBursts = _peekBursts;
            _version = _peekVersion;
            _dataLength = _version >= 6 ? data.Length - _CHECKSUM_BYTES : data.Length;

            int n = UInt();
            if (_failed || n > _data.Length) return false;
            _vehicleCount = n;
            _vehicleNames = new string[n];
            _vehicleObjectTypes = new string[n];
            _vehicleColors = new string[n];
            _vehicleCallsigns = new string[n];
            _vehiclePilots = new string[n];
            _vehicleFullFuels = new float[n];
            _vehicleCentres = new Vector3[n];
            for (int v = 0; v < n && !_failed; v++)
            {
                _vehicleNames[v] = Text();
                _vehicleObjectTypes[v] = Text();
                _vehicleColors[v] = Text();
                _vehicleCallsigns[v] = Text();
                _vehiclePilots[v] = Text();
                if (_version >= 5) _vehicleFullFuels[v] = UInt();
                if (_version >= 9) _vehicleCentres[v] = new Vector3(Int() / 100f, Int() / 100f, Int() / 100f);
            }
            if (_failed) return false;

            // The header ends partway through a byte; the coded values start at the next.
            int start = _position - _bitCount / 8;
            _payloadLength = _dataLength - start;
            if (_payloadLength < 0) return false;
            if (_payload.Length < _payloadLength + _PADDING) _payload = new byte[_payloadLength + _PADDING];
            Array.Copy(_data, start, _payload, 0, _payloadLength);
            Array.Clear(_payload, _payloadLength, _payload.Length - _payloadLength);
            _in = 0;
            if (_huffman) StartHuffman();
            else StartRange();
            if (_failed) return false;

            NextSection(_version >= 6 ? _SECTION_CHECK : _huffman ? _SECTION_TABLES : _SECTION_TIMES);
            _checksum = TV_Checksum._START;
            _vehicle = 0;
            _frameCount = 0;
            _bulletCount = 0;
            _hitCount = 0;
            _gunCount = 0;
            _burstCount = 0;
            _eventCount = 0;
            _trackCount = 0;
            _weaponIndex = -1;
            _weaponSampleCount = 0;
            _decoding = true;
            return true;
        }

        /// <summary>
        /// Reads the header, up to the vehicles, into the peek fields, so peeking leaves the decoded recording's alone.
        /// Returns false if it isn't a compact recording this can read.
        /// </summary>
        private bool Header()
        {
            if (Bits(8) != 74u || Bits(8) != 83u || Bits(8) != 84u || Bits(8) != 67u) return false; // "JSTC"
            int version = UInt();
            if (version < _OLDEST_VERSION || version > _VERSION) return false;
            _peekVersion = version;
            _textCount = 0;
            _contexts = version >= 8 ? _CONTEXTS : version == 7 ? _CONTEXTS_IN_VERSION_7 : version >= 5 ? _CONTEXTS_IN_VERSION_5 : version == 4 ? _CONTEXTS_IN_VERSION_4 : _CONTEXTS_IN_VERSION_3;
            int coder = UInt();
            if (coder < 0 || coder > 1) return false;
            _peekHuffman = coder == 1;
            int detail = version >= 4 ? UInt() : 0;
            if (detail < 0 || detail > 1) return false;
            _peekBursts = detail == 1;
            _peekReferenceLatitude = Int() / 1e7;
            _peekReferenceLongitude = Int() / 1e7;
            _peekSeaLevel = Int() / 1000f;
            long startMs = UInt() * 1000L + UInt();
            _peekStartUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(startMs);
            _peekLength = UInt() / 100f;
            _peekGravity = new Vector3(Int() / 1000f, Int() / 1000f, Int() / 1000f);
            _peekRecordedBy = Text();
            return !_failed;
        }

        /// <summary>
        /// Reads only the header of a compact recording, for a list of saved ones: PeekedStartUtc, PeekedLength and
        /// PeekedRecordedBy. It leaves the decoded recording alone, but can't run while one is decoding.
        /// </summary>
        [JetBrains.Annotations.PublicAPI]
        public bool Peek(byte[] data) => PeekAt(data, 0);

        /// <summary>Like Peek, for a recording that starts partway through an array, such as one in a list of saved ones.</summary>
        [JetBrains.Annotations.PublicAPI]
        public bool PeekAt(byte[] data, int offset)
        {
            if (_decoding || data == null) return false;
            _data = data;
            _position = offset;
            _bits = 0;
            _bitCount = 0;
            _failed = false;
            return Header();
        }

        /// <summary>Does the next pieces of work. Budgeted, it stops after about 2 ms. Returns true when it's all done.</summary>
        private bool Step(bool budgeted)
        {
            _watch.Restart();
            while (_section != _SECTION_DONE)
            {
                if (_section == _SECTION_TIMES) StepTimes();
                else if (_section == _SECTION_VEHICLES) StepVehicle();
                else if (_section == _SECTION_BULLETS) StepBullets();
                else if (_section == _SECTION_HITS) StepHits();
                else if (_section == _SECTION_BURSTS) StepBursts();
                else if (_section == _SECTION_LEVELS) StepLevels();
                else if (_section == _SECTION_EVENTS) StepEvents();
                else if (_section == _SECTION_TABLES) StepTables();
                else if (_section == _SECTION_CHECK) StepCheck();
                else StepWeapons();
                if (_failed)
                {
                    _decoding = false;
                    return true;
                }
                if (budgeted && _watch.Elapsed.TotalMilliseconds > _STEP_MILLISECONDS) return false;
            }
            _decoding = false;
            _hasRecording = true;
            return true;
        }

        /// <summary>A chunk of the checksum over everything before it. A recording that doesn't match is damaged, so it isn't read.</summary>
        private void StepCheck()
        {
            int words = _dataLength / 8;
            int end = _cursor + _CHECK_CHUNK < words ? _cursor + _CHECK_CHUNK : words;
            _checksum = TV_Checksum.Add(_checksum, _data, _cursor, end);
            _cursor = end;
            if (_cursor < words) return;
            if (TV_Checksum.Finish(_checksum, _data, _dataLength) != BitConverter.ToUInt32(_data, _dataLength))
            {
                _failed = true;
                return;
            }
            NextSection(_huffman ? _SECTION_TABLES : _SECTION_TIMES);
        }

        /// <summary>A count, which can't be more values than the payload could hold.</summary>
        private int ReadCount(int most)
        {
            int count = ReadValue(_COUNT);
            if (count < 0 || count > most) _failed = true;
            return _failed ? 0 : count;
        }

        private int ChunkEnd(int count) => _cursor + _CHUNK < count ? _cursor + _CHUNK : count;

        private void StepTimes()
        {
            if (_field < 0)
            {
                int frameCount = ReadCount(_MAX_COUNT / Mathf.Max(_vehicleCount, 1));
                _frameCount = frameCount;
                if (_times.Length < frameCount) _times = new int[frameCount];
                _frameTimes = new float[frameCount];
                int slots = frameCount * _vehicleCount;
                _positions = new Vector3[slots];
                _rotations = new Quaternion[slots];
                _speeds = new float[slots];
                _healths = new float[_version >= 5 ? slots : 0];
                _fuels = new float[_version >= 5 ? slots : 0];
                _frameKept = new bool[slots];
                _rotationKept = _version >= 8 ? new bool[slots] : _frameKept;
                _field = 0;
                _cursor = 0;
                return;
            }

            int end = ChunkEnd(_frameCount);
            int[] times = _times;
            for (int f = _cursor; f < end; f++)
            {
                times[f] = ReadValue(_FRAME_TIME) + Linear(times, f);
                _frameTimes[f] = times[f] / 100f; // Hundredths of a second.
            }
            _cursor = end;
            if (_cursor < _frameCount) return;
            if (_vehicleCount > 0) NextSection(_SECTION_VEHICLES);
            else StartShooting();
        }

        private void NextSection(int section)
        {
            _section = section;
            _field = -1;
            _cursor = 0;
            _segment = -1;
            _filled = 0;
        }

        #endregion // DECODING

        #region TRACKS

        /// <summary>
        /// One piece of the current vehicle: its kept frames, then a chunk of one channel's values, then which frames were
        /// kept, then a few segments of rebuilt frames.
        /// </summary>
        private void StepVehicle()
        {
            if (_segment >= 0)
            {
                for (int i = 0; i < _SEGMENTS_PER_CHECK && _segment >= 0; i++) RebuildSegment();
                return;
            }
            int keptCount = _keptCount;
            if (_field < _TRACK_FIELDS)
            {
                if (StepTrack(_frameCount, _KEPT_GAP, _YAW, _POSITION_GAP, _SPEED, _POSITION_X, true) || _failed) return;
                if (_keptCount > 0 && _turnedCount > 0) return;
                if (_frameCount > 0) _failed = true;
                NextVehicle();
                return;
            }

            int n = _vehicleCount;
            if (_field == _TRACK_FIELDS)
            {
                int end = ChunkEnd(keptCount);
                for (int k = _cursor; k < end; k++) _frameKept[_kept[k] * n + _vehicle] = true;
                _cursor = end;
                if (_cursor < keptCount) return;
                _cursor = 0;
                _field++;
                return;
            }
            if (_field == _TRACK_FIELDS + 1)
            {
                int end = ChunkEnd(_turnedCount);
                if (_version < 8) end = _turnedCount; // The same ones.
                else
                    for (int k = _cursor; k < end; k++) _rotationKept[_turned[k] * n + _vehicle] = true;
                _cursor = end;
                if (_cursor < _turnedCount) return;
                StartTurns();
                _cursor = 0;
                _field++;
                return;
            }

            Vector3 position = KeptPosition(0);
            float speed = _channels[6][0] * _SPEED_UNIT;
            int frames = _kept[0] + 1;
            int stop = ChunkEnd(frames);
            for (int f = _cursor; f < stop; f++) SetFrame(f * n + _vehicle, position, TurnAt(f), speed);
            _cursor = stop;
            if (_cursor < frames) return;
            _segment = 0;
            _filled = 0;
        }

        private void NextVehicle()
        {
            _vehicle++;
            _field = -1;
            _cursor = 0;
            _segment = -1;
            if (_vehicle < _vehicleCount) return;
            if (_version >= 5)
            {
                _vehicle = 0;
                _level = 0;
                NextSection(_SECTION_LEVELS);
            }
            else StartShooting();
        }

        /// <summary>
        /// Reads a chunk of the current track, as Compact.WriteTrack wrote it: its kept rotations' count and gaps, then yaw,
        /// pitch and roll by time, then its kept positions' count and gaps, from version 8, then speed by time, then
        /// positions along the nose, or by time without a speed. Returns true while there's more to read.
        /// </summary>
        private bool StepTrack(int sampleCount, int gapContext, int yawContext, int positionGapContext, int speedContext, int positionContext, bool hasSpeed)
        {
            if (_field < 0)
            {
                int k = ReadCount(sampleCount);
                _turnedCount = k;
                if (_turned.Length < k)
                {
                    _turned = new int[k];
                    _turnedTimes = new int[k];
                    for (int c = 3; c < 6; c++) _channels[c] = new int[k];
                }
                _field = 0;
                _cursor = 0;
                return !_failed;
            }

            if (_field == 4)
            {
                // Before version 8, positions are on the frames rotations are.
                int k = _version >= 8 ? ReadCount(sampleCount) : _turnedCount;
                _keptCount = k;
                if (_moved.Length < k)
                {
                    _moved = new int[k];
                    _movedTimes = new int[k];
                }
                if (_channels[0].Length < k)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        _channels[c] = new int[k];
                        _noseSteps[c] = new int[k];
                    }
                    _channels[6] = new int[k];
                }
                _kept = _version >= 8 ? _moved : _turned;
                _keptTimes = _version >= 8 ? _movedTimes : _turnedTimes;
                _field = _version >= 8 ? 5 : 6;
                _cursor = 0;
                return !_failed;
            }

            int field = _field;
            int count = field < 4 ? _turnedCount : _keptCount;
            int end = field == 7 && hasSpeed ? (_cursor + _NOSE_CHUNK < count ? _cursor + _NOSE_CHUNK : count) : ChunkEnd(count);
            if (field == 0 || field == 5)
            {
                // Gaps between kept frames.
                int[] kept = field == 0 ? _turned : _moved;
                int[] times = field == 0 ? _turnedTimes : _movedTimes;
                int context = field == 0 ? gapContext : positionGapContext;
                for (int i = _cursor; i < end; i++)
                {
                    int next = i == 0 ? 0 : kept[i - 1] + 1;
                    int f = ReadValue(context) + next;
                    if (f < next || f >= sampleCount)
                    {
                        _failed = true;
                        return false;
                    }
                    kept[i] = f;
                    times[i] = _times[f];
                }
            }
            else if (field <= 3)
            {
                int[] channel = _channels[2 + field];
                int context = yawContext + field - 1;
                for (int i = _cursor; i < end; i++) channel[i] = ReadValue(context) + ByTime(channel, _turnedTimes, i);
            }
            else if (field == 6)
            {
                int[] channel = _channels[6];
                if (hasSpeed)
                    for (int i = _cursor; i < end; i++) channel[i] = ReadValue(speedContext) + ByTime(channel, _keptTimes, i);
                else end = count;
            }
            else if (field == 7)
            {
                if (hasSpeed)
                    for (int i = _cursor; i < end; i++) NoseStep(i);
                else end = count;
            }
            else
            {
                int axis = field - 8;
                int[] channel = _channels[axis];
                int context = positionContext + axis;
                if (hasSpeed)
                {
                    int[] steps = _noseSteps[axis];
                    if (_version < 7)
                    {
                        for (int i = _cursor; i < end; i++) channel[i] = ReadValue(context) + (i == 0 ? 0 : channel[i - 1] + steps[i]);
                    }
                    else
                    {
                        for (int i = _cursor; i < end; i++) channel[i] = ReadValue(context) + AlongNose(channel, steps, _keptTimes, i);
                    }
                }
                else
                    for (int i = _cursor; i < end; i++) channel[i] = ReadValue(context) + ByTime(channel, _keptTimes, i);
            }
            if (_failed) return false;

            _cursor = end;
            if (_cursor < count) return true;
            _cursor = 0;
            _field++;
            return _field < _TRACK_FIELDS;
        }

        /// <summary>
        /// The last position moved along the nose, with the drift: how fast the last one was off, such as from the angle of
        /// attack. As in Compact.PredictPosition.
        /// </summary>
        private static int AlongNose(int[] values, int[] steps, int[] times, int i)
        {
            if (i == 0) return 0;
            int along = values[i - 1] + steps[i];
            if (i == 1) return along;
            int span = times[i - 1] - times[i - 2];
            long off = values[i - 1] - values[i - 2] - steps[i - 1];
            return along + RoundDiv(off * (times[i] - times[i - 1]), span > 1 ? span : 1);
        }

        /// <summary>
        /// How far the nose moves a vehicle into kept frame i from the one before, along the average of their noses at their
        /// speeds, in whole metres, as CompactCoding.NoseStep works it out.
        /// </summary>
        private void NoseStep(int i)
        {
            if (i == 0)
            {
                _noseSteps[0][0] = 0;
                _noseSteps[1][0] = 0;
                _noseSteps[2][0] = 0;
                _noseTurn = 0;
                FindNose(0);
                return;
            }
            int[] speeds = _channels[6];
            int yaw = _noseYaw;
            int pitch = _nosePitch;
            FindNose(i);
            long c0 = Cosine(pitch);
            long c1 = Cosine(_nosePitch);
            long s0 = speeds[i - 1];
            long s1 = speeds[i];
            long fx = Sine(yaw) * c0 * s0 + Sine(_noseYaw) * c1 * s1;
            long fy = -(Sine(pitch) * 16384L * s0) - Sine(_nosePitch) * 16384L * s1;
            long fz = Cosine(yaw) * c0 * s0 + Cosine(_noseYaw) * c1 * s1;
            long dt = _keptTimes[i] - _keptTimes[i - 1];
            const long divisor = 100L * 16384L * 16384L;
            _noseSteps[0][i] = RoundDiv(fx * dt, divisor);
            _noseSteps[1][i] = RoundDiv(fy * dt, divisor);
            _noseSteps[2][i] = RoundDiv(fz * dt, divisor);
        }

        /// <summary>Where the nose points at kept position i, on a line by time between the kept rotations around it, as in Compact.Between.</summary>
        private void FindNose(int i)
        {
            if (_version < 8)
            {
                _noseYaw = _channels[3][i];
                _nosePitch = _channels[4][i];
                return;
            }
            int[] turnedTimes = _turnedTimes;
            int time = _keptTimes[i];
            int r = _noseTurn;
            int last = _turnedCount - 1;
            while (r < last && turnedTimes[r + 1] <= time) r++;
            _noseTurn = r;
            int yaw = _channels[3][r];
            int pitch = _channels[4][r];
            int passed = time - turnedTimes[r];
            if (r < last && passed > 0)
            {
                int span = turnedTimes[r + 1] - turnedTimes[r];
                if (span < 1) span = 1;
                long turned = _channels[3][r + 1] - yaw;
                yaw += RoundDiv(turned * passed, span);
                turned = _channels[4][r + 1] - pitch;
                pitch += RoundDiv(turned * passed, span);
            }
            _noseYaw = yaw;
            _nosePitch = pitch;
        }

        /// <summary>Before the first TurnAt of a track.</summary>
        private void StartTurns()
        {
            _turn = 0;
            _turnEnd = _turned[0];
            _turnTo = KeptRotation(0);
            _turnLength = 0f;
        }

        /// <summary>A frame's rotation, on a slerp between the kept ones around it. Frames have to be asked for in order.</summary>
        private Quaternion TurnAt(int f)
        {
            if (f > _turnEnd)
            {
                int last = _turnedCount - 1;
                int k = _turn;
                while (k < last && _turned[k + 1] < f) k++;
                _turn = k;
                if (k < last)
                {
                    _turnEnd = _turned[k + 1];
                    _turnFrom = KeptRotation(k);
                    _turnTo = KeptRotation(k + 1);
                    _turnStart = _turnedTimes[k];
                    _turnLength = _turnedTimes[k + 1] - _turnStart;
                }
                else
                {
                    _turnEnd = int.MaxValue;
                    _turnTo = KeptRotation(last);
                    _turnLength = 0f;
                }
            }
            if (f == _turnEnd || _turnLength <= 0f) return _turnTo;
            return Quaternion.Slerp(_turnFrom, _turnTo, (_times[f] - _turnStart) / _turnLength);
        }

        /// <summary>
        /// Rebuilds the frames after kept frame k up to the next kept one, the way TV_Player plays a frame pair: a Hermite
        /// curve with Catmull-Rom tangents from the kept frames on either side, a slerp between rotations, and a straight
        /// line for speed. After the last kept frame, the frames hold, and the next vehicle is up. Does a few frames at a
        /// time, so a long segment takes several calls.
        /// </summary>
        private void RebuildSegment()
        {
            int n = _vehicleCount;
            int vehicle = _vehicle;
            int last = _keptCount - 1;
            int k = _segment;
            int[] speeds = _channels[6];

            if (k >= last)
            {
                Vector3 lastPosition = KeptPosition(last);
                float lastSpeed = speeds[last] * _SPEED_UNIT;
                int from = _kept[last] + 1 + _filled;
                int to = from + _FRAMES_PER_CALL < _frameCount ? from + _FRAMES_PER_CALL : _frameCount;
                for (int f = from; f < to; f++) SetFrame(f * n + vehicle, lastPosition, TurnAt(f), lastSpeed);
                _filled += _FRAMES_PER_CALL;
                if (to >= _frameCount) NextVehicle();
                return;
            }

            int before = k > 0 ? k - 1 : 0;
            int after = k + 2 < last ? k + 2 : last;
            int f0 = _kept[k];
            int f1 = _kept[k + 1];
            int t0 = _times[f0];
            int t1 = _times[f1];
            float length = t1 - t0;
            Vector3 p0 = KeptPosition(k);
            Vector3 p1 = KeptPosition(k + 1);
            Vector3 m0 = Tangent(KeptPosition(before), p1, _keptTimes[before], t1, length);
            Vector3 m1 = Tangent(p0, KeptPosition(after), t0, _keptTimes[after], length);
            float speed0 = speeds[k] * _SPEED_UNIT;
            float speed1 = speeds[k + 1] * _SPEED_UNIT;
            int start = f0 + 1 + _filled;
            int end = start + _FRAMES_PER_CALL < f1 ? start + _FRAMES_PER_CALL : f1;
            for (int f = start; f < end; f++)
            {
                float s = length > 0f ? (_times[f] - t0) / length : 0f;
                SetFrame(f * n + vehicle, Hermite(p0, p1, m0, m1, s), TurnAt(f), speed0 + (speed1 - speed0) * s);
            }
            if (end < f1)
            {
                _filled += _FRAMES_PER_CALL;
                return;
            }
            SetFrame(f1 * n + vehicle, p1, TurnAt(f1), speed1);
            _segment++;
            _filled = 0;
        }

        private Vector3 KeptPosition(int k) => new Vector3(_channels[0][k], _channels[1][k], _channels[2][k]);

        /// <summary>Yaw, pitch and roll in steps, as Unity's Quaternion.Euler takes them: pitch about X, yaw about Y, roll about Z.</summary>
        private Quaternion KeptRotation(int k) =>
            Quaternion.Euler(_channels[4][k] * _DEGREES_PER_STEP, _channels[3][k] * _DEGREES_PER_STEP, _channels[5][k] * _DEGREES_PER_STEP);

        private void SetFrame(int slot, Vector3 position, Quaternion rotation, float speed)
        {
            _positions[slot] = position;
            _rotations[slot] = rotation;
            _speeds[slot] = speed;
        }

        #endregion // TRACKS

        #region BULLETS, HITS AND EVENTS

        /// <summary>
        /// Bullets in chunks, field by field, as Compact.WriteBullets wrote them: sample times, ages, lives, positions on the
        /// line through the two before in the same check, velocities and gravity scales. Then they're turned into times and
        /// vectors.
        /// </summary>
        private void StepBullets()
        {
            if (_field < 0)
            {
                int count = ReadCount(_MAX_COUNT);
                _bulletCount = count;
                Fields(10, count);
                _bulletSampleTimes = new float[count];
                _bulletSpawnTimes = new float[count];
                _bulletDeathTimes = new float[count];
                _bulletIds = new uint[count];
                _bulletPositions = new Vector3[count];
                _bulletVelocities = new Vector3[count];
                _bulletGravityScales = new float[count];
                _field = 0;
                _cursor = 0;
                return;
            }

            int n = _bulletCount;
            int end = ChunkEnd(n);
            int field = _field;
            int[] sample = _fields[0];
            int[] age = _fields[1];
            if (field == 0)
                for (int i = _cursor; i < end; i++) sample[i] = ReadValue(_BULLET_SAMPLE) + (i > 0 ? sample[i - 1] : 0);
            else if (field == 1)
                for (int i = _cursor; i < end; i++) age[i] = ReadValue(_BULLET_AGE) + (i > 0 && sample[i] == sample[i - 1] ? age[i - 1] : 0);
            else if (field == 2)
            {
                int[] life = _fields[2];
                for (int i = _cursor; i < end; i++) life[i] = ReadValue(_BULLET_LIFE) + (i > 0 ? life[i - 1] : 0);
            }
            else if (field <= 5)
            {
                int[] axis = _fields[field];
                int context = _BULLET_X + field - 3;
                for (int i = _cursor; i < end; i++) axis[i] = ReadValue(context) + BulletPrediction(axis, sample, age, i);
            }
            else if (field <= 9)
            {
                int[] values = _fields[field];
                int context = field <= 8 ? _BULLET_VELOCITY_X + field - 6 : _BULLET_GRAVITY;
                for (int i = _cursor; i < end; i++) values[i] = ReadValue(context) + (i > 0 ? values[i - 1] : 0);
            }
            else
            {
                int[] life = _fields[2];
                int[] x = _fields[3], y = _fields[4], z = _fields[5], vx = _fields[6], vy = _fields[7], vz = _fields[8], g = _fields[9];
                for (int i = _cursor; i < end; i++)
                {
                    float sampleTime = sample[i] / 1000f;
                    float spawn = sampleTime - age[i] / 100f;
                    _bulletSampleTimes[i] = sampleTime;
                    _bulletSpawnTimes[i] = spawn;
                    _bulletDeathTimes[i] = spawn + life[i] / 100f;
                    _bulletIds[i] = (uint)i; // Not stored. Repeats are already gone, so order is enough.
                    _bulletPositions[i] = new Vector3(x[i], y[i], z[i]) * _BULLET_POSITION_UNIT;
                    _bulletVelocities[i] = new Vector3(vx[i], vy[i], vz[i]) * _BULLET_VELOCITY_UNIT;
                    _bulletGravityScales[i] = g[i] / 1000f;
                }
            }
            if (_failed) return;

            _cursor = end;
            if (_cursor < n) return;
            _cursor = 0;
            _field++;
            if (_field > 10) NextSection(_SECTION_HITS);
        }

        /// <summary>On the line through the two bullets before, by age, when all three are from one check; else the last one.</summary>
        private static int BulletPrediction(int[] values, int[] sample, int[] age, int i)
        {
            if (i == 0) return 0;
            if (i >= 2 && sample[i] == sample[i - 1] && sample[i - 1] == sample[i - 2] && age[i - 1] != age[i - 2])
                return values[i - 1] + RoundDiv((long)(values[i - 1] - values[i - 2]) * (age[i] - age[i - 1]), age[i - 1] - age[i - 2]);
            return values[i - 1];
        }

        private void StepHits()
        {
            if (_field < 0)
            {
                int count = ReadCount(_MAX_COUNT);
                _hitCount = count;
                Fields(4, count);
                _hitTimes = new float[count];
                _hitPositions = new Vector3[count];
                _hitRadii = new float[count];
                _field = 0;
                _cursor = 0;
                return;
            }

            int n = _hitCount;
            int end = ChunkEnd(n);
            int field = _field;
            if (field <= 3)
            {
                int[] values = _fields[field];
                int context = field == 0 ? _HIT_TIME : _HIT_X + field - 1;
                for (int i = _cursor; i < end; i++) values[i] = ReadValue(context) + (i > 0 ? values[i - 1] : 0);
            }
            else
            {
                int[] time = _fields[0], x = _fields[1], y = _fields[2], z = _fields[3];
                for (int i = _cursor; i < end; i++)
                {
                    _hitTimes[i] = time[i] / _HIT_TIME_STEPS;
                    _hitPositions[i] = new Vector3(x[i], y[i], z[i]) * _HIT_POSITION_UNIT;
                    _hitRadii[i] = ReadValue(_HIT_RADIUS);
                }
            }
            if (_failed) return;

            _cursor = end;
            if (_cursor < n) return;
            _cursor = 0;
            _field++;
            if (_field > 4) NextSection(_SECTION_EVENTS);
        }

        private void StepEvents()
        {
            if (_field < 0)
            {
                int count = ReadCount(_MAX_COUNT);
                _eventCount = count;
                _eventTimes = new float[count];
                _eventKinds = new int[count];
                _eventVehicles = new int[count];
                _eventOthers = new int[count];
                _eventTexts = new string[count];
                _field = 0;
                _cursor = 0;
                _eventTime = 0;
                return;
            }

            int n = _eventCount;
            int end = _cursor + _EVENT_CHUNK < n ? _cursor + _EVENT_CHUNK : n;
            for (int i = _cursor; i < end; i++)
            {
                _eventTime += ReadValue(_EVENT_TIME);
                _eventTimes[i] = _eventTime / (_version >= 7 ? 100f : 1000f);
                _eventKinds[i] = ReadValue(_EVENT_KIND);
                _eventVehicles[i] = ReadValue(_EVENT_VEHICLE);
                _eventOthers[i] = ReadValue(_EVENT_OTHER);
                _eventTexts[i] = ReadText();
            }
            if (_failed) return;
            _cursor = end;
            if (_cursor < n) return;
            NextSection(_SECTION_WEAPONS);
        }


        /// <summary>Scratch arrays for a section's fields, at least this many values each.</summary>
        private void Fields(int fields, int count)
        {
            if (_fields.Length < fields) _fields = new int[fields][];
            for (int f = 0; f < fields; f++)
                if (_fields[f] == null || _fields[f].Length < count) _fields[f] = new int[count];
        }

        #endregion // BULLETS, HITS AND EVENTS

        #region HEALTH AND FUEL

        /// <summary>
        /// One vehicle's health or fuel at a time, as Compact.WriteLevel wrote them: where it changes, in whole percent, then
        /// a value on every frame. It's unknown, so NaN, before the first change.
        /// </summary>
        private void StepLevels()
        {
            bool fuel = _level == 1;
            if (_field < 0)
            {
                int count = ReadCount(_frameCount);
                if (_failed) return;
                _levelCount = count;
                if (_levelFrames.Length < count)
                {
                    _levelFrames = new int[count];
                    _levelPercents = new int[count];
                }
                _levelNext = 0; // The gap before, while reading.
                _field = 0;
                _cursor = 0;
                return;
            }

            if (_field == 0)
            {
                int count = _levelCount;
                int end = ChunkEnd(count);
                int gapContext = fuel ? _FUEL_GAP : _HEALTH_GAP;
                int valueContext = fuel ? _FUEL_VALUE : _HEALTH_VALUE;
                for (int i = _cursor; i < end; i++)
                {
                    _levelNext += ReadValue(gapContext);
                    int frame = (i > 0 ? _levelFrames[i - 1] : 0) + _levelNext;
                    if (_failed || _levelNext < 0 || frame >= _frameCount)
                    {
                        _failed = true;
                        return;
                    }
                    _levelFrames[i] = frame;
                    _levelPercents[i] = ReadValue(valueContext) + (i > 0 ? _levelPercents[i - 1] : 0);
                }
                _cursor = end;
                if (_cursor < count) return;
                _levelNext = 0;
                _levelHeld = -1;
                _field = 1;
                _cursor = 0;
                return;
            }

            float[] values = fuel ? _fuels : _healths;
            int n = _vehicleCount;
            int stop = ChunkEnd(_frameCount);
            float value = _levelHeld < 0 ? float.NaN : _levelHeld / 100f;
            for (int f = _cursor; f < stop; f++)
            {
                while (_levelNext < _levelCount && _levelFrames[_levelNext] <= f)
                {
                    _levelHeld = _levelPercents[_levelNext++];
                    value = _levelHeld < 0 ? float.NaN : _levelHeld / 100f;
                }
                values[f * n + _vehicle] = value;
            }
            _cursor = stop;
            if (_cursor < _frameCount) return;

            _field = -1;
            _cursor = 0;
            _level++;
            if (_level < 2) return;
            _level = 0;
            _vehicle++;
            if (_vehicle >= _vehicleCount) StartShooting();
        }

        private void StartShooting() => NextSection(_hasBursts ? _SECTION_BURSTS : _SECTION_BULLETS);

        #endregion // HEALTH AND FUEL

        #region BURSTS

        /// <summary>
        /// Guns and their bursts, as Compact.WriteBursts wrote them, then the bullets they stand for, as
        /// CompactBursts.Rebuild makes them: evenly spaced over the burst, from where the vehicle and its aim were.
        /// </summary>
        private void StepBursts()
        {
            if (_field < 0)
            {
                int guns = ReadCount(_MAX_COUNT / _GUN_FIELDS);
                if (_failed) return;
                _gunCount = guns;
                _gunFields = new int[guns * _GUN_FIELDS];
                _gunLives = new int[guns];
                _gunYaws = new int[guns];
                _gunPitches = new int[guns];
                int fieldCount = _gunFields.Length;
                for (int i = 0; i < fieldCount; i++) _gunFields[i] = ReadValue(_GUN_FIELD);
                for (int g = 0; g < guns; g++)
                {
                    int vehicle = _gunFields[g * _GUN_FIELDS];
                    if (vehicle < -1 || vehicle >= _vehicleCount || (vehicle >= 0 && _frameCount == 0)) _failed = true;
                }

                int count = ReadCount(_MAX_COUNT / 8);
                if (_failed) return;
                _burstCount = count;
                _burstStarts = new int[count];
                _burstLengths = new int[count];
                _burstGuns = new int[count];
                _burstCounts = new int[count];
                _burstLives = new int[count];
                _burstAimStarts = new int[count];
                _burstAimCodes = new int[count];
                if (_aimYaws.Length < count)
                {
                    _aimYaws = new int[count];
                    _aimPitches = new int[count];
                }
                _aimCount = 0;
                _bulletCount = 0;
                _field = 0;
                _cursor = 0;
                return;
            }

            if (_field == 0)
            {
                int end = _cursor + _BURST_CHUNK < _burstCount ? _cursor + _BURST_CHUNK : _burstCount;
                for (int b = _cursor; b < end; b++)
                {
                    ReadBurst(b);
                    if (_failed) return;
                }
                _cursor = end;
                if (_cursor < _burstCount) return;

                int bullets = _bulletCount;
                _bulletSampleTimes = new float[bullets];
                _bulletSpawnTimes = new float[bullets];
                _bulletDeathTimes = new float[bullets];
                _bulletIds = new uint[bullets];
                _bulletPositions = new Vector3[bullets];
                _bulletVelocities = new Vector3[bullets];
                _bulletGravityScales = new float[bullets];
                _field = 1;
                _burst = 0;
                _poseFrame = 0;
                _cursor = 0; // Into the burst.
                _segment = 0; // Into the bullets.
                return;
            }

            for (int i = 0; i < _BULLET_CHUNK && _burst < _burstCount; i++)
            {
                MakeBullet(_burst, _cursor, _segment);
                _segment++;
                _cursor++;
                if (_cursor < _burstCounts[_burst]) continue;
                _burst++;
                _cursor = 0;
            }
            if (_burst < _burstCount) return;
            _segment = -1;
            NextSection(_SECTION_EVENTS);
        }

        private void ReadBurst(int b)
        {
            _burstStarts[b] = ReadValue(_BURST_START) + (b > 0 ? _burstStarts[b - 1] : 0);
            _burstLengths[b] = ReadValue(_BURST_LENGTH);
            int gun = ReadValue(_BURST_GUN);
            int count = ReadValue(_BURST_COUNT);
            if (gun < 0 || gun >= _gunCount || count < 1 || count > _MAX_COUNT - _bulletCount)
            {
                _failed = true;
                return;
            }
            _burstGuns[b] = gun;
            _burstCounts[b] = count;
            _bulletCount += count;
            _gunLives[gun] += ReadValue(_BURST_LIFE);
            _burstLives[b] = _gunLives[gun];
            int code = ReadValue(_AIM_CODE);
            if (code < 0 || code > _MAX_AIM_CODE)
            {
                _failed = true;
                return;
            }
            _burstAimStarts[b] = _aimCount;
            _burstAimCodes[b] = code;
            int aims = AimCount(code);
            if (_aimCount + aims > _aimYaws.Length)
            {
                int capacity = Mathf.Max(_aimCount + aims, _aimYaws.Length * 2);
                var yaws = new int[capacity];
                var pitches = new int[capacity];
                Array.Copy(_aimYaws, yaws, _aimCount);
                Array.Copy(_aimPitches, pitches, _aimCount);
                _aimYaws = yaws;
                _aimPitches = pitches;
            }
            for (int k = 0; k < aims; k++)
            {
                _gunYaws[gun] += ReadValue(_AIM_YAW);
                _gunPitches[gun] += ReadValue(_AIM_PITCH);
                _aimYaws[_aimCount] = _gunYaws[gun];
                _aimPitches[_aimCount] = _gunPitches[gun];
                _aimCount++;
            }
        }

        /// <summary>How many aims a code stands for: 1, 2, 3, 5, 9, 17 or 33.</summary>
        private static int AimCount(int code) => code == 0 ? 1 : (1 << (code - 1)) + 1;

        private void MakeBullet(int burst, int i, int bullet)
        {
            int gun = _burstGuns[burst];
            int fields = gun * _GUN_FIELDS;
            int count = _burstCounts[burst];
            float time = count > 1 ? (_burstStarts[burst] + (float)_burstLengths[burst] * i / (count - 1)) / 100f : _burstStarts[burst] / 100f;

            int key = _burstAimStarts[burst];
            int aims = AimCount(_burstAimCodes[burst]);
            float yaw = _aimYaws[key];
            float pitch = _aimPitches[key];
            if (aims > 1 && count > 1)
            {
                float u = (float)i * (aims - 1) / (count - 1);
                int k = Mathf.Min((int)u, aims - 1);
                int next = key + (k + 1 < aims ? k + 1 : k);
                float s = u - k;
                key += k;
                yaw = _aimYaws[key] + (_aimYaws[next] - _aimYaws[key]) * s;
                pitch = _aimPitches[key] + (_aimPitches[next] - _aimPitches[key]) * s;
            }

            // The gun's spread, from two numbers that look random but are always the same for a bullet. Evenly spread noise
            // 1.732 times as wide has the spread as its rms.
            int h = (burst % 100000 * 7919 + i % 1000 * 10473) % 65536;
            h = (h * 25173 + 13849) % 65536;
            float spread = _gunFields[fields + 5] / 1000f * 1.732f * Mathf.Rad2Deg;
            float jitterYaw = (h / 32767.5f - 1f) * spread;
            h = (h * 25173 + 13849) % 65536;
            float jitterPitch = (h / 32767.5f - 1f) * spread;
            Vector3 direction = Quaternion.Euler(pitch * _DEGREES_PER_AIM_STEP + jitterPitch, yaw * _DEGREES_PER_AIM_STEP + jitterYaw, 0f) * Vector3.forward;

            Pose(_gunFields[fields], time);
            Vector3 offset = new Vector3(_gunFields[fields + 1], _gunFields[fields + 2], _gunFields[fields + 3]) * 0.1f;
            _bulletSampleTimes[bullet] = time;
            _bulletSpawnTimes[bullet] = time;
            _bulletDeathTimes[bullet] = time + _burstLives[burst] / 100f;
            _bulletIds[bullet] = (uint)bullet;
            _bulletPositions[bullet] = _posePosition + _poseRotation * offset;
            _bulletVelocities[bullet] = _poseVelocity + _poseRotation * (direction * _gunFields[fields + 4]);
            _bulletGravityScales[bullet] = _gunFields[fields + 6] / 1000f;
        }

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
            int n = _vehicleCount;
            int last = _frameCount - 1;
            float[] times = _frameTimes;
            if (last <= 0)
            {
                _posePosition = _positions[vehicle];
                _poseRotation = _rotations[vehicle];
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
            _posePosition = Vector3.Lerp(_positions[slot], _positions[slot + n], s);
            _poseRotation = Quaternion.Slerp(_rotations[slot], _rotations[slot + n], s);
            _poseVelocity = Vector3.Lerp(FrameVelocity(a, vehicle, last), FrameVelocity(a + 1, vehicle, last), s);
        }

        private Vector3 FrameVelocity(int frame, int vehicle, int last)
        {
            int before = frame > 0 ? frame - 1 : 0;
            int after = frame < last ? frame + 1 : last;
            float span = _frameTimes[after] - _frameTimes[before];
            int n = _vehicleCount;
            return span > 0f ? (_positions[after * n + vehicle] - _positions[before * n + vehicle]) / span : Vector3.zero;
        }

        #endregion // BURSTS

        #region WEAPONS

        /// <summary>
        /// A piece of one weapon: its fields, with a bomb's release, then for a guided one its sample times, its kept samples,
        /// and the samples rebuilt on all those times.
        /// </summary>
        private void StepWeapons()
        {
            if (_weaponIndex < 0)
            {
                int tracks = ReadCount(_MAX_COUNT);
                _trackCount = tracks;
                _trackKinds = new int[tracks];
                _trackNames = new string[tracks];
                _trackLaunchers = new int[tracks];
                _trackStarts = new float[tracks];
                _trackEnds = new float[tracks];
                _trackExploded = new bool[tracks];
                _trackEndPositions = new Vector3[tracks];
                _trackReleaseTimes = new float[tracks];
                _trackReleasePositions = new Vector3[tracks];
                _trackReleaseVelocities = new Vector3[tracks];
                _trackDrags = new float[tracks];
                _trackFixedSteps = new float[tracks];
                _trackSampleStarts = new int[tracks];
                _trackSampleCounts = new int[tracks];
                _weaponIndex = -1;
                NextWeapon();
                return;
            }

            int t = _weaponIndex;
            int count = _weaponCount;
            if (_weaponStage == _WEAPON_FIELDS)
            {
                ReadWeapon(t);
                return;
            }

            if (_weaponStage == _WEAPON_TIMES)
            {
                int[] times = _times;
                int end = ChunkEnd(count);
                for (int i = _cursor; i < end; i++) times[i] = ReadValue(_WEAPON_TIME) + Linear(times, i);
                _cursor = end;
                if (_cursor < count) return;
                _weaponStage = _WEAPON_TRACK;
                _field = -1;
                _cursor = 0;
                return;
            }

            if (_weaponStage == _WEAPON_TRACK)
            {
                if (StepTrack(count, _WEAPON_GAP, _WEAPON_YAW, _WEAPON_POSITION_GAP, -1, _WEAPON_X, false) || _failed) return;
                if (_keptCount == 0 || _turnedCount == 0)
                {
                    NextWeapon();
                    return;
                }
                GrowWeaponSamples(_weaponSampleCount + count);
                StartTurns();
                _weaponStage = _WEAPON_START;
                _cursor = 0;
                return;
            }

            if (_weaponStage == _WEAPON_START)
            {
                // Before its first kept sample, it holds.
                int samples = _kept[0] + 1;
                int end = ChunkEnd(samples);
                Vector3 position = KeptPosition(0);
                for (int f = _cursor; f < end; f++) SetSample(f, t, position, TurnAt(f));
                _cursor = end;
                if (_cursor < samples) return;
                _weaponStage = _WEAPON_SEGMENTS;
                _segment = 0;
                _filled = 0;
                return;
            }

            for (int i = 0; i < _SEGMENTS_PER_CHECK && _segment >= 0; i++) RebuildWeaponSegment();
        }

        private void NextWeapon()
        {
            _weaponIndex++;
            _weaponStage = _WEAPON_FIELDS;
            _field = -1;
            _cursor = 0;
            _segment = -1;
            if (_weaponIndex >= _trackCount) NextSection(_SECTION_DONE);
        }

        private void ReadWeapon(int t)
        {
            int kind = ReadValue(_WEAPON_FIELD);
            _trackKinds[t] = kind;
            _trackLaunchers[t] = ReadValue(_WEAPON_FIELD);
            int start = ReadValue(_WEAPON_FIELD);
            _trackStarts[t] = start / 100f;
            _trackEnds[t] = (start + ReadValue(_WEAPON_FIELD)) / 100f;
            _trackExploded[t] = ReadValue(_WEAPON_FIELD) != 0;
            _trackEndPositions[t] = new Vector3(ReadValue(_WEAPON_FIELD), ReadValue(_WEAPON_FIELD), ReadValue(_WEAPON_FIELD));
            _trackNames[t] = ReadText();
            _trackSampleStarts[t] = _weaponSampleCount;
            _trackSampleCounts[t] = 0;

            if (kind == _WEAPON_BOMB)
            {
                _trackReleaseTimes[t] = ReadValue(_WEAPON_FIELD) / 100f;
                _trackReleasePositions[t] = new Vector3(ReadValue(_WEAPON_FIELD), ReadValue(_WEAPON_FIELD), ReadValue(_WEAPON_FIELD));
                _trackReleaseVelocities[t] = new Vector3(ReadValue(_WEAPON_FIELD), ReadValue(_WEAPON_FIELD), ReadValue(_WEAPON_FIELD)) / 10f;
                _trackDrags[t] = ReadValue(_WEAPON_FIELD) / _DRAG_SCALE;
                _trackFixedSteps[t] = ReadValue(_WEAPON_FIELD) / _STEP_SCALE;
                NextWeapon();
                return;
            }

            int count = ReadCount(_MAX_WEAPON_SAMPLES);
            if (_failed) return;
            if (_times.Length < count) _times = new int[count];
            _weaponCount = count;
            _weaponStage = _WEAPON_TIMES;
            _cursor = 0;
        }

        /// <summary>Rebuilds the samples after kept sample k up to the next kept one, as RebuildSegment does a vehicle's frames.</summary>
        private void RebuildWeaponSegment()
        {
            int t = _weaponIndex;
            int count = _weaponCount;
            int[] times = _times;
            int last = _keptCount - 1;
            int k = _segment;
            if (k >= last)
            {
                Vector3 lastPosition = KeptPosition(last);
                int from = _kept[last] + 1 + _filled;
                int to = from + _FRAMES_PER_CALL < count ? from + _FRAMES_PER_CALL : count;
                for (int f = from; f < to; f++) SetSample(f, t, lastPosition, TurnAt(f));
                _filled += _FRAMES_PER_CALL;
                if (to < count) return;
                _weaponSampleCount += count;
                _trackSampleCounts[t] = count;
                NextWeapon();
                return;
            }

            int before = k > 0 ? k - 1 : 0;
            int after = k + 2 < last ? k + 2 : last;
            int f0 = _kept[k];
            int f1 = _kept[k + 1];
            int t0 = times[f0];
            int t1 = times[f1];
            float length = t1 - t0;
            Vector3 p0 = KeptPosition(k);
            Vector3 p1 = KeptPosition(k + 1);
            Vector3 m0 = Tangent(KeptPosition(before), p1, _keptTimes[before], t1, length);
            Vector3 m1 = Tangent(p0, KeptPosition(after), t0, _keptTimes[after], length);
            int start = f0 + 1 + _filled;
            int end = start + _FRAMES_PER_CALL < f1 ? start + _FRAMES_PER_CALL : f1;
            for (int f = start; f < end; f++)
            {
                float s = length > 0f ? (times[f] - t0) / length : 0f;
                SetSample(f, t, Hermite(p0, p1, m0, m1, s), TurnAt(f));
            }
            if (end < f1)
            {
                _filled += _FRAMES_PER_CALL;
                return;
            }
            SetSample(f1, t, p1, TurnAt(f1));
            _segment++;
            _filled = 0;
        }

        /// <summary>One of the current weapon's samples.</summary>
        private void SetSample(int f, int track, Vector3 position, Quaternion rotation)
        {
            int i = _weaponSampleCount + f;
            _weaponSampleTimes[i] = _times[f] / 100f;
            _weaponSampleTracks[i] = track;
            _weaponSamplePositions[i] = position;
            _weaponSampleRotations[i] = rotation;
        }

        private void GrowWeaponSamples(int needed)
        {
            if (_weaponSampleTimes.Length >= needed) return;
            int capacity = Mathf.Max(needed, _weaponSampleTimes.Length * 2);
            var times = new float[capacity];
            var tracks = new int[capacity];
            var positions = new Vector3[capacity];
            var rotations = new Quaternion[capacity];
            Array.Copy(_weaponSampleTimes, times, _weaponSampleCount);
            Array.Copy(_weaponSampleTracks, tracks, _weaponSampleCount);
            Array.Copy(_weaponSamplePositions, positions, _weaponSampleCount);
            Array.Copy(_weaponSampleRotations, rotations, _weaponSampleCount);
            _weaponSampleTimes = times;
            _weaponSampleTracks = tracks;
            _weaponSamplePositions = positions;
            _weaponSampleRotations = rotations;
        }

        #endregion // WEAPONS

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
            return values[i - 1] + RoundDiv((long)(values[i - 1] - values[i - 2]) * (times[i] - times[i - 1]), span);
        }

        /// <summary>
        /// A division rounded to the nearest, halves away from zero, for a positive divisor. Kept in an int's range, since
        /// garbled data can leave it, and Udon's conversion to int throws then.
        /// </summary>
        private static int RoundDiv(long value, long divisor) =>
            (int)Math.Max(Math.Min(value >= 0 ? (value + divisor / 2) / divisor : -((-value + divisor / 2) / divisor), int.MaxValue), int.MinValue);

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

        #endregion // CURVE

        #region CODING

        private void StartRange()
        {
            int frequencyCount = _CONTEXTS * 33;
            if (_frequencies.Length != frequencyCount)
            {
                _frequencies = new uint[frequencyCount];
                _totals = new uint[_CONTEXTS];
                _probs = new uint[_CONTEXTS * 33 * _ADAPTIVE_BITS];
            }
            Fill(_frequencies, 1u);
            Fill(_totals, 33u);
            Fill(_probs, 1024u);
            if (_version >= 7) StartTrained();
            _range = 0xFFFFFFFF;
            _code = 0u;
            for (int i = 0; i < 5; i++) _code = (_code << 8) | _payload[_in++];
        }

        /// <summary>The tracks' statistics start from what they usually are.</summary>
        private void StartTrained()
        {
            for (int c = 0; c < _TRAINED_CONTEXTS; c++)
            {
                Array.Copy(_trainedFrequencies, c * _TRAINED_LENGTHS, _frequencies, c * 33, _TRAINED_LENGTHS);
                Array.Copy(_trainedBits, c * _TRAINED_LENGTHS * _ADAPTIVE_BITS, _probs, c * 33 * _ADAPTIVE_BITS, _TRAINED_LENGTHS * _ADAPTIVE_BITS);
                uint total = 33u - _TRAINED_LENGTHS;
                for (int n = 0; n < _TRAINED_LENGTHS; n++) total += _trainedFrequencies[c * _TRAINED_LENGTHS + n];
                _totals[c] = total;
            }
        }

        /// <summary>Sets every value by copying twice as many each time, since a loop over them takes milliseconds.</summary>
        private static void Fill(uint[] values, uint value)
        {
            int count = values.Length;
            values[0] = value;
            for (int filled = 1; filled < count; filled *= 2)
                Array.Copy(values, 0, values, filled, filled < count - filled ? filled : count - filled);
        }

        private void StartHuffman()
        {
            _bits = 0;
            _bitCount = 0;
            if (_lookup.Length != _CONTEXTS * _LOOKUP)
            {
                _lookup = new int[_CONTEXTS * _LOOKUP];
                _lengthCounts = new int[_CONTEXTS * (_MAX_CODE + 1)];
                _firstCodes = new int[_CONTEXTS * (_MAX_CODE + 1)];
                _firstIndices = new int[_CONTEXTS * (_MAX_CODE + 1)];
                _symbols = new int[_CONTEXTS * 33];
                _hasTable = new bool[_CONTEXTS];
            }
            Array.Clear(_hasTable, 0, _CONTEXTS);
        }

        /// <summary>
        /// Reads the next context's Huffman table: whether it's used, its highest bit length, and each length's code length.
        /// Then builds the canonical decoding and a lookup for codes of up to 9 bits.
        /// </summary>
        private void StepTables()
        {
            int c = _cursor;
            if (c >= _contexts)
            {
                NextSection(_SECTION_TIMES);
                return;
            }
            _cursor++;
            if (_in > _payloadLength + _PADDING / 2)
            {
                _failed = true; // A cut-off recording. A table is under 18 bytes, so it can't read past the padding.
                return;
            }
            bool used = PayloadBits(1) == 1u;
            _hasTable[c] = used;
            if (!used) return;
            int highest = (int)PayloadBits(6);
            if (highest > 32)
            {
                _failed = true;
                return;
            }

            int lengthBase = c * (_MAX_CODE + 1);
            Array.Clear(_lengthCounts, lengthBase, _MAX_CODE + 1);
            int[] lengths = _codeLengths;
            Array.Clear(lengths, 0, 33);
            for (int s = 0; s <= highest; s++)
            {
                int length = (int)PayloadBits(4);
                if (length == 0) continue;
                lengths[s] = length;
                _lengthCounts[lengthBase + length]++;
            }
            int code = 0;
            int index = 0;
            for (int l = 1; l <= _MAX_CODE; l++)
            {
                code = (code + _lengthCounts[lengthBase + l - 1]) << 1;
                _firstCodes[lengthBase + l] = code;
                _firstIndices[lengthBase + l] = index;
                index += _lengthCounts[lengthBase + l];
            }

            // Symbols in canonical order, and the lookup: each short code, read lowest bit first, fills every entry that
            // starts with it.
            int lookupBase = c * _LOOKUP;
            Array.Clear(_lookup, lookupBase, _LOOKUP);
            int next = c * 33;
            for (int l = 1; l <= _MAX_CODE; l++)
            {
                if (_lengthCounts[lengthBase + l] == 0) continue;
                int lengthCode = _firstCodes[lengthBase + l];
                for (int s = 0; s <= highest; s++)
                {
                    if (lengths[s] != l) continue;
                    _symbols[next] = s;
                    next++;
                    if (l <= _LOOKUP_BITS)
                    {
                        int reversed = 0;
                        for (int b = 0; b < l; b++) reversed |= ((lengthCode >> b) & 1) << (l - 1 - b);
                        int step = 1 << l;
                        int entry = s | (l << 6);
                        int end = lookupBase + _LOOKUP;
                        for (int i = lookupBase + reversed; i < end; i += step) _lookup[i] = entry;
                    }
                    lengthCode++;
                }
            }
        }

        /// <summary>Reads Huffman bits from the payload, lowest first.</summary>
        private uint PayloadBits(int width)
        {
            if (width == 0) return 0u;
            while (_bitCount < width)
            {
                _bits |= (ulong)_payload[_in++] << _bitCount;
                _bitCount += 8;
            }
            uint value = (uint)(_bits & ((1UL << width) - 1UL));
            _bits >>= width;
            _bitCount -= width;
            return value;
        }

        /// <summary>The next value, coded in one of the contexts. Inlined, since it runs for every value in the recording.</summary>
        private int ReadValue(int context)
        {
            if (_in > _payloadLength + _PADDING / 2)
            {
                // Read past the end: a cut-off or garbled recording.
                _failed = true;
                return 0;
            }
            uint u;
            if (_huffman)
            {
                while (_bitCount < 48)
                {
                    _bits |= (ulong)_payload[_in++] << _bitCount;
                    _bitCount += 8;
                }
                if (!_hasTable[context])
                {
                    _failed = true;
                    return 0;
                }
                int entry = _lookup[context * _LOOKUP + (int)(_bits & (_LOOKUP - 1))];
                int n;
                if (entry != 0)
                {
                    n = entry & 63;
                    int length = entry >> 6;
                    _bits >>= length;
                    _bitCount -= length;
                }
                else
                {
                    // A long code, top bit first, one bit at a time.
                    int lengthBase = context * (_MAX_CODE + 1);
                    int code = 0;
                    n = -1;
                    for (int l = 1; l <= _MAX_CODE; l++)
                    {
                        code = (code << 1) | (int)(_bits & 1UL);
                        _bits >>= 1;
                        _bitCount--;
                        int offset = code - _firstCodes[lengthBase + l];
                        if (offset >= 0 && offset < _lengthCounts[lengthBase + l])
                        {
                            n = _symbols[context * 33 + _firstIndices[lengthBase + l] + offset];
                            break;
                        }
                    }
                    if (n < 0)
                    {
                        _failed = true;
                        return 0;
                    }
                }
                if (n == 0) return 0;
                int m = n - 1;
                u = (1u << m) | (uint)(_bits & ((1UL << m) - 1UL));
                _bits >>= m;
                _bitCount -= m;
                return (int)(u >> 1) ^ -(int)(u & 1u);
            }

            // The bit length: where the code falls in the context's frequency table.
            int table = context * 33;
            uint total = _totals[context];
            uint r = _range / total;
            uint f = _code / r;
            if (f >= total) f = total - 1u;
            int symbol = 0;
            uint cumulative = 0u;
            uint frequency = _frequencies[table];
            while (cumulative + frequency <= f)
            {
                cumulative += frequency;
                symbol++;
                frequency = _frequencies[table + symbol];
            }
            _code -= r * cumulative;
            _range = r * frequency;
            while (_range < _TOP)
            {
                _range <<= 8;
                _code = (_code << 8) | _payload[_in++];
            }
            _frequencies[table + symbol] = frequency + _FREQUENCY_STEP;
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
            if (symbol == 0) return 0;

            // The two bits under the leading one, adaptive, then the rest plain in groups of up to 16.
            u = 1u;
            int adaptive = symbol - 1 < _ADAPTIVE_BITS ? symbol - 1 : _ADAPTIVE_BITS;
            int probBase = (context * 33 + symbol) * _ADAPTIVE_BITS;
            for (int j = 0; j < adaptive; j++)
            {
                int index = probBase + j;
                uint probability = _probs[index];
                uint bound = (_range >> 11) * probability;
                if (_code < bound)
                {
                    _range = bound;
                    _probs[index] = probability + ((2048u - probability) >> 5);
                    u <<= 1;
                }
                else
                {
                    _code -= bound;
                    _range -= bound;
                    _probs[index] = probability - (probability >> 5);
                    u = (u << 1) | 1u;
                }
                while (_range < _TOP)
                {
                    _range <<= 8;
                    _code = (_code << 8) | _payload[_in++];
                }
            }
            int plain = symbol - 1 - adaptive;
            while (plain > 0)
            {
                int take = plain < 16 ? plain : 16;
                plain -= take;
                _range >>= take;
                uint value = _code / _range;
                _code -= value * _range;
                u = (u << take) | value;
                while (_range < _TOP)
                {
                    _range <<= 8;
                    _code = (_code << 8) | _payload[_in++];
                }
            }
            return (int)(u >> 1) ^ -(int)(u & 1u);
        }

        private string ReadText()
        {
            if (_version >= 7)
            {
                int reference = ReadValue(_TEXT_REF);
                if (reference != 1) return KnownText(reference);
            }
            return AddText(ReadTextBytes());
        }

        /// <summary>A text there's been already, or an empty one.</summary>
        private string KnownText(int reference)
        {
            if (reference == 0) return "";
            if (reference >= 2 && reference - 2 < _textCount) return _texts[reference - 2];
            _failed = true;
            return "";
        }

        private string AddText(string text)
        {
            if (_textCount == _texts.Length)
            {
                var grown = new string[_textCount * 2];
                _texts.CopyTo(grown, 0);
                _texts = grown;
            }
            _texts[_textCount++] = text;
            return text;
        }

        private string ReadTextBytes()
        {
            int length = ReadValue(_TEXT);
            if (length < 0 || length > _payloadLength)
            {
                _failed = true;
                return "";
            }
            var utf8 = new byte[length];
            for (int i = 0; i < length; i++) utf8[i] = (byte)(ReadValue(_TEXT) & 0xFF);
            return System.Text.Encoding.UTF8.GetString(utf8);
        }

        #endregion // CODING

        #region HEADER BITS

        /// <summary>Reads a header value of up to 32 bits, lowest first. Past the end it reads zeros and marks the read as failed.</summary>
        private uint Bits(int width)
        {
            if (width == 0) return 0u;
            int length = _data.Length;
            while (_bitCount < width)
            {
                if (_position < length) _bits |= (ulong)_data[_position] << _bitCount;
                else _failed = true;
                _position++;
                _bitCount += 8;
            }
            uint value = (uint)(_bits & ((1UL << width) - 1UL));
            _bits >>= width;
            _bitCount -= width;
            return value;
        }

        private int UInt()
        {
            uint value = UIntBits();
            if (value <= int.MaxValue) return (int)value;
            _failed = true; // Udon's conversion throws.
            return 0;
        }

        private uint UIntBits()
        {
            uint value = 0u;
            for (int shift = 0; shift < 35; shift += 7)
            {
                uint group = Bits(8);
                value |= (group & 127u) << shift;
                if ((group & 128u) == 0u || _failed) return value;
            }
            _failed = true;
            return 0u;
        }

        private int Int()
        {
            uint u = UIntBits();
            return (int)(u >> 1) ^ -(int)(u & 1u);
        }

        private string Text()
        {
            if (_peekVersion < 7) return TextBytes();
            int reference = UInt();
            return reference == 1 ? AddText(TextBytes()) : KnownText(reference);
        }

        private string TextBytes()
        {
            int length = UInt();
            if (_failed || length > _data.Length) return "";
            // Everything in the header is whole bytes, so none are left over in the bits.
            if (length < 0 || length > _data.Length - _position)
            {
                _failed = true;
                return "";
            }
            string text = System.Text.Encoding.UTF8.GetString(_data, _position, length);
            _position += length;
            return text;
        }

        #endregion // HEADER BITS

        #region READING

        // The decoded recording, laid out like TV_Recorder's read API. Public, not internal: U# can miss exporting another
        // behaviour's internal property getters, and then reads silently return defaults.

        public bool HasRecording => _hasRecording;
        public double ReferenceLatitude => _referenceLatitude;
        public double ReferenceLongitude => _referenceLongitude;
        public float SeaLevel => _seaLevel;
        public DateTime StartUtc => _startUtc;
        /// <summary>From the header: how long the recording is, in seconds.</summary>
        public float Length => _length;
        /// <summary>The display name of the player who recorded it.</summary>
        public string RecordedBy => _recordedBy;
        public DateTime PeekedStartUtc => _peekStartUtc;
        public float PeekedLength => _peekLength;
        public string PeekedRecordedBy => _peekRecordedBy;
        /// <summary>Whether each vehicle's position was kept, rather than rebuilt, by frame times vehicle count plus vehicle.</summary>
        public bool[] FrameKept => _frameKept;
        /// <summary>The same for its rotations, which before version 8 are the same frames.</summary>
        public bool[] RotationKept => _rotationKept;
        public Vector3 Gravity => _gravity;
        public int VehicleCount => _vehicleCount;
        public string[] VehicleNames => _vehicleNames;
        public string[] VehicleObjectTypes => _vehicleObjectTypes;
        public string[] VehicleColors => _vehicleColors;
        public string[] VehicleCallsigns => _vehicleCallsigns;
        public string[] VehiclePilots => _vehiclePilots;
        public int FrameCount => _frameCount;
        public float[] FrameTimes => _frameTimes;
        public Vector3[] Positions => _positions;
        public Quaternion[] Rotations => _rotations;
        public float[] Speeds => _speeds;
        /// <summary>From 0 to 1, NaN where it isn't known, and empty for a recording from before version 5.</summary>
        public float[] Healths => _healths;
        /// <summary>Of a full tank, from 0 to 1, like Healths.</summary>
        public float[] Fuels => _fuels;
        /// <summary>What each vehicle's full tank weighs in kg, or 0.</summary>
        public float[] VehicleFullFuels => _vehicleFullFuels;
        /// <summary>Each vehicle's recorded point from its model's pivot, in metres along its own axes. Zero before version 9.</summary>
        public Vector3[] VehicleCentres => _vehicleCentres;
        public int BulletCount => _bulletCount;
        public float[] BulletSampleTimes => _bulletSampleTimes;
        public float[] BulletSpawnTimes => _bulletSpawnTimes;
        public float[] BulletDeathTimes => _bulletDeathTimes;
        public uint[] BulletIds => _bulletIds;
        public Vector3[] BulletPositions => _bulletPositions;
        public Vector3[] BulletVelocities => _bulletVelocities;
        public float[] BulletGravityScales => _bulletGravityScales;
        /// <summary>Whether the bullets are made up from bursts. Then these have the bursts, as CompactBursts in the converter.</summary>
        public bool HasBursts => _hasBursts;
        public int GunCount => _gunCount;
        /// <summary>Vehicle, offset x, y, z in decimetres, speed, spread in 1/1000 rad and gravity scale in 1/1000, by gun times 7 plus field.</summary>
        public int[] GunFields => _gunFields;
        public int BurstCount => _burstCount;
        public int[] BurstStarts => _burstStarts;
        public int[] BurstLengths => _burstLengths;
        public int[] BurstGuns => _burstGuns;
        public int[] BurstBullets => _burstCounts;
        public int[] BurstLives => _burstLives;
        /// <summary>Where each burst's aims start in the aim arrays, and the code for how many it has.</summary>
        public int[] BurstAimStarts => _burstAimStarts;
        public int[] BurstAimCodes => _burstAimCodes;
        public int[] AimYaws => _aimYaws;
        public int[] AimPitches => _aimPitches;
        public int HitCount => _hitCount;
        public float[] HitTimes => _hitTimes;
        public Vector3[] HitPositions => _hitPositions;
        public float[] HitRadii => _hitRadii;
        public int EventCount => _eventCount;
        public float[] EventTimes => _eventTimes;
        public int[] EventKinds => _eventKinds;
        public int[] EventVehicles => _eventVehicles;
        public int[] EventOthers => _eventOthers;
        public string[] EventTexts => _eventTexts;
        public int TrackCount => _trackCount;
        public int[] TrackKinds => _trackKinds;
        public string[] TrackNames => _trackNames;
        public int[] TrackLaunchers => _trackLaunchers;
        public float[] TrackStarts => _trackStarts;
        public float[] TrackEnds => _trackEnds;
        public bool[] TrackExploded => _trackExploded;
        public Vector3[] TrackEndPositions => _trackEndPositions;
        public float[] TrackReleaseTimes => _trackReleaseTimes;
        public Vector3[] TrackReleasePositions => _trackReleasePositions;
        public Vector3[] TrackReleaseVelocities => _trackReleaseVelocities;
        public float[] TrackDrags => _trackDrags;
        public float[] TrackFixedSteps => _trackFixedSteps;
        /// <summary>Where each guided track's samples start in the sample arrays, and how many it has.</summary>
        public int[] TrackSampleStarts => _trackSampleStarts;
        public int[] TrackSampleCounts => _trackSampleCounts;
        public int WeaponSampleCount => _weaponSampleCount;
        public float[] WeaponSampleTimes => _weaponSampleTimes;
        public int[] WeaponSampleTracks => _weaponSampleTracks;
        public Vector3[] WeaponSamplePositions => _weaponSamplePositions;
        public Quaternion[] WeaponSampleRotations => _weaponSampleRotations;

        #endregion // READING
    }
}
