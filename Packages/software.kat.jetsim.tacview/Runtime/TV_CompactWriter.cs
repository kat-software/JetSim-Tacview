
using System;
using UdonSharp;
using UnityEngine;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Writes the recorder's last recording in the compact format, for sharing, saving and exporting.
    /// </summary>
    /// <remarks>
    /// Follows the converter's Compact class, the reference implementation, step for step. See Docs/Playback.md,
    /// "Compact format", for the layout.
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

        #region PRIVATE FIELDS

        private const int _VERSION = 2;
        private const float _POSITION_TOLERANCE = 2f; // Metres.
        private const float _ROTATION_TOLERANCE = 2f; // Degrees.
        private const int _MAX_GAP = 32;
        private const float _ROTATION_SCALE = 256f;
        private const int _BLOCK = 16;
        private const int _WIDTH_BITS = 6;
        private const int _CHANNELS = 8; // Position x, y, z; rotation x, y, z, w; speed.
        private const int _MAX_PASSES = 16;
        private const float _REPEAT_WINDOW = 2f; // Seconds back to look for a bullet found twice.

        // Event kinds, as TV_Recorder stores them.
        private const int _EVENT_PILOT = 0;
        private const int _EVENT_DESTROYED = 1;
        private const int _EVENT_LEFT = 4;
        private const int _EVENT_RETURNED = 5;
        private const int _EVENT_RESPAWNED = 6;

        private byte[] _buffer = new byte[0];
        private int _length;
        private ulong _bits;
        private int _bitCount;

        // One vehicle's quantized values on every frame, by channel, and the frames it keeps.
        private int[][] _values = new int[0][];
        private bool[] _keep = new bool[0];
        private int[] _kept = new int[0];
        private int _keptCount;
        private int[] _times = new int[0];
        private int[] _scratch = new int[0];
        private int _startCount;

        // Encoding runs in slices over several frames. This is where it's got to.
        private const float _STEP_MILLISECONDS = 2f;
        private const int _QUANTIZE_CHUNK = 256;
        private const int _PHASE_IDLE = 0;
        private const int _PHASE_VEHICLES = 1;
        private const int _PHASE_REST = 2;
        private const int _PHASE_WEAPONS = 3;
        private const int _WEAPON_CHANNELS = 7; // Position x, y, z; rotation x, y, z, w. No speed.
        private const int _WEAPON_BOMB = 1;
        private const float _DRAG_SCALE = 100000f; // Drag in hundred-thousandths.
        private const float _STEP_SCALE = 1000000f; // The fixed timestep in microseconds.
        private const int _STAGE_QUANTIZE = 0;
        private const int _STAGE_GREEDY = 1;
        private const int _STAGE_VERIFY = 2;
        private const int _STAGE_WRITE = 3;

        private System.Diagnostics.Stopwatch _watch;
        private int _phase;
        private int _vehicle;
        private int _stage;
        private int _cursor;
        private int _pass;
        private bool _added;
        private Quaternion _previous;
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
                if (_phase == _PHASE_REST || _phase == _PHASE_WEAPONS) return 0.98f; // Weapons are a small part.
                int vehicles = _srcVehicleCount;
                if (vehicles == 0) return 1f;

                // Within a vehicle: quantizing about a tenth, picking frames about half, checking them most of the rest.
                float count = _frameCount > 0 ? _frameCount : 1f;
                float within;
                if (_stage == _STAGE_QUANTIZE) within = 0.1f * _cursor / count;
                else if (_stage == _STAGE_GREEDY) within = 0.1f + 0.5f * _cursor / count;
                else if (_stage == _STAGE_VERIFY) within = 0.6f + 0.3f * (_keptCount > 1 ? (float)_cursor / (_keptCount - 1) : 1f);
                else within = 0.9f + 0.1f * (_cursor + 1) / (_CHANNELS + 1);
                return Mathf.Clamp01((_vehicle + within) / vehicles);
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

            _length = 0;
            _bits = 0;
            _bitCount = 0;
            if (_buffer.Length < 1024) _buffer = new byte[1024];
            Allocate(_frameCount);
            if (_watch == null) _watch = new System.Diagnostics.Stopwatch();

            // "JSTC"
            Bits(74u, 8);
            Bits(83u, 8);
            Bits(84u, 8);
            Bits(67u, 8);
            UInt(_VERSION);

            Int((int)Math.Round(_srcReferenceLatitude * 1e7));
            Int((int)Math.Round(_srcReferenceLongitude * 1e7));
            Int((int)Math.Round(_srcSeaLevel * 1000.0));
            DateTime start = _srcStartUtc.AddSeconds(_shift);
            long startMs = (long)Math.Round((start - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds);
            long startSeconds = startMs / 1000;
            UInt((int)startSeconds);
            UInt((int)(startMs - startSeconds * 1000)); // Udon has no long remainder.
            UInt(Cs(_end - _shift)); // The length, so a saved recording can be listed without decoding it.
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
            }

            // Frame times in hundredths of a second, as in Compact.
            for (int f = 0; f < _frameCount; f++) _times[f] = Cs(frameTimes[first + f] - _shift);
            UInt(_frameCount);
            PredictedChannel(_times, _frameCount);

            _phase = n > 0 ? _PHASE_VEHICLES : _PHASE_REST;
            _count = _frameCount;
            _seriesIsWeapon = false;
            _vehicle = 0;
            _stage = _STAGE_QUANTIZE;
            _cursor = 0;
        }

        /// <summary>Does the next pieces of work. Budgeted, it stops after about 2 ms. Returns true when it's all done.</summary>
        private bool Step(bool budgeted)
        {
            _watch.Restart();
            while (_phase == _PHASE_VEHICLES)
            {
                StepVehicle();
                if (budgeted && _watch.Elapsed.TotalMilliseconds > _STEP_MILLISECONDS) return false;
            }

            if (_phase == _PHASE_REST)
            {
                if (_sourceReader)
                {
                    WriteDecodedBullets(_shift, _end);
                    WriteDecodedHits(_shift, _end);
                }
                else
                {
                    TV_BulletSource[] sources = recorder_Singleton.BulletSources;
                    WriteBullets(sources, _shift, _end);
                    WriteHits(sources, _shift, _end);
                }
                WriteEvents(_shift, _end);
                BeginWeapons();
                if (budgeted && _watch.Elapsed.TotalMilliseconds > _STEP_MILLISECONDS) return false;
            }

            while (_phase == _PHASE_WEAPONS)
            {
                StepVehicle();
                if (budgeted && _watch.Elapsed.TotalMilliseconds > _STEP_MILLISECONDS) return false;
            }

            if (_bitCount > 0) Push((byte)(_bits & 0xFF));
            _phase = _PHASE_IDLE;
            return true;
        }

        /// <summary>One piece of the current vehicle: a chunk of frames to quantize, one kept frame to pick, one segment to check, or one channel to write.</summary>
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

            // Writing: the kept frames first, then one channel of values at a time.
            if (_cursor < 0)
            {
                UInt(_keptCount);
                for (int k = 0; k < _keptCount; k++) _scratch[k] = k == 0 ? _kept[0] : _kept[k] - _kept[k - 1] - 1;
                Channel(_scratch, _keptCount);
            }
            else
            {
                int[] channel = _values[_cursor];
                for (int k = 0; k < _keptCount; k++) _scratch[k] = channel[_kept[k]];
                PredictedChannel(_scratch, _keptCount);
            }
            _cursor++;
            if (_cursor < (_seriesIsWeapon ? _WEAPON_CHANNELS : _CHANNELS)) return;

            if (_seriesIsWeapon)
            {
                _weaponIndex++;
                StartWeaponTrack();
                return;
            }
            _vehicle++;
            _stage = _STAGE_QUANTIZE;
            _cursor = 0;
            if (_vehicle == _srcVehicleCount) _phase = _PHASE_REST;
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

            UInt(_weaponTrackCount);
            _phase = _PHASE_WEAPONS;
            _seriesIsWeapon = true;
            _weaponIndex = 0;
            StartWeaponTrack();
        }

        /// <summary>
        /// Writes the next weapon's header. A bomb is done with that, so it goes on to the next. A guided one gets its sample
        /// times written, and its samples go through the same stages as a vehicle's frames.
        /// </summary>
        private void StartWeaponTrack()
        {
            while (_weaponIndex < _weaponTrackCount)
            {
                int t = _weaponTracks[_weaponIndex];
                int kind = _srcTrackKinds[t];
                UInt(kind);
                Int(_srcTrackLaunchers[t]);
                Text(_srcTrackNames[t]);
                int start = Cs(_srcTrackStarts[t] - _shift);
                Int(start);
                int length = Cs(_srcTrackEnds[t] - _shift) - start;
                UInt(length > 0 ? length : 0);
                UInt(_srcTrackExploded[t] ? 1 : 0);
                Vector3 end = _srcTrackEndPositions[t];
                Int(Mathf.RoundToInt(end.x));
                Int(Mathf.RoundToInt(end.y));
                Int(Mathf.RoundToInt(end.z));

                if (kind == _WEAPON_BOMB)
                {
                    Vector3 release = _srcTrackReleasePositions[t];
                    Vector3 velocity = _srcTrackReleaseVelocities[t];
                    Int(Cs(_srcTrackReleaseTimes[t] - _shift));
                    Int(Mathf.RoundToInt(release.x));
                    Int(Mathf.RoundToInt(release.y));
                    Int(Mathf.RoundToInt(release.z));
                    Int(Dm(velocity.x));
                    Int(Dm(velocity.y));
                    Int(Dm(velocity.z));
                    UInt(Mathf.RoundToInt(_srcTrackDrags[t] * _DRAG_SCALE));
                    UInt(Mathf.RoundToInt(_srcTrackFixedSteps[t] * _STEP_SCALE));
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
                for (int f = 0; f < n; f++) _times[f] = Cs(sampleTimes[_seriesSamples[f]] - _shift);
                UInt(n);
                PredictedChannel(_times, n);
                _count = n;
                _stage = _STAGE_QUANTIZE;
                _cursor = 0;
                return;
            }
            _phase = _PHASE_IDLE; // Step finishes the bytes.
        }

        /// <summary>Quantizes a guided weapon's samples, like Quantize does a vehicle's frames.</summary>
        private void QuantizeWeapon(int from, int to)
        {
            Vector3[] positions = _srcWeaponSamplePositions;
            Quaternion[] rotations = _srcWeaponSampleRotations;
            int[] px = _values[0], py = _values[1], pz = _values[2], qx = _values[3], qy = _values[4], qz = _values[5], qw = _values[6];
            for (int f = from; f < to; f++)
            {
                int sample = _seriesSamples[f];
                Vector3 position = positions[sample];
                px[f] = Mathf.RoundToInt(position.x);
                py[f] = Mathf.RoundToInt(position.y);
                pz[f] = Mathf.RoundToInt(position.z);
                Quaternion rotation = rotations[sample];
                if (f > 0 && Quaternion.Dot(rotation, _previous) < 0f) rotation = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
                _previous = rotation;
                qx[f] = Mathf.RoundToInt(rotation.x * _ROTATION_SCALE);
                qy[f] = Mathf.RoundToInt(rotation.y * _ROTATION_SCALE);
                qz[f] = Mathf.RoundToInt(rotation.z * _ROTATION_SCALE);
                qw[f] = Mathf.RoundToInt(rotation.w * _ROTATION_SCALE);
            }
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
            _values = new int[_CHANNELS][];
            for (int c = 0; c < _CHANNELS; c++) _values[c] = new int[frameCount];
            _scratch = new int[frameCount];
        }

        /// <summary>Quantizes one vehicle's frames from one index up to another.</summary>
        private void Quantize(int vehicle, int from, int to)
        {
            int n = _srcVehicleCount;
            Vector3[] positions = _srcPositions;
            Quaternion[] rotations = _srcRotations;
            float[] speeds = _srcSpeeds;
            int[] px = _values[0], py = _values[1], pz = _values[2], qx = _values[3], qy = _values[4], qz = _values[5], qw = _values[6], sp = _values[7];

            for (int f = from; f < to; f++)
            {
                int slot = (_first + f) * n + vehicle;
                Vector3 position = positions[slot];
                px[f] = Mathf.RoundToInt(position.x);
                py[f] = Mathf.RoundToInt(position.y);
                pz[f] = Mathf.RoundToInt(position.z);

                // The sign nearest the last frame's, so the components move smoothly and predict well.
                Quaternion rotation = rotations[slot];
                if (f > 0 && Quaternion.Dot(rotation, _previous) < 0f) rotation = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
                _previous = rotation;
                qx[f] = Mathf.RoundToInt(rotation.x * _ROTATION_SCALE);
                qy[f] = Mathf.RoundToInt(rotation.y * _ROTATION_SCALE);
                qz[f] = Mathf.RoundToInt(rotation.z * _ROTATION_SCALE);
                qw[f] = Mathf.RoundToInt(rotation.w * _ROTATION_SCALE);
                sp[f] = Mathf.RoundToInt(speeds[slot]);
            }
        }

        private Vector3 QuantizedPosition(int f) => new Vector3(_values[0][f], _values[1][f], _values[2][f]);

        private Quaternion QuantizedRotation(int f) => Quaternion.Normalize(new Quaternion(_values[3][f], _values[4][f], _values[5][f], _values[6][f]));

        /// <summary>Whether two frames have the same quantized values in every channel the series uses.</summary>
        private bool Same(int a, int b)
        {
            int channels = _seriesIsWeapon ? _WEAPON_CHANNELS : _CHANNELS;
            for (int c = 0; c < channels; c++)
                if (_values[c][a] != _values[c][b]) return false;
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
            int before = a > 0 ? a - 1 : 0;
            int after = b + 1 < count ? b + 1 : count - 1;
            Vector3 p0 = QuantizedPosition(a);
            Vector3 p1 = QuantizedPosition(b);
            float length = _times[b] - _times[a];
            Vector3 m0 = Tangent(QuantizedPosition(before), p1, _times[before], _times[b], length);
            Vector3 m1 = Tangent(p0, QuantizedPosition(after), _times[a], _times[after], length);
            Quaternion q0 = QuantizedRotation(a);
            Quaternion q1 = QuantizedRotation(b);
            for (int f = a + 1; f < b; f++)
            {
                float s = (_times[f] - _times[a]) / length;
                if (Vector3.Distance(Hermite(p0, p1, m0, m1, s), QuantizedPosition(f)) > _POSITION_TOLERANCE) return false;
                if (Angle(Quaternion.Slerp(q0, q1, s), QuantizedRotation(f)) > _ROTATION_TOLERANCE) return false;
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

            int before = k > 0 ? k - 1 : 0;
            int after = k + 2 < last ? k + 2 : last;
            int t0 = _times[f0];
            int t1 = _times[f1];
            float length = t1 - t0;
            Vector3 p0 = QuantizedPosition(f0);
            Vector3 p1 = QuantizedPosition(f1);
            Vector3 m0 = Tangent(QuantizedPosition(_kept[before]), p1, _times[_kept[before]], t1, length);
            Vector3 m1 = Tangent(p0, QuantizedPosition(_kept[after]), t0, _times[_kept[after]], length);
            Quaternion q0 = QuantizedRotation(f0);
            Quaternion q1 = QuantizedRotation(f1);
            bool added = false;
            for (int f = f0 + 1; f < f1; f++)
            {
                float s = length > 0f ? (_times[f] - t0) / length : 0f;
                if (Vector3.Distance(Hermite(p0, p1, m0, m1, s), QuantizedPosition(f)) > _POSITION_TOLERANCE
                    || Angle(Quaternion.Slerp(q0, q1, s), QuantizedRotation(f)) > _ROTATION_TOLERANCE)
                {
                    _keep[f] = true;
                    added = true;
                }
            }
            return added;
        }

        #endregion // ENCODING

        #region BULLETS AND HITS

        /// <summary>Bullets alive in the range, merged from every source by sample time.</summary>
        private void WriteBullets(TV_BulletSource[] sources, float shift, float end)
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
            UInt(count);
            int[] values = Scratch(count);

            // Sample times in milliseconds; spawn and death in hundredths of a second; whole metres and m/s. No IDs.
            for (int field = 0; field < 10; field++)
            {
                for (int i = 0; i < count; i++)
                {
                    TV_BulletSource source = sources[order[2 * i]];
                    int b = order[2 * i + 1];
                    float sample = source.SpawnSampleTimes[b];
                    if (field == 0) values[i] = Ms(sample - shift);
                    else if (field == 1) values[i] = Cs(sample - source.SpawnTimes[b]);
                    else if (field == 2) values[i] = Cs(source.DeathTimes[b] - sample);
                    else if (field == 3) values[i] = Mathf.RoundToInt(source.SpawnPositions[b].x);
                    else if (field == 4) values[i] = Mathf.RoundToInt(source.SpawnPositions[b].y);
                    else if (field == 5) values[i] = Mathf.RoundToInt(source.SpawnPositions[b].z);
                    else if (field == 6) values[i] = Mathf.RoundToInt(source.SpawnVelocities[b].x);
                    else if (field == 7) values[i] = Mathf.RoundToInt(source.SpawnVelocities[b].y);
                    else if (field == 8) values[i] = Mathf.RoundToInt(source.SpawnVelocities[b].z);
                    else values[i] = Mm(source.SpawnGravityScales[b]);
                }
                if (field == 1 || field == 2) Channel(values, count);
                else DeltaChannel(values, count);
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

        /// <summary>A decoded recording's bullets alive in the range. They're in sample time order without repeats already.</summary>
        private void WriteDecodedBullets(float shift, float end)
        {
            TV_CompactReader d = _sourceReader;
            int total = d.BulletCount;
            float[] samples = d.BulletSampleTimes;
            float[] spawns = d.BulletSpawnTimes;
            float[] deaths = d.BulletDeathTimes;
            Vector3[] positions = d.BulletPositions;
            Vector3[] velocities = d.BulletVelocities;
            float[] gravityScales = d.BulletGravityScales;
            var index = new int[total];
            int count = 0;
            for (int i = 0; i < total; i++)
                if (deaths[i] >= shift && spawns[i] <= end) index[count++] = i;

            UInt(count);
            int[] values = Scratch(count);
            for (int field = 0; field < 10; field++)
            {
                for (int i = 0; i < count; i++)
                {
                    int b = index[i];
                    float sample = samples[b];
                    if (field == 0) values[i] = Ms(sample - shift);
                    else if (field == 1) values[i] = Cs(sample - spawns[b]);
                    else if (field == 2) values[i] = Cs(deaths[b] - sample);
                    else if (field == 3) values[i] = Mathf.RoundToInt(positions[b].x);
                    else if (field == 4) values[i] = Mathf.RoundToInt(positions[b].y);
                    else if (field == 5) values[i] = Mathf.RoundToInt(positions[b].z);
                    else if (field == 6) values[i] = Mathf.RoundToInt(velocities[b].x);
                    else if (field == 7) values[i] = Mathf.RoundToInt(velocities[b].y);
                    else if (field == 8) values[i] = Mathf.RoundToInt(velocities[b].z);
                    else values[i] = Mm(gravityScales[b]);
                }
                if (field == 1 || field == 2) Channel(values, count);
                else DeltaChannel(values, count);
            }
        }

        /// <summary>A decoded recording's hits in the range, in time order already.</summary>
        private void WriteDecodedHits(float shift, float end)
        {
            TV_CompactReader d = _sourceReader;
            int total = d.HitCount;
            float[] times = d.HitTimes;
            Vector3[] positions = d.HitPositions;
            float[] radii = d.HitRadii;
            var index = new int[total];
            int count = 0;
            for (int i = 0; i < total; i++)
                if (times[i] >= shift && times[i] <= end) index[count++] = i;

            UInt(count);
            int[] values = Scratch(count);
            for (int field = 0; field < 5; field++)
            {
                for (int i = 0; i < count; i++)
                {
                    int h = index[i];
                    if (field == 0) values[i] = Cs(times[h] - shift);
                    else if (field == 1) values[i] = Mathf.RoundToInt(positions[h].x);
                    else if (field == 2) values[i] = Mathf.RoundToInt(positions[h].y);
                    else if (field == 3) values[i] = Mathf.RoundToInt(positions[h].z);
                    else values[i] = Mathf.RoundToInt(radii[h]);
                }
                if (field == 4) Channel(values, count);
                else DeltaChannel(values, count);
            }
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
            UInt(total);
            int[] values = Scratch(total);
            for (int field = 0; field < 5; field++)
            {
                for (int i = 0; i < total; i++)
                {
                    TV_BulletSource source = sources[order[2 * i]];
                    int h = order[2 * i + 1];
                    // Hundredths of a second and whole metres.
                    if (field == 0) values[i] = Cs(source.HitTimes[h] - shift);
                    else if (field == 1) values[i] = Mathf.RoundToInt(source.HitPositions[h].x);
                    else if (field == 2) values[i] = Mathf.RoundToInt(source.HitPositions[h].y);
                    else if (field == 3) values[i] = Mathf.RoundToInt(source.HitPositions[h].z);
                    else values[i] = Mathf.RoundToInt(source.HitRadii[h]);
                }
                if (field == 4) Channel(values, total);
                else DeltaChannel(values, total);
            }
        }

        /// <summary>
        /// The bullets or hits in the range, as (source, index) pairs in time order. Each source's are in time order already,
        /// so it merges them, taking the lower source on a tie like a stable sort would.
        /// </summary>
        private int[] MergeOrder(TV_BulletSource[] sources, int total, float shift, float end, bool bullets)
        {
            int sourceCount = sources.Length;
            var next = new int[sourceCount];
            var order = new int[2 * total];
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

        #region EVENTS

        private string PilotAt(int vehicle, float time)
        {
            string pilot = _srcVehiclePilots[vehicle];
            float[] times = _srcEventTimes;
            int[] kinds = _srcEventKinds;
            int[] vehicles = _srcEventVehicles;
            string[] texts = _srcEventTexts;
            for (int e = 0; e < _srcEventCount; e++)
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

            UInt(_startCount + inRange);
            int lastTime = 0;
            for (int i = 0; i < _startCount; i++) lastTime = WriteEvent(startEvents[i], startTimes[i], shift, lastTime);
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
            Int(ms - lastTime);
            UInt(_srcEventKinds[e]);
            Int(_srcEventVehicles[e]);
            Int(_srcEventOthers[e]);
            Text(_srcEventTexts[e]);
            return ms;
        }

        #endregion // EVENTS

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

        #region BITS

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

        /// <summary>Blocks of 16 values: a 6-bit width from 0 to 32, then each value zigzagged at that width.</summary>
        private void Channel(int[] values, int count)
        {
            for (int start = 0; start < count; start += _BLOCK)
            {
                int end = start + _BLOCK < count ? start + _BLOCK : count;
                uint widest = 0;
                for (int i = start; i < end; i++) widest |= Zigzag(values[i]);
                int width = 0;
                while (width < 32 && (widest >> width) != 0) width++;
                Bits((uint)width, _WIDTH_BITS);
                for (int i = start; i < end; i++) Bits(Zigzag(values[i]), width);
            }
        }

        /// <summary>Each value as its difference from the one before. Writes the differences over the values.</summary>
        private void DeltaChannel(int[] values, int count)
        {
            for (int i = count - 1; i > 0; i--) values[i] -= values[i - 1];
            Channel(values, count);
        }

        /// <summary>Each value as its difference from a straight line through the two before it. Leaves the values as they were.</summary>
        private void PredictedChannel(int[] values, int count)
        {
            int[] residuals = Scratch2(count);
            for (int i = 0; i < count; i++)
                residuals[i] = values[i] - (i >= 2 ? 2 * values[i - 1] - values[i - 2] : i == 1 ? values[0] : 0);
            Channel(residuals, count);
        }

        private int[] _scratch2 = new int[0];

        private int[] Scratch(int count)
        {
            if (_scratch.Length < count) _scratch = new int[count];
            return _scratch;
        }

        private int[] Scratch2(int count)
        {
            if (_scratch2.Length < count) _scratch2 = new int[count];
            return _scratch2;
        }

        private static uint Zigzag(int value) => (uint)((value << 1) ^ (value >> 31));

        #endregion // BITS

        #region UNITS

        private static int Ms(float seconds) => Mathf.RoundToInt(seconds * 1000f);
        private static int Cs(float seconds) => Mathf.RoundToInt(seconds * 100f);
        private static int Dm(float metres) => Mathf.RoundToInt(metres * 10f);
        private static int Mm(float units) => Mathf.RoundToInt(units * 1000f);

        #endregion // UNITS
    }
}
