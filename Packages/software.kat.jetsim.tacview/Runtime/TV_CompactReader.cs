
using System;
using UdonSharp;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Reads a compact recording into the same arrays TV_Recorder keeps, with every vehicle rebuilt on the full frame grid.
    /// </summary>
    /// <remarks>
    /// Follows the converter's Compact class, the reference implementation. Frame data is indexed
    /// [frame * VehicleCount + vehicle], as in the recorder.
    /// </remarks>
    [AddComponentMenu("/")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_CompactReader : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        private const int _VERSION = 2; // 2 added the length and who recorded it. Version 1 still reads.
        private const float _ROTATION_SCALE = 256f;
        private const int _BLOCK = 16;
        private const int _WIDTH_BITS = 6;
        private const int _CHANNELS = 8;

        private byte[] _data;
        private int _position; // In bytes.
        private ulong _bits;
        private int _bitCount;
        private bool _failed;

        private int[] _residuals = new int[0];
        private int[][] _channels = new int[0][];
        private int[] _kept = new int[0];
        private int _keptCount;
        private int[] _times = new int[0];
        private int _weaponIndex = -1; // The next weapon to read, or -1 before the weapons.
        private const int _WEAPON_CHANNELS = 7;
        private const int _WEAPON_BOMB = 1;
        private const float _DRAG_SCALE = 100000f;
        private const float _STEP_SCALE = 1000000f;

        // Decoding runs in slices over several frames. This is where it's got to.
        private const float _STEP_MILLISECONDS = 2f;
        private const int _SEGMENTS_PER_CHECK = 8;
        private System.Diagnostics.Stopwatch _watch;
        private bool _decoding;
        private int _vehicle;
        private int _segment; // -1 while the vehicle's channels are still to read.
        private UdonSharpBehaviour _listener;
        private string _doneEvent;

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
        private Vector3 _gravity;

        private int _vehicleCount;
        private string[] _vehicleNames = new string[0];
        private string[] _vehicleObjectTypes = new string[0];
        private string[] _vehicleColors = new string[0];
        private string[] _vehicleCallsigns = new string[0];
        private string[] _vehiclePilots = new string[0];

        private int _frameCount;
        private float[] _frameTimes = new float[0];
        private Vector3[] _positions = new Vector3[0];
        private Quaternion[] _rotations = new Quaternion[0];
        private float[] _speeds = new float[0];
        private bool[] _frameKept = new bool[0];

        private int _bulletCount;
        private float[] _bulletSampleTimes = new float[0];
        private float[] _bulletSpawnTimes = new float[0];
        private float[] _bulletDeathTimes = new float[0];
        private uint[] _bulletIds = new uint[0];
        private Vector3[] _bulletPositions = new Vector3[0];
        private Vector3[] _bulletVelocities = new Vector3[0];
        private float[] _bulletGravityScales = new float[0];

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

        /// <summary>Reads a compact recording in one go. Returns false if it isn't one, or is from a newer version, or ends early.</summary>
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
                if (!_decoding || _vehicleCount == 0) return 1f;
                float within = _segment < 0 || _keptCount < 2 ? 0f : (float)_segment / (_keptCount - 1);
                return Mathf.Clamp01((_vehicle + within) / _vehicleCount);
            }
        }

        /// <summary>Reads everything up to the vehicles' frames. Returns false if that fails.</summary>
        private bool Begin(byte[] data)
        {
            _data = data;
            _position = 0;
            _bits = 0;
            _bitCount = 0;
            _failed = false;
            _hasRecording = false;
            if (_watch == null) _watch = new System.Diagnostics.Stopwatch();

            if (!Header()) return false;
            _referenceLatitude = _peekReferenceLatitude;
            _referenceLongitude = _peekReferenceLongitude;
            _seaLevel = _peekSeaLevel;
            _startUtc = _peekStartUtc;
            _length = _peekLength;
            _gravity = _peekGravity;
            _recordedBy = _peekRecordedBy;

            int n = UInt();
            if (_failed || n > _data.Length) return false;
            _vehicleCount = n;
            _vehicleNames = new string[n];
            _vehicleObjectTypes = new string[n];
            _vehicleColors = new string[n];
            _vehicleCallsigns = new string[n];
            _vehiclePilots = new string[n];
            for (int v = 0; v < n; v++)
            {
                _vehicleNames[v] = Text();
                _vehicleObjectTypes[v] = Text();
                _vehicleColors[v] = Text();
                _vehicleCallsigns[v] = Text();
                _vehiclePilots[v] = Text();
            }

            int frameCount = UInt();
            if (_failed || frameCount > 8 * _data.Length) return false;
            _frameCount = frameCount;
            if (_times.Length < frameCount)
            {
                _times = new int[frameCount];
                _kept = new int[frameCount];
                _channels = new int[_CHANNELS][];
                for (int c = 0; c < _CHANNELS; c++) _channels[c] = new int[frameCount];
            }
            PredictedChannel(_times, frameCount);
            if (_failed) return false;
            _frameTimes = new float[frameCount];
            for (int f = 0; f < frameCount; f++) _frameTimes[f] = _times[f] / 100f; // Hundredths of a second.

            _positions = new Vector3[frameCount * n];
            _rotations = new Quaternion[frameCount * n];
            _speeds = new float[frameCount * n];
            _frameKept = new bool[frameCount * n];
            _vehicle = 0;
            _segment = -1;
            _weaponIndex = -1;
            _trackCount = 0;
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
            if (version < 1 || version > _VERSION) return false;

            _peekReferenceLatitude = Int() / 1e7;
            _peekReferenceLongitude = Int() / 1e7;
            _peekSeaLevel = Int() / 1000f;
            long startMs = UInt() * 1000L + UInt();
            _peekStartUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(startMs);
            _peekLength = version >= 2 ? UInt() / 100f : 0f;
            _peekGravity = new Vector3(Int() / 1000f, Int() / 1000f, Int() / 1000f);
            _peekRecordedBy = version >= 2 ? Text() : "";
            return !_failed;
        }

        /// <summary>
        /// Reads only the header of a compact recording, for a list of saved ones: PeekedStartUtc, PeekedLength and
        /// PeekedRecordedBy. It leaves the decoded recording alone, but can't run while one is decoding. Version 1 has no
        /// length or name.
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
            while (_vehicle < _vehicleCount)
            {
                if (_segment < 0) ReadVehicle();
                else
                {
                    // A few segments between clock checks, since one segment is cheap.
                    for (int i = 0; i < _SEGMENTS_PER_CHECK && _segment >= 0; i++) RebuildSegment();
                }
                if (_failed)
                {
                    _decoding = false;
                    return true;
                }
                if (budgeted && _watch.Elapsed.TotalMilliseconds > _STEP_MILLISECONDS) return false;
            }

            if (_weaponIndex < 0)
            {
                ReadBullets();
                ReadHits();
                ReadEvents();
                BeginWeapons();
                if (budgeted && _watch.Elapsed.TotalMilliseconds > _STEP_MILLISECONDS && !_failed) return false;
            }

            while (_weaponIndex < _trackCount && !_failed)
            {
                ReadWeapon(_weaponIndex++);
                if (budgeted && _watch.Elapsed.TotalMilliseconds > _STEP_MILLISECONDS) return false;
            }

            _decoding = false;
            _hasRecording = !_failed;
            return true;
        }

        private void BeginWeapons()
        {
            int count = UInt();
            if (_failed || count > _data.Length)
            {
                _failed = true;
                return;
            }
            _trackCount = count;
            _trackKinds = new int[count];
            _trackNames = new string[count];
            _trackLaunchers = new int[count];
            _trackStarts = new float[count];
            _trackEnds = new float[count];
            _trackExploded = new bool[count];
            _trackEndPositions = new Vector3[count];
            _trackReleaseTimes = new float[count];
            _trackReleasePositions = new Vector3[count];
            _trackReleaseVelocities = new Vector3[count];
            _trackDrags = new float[count];
            _trackFixedSteps = new float[count];
            _trackSampleStarts = new int[count];
            _trackSampleCounts = new int[count];
            _weaponSampleCount = 0;
            _weaponIndex = 0;
        }

        /// <summary>One weapon: a bomb's release, or a guided one's samples rebuilt on all its sample times, as Compact.ReadWeapons does.</summary>
        private void ReadWeapon(int t)
        {
            int kind = UInt();
            _trackKinds[t] = kind;
            _trackLaunchers[t] = Int();
            _trackNames[t] = Text();
            int start = Int();
            _trackStarts[t] = start / 100f;
            _trackEnds[t] = (start + UInt()) / 100f;
            _trackExploded[t] = UInt() != 0;
            _trackEndPositions[t] = new Vector3(Int(), Int(), Int());
            _trackSampleStarts[t] = _weaponSampleCount;
            _trackSampleCounts[t] = 0;

            if (kind == _WEAPON_BOMB)
            {
                _trackReleaseTimes[t] = Int() / 100f;
                _trackReleasePositions[t] = new Vector3(Int(), Int(), Int());
                _trackReleaseVelocities[t] = new Vector3(Int(), Int(), Int()) / 10f;
                _trackDrags[t] = UInt() / _DRAG_SCALE;
                _trackFixedSteps[t] = UInt() / _STEP_SCALE;
                return;
            }

            int count = UInt();
            if (_failed || count > 8 * _data.Length)
            {
                _failed = true;
                return;
            }
            if (_times.Length < count)
            {
                _times = new int[count];
                _kept = new int[count];
                _channels = new int[_CHANNELS][];
                for (int c = 0; c < _CHANNELS; c++) _channels[c] = new int[count];
            }
            PredictedChannel(_times, count);
            int keptCount = UInt();
            if (_failed || keptCount > count)
            {
                _failed = true;
                return;
            }
            Channel(_kept, keptCount);
            for (int k = 1; k < keptCount; k++) _kept[k] += _kept[k - 1] + 1;
            for (int c = 0; c < _WEAPON_CHANNELS; c++) PredictedChannel(_channels[c], keptCount);
            if (_failed || keptCount == 0) return;
            if (_kept[keptCount - 1] >= count)
            {
                _failed = true;
                return;
            }

            GrowWeaponSamples(_weaponSampleCount + count);
            int first = _weaponSampleCount;
            int last = keptCount - 1;
            for (int f = 0; f <= _kept[0]; f++) SetSample(first + f, t, _times[f], KeptPosition(0), KeptRotation(0));
            for (int k = 0; k < last; k++)
            {
                int before = k > 0 ? k - 1 : 0;
                int after = k + 2 < last ? k + 2 : last;
                int f0 = _kept[k];
                int f1 = _kept[k + 1];
                int t0 = _times[f0];
                int t1 = _times[f1];
                float length = t1 - t0;
                Vector3 p0 = KeptPosition(k);
                Vector3 p1 = KeptPosition(k + 1);
                Vector3 m0 = Tangent(KeptPosition(before), p1, _times[_kept[before]], t1, length);
                Vector3 m1 = Tangent(p0, KeptPosition(after), t0, _times[_kept[after]], length);
                Quaternion q0 = KeptRotation(k);
                Quaternion q1 = KeptRotation(k + 1);
                for (int f = f0 + 1; f < f1; f++)
                {
                    float s = length > 0f ? (_times[f] - t0) / length : 0f;
                    SetSample(first + f, t, _times[f], Hermite(p0, p1, m0, m1, s), Quaternion.Slerp(q0, q1, s));
                }
                SetSample(first + f1, t, _times[f1], p1, q1);
            }
            for (int f = _kept[last] + 1; f < count; f++) SetSample(first + f, t, _times[f], KeptPosition(last), KeptRotation(last));

            _weaponSampleCount += count;
            _trackSampleCounts[t] = count;
        }

        private void SetSample(int i, int track, int time, Vector3 position, Quaternion rotation)
        {
            _weaponSampleTimes[i] = time / 100f;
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
            System.Array.Copy(_weaponSampleTimes, times, _weaponSampleCount);
            System.Array.Copy(_weaponSampleTracks, tracks, _weaponSampleCount);
            System.Array.Copy(_weaponSamplePositions, positions, _weaponSampleCount);
            System.Array.Copy(_weaponSampleRotations, rotations, _weaponSampleCount);
            _weaponSampleTimes = times;
            _weaponSampleTracks = tracks;
            _weaponSamplePositions = positions;
            _weaponSampleRotations = rotations;
        }

        /// <summary>Reads one vehicle's kept frames and their values, and fills the frames before the first kept one.</summary>
        private void ReadVehicle()
        {
            int keptCount = UInt();
            if (_failed || keptCount > _frameCount || (keptCount == 0 && _frameCount > 0))
            {
                _failed = true;
                return;
            }
            _keptCount = keptCount;
            Channel(_kept, keptCount);
            for (int k = 1; k < keptCount; k++) _kept[k] += _kept[k - 1] + 1;
            for (int c = 0; c < _CHANNELS; c++) PredictedChannel(_channels[c], keptCount);
            if (_failed) return;
            if (keptCount == 0)
            {
                _vehicle++; // No frames at all.
                return;
            }
            if (_kept[keptCount - 1] >= _frameCount)
            {
                _failed = true;
                return;
            }

            int n = _vehicleCount;
            for (int k = 0; k < keptCount; k++) _frameKept[_kept[k] * n + _vehicle] = true;
            Vector3 position = KeptPosition(0);
            Quaternion rotation = KeptRotation(0);
            for (int f = 0; f <= _kept[0]; f++) SetFrame(f * n + _vehicle, position, rotation, _channels[7][0]);
            _segment = 0;
        }

        /// <summary>
        /// Rebuilds the frames after kept frame k up to the next kept one, the way TV_Player plays a frame pair: a Hermite
        /// curve with Catmull-Rom tangents from the kept frames on either side, a slerp between rotations, and a straight
        /// line for speed. After the last kept frame, the frames hold, and the next vehicle is up.
        /// </summary>
        private void RebuildSegment()
        {
            int n = _vehicleCount;
            int vehicle = _vehicle;
            int last = _keptCount - 1;
            int k = _segment;
            int[] speeds = _channels[7];

            if (k >= last)
            {
                Vector3 lastPosition = KeptPosition(last);
                Quaternion lastRotation = KeptRotation(last);
                for (int f = _kept[last] + 1; f < _frameCount; f++) SetFrame(f * n + vehicle, lastPosition, lastRotation, speeds[last]);
                _vehicle++;
                _segment = -1;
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
            Vector3 m0 = Tangent(KeptPosition(before), p1, _times[_kept[before]], t1, length);
            Vector3 m1 = Tangent(p0, KeptPosition(after), t0, _times[_kept[after]], length);
            Quaternion q0 = KeptRotation(k);
            Quaternion q1 = KeptRotation(k + 1);
            float speed0 = speeds[k];
            float speed1 = speeds[k + 1];
            for (int f = f0 + 1; f < f1; f++)
            {
                float s = length > 0f ? (_times[f] - t0) / length : 0f;
                SetFrame(f * n + vehicle, Hermite(p0, p1, m0, m1, s), Quaternion.Slerp(q0, q1, s), speed0 + (speed1 - speed0) * s);
            }
            SetFrame(f1 * n + vehicle, p1, q1, speed1);
            _segment++;
        }

        private Vector3 KeptPosition(int k) => new Vector3(_channels[0][k], _channels[1][k], _channels[2][k]);

        private Quaternion KeptRotation(int k) => Quaternion.Normalize(new Quaternion(_channels[3][k], _channels[4][k], _channels[5][k], _channels[6][k]));

        private void SetFrame(int slot, Vector3 position, Quaternion rotation, float speed)
        {
            _positions[slot] = position;
            _rotations[slot] = rotation;
            _speeds[slot] = speed;
        }

        private void ReadBullets()
        {
            int count = UInt();
            if (_failed) return;
            _bulletCount = count;
            _bulletSampleTimes = new float[count];
            _bulletSpawnTimes = new float[count];
            _bulletDeathTimes = new float[count];
            _bulletIds = new uint[count];
            _bulletPositions = new Vector3[count];
            _bulletVelocities = new Vector3[count];
            _bulletGravityScales = new float[count];

            int[] values = Residuals(count);
            DeltaChannel(values, count);
            for (int i = 0; i < count; i++) _bulletSampleTimes[i] = values[i] / 1000f;
            Channel(values, count);
            for (int i = 0; i < count; i++) _bulletSpawnTimes[i] = _bulletSampleTimes[i] - values[i] / 100f;
            Channel(values, count);
            for (int i = 0; i < count; i++) _bulletDeathTimes[i] = _bulletSampleTimes[i] + values[i] / 100f;
            for (int i = 0; i < count; i++) _bulletIds[i] = (uint)i; // Not stored. Repeats are already gone, so order is enough.

            for (int vectors = 0; vectors < 2; vectors++)
            {
                int[] x = Axis(0, count), y = Axis(1, count), z = Axis(2, count);
                DeltaChannel(x, count);
                DeltaChannel(y, count);
                DeltaChannel(z, count);
                Vector3[] target = vectors == 0 ? _bulletPositions : _bulletVelocities;
                for (int i = 0; i < count; i++) target[i] = new Vector3(x[i], y[i], z[i]);
            }
            DeltaChannel(values, count);
            for (int i = 0; i < count; i++) _bulletGravityScales[i] = values[i] / 1000f;
        }

        private void ReadHits()
        {
            int count = UInt();
            if (_failed) return;
            _hitCount = count;
            _hitTimes = new float[count];
            _hitPositions = new Vector3[count];
            _hitRadii = new float[count];

            int[] values = Residuals(count);
            DeltaChannel(values, count);
            for (int i = 0; i < count; i++) _hitTimes[i] = values[i] / 100f;
            int[] x = Axis(0, count), y = Axis(1, count), z = Axis(2, count);
            DeltaChannel(x, count);
            DeltaChannel(y, count);
            DeltaChannel(z, count);
            for (int i = 0; i < count; i++) _hitPositions[i] = new Vector3(x[i], y[i], z[i]);
            Channel(values, count);
            for (int i = 0; i < count; i++) _hitRadii[i] = values[i];
        }

        private void ReadEvents()
        {
            int count = UInt();
            if (_failed) return;
            _eventCount = count;
            _eventTimes = new float[count];
            _eventKinds = new int[count];
            _eventVehicles = new int[count];
            _eventOthers = new int[count];
            _eventTexts = new string[count];
            int time = 0;
            for (int i = 0; i < count; i++)
            {
                time += Int();
                _eventTimes[i] = time / 1000f;
                _eventKinds[i] = UInt();
                _eventVehicles[i] = Int();
                _eventOthers[i] = Int();
                _eventTexts[i] = Text();
            }
        }

        private int[][] _axes = new int[3][] { new int[0], new int[0], new int[0] };

        private int[] Axis(int axis, int count)
        {
            if (_axes[axis].Length < count) _axes[axis] = new int[count];
            return _axes[axis];
        }

        private int[] Residuals(int count)
        {
            if (_residuals.Length < count) _residuals = new int[count];
            return _residuals;
        }

        #endregion // DECODING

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

        #region BITS

        /// <summary>Reads a value of up to 32 bits, lowest first. Past the end it reads zeros and marks the read as failed.</summary>
        private uint Bits(int width)
        {
            if (width == 0) return 0u;
            while (_bitCount < width)
            {
                if (_position < _data.Length) _bits |= (ulong)_data[_position] << _bitCount;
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
            uint value = 0u;
            for (int shift = 0; shift < 35; shift += 7)
            {
                uint group = Bits(8);
                value |= (group & 127u) << shift;
                if ((group & 128u) == 0u || _failed) return (int)value;
            }
            _failed = true;
            return 0;
        }

        private int Int() => Unzigzag((uint)UInt());

        private string Text()
        {
            int length = UInt();
            if (_failed || length > _data.Length) return "";
            var utf8 = new byte[length];
            for (int i = 0; i < length; i++) utf8[i] = (byte)Bits(8);
            return System.Text.Encoding.UTF8.GetString(utf8);
        }

        private void Channel(int[] values, int count)
        {
            for (int start = 0; start < count; start += _BLOCK)
            {
                int width = (int)Bits(_WIDTH_BITS);
                int end = start + _BLOCK < count ? start + _BLOCK : count;
                for (int i = start; i < end; i++) values[i] = Unzigzag(Bits(width));
            }
        }

        private void DeltaChannel(int[] values, int count)
        {
            Channel(values, count);
            for (int i = 1; i < count; i++) values[i] += values[i - 1];
        }

        private void PredictedChannel(int[] values, int count)
        {
            Channel(values, count);
            for (int i = 0; i < count; i++) values[i] += i >= 2 ? 2 * values[i - 1] - values[i - 2] : i == 1 ? values[0] : 0;
        }

        private static int Unzigzag(uint value) => (int)(value >> 1) ^ -(int)(value & 1u);

        #endregion // BITS

        #region READING

        // The decoded recording, laid out like TV_Recorder's read API. Public, not internal: U# can miss exporting another
        // behaviour's internal property getters, and then reads silently return defaults.

        public bool HasRecording => _hasRecording;
        public double ReferenceLatitude => _referenceLatitude;
        public double ReferenceLongitude => _referenceLongitude;
        public float SeaLevel => _seaLevel;
        public DateTime StartUtc => _startUtc;
        /// <summary>From the header: how long the recording is, in seconds. 0 for version 1.</summary>
        public float Length => _length;
        /// <summary>The display name of the player who recorded it. Empty for version 1.</summary>
        public string RecordedBy => _recordedBy;
        public DateTime PeekedStartUtc => _peekStartUtc;
        public float PeekedLength => _peekLength;
        public string PeekedRecordedBy => _peekRecordedBy;
        /// <summary>Whether each vehicle's frame was kept, rather than rebuilt, by frame times vehicle count plus vehicle.</summary>
        public bool[] FrameKept => _frameKept;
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
        public int BulletCount => _bulletCount;
        public float[] BulletSampleTimes => _bulletSampleTimes;
        public float[] BulletSpawnTimes => _bulletSpawnTimes;
        public float[] BulletDeathTimes => _bulletDeathTimes;
        public uint[] BulletIds => _bulletIds;
        public Vector3[] BulletPositions => _bulletPositions;
        public Vector3[] BulletVelocities => _bulletVelocities;
        public float[] BulletGravityScales => _bulletGravityScales;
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
