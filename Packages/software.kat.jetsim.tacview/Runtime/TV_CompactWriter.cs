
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
    /// Writes the recorder's last recording in the compact format, version 9, for sharing, saving and exporting.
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

        private const int _VERSION = 9;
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
        private const int _TEXT_REF = 52;
        private const int _POSITION_GAP = 53;
        private const int _WEAPON_POSITION_GAP = 54;
        private const int _CONTEXTS = 55;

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
        private int _tableContext;
        private readonly int[] _tableCounts = new int[33];
        private readonly int[] _tableLengths = new int[33];
        private readonly int[] _treeWeights = new int[66];
        private readonly int[] _treeParents = new int[66];
        private readonly bool[] _treeAlive = new bool[66];
        private readonly int[] _treeSymbols = new int[33];

        // One track's quantized values on every frame, by channel: position x, y, z, yaw, pitch, roll, speed. Positions and
        // rotations as a reader rebuilds them, for the tolerance checks. Then the frames its rotations are kept on, or after
        // that its positions and speeds, their values, and how far the nose moves into each kept position.
        private int[][] _track = new int[0][];
        private Vector3[] _trackPositions = new Vector3[0];
        private Quaternion[] _trackRotations = new Quaternion[0];
        private bool[] _keep = new bool[0];
        private int[] _kept = new int[0];
        private int _keptCount;
        private int[] _keptTimes = new int[0];
        private bool _turning; // Rotations first.
        private int _turnCount; // The kept rotations, for the nose.
        private int[] _turnTimes = new int[0];
        private int _noseTurn; // Which of them the nose has got to, and where it pointed at the last kept position.
        private int _noseYaw;
        private int _nosePitch;
        private int[][] _keptValues = new int[0][];
        private int[][] _noseSteps = new int[0][];
        private int[] _times = new int[0];
        private int _startCount;
        private int _eventStage; // 0 while looking for the starting state, then 1 while writing.
        private int _eventCursor;
        private int _eventsInRange;
        private int _lastEventTime;
        private int[] _startPresence = new int[0]; // Per vehicle, the last event of its kind before the start, or -1.
        private int[] _startDeaths = new int[0];

        // Bullets and hits by field, before they're written.
        private int[][] _fields = new int[0][];
        private int _bulletCount;
        private int _hitCount;

        // Bullets or hits from every source, one after another, then merged by time. A decoded recording's arrays are the
        // reader's own, so these are never written to.
        private const int _GATHER_START = 0;
        private const int _GATHER_COPY = 1;
        private const int _GATHER_MERGE = 2;
        private const int _GATHER_SET = 3;
        private const int _GATHER_SORT = 4;
        private int _gather;
        private int _gatherIndex;
        private float[] _flatTimes = new float[0]; // Sample times, or hit times.
        private float[] _flatSpawns = new float[0];
        private float[] _flatDeaths = new float[0];
        private uint[] _flatIds = new uint[0];
        private Vector3[] _flatPositions = new Vector3[0];
        private Vector3[] _flatVelocities = new Vector3[0];
        private float[] _flatScales = new float[0]; // Gravity scales, or hit radii.
        private TV_BulletSource[] _flatSources = new TV_BulletSource[0];
        private int _runCount; // Sources that have any.
        private int[] _runNext = new int[0]; // Each one's next to merge, and where it ends.
        private int[] _runEnds = new int[0];
        private int[] _merged = new int[0];
        private int _mergedCount;
        // Bullets kept so far by ID, to find the ones found twice: a hash table of chains, newest first. 0 is none.
        private int[] _idHeads = new int[0];
        private int[] _idNext = new int[0];
        private int[] _keptFlat = new int[0];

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
        private int _gunScan;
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
        // How much to do between looks at the clock. Each is well under a millisecond, so a slice ends close to its 2 ms.
        private const int _TIMES_CHUNK = 64;
        private const int _QUANTIZE_CHUNK = 24;
        private const int _GREEDY_CHUNK = 4;
        private const int _COLLECT_CHUNK = 256;
        private const int _MISS_CHUNK = 64;
        private const int _TRACK_CHUNK = 48;
        private const int _GATHER_CHUNK = 16;
        private const int _FIELD_CHUNK = 64;
        private const int _LEVEL_CHUNK = 64;
        private const int _CODE_CHUNK = 64;
        private const int _COUNT_CHUNK = 64; // Values counted for Huffman.
        private const int _PHASE_IDLE = 0;
        private const int _PHASE_VEHICLES = 1;
        private const int _PHASE_BULLETS = 2;
        private const int _PHASE_REST = 3;
        private const int _PHASE_WEAPONS = 4;
        private const int _PHASE_CODE = 5;
        private const int _PHASE_BURSTS = 6; // Instead of bullets.
        private const int _PHASE_LEVELS = 7; // Health and fuel.
        private const int _PHASE_TIMES = 8; // The first: frame times.
        private const int _PHASE_HITS = 9;
        private const int _PHASE_CHECK = 10; // The last: the checksum.
        private const int _CHECK_CHUNK = 128; // Words of 8 bytes.
        private ulong _checksum;
        private const int _STAGE_QUANTIZE = 0;
        private const int _STAGE_GREEDY = 1;
        private const int _STAGE_VERIFY = 2;
        private const int _STAGE_WRITE = 3;
        private const int _STAGE_SOURCE_KEPT = 4; // The frames a decoded recording kept.
        private const int _STAGE_COLLECT = 5; // Lists the kept frames, before checking or writing them.
        private const int _STAGE_GROUP_COUNT = 6; // Before the first weapon.
        private const int _STAGE_GROUP_FILL = 7;
        private const int _STAGE_NEXT_WEAPON = 8;
        private const int _STAGE_WEAPON_TIMES = 9;
        private const int _STAGE_PRUNE = 10;
        private const int _GROUP_CHUNK = 64;
        private const int _EVENT_SCAN_CHUNK = 32;
        private const int _EVENT_CHUNK = 4;
        // Writing a track: the gaps of its rotations, yaw, pitch and roll, then the gaps of its positions, speed, nose steps, x, y, z.
        private const int _LAST_TURN_PART = 2;
        private const int _LAST_PART = 7;

        private System.Diagnostics.Stopwatch _watch;
        private int _phase;
        private int _vehicle;
        private int _stage;
        private int _cursor;
        private int _pass;
        private int _partCursor; // Into the part of a track, or field of the bullets or hits, that's being written.
        private int _collectNext; // The stage after collecting.
        private int _missFrame; // Where checking a segment has got to, or 0 at its start.
        private int _greedyB = -1; // How far the frame being picked has got, or -1 before it's started.
        private bool _greedyStill;
        private bool _added;
        private int _pruned; // Kept for good, at the front of _kept.
        private string[] _texts = new string[16]; // The texts written so far. After that, each is its number.
        private int _textCount;
        private int _first;
        private int _frameCount;
        private int _count; // How many frames or samples the current series has.

        // Weapons: the tracks in the range, the one being written, and a guided one's samples.
        private bool _seriesIsWeapon;
        private int[] _weaponTracks = new int[0];
        private int _weaponTrackCount;
        private int _weaponIndex;
        private int[] _sampleStarts = new int[0]; // Each weapon's, in the grouped samples, and where the last one's end.
        private int[] _sampleNext = new int[0];
        private int[] _groupedSamples = new int[0];
        private int _seriesStart;
        private float _shift;
        private float _end;
        private UdonSharpBehaviour _listener;
        private string _doneEvent;
        private byte[] _encoded = new byte[0];

        // What's being encoded: the recorder's last recording, or a decoded one when _sourceReader is set. Read once at
        // the start, so the stages don't go back to the other behaviour for every value.
        private TV_CompactReader _sourceReader;
        private bool[] _srcFrameKept; // A decoded recording's kept positions, or null for the recorder's.
        private bool[] _srcRotationKept;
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
        private Vector3[] _srcCentres = new Vector3[0];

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
                _srcRotationKept = reader.RotationKept;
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
                _srcCentres = reader.VehicleCentres;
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
            _srcRotationKept = null;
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
            _srcCentres = r.VehicleCentres;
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
                if (_phase == _PHASE_TIMES) return 0f;
                if (_phase == _PHASE_CODE) return 0.8f + 0.2f * (_valueCount > 0 ? (float)_cursor / _valueCount : 1f);
                if (_phase != _PHASE_VEHICLES) return 0.8f; // Bullets and weapons are a small part.
                int vehicles = _srcVehicleCount;
                if (vehicles == 0) return 0.8f;

                // Within a vehicle: quantizing about a tenth, then for its rotations and then its positions, picking frames
                // about half, checking them most of the rest.
                float count = _frameCount > 0 ? _frameCount : 1f;
                if (_stage == _STAGE_QUANTIZE) return 0.8f * Mathf.Clamp01((_vehicle + 0.1f * _cursor / count) / vehicles);
                float within;
                if (_stage == _STAGE_GREEDY) within = 0.55f * _cursor / count;
                else if (_stage == _STAGE_VERIFY) within = 0.55f + 0.35f * (_keptCount > 1 ? (float)_cursor / (_keptCount - 1) : 1f);
                else within = 0.9f;
                return 0.8f * Mathf.Clamp01((_vehicle + 0.1f + 0.45f * (_turning ? within : 1f + within)) / vehicles);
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
            _gunScan = 0;
            _gunCount = 0;
            _burstCount = 0;
            _aimCount = 0;
            _poseFrame = 0;

            _eventStage = 0;
            _eventCursor = 0;
            _length = 0;
            _bits = 0;
            _bitCount = 0;
            _valueCount = 0;
            _textCount = 0;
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
            string[] pilots = PilotsAt(_shift);
            UInt(n);
            for (int v = 0; v < n; v++)
            {
                Text(names[v]);
                Text(objectTypes[v]);
                Text(colors[v]);
                Text(callsigns[v]);
                Text(pilots[v]);
                UInt(Mathf.RoundToInt(_srcFullFuels[v]));
                Vector3 centre = _srcCentres[v] * 100f;
                Int(Mathf.RoundToInt(centre.x));
                Int(Mathf.RoundToInt(centre.y));
                Int(Mathf.RoundToInt(centre.z));
            }
            // The coded values start on a whole byte.
            if (_bitCount > 0) Push((byte)(_bits & 0xFF));
            _bits = 0;
            _bitCount = 0;

            // Frame times in hundredths of a second, on a straight line through the two before.
            Write(_COUNT, _frameCount);
            _phase = _PHASE_TIMES;
            _seriesIsWeapon = false;
            _partCursor = 0;
            _greedyB = -1;
            _missFrame = 0;
            _gather = _GATHER_START;
            _cursor = 0;
        }

        private void StepTimes()
        {
            int count = _frameCount;
            int end = _cursor + _TIMES_CHUNK < count ? _cursor + _TIMES_CHUNK : count;
            float[] frameTimes = _srcFrameTimes;
            int[] times = _times;
            for (int f = _cursor; f < end; f++)
            {
                times[f] = Cs(frameTimes[_first + f] - _shift);
                Write(_FRAME_TIME, times[f] - Linear(times, f));
            }
            _cursor = end;
            if (_cursor < count) return;

            _count = count;
            _vehicle = 0;
            _stage = _STAGE_QUANTIZE;
            if (_srcVehicleCount > 0)
            {
                _phase = _PHASE_VEHICLES;
                _cursor = 0;
            }
            else StartShooting();
        }

        private void StartShooting()
        {
            _phase = _bursts ? _PHASE_BURSTS : _PHASE_BULLETS;
            _cursor = -1;
            _partCursor = 0;
            _gather = _GATHER_START;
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
                else if (_phase == _PHASE_TIMES) StepTimes();
                else if (_phase == _PHASE_HITS) StepHits();
                else if (_phase == _PHASE_REST)
                {
                    if (StepEvents(_shift, _end)) BeginWeapons();
                }
                else if (_phase == _PHASE_CHECK) StepCheck();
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
            if (_stage == _STAGE_GROUP_COUNT || _stage == _STAGE_GROUP_FILL)
            {
                StepGroup();
                return;
            }

            if (_stage == _STAGE_NEXT_WEAPON)
            {
                StartWeaponTrack();
                return;
            }

            if (_stage == _STAGE_WEAPON_TIMES)
            {
                int stop = _cursor + _FIELD_CHUNK < count ? _cursor + _FIELD_CHUNK : count;
                int[] times = _times;
                for (int f = _cursor; f < stop; f++)
                {
                    times[f] = Cs(_srcWeaponSampleTimes[_groupedSamples[_seriesStart + f]] - _shift);
                    Write(_WEAPON_TIME, times[f] - Linear(times, f));
                }
                _cursor = stop;
                if (_cursor < count) return;
                _stage = _STAGE_QUANTIZE;
                _cursor = 0;
                return;
            }

            if (_stage == _STAGE_QUANTIZE)
            {
                int stop = _cursor + _QUANTIZE_CHUNK < count ? _cursor + _QUANTIZE_CHUNK : count;
                if (_seriesIsWeapon) QuantizeWeapon(_cursor, stop);
                else Quantize(_vehicle, _cursor, stop);
                _cursor = stop;
                if (_cursor < count) return;
                _turning = true;
                BeginKeeping();
                return;
            }

            if (_stage == _STAGE_SOURCE_KEPT)
            {
                int n = _srcVehicleCount;
                int stop = _cursor + _COLLECT_CHUNK < count - 1 ? _cursor + _COLLECT_CHUNK : count - 1;
                bool[] sourceKept = _turning ? _srcRotationKept : _srcFrameKept;
                for (int f = _cursor; f < stop; f++) _keep[f] = sourceKept[(_first + f) * n + _vehicle];
                _cursor = stop;
                if (_cursor >= count - 1) BeginCollect(_STAGE_VERIFY);
                return;
            }

            if (_stage == _STAGE_COLLECT)
            {
                int stop = _cursor + _COLLECT_CHUNK < count ? _cursor + _COLLECT_CHUNK : count;
                for (int f = _cursor; f < stop; f++)
                    if (_keep[f]) _kept[_keptCount++] = f;
                _cursor = stop;
                if (_cursor < count) return;
                _stage = _collectNext;
                _cursor = _stage == _STAGE_WRITE ? -1 : _stage == _STAGE_PRUNE ? 1 : 0;
                _pruned = 1;
                _added = false;
                return;
            }

            if (_stage == _STAGE_GREEDY)
            {
                // Skips ahead from the last kept frame. While every frame since is the same, like a parked aircraft, there's
                // nothing to check and no cap. After that, at most _MAX_GAP frames, and only as far as the guessed curve fits.
                int a = _cursor;
                if (_greedyB < 0)
                {
                    _greedyB = a + 1;
                    _greedyStill = Same(a, a + 1);
                }
                int b = _greedyB;
                bool still = _greedyStill;
                int tries = 0;
                while (b + 1 < count)
                {
                    still = still && Same(a, b + 1);
                    if (!still && (b + 1 - a > _MAX_GAP || !Fits(a, b + 1, count))) break;
                    b++;
                    if (++tries < _GREEDY_CHUNK || b + 1 >= count) continue;
                    _greedyB = b;
                    _greedyStill = still;
                    return;
                }
                _greedyB = -1;
                _keep[b] = true;
                _cursor = b;
                if (_cursor == count - 1) BeginCollect(_STAGE_VERIFY);
                return;
            }

            if (_stage == _STAGE_VERIFY)
            {
                // Rebuilds one segment as a reader would, and keeps any frame in it that misses. Then the next pass, until none do.
                if (_cursor < _keptCount - 1)
                {
                    if (KeepMisses(_cursor)) _cursor++;
                    return;
                }
                // A decoded recording's frames stay as they are.
                int then = _srcFrameKept != null && !_seriesIsWeapon ? _STAGE_WRITE : _STAGE_PRUNE;
                BeginCollect(_added && ++_pass < _MAX_PASSES ? _STAGE_VERIFY : then);
                return;
            }

            if (_stage == _STAGE_PRUNE)
            {
                if (_cursor < _keptCount - 1)
                {
                    Prune(_cursor);
                    _cursor++;
                    return;
                }
                if (_keptCount > 1) _kept[_pruned++] = _kept[_keptCount - 1];
                _keptCount = _pruned;
                _stage = _STAGE_WRITE;
                _cursor = -1;
                return;
            }

            if (!WriteTrackPart(_cursor)) return;
            _partCursor = 0;
            _cursor++;
            if (_turning)
            {
                if (_cursor <= _LAST_TURN_PART) return;
                _turning = false;
                BeginKeeping();
                return;
            }
            if (_cursor == 0) _cursor = _LAST_TURN_PART + 1;
            if (_cursor <= _LAST_PART) return;

            if (_seriesIsWeapon)
            {
                _weaponIndex++;
                _stage = _STAGE_NEXT_WEAPON;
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

        /// <summary>Starts picking the frames to keep rotations on, or positions. Of two or fewer, all.</summary>
        private void BeginKeeping()
        {
            int count = _count;
            if (count <= 2)
            {
                for (int f = 0; f < count; f++) _kept[f] = f;
                _keptCount = count;
                _stage = _STAGE_WRITE;
                _cursor = -1;
                return;
            }
            Array.Clear(_keep, 0, count);
            _keep[0] = true;
            _keep[count - 1] = true;
            _pass = 0;

            // A decoded recording keeps the frames it kept, so dropped ones stay dropped. Checking still adds any the
            // trim moved too far, near the cuts, where the curve's tangents change.
            _stage = _srcFrameKept != null && !_seriesIsWeapon ? _STAGE_SOURCE_KEPT : _STAGE_GREEDY;
            _cursor = _stage == _STAGE_GREEDY ? 0 : 1;
            _greedyB = -1;
        }

        /// <summary>
        /// A chunk of one part of the current track, as Compact.WriteTrack writes it: its kept rotations' count and gaps,
        /// then yaw, pitch and roll by time. Then its kept positions' count and gaps, then speed by time, then x, y and z
        /// along the nose, or by time without a speed. Returns whether the part is done.
        /// </summary>
        private bool WriteTrackPart(int part)
        {
            bool weapon = _seriesIsWeapon;
            if (weapon && (part == 3 || part == 4)) return true; // No speed, so no nose steps.
            int k = _keptCount;
            int start = _partCursor;
            int end = start + _TRACK_CHUNK < k ? start + _TRACK_CHUNK : k;
            _partCursor = end;
            int[] kept = _kept;
            int[] keptTimes = _keptTimes;
            if (part < 0)
            {
                if (start == 0) Write(_COUNT, k);
                int gapContext = _turning ? (weapon ? _WEAPON_GAP : _KEPT_GAP) : weapon ? _WEAPON_POSITION_GAP : _POSITION_GAP;
                int[] times = _times;
                if (_turning)
                {
                    keptTimes = _turnTimes;
                    _turnCount = k;
                }
                for (int i = start; i < end; i++)
                {
                    Write(gapContext, i == 0 ? kept[0] : kept[i] - kept[i - 1] - 1);
                    keptTimes[i] = times[kept[i]];
                }
            }
            else if (part <= 3)
            {
                // Yaw, pitch, roll, speed.
                int[] from = _track[3 + part];
                int[] values = _keptValues[3 + part];
                int context = part == 3 ? _SPEED : (weapon ? _WEAPON_YAW : _YAW) + part;
                if (_turning) keptTimes = _turnTimes;
                for (int i = start; i < end; i++)
                {
                    values[i] = from[kept[i]];
                    Write(context, values[i] - ByTime(values, keptTimes, i));
                }
            }
            else if (part == 4)
            {
                for (int i = start; i < end; i++)
                {
                    if (i > 0)
                    {
                        NoseStep(i);
                        continue;
                    }
                    _noseSteps[0][0] = 0;
                    _noseSteps[1][0] = 0;
                    _noseSteps[2][0] = 0;
                    _noseTurn = 0;
                    FindNose(0);
                }
            }
            else
            {
                int axis = part - 5;
                int[] from = _track[axis];
                int[] values = _keptValues[axis];
                int context = (weapon ? _WEAPON_X : _POSITION_X) + axis;
                int[] steps = _noseSteps[axis];
                for (int i = start; i < end; i++)
                {
                    values[i] = from[kept[i]];
                    Write(context, values[i] - (weapon ? ByTime(values, keptTimes, i) : AlongNose(values, steps, keptTimes, i)));
                }
            }
            return end == k;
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
            return along + (int)RoundDiv(off * (times[i] - times[i - 1]), span > 1 ? span : 1);
        }

        /// <summary>
        /// How far the nose moves a vehicle into kept frame i from the one before, along the average of their noses at their
        /// speeds, in whole metres, as CompactCoding.NoseStep works it out.
        /// </summary>
        private void NoseStep(int i)
        {
            int[] speeds = _keptValues[6];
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
            _noseSteps[0][i] = (int)RoundDiv(fx * dt, divisor);
            _noseSteps[1][i] = (int)RoundDiv(fy * dt, divisor);
            _noseSteps[2][i] = (int)RoundDiv(fz * dt, divisor);
        }

        /// <summary>Where the nose points at kept position i, on a line by time between the kept rotations around it, as in Compact.Between.</summary>
        private void FindNose(int i)
        {
            int[] turnTimes = _turnTimes;
            int time = _keptTimes[i];
            int r = _noseTurn;
            int last = _turnCount - 1;
            while (r < last && turnTimes[r + 1] <= time) r++;
            _noseTurn = r;
            int yaw = _keptValues[3][r];
            int pitch = _keptValues[4][r];
            int passed = time - turnTimes[r];
            if (r < last && passed > 0)
            {
                int span = turnTimes[r + 1] - turnTimes[r];
                if (span < 1) span = 1;
                long turned = _keptValues[3][r + 1] - yaw;
                yaw += (int)RoundDiv(turned * passed, span);
                turned = _keptValues[4][r + 1] - pitch;
                pitch += (int)RoundDiv(turned * passed, span);
            }
            _noseYaw = yaw;
            _nosePitch = pitch;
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

            // Samples are in time order among everyone's, so they're grouped by weapon first.
            if (_sampleStarts.Length < tracks + 1)
            {
                _sampleStarts = new int[tracks + 1];
                _sampleNext = new int[tracks + 1];
            }
            else Array.Clear(_sampleStarts, 0, tracks + 1);
            if (_groupedSamples.Length < _srcWeaponSampleCount) _groupedSamples = new int[_srcWeaponSampleCount];
            _stage = _STAGE_GROUP_COUNT;
            _cursor = 0;
        }

        /// <summary>A chunk of counting each weapon's samples, or of listing them.</summary>
        private void StepGroup()
        {
            int count = _srcWeaponSampleCount;
            int[] tracks = _srcWeaponSampleTracks;
            int stop = _cursor + _GROUP_CHUNK < count ? _cursor + _GROUP_CHUNK : count;
            if (_stage == _STAGE_GROUP_COUNT)
            {
                for (int i = _cursor; i < stop; i++) _sampleStarts[tracks[i] + 1]++;
                _cursor = stop;
                if (_cursor < count) return;
                int trackCount = _srcTrackCount;
                for (int t = 0; t < trackCount; t++) _sampleStarts[t + 1] += _sampleStarts[t];
                Array.Copy(_sampleStarts, _sampleNext, trackCount + 1);
                _stage = _STAGE_GROUP_FILL;
                _cursor = 0;
                return;
            }
            for (int i = _cursor; i < stop; i++) _groupedSamples[_sampleNext[tracks[i]]++] = i;
            _cursor = stop;
            if (_cursor >= count) _stage = _STAGE_NEXT_WEAPON;
        }

        /// <summary>
        /// Writes the next weapon's fields. A bomb is done with that. A guided one gets its sample times written, and its
        /// samples go through the same stages as a vehicle's frames.
        /// </summary>
        private void StartWeaponTrack()
        {
            if (_weaponIndex < _weaponTrackCount)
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
                    _stage = _STAGE_NEXT_WEAPON;
                    return;
                }

                Allocate(_sampleStarts[t + 1] - _sampleStarts[t]);
                _seriesStart = _sampleStarts[t];
                _count = _sampleStarts[t + 1] - _seriesStart;
                Write(_COUNT, _count);
                _stage = _STAGE_WEAPON_TIMES;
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
            _turnTimes = new int[frameCount];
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
                int sample = _groupedSamples[_seriesStart + f];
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

        /// <summary>Whether two frames have the same quantized rotation, or position and speed.</summary>
        private bool Same(int a, int b)
        {
            int first = _turning ? 3 : 0;
            if (_track[first][a] != _track[first][b] || _track[first + 1][a] != _track[first + 1][b] || _track[first + 2][a] != _track[first + 2][b]) return false;
            return _turning || _seriesIsWeapon || _track[6][a] == _track[6][b];
        }

        private void BeginCollect(int next)
        {
            _keptCount = 0;
            _cursor = 0;
            _collectNext = next;
            _stage = _STAGE_COLLECT;
        }

        /// <summary>Whether skipping from frame a to frame b keeps every frame between within tolerance, with guessed tangents.</summary>
        private bool Fits(int a, int b, int count)
        {
            if (_turning) return TurnHolds(a, b);
            Vector3[] positions = _trackPositions;
            int[] times = _times;
            int before = a > 0 ? a - 1 : 0;
            int after = b + 1 < count ? b + 1 : count - 1;
            Vector3 p0 = positions[a];
            Vector3 p1 = positions[b];
            float length = times[b] - times[a];
            Vector3 m0 = Tangent(positions[before], p1, times[before], times[b], length);
            Vector3 m1 = Tangent(p0, positions[after], times[a], times[after], length);
            for (int f = a + 1; f < b; f++)
                if (Vector3.Distance(Hermite(p0, p1, m0, m1, (times[f] - times[a]) / length), positions[f]) > _POSITION_TOLERANCE) return false;
            return true;
        }

        /// <summary>Whether turning straight from frame a to frame b keeps every rotation between within tolerance.</summary>
        private bool TurnHolds(int a, int b)
        {
            Quaternion[] rotations = _trackRotations;
            int[] times = _times;
            int t0 = times[a];
            float length = times[b] - t0;
            Quaternion q0 = rotations[a];
            Quaternion q1 = rotations[b];
            for (int f = a + 1; f < b; f++)
            {
                float s = length > 0f ? (times[f] - t0) / length : 0f;
                if (Angle(Quaternion.Slerp(q0, q1, s), rotations[f]) > _ROTATION_TOLERANCE) return false;
            }
            return true;
        }

        /// <summary>
        /// Rebuilds a chunk of the frames between kept frames k and k + 1 as a reader would, and keeps any that misses. A still
        /// stretch can be the whole recording long. Returns whether the segment is done.
        /// </summary>
        private bool KeepMisses(int k)
        {
            int last = _keptCount - 1;
            int f0 = _kept[k];
            int f1 = _kept[k + 1];
            if (f1 - f0 < 2) return true;

            int[] times = _times;
            int t0 = times[f0];
            int t1 = times[f1];
            float length = t1 - t0;
            int from = _missFrame > 0 ? _missFrame : f0 + 1;
            int to = from + _MISS_CHUNK < f1 ? from + _MISS_CHUNK : f1;
            if (_turning)
            {
                Quaternion[] rotations = _trackRotations;
                Quaternion q0 = rotations[f0];
                Quaternion q1 = rotations[f1];
                for (int f = from; f < to; f++)
                {
                    float s = length > 0f ? (times[f] - t0) / length : 0f;
                    if (Angle(Quaternion.Slerp(q0, q1, s), rotations[f]) <= _ROTATION_TOLERANCE) continue;
                    _keep[f] = true;
                    _added = true;
                }
            }
            else
            {
                Vector3[] positions = _trackPositions;
                int before = _kept[k > 0 ? k - 1 : 0];
                int after = _kept[k + 2 < last ? k + 2 : last];
                Vector3 p0 = positions[f0];
                Vector3 p1 = positions[f1];
                Vector3 m0 = Tangent(positions[before], p1, times[before], t1, length);
                Vector3 m1 = Tangent(p0, positions[after], t0, times[after], length);
                for (int f = from; f < to; f++)
                {
                    float s = length > 0f ? (times[f] - t0) / length : 0f;
                    if (Vector3.Distance(Hermite(p0, p1, m0, m1, s), positions[f]) <= _POSITION_TOLERANCE) continue;
                    _keep[f] = true;
                    _added = true;
                }
            }
            _missFrame = to < f1 ? to : 0;
            return to == f1;
        }

        /// <summary>
        /// Takes out kept frame r if the tolerance holds without it, or swaps it and the next one for the one halfway
        /// between them if that does. Otherwise it's kept for good. As in Compact.Prune.
        /// </summary>
        private void Prune(int r)
        {
            int[] kept = _kept;
            int last = _keptCount - 1;
            int count = _pruned;
            int frame = kept[r];
            int previous = kept[count - 1];
            int before = kept[count > 1 ? count - 2 : 0];
            int earlier = kept[count > 2 ? count - 3 : 0];
            int next = kept[r + 1];
            int second = kept[r + 2 < last ? r + 2 : last];
            int third = kept[r + 3 < last ? r + 3 : last];
            if (Holds(before, previous, next, second) && Holds(earlier, before, previous, next) && Holds(previous, next, second, third)) return;

            if (r + 1 < last)
            {
                int middle = (frame + next) / 2;
                int fourth = kept[r + 4 < last ? r + 4 : last];
                if (Holds(before, previous, middle, second) && Holds(previous, middle, second, third)
                    && Holds(earlier, before, previous, middle) && Holds(middle, second, third, fourth))
                {
                    kept[r + 1] = middle; // It's looked at next.
                    return;
                }
            }
            kept[count] = frame;
            _pruned = count + 1;
        }

        /// <summary>Whether the frames between a and b hold, with the kept frames before and after them.</summary>
        private bool Holds(int before, int a, int b, int after)
        {
            if (b - a < 2) return true;
            if (b - a > _MAX_GAP) return false; // A still stretch. Its ends stay as they are.
            if (_turning) return TurnHolds(a, b);
            Vector3[] positions = _trackPositions;
            int[] times = _times;
            int t0 = times[a];
            float length = times[b] - t0;
            Vector3 p0 = positions[a];
            Vector3 p1 = positions[b];
            Vector3 m0 = Tangent(positions[before], p1, times[before], times[b], length);
            Vector3 m1 = Tangent(p0, positions[after], t0, times[after], length);
            for (int f = a + 1; f < b; f++)
            {
                float s = length > 0f ? (times[f] - t0) / length : 0f;
                if (Vector3.Distance(Hermite(p0, p1, m0, m1, s), positions[f]) > _POSITION_TOLERANCE) return false;
            }
            return true;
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
            int end = values.Length == 0 ? frameCount : _cursor + _LEVEL_CHUNK < frameCount ? _cursor + _LEVEL_CHUNK : frameCount;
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
            StartShooting();
        }

        #endregion // HEALTH AND FUEL

        #region BULLETS AND HITS

        /// <summary>
        /// A chunk of the bullets, as Compact.WriteBullets writes them: first gathered from the recorder or the reader, merged
        /// by sample time, without repeats, and sorted by sample time and then age. Then a field at a time: sample times,
        /// ages, lives, positions on the line through the two before in the same check, velocities and gravity scales.
        /// </summary>
        private void StepBullets()
        {
            if (_cursor < 0)
            {
                if (!StepGather(true)) return;
                Write(_COUNT, _bulletCount);
                _cursor = 0;
                _partCursor = 0;
                return;
            }

            int count = _bulletCount;
            int start = _partCursor;
            int end = start + _FIELD_CHUNK < count ? start + _FIELD_CHUNK : count;
            int field = _cursor;
            int[] sample = _fields[0];
            int[] age = _fields[1];
            if (field == 0)
                for (int i = start; i < end; i++) Write(_BULLET_SAMPLE, sample[i] - (i > 0 ? sample[i - 1] : 0));
            else if (field == 1)
                for (int i = start; i < end; i++) Write(_BULLET_AGE, age[i] - (i > 0 && sample[i] == sample[i - 1] ? age[i - 1] : 0));
            else if (field >= 3 && field <= 5)
            {
                int[] axis = _fields[field];
                int context = _BULLET_X + field - 3;
                for (int i = start; i < end; i++) Write(context, axis[i] - BulletPrediction(axis, sample, age, i));
            }
            else
            {
                int[] values = _fields[field];
                int context = field == 2 ? _BULLET_LIFE : field <= 8 ? _BULLET_VELOCITY_X + field - 6 : _BULLET_GRAVITY;
                for (int i = start; i < end; i++) Write(context, values[i] - (i > 0 ? values[i - 1] : 0));
            }
            _partCursor = end;
            if (end < count) return;
            _partCursor = 0;
            _cursor++;
            if (_cursor < 10) return;
            _phase = _PHASE_HITS;
            _cursor = -1;
            _gather = _GATHER_START;
        }

        /// <summary>A chunk of the hits, as Compact.WriteHits writes them: gathered and merged like the bullets, then a field at a time.</summary>
        private void StepHits()
        {
            if (_cursor < 0)
            {
                if (!StepGather(false)) return;
                Write(_COUNT, _hitCount);
                _cursor = 0;
                _partCursor = 0;
                return;
            }

            int count = _hitCount;
            int start = _partCursor;
            int end = start + _FIELD_CHUNK < count ? start + _FIELD_CHUNK : count;
            int[] values = _fields[_cursor];
            if (_cursor == 4)
                for (int i = start; i < end; i++) Write(_HIT_RADIUS, values[i]);
            else
            {
                int context = _cursor == 0 ? _HIT_TIME : _HIT_X + _cursor - 1;
                for (int i = start; i < end; i++) Write(context, values[i] - (i > 0 ? values[i - 1] : 0));
            }
            _partCursor = end;
            if (end < count) return;
            _partCursor = 0;
            _cursor++;
            if (_cursor == 5) _phase = _PHASE_REST;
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
        /// A piece of gathering the bullets or hits in the range into the fields. Each source's are in time order already, so
        /// they're merged, taking the lower source on a tie like a stable sort would. Returns whether it's done.
        /// </summary>
        private bool StepGather(bool bullets)
        {
            if (_gather == _GATHER_START)
            {
                BeginGather(bullets);
                return false;
            }
            if (_gather == _GATHER_COPY)
            {
                if (_gatherIndex < _flatSources.Length) CopySource(_flatSources[_gatherIndex++], bullets);
                else
                {
                    _gather = _GATHER_MERGE;
                    _mergedCount = 0;
                }
                return false;
            }
            if (_gather == _GATHER_MERGE)
            {
                if (MergeChunk(bullets)) return false;
                int total = _mergedCount;
                Fields(bullets ? 10 : 5, total);
                if (bullets)
                {
                    _bulletCount = 0;
                    if (!_sourceReader)
                    {
                        int size = 16;
                        while (size < total * 2) size *= 2;
                        _idHeads = new int[size];
                        if (_idNext.Length < total)
                        {
                            _idNext = new int[total];
                            _keptFlat = new int[total];
                        }
                    }
                }
                _gather = _GATHER_SET;
                _gatherIndex = 0;
                return false;
            }
            if (_gather == _GATHER_SET)
            {
                int end = _gatherIndex + _GATHER_CHUNK < _mergedCount ? _gatherIndex + _GATHER_CHUNK : _mergedCount;
                for (int i = _gatherIndex; i < end; i++)
                {
                    int b = _merged[i];
                    if (!bullets) SetHit(i, _flatTimes[b], _flatPositions[b], _flatScales[b]);
                    else if (_sourceReader || !IsRepeat(b)) SetBullet(_bulletCount++, _flatTimes[b], _flatSpawns[b], _flatDeaths[b], _flatPositions[b], _flatVelocities[b], _flatScales[b], _shift);
                }
                _gatherIndex = end;
                if (end < _mergedCount) return false;
                _hitCount = _mergedCount;
                _gatherIndex = 1;
                _gather = _GATHER_SORT;
                return !bullets;
            }
            return SortChunk();
        }

        private void BeginGather(bool bullets)
        {
            _runCount = 0;
            _gatherIndex = 0;
            if (_sourceReader)
            {
                // The reader's own arrays, as one run.
                TV_CompactReader d = _sourceReader;
                int count = bullets ? d.BulletCount : d.HitCount;
                _flatTimes = bullets ? d.BulletSampleTimes : d.HitTimes;
                _flatSpawns = d.BulletSpawnTimes;
                _flatDeaths = d.BulletDeathTimes;
                _flatPositions = bullets ? d.BulletPositions : d.HitPositions;
                _flatVelocities = d.BulletVelocities;
                _flatScales = bullets ? d.BulletGravityScales : d.HitRadii;
                _runNext = new int[1];
                _runEnds = new int[1];
                _runEnds[0] = count;
                _runCount = 1;
                AllocateMerged(count);
                _flatSources = new TV_BulletSource[0];
                _gather = _GATHER_COPY;
                return;
            }

            _flatSources = recorder_Singleton.BulletSources;
            int total = 0;
            foreach (TV_BulletSource source in _flatSources) total += bullets ? source.SpawnCount : source.HitCount;
            _flatTimes = new float[total];
            _flatPositions = new Vector3[total];
            _flatScales = new float[total];
            if (bullets)
            {
                _flatSpawns = new float[total];
                _flatDeaths = new float[total];
                _flatIds = new uint[total];
                _flatVelocities = new Vector3[total];
            }
            _runNext = new int[_flatSources.Length];
            _runEnds = new int[_flatSources.Length];
            AllocateMerged(total);
            _gather = _GATHER_COPY;
        }

        private void AllocateMerged(int count)
        {
            if (_merged.Length < count) _merged = new int[count];
        }

        private void CopySource(TV_BulletSource source, bool bullets)
        {
            int count = bullets ? source.SpawnCount : source.HitCount;
            if (count == 0) return;
            int at = _runCount > 0 ? _runEnds[_runCount - 1] : 0;
            Array.Copy(bullets ? source.SpawnSampleTimes : source.HitTimes, 0, _flatTimes, at, count);
            Array.Copy(bullets ? source.SpawnPositions : source.HitPositions, 0, _flatPositions, at, count);
            Array.Copy(bullets ? source.SpawnGravityScales : source.HitRadii, 0, _flatScales, at, count);
            if (bullets)
            {
                Array.Copy(source.SpawnTimes, 0, _flatSpawns, at, count);
                Array.Copy(source.DeathTimes, 0, _flatDeaths, at, count);
                Array.Copy(source.SpawnIds, 0, _flatIds, at, count);
                Array.Copy(source.SpawnVelocities, 0, _flatVelocities, at, count);
            }
            _runNext[_runCount] = at;
            _runEnds[_runCount] = at + count;
            _runCount++;
        }

        /// <summary>Merges a chunk of the runs by time. Returns whether there's more.</summary>
        private bool MergeChunk(bool bullets)
        {
            float shift = _shift;
            float last = _end;
            for (int i = 0; i < _GATHER_CHUNK; i++)
            {
                int best = -1;
                float bestTime = 0f;
                for (int r = 0; r < _runCount; r++)
                {
                    int next = _runNext[r];
                    if (next == _runEnds[r]) continue;
                    float time = _flatTimes[next];
                    if (best >= 0 && time >= bestTime) continue;
                    best = r;
                    bestTime = time;
                }
                if (best < 0) return false;
                int b = _runNext[best]++;
                bool inRange = bullets ? _flatDeaths[b] >= shift && _flatSpawns[b] <= last : bestTime >= shift && bestTime <= last;
                if (inRange) _merged[_mergedCount++] = b;
            }
            return true;
        }

        /// <summary>
        /// Whether a bullet was found before, as Compact.WithoutRepeats decides: one with the same ID as a kept one, spawned
        /// within a second of it and sampled in the 2 seconds before. Otherwise it's remembered as kept.
        /// </summary>
        private bool IsRepeat(int b)
        {
            uint id = _flatIds[b];
            float sample = _flatTimes[b];
            float spawn = _flatSpawns[b];
            int bucket = (int)(id & (uint)(_idHeads.Length - 1));
            for (int k = _idHeads[bucket]; k > 0; k = _idNext[k - 1])
            {
                int kept = _keptFlat[k - 1];
                if (_flatTimes[kept] <= sample - _REPEAT_WINDOW) break;
                if (_flatIds[kept] == id && Mathf.Abs(spawn - _flatSpawns[kept]) < 1f) return true;
            }
            _keptFlat[_bulletCount] = b;
            _idNext[_bulletCount] = _idHeads[bucket];
            _idHeads[bucket] = _bulletCount + 1;
            return false;
        }

        /// <summary>
        /// A bullet's fields: sample time in ms, age and life in hundredths, position in 2 m, velocity in 4 m/s and gravity
        /// scale in thousandths.
        /// </summary>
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
        /// A chunk of sorting the bullets by sample time and then age, keeping the order of ties. They come in sample time
        /// order, so it's an insertion sort that only moves bullets within a check. Returns whether it's done.
        /// </summary>
        private bool SortChunk()
        {
            int count = _bulletCount;
            int[] sample = _fields[0];
            int[] age = _fields[1];
            int end = _gatherIndex + _GATHER_CHUNK < count ? _gatherIndex + _GATHER_CHUNK : count;
            for (int i = _gatherIndex; i < end; i++)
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
            _gatherIndex = end;
            return end >= count;
        }

        /// <summary>A hit's time in twentieths of a second, position in 4 m and radius in metres.</summary>
        private void SetHit(int i, float time, Vector3 position, float radius)
        {
            _fields[0][i] = Mathf.RoundToInt((time - _shift) * _HIT_TIME_STEPS);
            _fields[1][i] = Mathf.RoundToInt(position.x / _HIT_POSITION_UNIT);
            _fields[2][i] = Mathf.RoundToInt(position.y / _HIT_POSITION_UNIT);
            _fields[3][i] = Mathf.RoundToInt(position.z / _HIT_POSITION_UNIT);
            _fields[4][i] = Mathf.RoundToInt(radius);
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
            if (_gunScan == 0)
                while (_shotGun < _gunTotals.Length && _gunTotals[_shotGun] == 0) _shotGun++;
            if (_shotGun >= _gunTotals.Length)
            {
                _shotSource++;
                _shotStage = _SHOT_ORDER;
                _shotIndex = 0;
                return;
            }

            int[] guns = source.SpawnGuns;
            if (_gunScan == 0) _gunShotCount = 0;
            int count = _shotCount;
            int end = _gunScan + _FIELD_CHUNK < count ? _gunScan + _FIELD_CHUNK : count;
            for (int i = _gunScan; i < end; i++)
                if (guns[_shots[i]] == _shotGun) _gunShots[_gunShotCount++] = i;
            _gunScan = end;
            if (end < count) return;
            _gunScan = 0;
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

        /// <summary>Each vehicle's pilot at a time: the one it started with, or from the last Pilot event by then.</summary>
        private string[] PilotsAt(float time)
        {
            var pilots = new string[_srcVehicleCount];
            Array.Copy(_srcVehiclePilots, pilots, _srcVehicleCount);
            float[] times = _srcEventTimes;
            int[] kinds = _srcEventKinds;
            int[] vehicles = _srcEventVehicles;
            int eventCount = _srcEventCount;
            for (int e = 0; e < eventCount; e++)
            {
                if (kinds[e] != _EVENT_PILOT || times[e] > time) continue;
                int vehicle = vehicles[e];
                if (vehicle >= 0 && vehicle < _srcVehicleCount) pilots[vehicle] = _srcEventTexts[e];
            }
            return pilots;
        }

        /// <summary>
        /// The events in the range, after what the range starts with: a Left event at the start for a vehicle that's left,
        /// and the Destroyed event of one that's still destroyed, at its time before the start. A chunk at a
        /// time: returns whether that's all of them.
        /// </summary>
        private bool StepEvents(float shift, float end)
        {
            int eventCount = _srcEventCount;
            float[] times = _srcEventTimes;
            int n = _srcVehicleCount;
            int chunk = _eventStage == 0 ? _EVENT_SCAN_CHUNK : _EVENT_CHUNK;
            int stop = _eventCursor + chunk < eventCount ? _eventCursor + chunk : eventCount;
            if (_eventStage == 0)
            {
                int[] kinds = _srcEventKinds;
                int[] vehicles = _srcEventVehicles;
                if (_eventCursor == 0)
                {
                    _eventsInRange = 0;
                    _startPresence = new int[n];
                    _startDeaths = new int[n];
                    for (int v = 0; v < n; v++)
                    {
                        _startPresence[v] = -1;
                        _startDeaths[v] = -1;
                    }
                }
                for (int e = _eventCursor; e < stop; e++)
                {
                    float time = times[e];
                    if (time > shift)
                    {
                        if (time <= end) _eventsInRange++;
                        continue;
                    }
                    int v = vehicles[e];
                    if (v < 0 || v >= n) continue;
                    int kind = kinds[e];
                    if (kind == _EVENT_LEFT || kind == _EVENT_RETURNED) _startPresence[v] = e;
                    if (kind == _EVENT_DESTROYED) _startDeaths[v] = e;
                    if (kind == _EVENT_RESPAWNED || kind == _EVENT_RETURNED) _startDeaths[v] = -1;
                }
                _eventCursor = stop;
                if (_eventCursor < eventCount) return false;

                // Starting state: up to two events per vehicle, as indices into the recorder's events, with the Left ones
                // marked so they're written at the start.
                var startEvents = new int[2 * n];
                var startTimes = new float[2 * n];
                _startCount = 0;
                for (int v = 0; v < n; v++)
                {
                    int presence = _startPresence[v];
                    int death = _startDeaths[v];
                    if (presence >= 0 && kinds[presence] == _EVENT_LEFT) Insert(startEvents, startTimes, presence, shift);
                    if (death >= 0) Insert(startEvents, startTimes, death, times[death]);
                }
                Write(_COUNT, _startCount + _eventsInRange);
                _lastEventTime = 0;
                int startCount = _startCount;
                for (int i = 0; i < startCount; i++) _lastEventTime = WriteEvent(startEvents[i], startTimes[i], shift, _lastEventTime);
                _eventStage = 1;
                _eventCursor = 0;
                return false;
            }

            for (int e = _eventCursor; e < stop; e++)
                if (times[e] > shift && times[e] <= end) _lastEventTime = WriteEvent(e, times[e], shift, _lastEventTime);
            _eventCursor = stop;
            return _eventCursor >= eventCount;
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
            int cs = Cs(time - shift);
            Write(_EVENT_TIME, cs - lastTime);
            Write(_EVENT_KIND, _srcEventKinds[e]);
            Write(_EVENT_VEHICLE, _srcEventVehicles[e]);
            Write(_EVENT_OTHER, _srcEventOthers[e]);
            WriteText(_srcEventTexts[e]);
            return cs;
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

        /// <summary>A text as values: 0 for an empty one, 1 for a new one and then its UTF-8 length and bytes, or 2 and up for one there's been already.</summary>
        private void WriteText(string text)
        {
            int reference = TextReference(text);
            Write(_TEXT_REF, reference);
            if (reference != 1) return;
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
            int chunk = _huffman && _stage == 1 ? _COUNT_CHUNK : _CODE_CHUNK;
            int end = _cursor + chunk < count ? _cursor + chunk : count;
            int[] data = _valueData;
            byte[] contexts = _valueContexts;
            if (!_huffman)
            {
                for (int i = _cursor; i < end; i++) EncodeRange(contexts[i], data[i]);
                _cursor = end;
                if (_cursor < count) return;
                for (int i = 0; i < 5; i++) ShiftLow();
                BeginCheck();
                return;
            }

            if (_stage == 1)
            {
                int[] histogram = _histogram;
                for (int i = _cursor; i < end; i++) histogram[contexts[i] * 33 + BitLength(Zigzag(data[i]))]++;
                _cursor = end;
                if (_cursor < count) return;
                _stage = 3;
                _tableContext = 0;
                return;
            }

            if (_stage == 3)
            {
                WriteHuffmanTable(_tableContext++);
                if (_tableContext < _CONTEXTS) return;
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
            BeginCheck();
        }

        private void BeginCheck()
        {
            _phase = _PHASE_CHECK;
            _cursor = 0;
            _checksum = TV_Checksum._START;
        }

        /// <summary>A chunk of the checksum over everything before it, then the checksum, lowest byte first.</summary>
        private void StepCheck()
        {
            int words = _length / 8;
            int end = _cursor + _CHECK_CHUNK < words ? _cursor + _CHECK_CHUNK : words;
            _checksum = TV_Checksum.Add(_checksum, _buffer, _cursor, end);
            _cursor = end;
            if (_cursor < words) return;
            uint sum = TV_Checksum.Finish(_checksum, _buffer, _length);
            for (int shift = 0; shift < 32; shift += 8) Push((byte)((sum >> shift) & 0xFFu));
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
            Fill(_frequencies, 1u);
            Fill(_totals, 33u);
            Fill(_probs, 1024u);
            // From what they usually are.
            for (int c = 0; c < _TRAINED_CONTEXTS; c++)
            {
                Array.Copy(_trainedFrequencies, c * _TRAINED_LENGTHS, _frequencies, c * 33, _TRAINED_LENGTHS);
                Array.Copy(_trainedBits, c * _TRAINED_LENGTHS * _ADAPTIVE_BITS, _probs, c * 33 * _ADAPTIVE_BITS, _TRAINED_LENGTHS * _ADAPTIVE_BITS);
                uint total = 33u - _TRAINED_LENGTHS;
                for (int n = 0; n < _TRAINED_LENGTHS; n++) total += _trainedFrequencies[c * _TRAINED_LENGTHS + n];
                _totals[c] = total;
            }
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
            Array.Clear(_histogram, 0, symbols);
        }

        /// <summary>Fills an array by copying what's filled so far, so Udon does a handful of copies instead of a loop.</summary>
        private static void Fill(uint[] values, uint value)
        {
            int count = values.Length;
            values[0] = value;
            for (int filled = 1; filled < count; filled *= 2)
                Array.Copy(values, 0, values, filled, filled < count - filled ? filled : count - filled);
        }

        /// <summary>
        /// One context's table: a bit for whether it's used, then its highest bit length in 6 bits, then each length's code
        /// length in 4 bits. Also each code, canonical, with its bits reversed so they go out top bit first.
        /// </summary>
        private void WriteHuffmanTable(int c)
        {
            int[] lengths = _tableLengths;
            int table = c * 33;
            Array.Copy(_histogram, table, _tableCounts, 0, 33);
            CodeLengths(_tableCounts, lengths, _treeWeights, _treeParents, _treeAlive, _treeSymbols);

            int highest = -1;
            for (int s = 0; s < 33; s++)
                if (lengths[s] > 0) highest = s;
            Bits(highest >= 0 ? 1u : 0u, 1);
            if (highest < 0) return;
            Bits((uint)highest, 6);
            for (int s = 0; s <= highest; s++) Bits((uint)lengths[s], 4);

            int code = 0;
            for (int l = 1; l <= _MAX_CODE; l++)
            {
                for (int s = 0; s <= highest; s++)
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
        private void UInt(int value) => UIntBits((uint)value);

        private void UIntBits(uint v)
        {
            do
            {
                uint group = v & 127u;
                v >>= 7;
                Bits(v != 0 ? group | 128u : group, 8);
            } while (v != 0);
        }

        /// <summary>Zigzagged without leaving an int's range on the way, where Udon's conversions throw: a longitude is up to 1.8 billion.</summary>
        private void Int(int value) => UIntBits(value >= 0 ? (uint)value << 1 : ((uint)(-(value + 1)) << 1) | 1u);

        /// <summary>What to write for a text. A new one is in the table from here on.</summary>
        private int TextReference(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            for (int i = 0; i < _textCount; i++)
                if (string.Equals(_texts[i], text, StringComparison.Ordinal)) return i + 2;
            if (_textCount == _texts.Length)
            {
                var grown = new string[_textCount * 2];
                _texts.CopyTo(grown, 0);
                _texts = grown;
            }
            _texts[_textCount++] = text;
            return 1;
        }

        private void Text(string text)
        {
            int reference = TextReference(text);
            UInt(reference);
            if (reference != 1) return;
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
