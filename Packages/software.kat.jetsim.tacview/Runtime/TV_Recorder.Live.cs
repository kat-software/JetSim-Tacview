
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// For watching the combat live on a table, the recorder captures without recording. It needs arrays of its own then,
    /// so the last recording, which may not be saved, is set aside until it's over: every array the capture writes to is
    /// swapped for another, and swapped back before anything reads the last recording or a new one starts.
    /// While recording, the table watches the recording itself.
    /// </remarks>
    public partial class TV_Recorder
    {
        #region LIVE

        private const float _LIVE_ROOM = 1.5f; // The buffer, of what's kept.
        private const float _BULLET_LIFE = 10f; // Seconds. Bullets sampled this long before the oldest frame may still fly.

        private const double _GO_ON_WITHIN = 10d; // Seconds after a recording stops that live goes on from it, as an export can hold it up.

        private bool _isLive; // Capturing only to be watched.
        private double _stoppedAt = double.NegativeInfinity; // When the last recording stopped.
        private System.DateTime _liveStartUtc;
        private string _liveBy = "";
        private int _capture; // Counts up whenever a capture starts over, so a table knows to load it again.
        private int _watchers;
        private object[] _kept; // The last recording, while live.
        private object[] _spare; // The live capture's arrays, between times.

        /// <summary>Recording, or capturing to be watched.</summary>
        private bool IsCapturing => _isRecording || _isLive;

        /// <summary>How many frames the last recording has, live or not.</summary>
        private int KeptFrames => _isLive ? (int)_kept[0] : _frameCount;

        private float KeptSeconds()
        {
            int frames = KeptFrames;
            if (frames == 0) return 0f;
            return _isLive ? ((float[])_kept[1])[frames - 1] : _frameTimes[frames - 1];
        }

        /// <summary>One more table, or one less, watches live.</summary>
        /// <remarks>Called by TV_Player.</remarks>
        internal void _Watch(int tables)
        {
            _watchers += tables;
            if (_watchers <= 0) _StopLive();
        }

        /// <summary>Which capture is going on, or 0 if none is.</summary>
        /// <remarks>Called by TV_Player.</remarks>
        internal int _GetCapture() => IsCapturing ? _capture : 0;

        /// <remarks>Called by TV_Player.</remarks>
        internal double _GetCaptureStart() => _recordingStartTime;

        /// <remarks>Called by TV_Player.</remarks>
        internal float _GetFrameSeconds() => _secondsPerFrame;

        /// <summary>Starts capturing to be watched. It does nothing while the last recording is being read, so call it until there's a capture.</summary>
        /// <remarks>Called by TV_Player.</remarks>
        internal void _StartLive()
        {
            if (IsCapturing || _isExporting || (compactWriter_Singleton && compactWriter_Singleton.IsEncoding)) return;

            _kept = PackRecording();
            foreach (TV_BulletSource source in bulletSources) source._KeepRecording();
            if (_spare != null) UnpackRecording(_spare);
            else
            {
                MakeLiveArrays();
                _allocatedVehicles = -1;
            }
            if (_allocatedVehicles != vehicleDescriptors.Length) AllocateFrames(liveBufferMinutes * _LIVE_ROOM);
            _spare = null;

            _isLive = true;
            // Right after a recording that was being watched, the buffer goes on from its end, so it can still be gone back in.
            bool goOn = Time.timeAsDouble - _stoppedAt < _GO_ON_WITHIN && (int)_kept[0] > 1 && (int)_kept[16] == _vehicleCount;
            if (goOn)
            {
                CopyEnd(_kept, 0f, false);
                _liveStartUtc = _recordingStartUtc;
                _liveBy = _recordedBy;
            }
            else
            {
                _liveStartUtc = System.DateTime.UtcNow;
                VRC.SDKBase.VRCPlayerApi local = VRC.SDKBase.Networking.LocalPlayer;
                _liveBy = VRC.SDKBase.Utilities.IsValid(local) ? local.displayName : "";
            }
            _stoppedAt = double.NegativeInfinity;
            StartCapture(goOn);
        }

        /// <summary>
        /// The last liveBufferMinutes of another capture, into the arrays, its times moved by a shift: the frames, then what
        /// happened, as when the buffer drops its oldest part. The bullet sources do the same with theirs: the one set aside,
        /// or the spare.
        /// </summary>
        private void CopyEnd(object[] recording, float shift, bool fromSpare)
        {
            int frames = (int)recording[0];
            int n = _vehicleCount;
            int keep = Mathf.Min(frames, Mathf.Min(Mathf.CeilToInt(liveBufferMinutes * 60f * framesPerSecond), _maxFrames - 1));
            int cut = frames - keep;
            float[] times = (float[])recording[1];
            float cutTime = times[cut];
            System.Array.Copy(times, cut, _frameTimes, 0, keep);
            if (shift != 0f)
                for (int i = 0; i < keep; i++) _frameTimes[i] += shift;
            cutTime += shift;
            int from = cut * n;
            int slots = keep * n;
            System.Array.Copy((Vector3[])recording[2], from, _positions, 0, slots);
            System.Array.Copy((Vector4[])recording[3], from, _rotations, 0, slots);
            System.Array.Copy((float[])recording[4], from, _speeds, 0, slots);
            System.Array.Copy((float[])recording[5], from, _verticalGs, 0, slots);
            System.Array.Copy((float[])recording[6], from, _throttles, 0, slots);
            System.Array.Copy((float[])recording[7], from, _healths, 0, slots);
            System.Array.Copy((float[])recording[8], from, _fuels, 0, slots);
            _frameCount = keep;
            System.Array.Copy((float[])recording[14], _lastTelemetry, _lastTelemetry.Length);
            System.Array.Copy((bool[])recording[30], _vehicleActive, n);

            KeepChanges((int)recording[9], (int[])recording[10], (int[])recording[11], (int[])recording[12], (float[])recording[13], cut);

            // All of them, then the old ones go.
            int events = (int)recording[33];
            while (_eventTimes.Length < events) GrowEvents();
            System.Array.Copy((float[])recording[34], _eventTimes, events);
            System.Array.Copy((int[])recording[35], _eventKinds, events);
            System.Array.Copy((int[])recording[36], _eventVehicles, events);
            System.Array.Copy((int[])recording[37], _eventOthers, events);
            System.Array.Copy((string[])recording[38], _eventTexts, events);
            _eventCount = events;
            if (shift != 0f)
                for (int e = 0; e < events; e++) _eventTimes[e] += shift;
            DropOldEvents(cutTime);

            int tracks = (int)recording[39];
            while (_trackKinds.Length < tracks) GrowTracks();
            System.Array.Copy((int[])recording[40], _trackKinds, tracks);
            System.Array.Copy((string[])recording[41], _trackNames, tracks);
            System.Array.Copy((int[])recording[42], _trackLaunchers, tracks);
            System.Array.Copy((float[])recording[43], _trackStarts, tracks);
            System.Array.Copy((float[])recording[44], _trackEnds, tracks);
            System.Array.Copy((bool[])recording[45], _trackExploded, tracks);
            System.Array.Copy((Vector3[])recording[46], _trackEndPositions, tracks);
            System.Array.Copy((float[])recording[47], _trackReleaseTimes, tracks);
            System.Array.Copy((Vector3[])recording[48], _trackReleasePositions, tracks);
            System.Array.Copy((Vector3[])recording[49], _trackReleaseVelocities, tracks);
            System.Array.Copy((float[])recording[50], _trackDrags, tracks);
            System.Array.Copy((float[])recording[51], _trackFixedSteps, tracks);
            _trackCount = tracks;
            if (shift != 0f)
                for (int t = 0; t < tracks; t++)
                {
                    _trackStarts[t] += shift;
                    if (_trackEnds[t] >= 0f) _trackEnds[t] += shift;
                    _trackReleaseTimes[t] += shift;
                }
            int samples = (int)recording[52];
            while (_weaponSampleTimes.Length < samples) GrowWeaponSamples();
            System.Array.Copy((float[])recording[53], _weaponSampleTimes, samples);
            System.Array.Copy((int[])recording[54], _weaponSampleTracks, samples);
            System.Array.Copy((Vector3[])recording[55], _weaponSamplePositions, samples);
            System.Array.Copy((Quaternion[])recording[56], _weaponSampleRotations, samples);
            _weaponSampleCount = samples;
            if (shift != 0f)
                for (int s = 0; s < samples; s++) _weaponSampleTimes[s] += shift;
            _flyingCount = 0;
            DropOldWeapons(cutTime);

            foreach (TV_BulletSource source in bulletSources) source._CopyEnd(cutTime - _BULLET_LIFE, shift, fromSpare);
        }

        /// <summary>
        /// Drops the frames before the last liveBufferMinutes, with what happened then. What a vehicle was at that point,
        /// its pilot, whether it was there and whether it was destroyed, is kept as the last event of each before it. Times
        /// stay as they were, so the frames start later than 0. Tables load it again.
        /// </summary>
        private void DropOldest()
        {
            int keep = Mathf.Min(Mathf.CeilToInt(liveBufferMinutes * 60f * framesPerSecond), _frameCount - 1);
            int cut = _frameCount - keep;
            if (cut <= 0) return;
            float cutTime = _frameTimes[cut];
            int n = _vehicleCount;
            System.Array.Copy(_frameTimes, cut, _frameTimes, 0, keep);
            int from = cut * n;
            int slots = keep * n;
            System.Array.Copy(_positions, from, _positions, 0, slots);
            System.Array.Copy(_rotations, from, _rotations, 0, slots);
            System.Array.Copy(_speeds, from, _speeds, 0, slots);
            System.Array.Copy(_verticalGs, from, _verticalGs, 0, slots);
            System.Array.Copy(_throttles, from, _throttles, 0, slots);
            System.Array.Copy(_healths, from, _healths, 0, slots);
            System.Array.Copy(_fuels, from, _fuels, 0, slots);
            _frameCount = keep;

            KeepChanges(_changeCount, _changeFrames, _changeVehicles, _changeIndices, _changeValues, cut);

            DropOldEvents(cutTime);
            DropOldWeapons(cutTime);
            foreach (TV_BulletSource source in bulletSources) source._DropBefore(cutTime - _BULLET_LIFE);
            _capture++;
        }

        /// <summary>
        /// The telemetry changes from a cut frame on, into the change arrays, moved to start at frame 0. Each value a vehicle
        /// had at the cut goes first, at frame 0: it's only known from its change before the cut, and the next change only
        /// comes when it changes again, which may be never.
        /// </summary>
        /// <remarks>Internal so the Udon tests in Tests/Udon~ can call it.</remarks>
        internal void KeepChanges(int changes, int[] frames, int[] vehicles, int[] indices, float[] values, int cut)
        {
            int per = TV_VehicleRecorder._TELEMETRY_COUNT;
            int slots = _vehicleCount * per;
            var lastBefore = new int[slots];
            for (int s = 0; s < slots; s++) lastBefore[s] = -1;
            int first = 0;
            while (first < changes && frames[first] < cut)
            {
                int slot = vehicles[first] * per + indices[first];
                if (slot >= 0 && slot < slots) lastBefore[slot] = first;
                first++;
            }
            if (frames == _changeFrames)
            {
                // Written over as it's read, from the start.
                frames = (int[])frames.Clone();
                vehicles = (int[])vehicles.Clone();
                indices = (int[])indices.Clone();
                values = (float[])values.Clone();
            }

            _changeCount = 0;
            for (int s = 0; s < slots; s++)
            {
                int i = lastBefore[s];
                if (i >= 0) AddChangeAt(0, vehicles[i], indices[i], values[i]);
            }
            for (int i = first; i < changes; i++) AddChangeAt(frames[i] - cut, vehicles[i], indices[i], values[i]);
        }

        private void DropOldEvents(float cutTime)
        {
            int n = _vehicleCount;
            var lastPilot = new int[n];
            var lastPresence = new int[n];
            var lastLife = new int[n];
            for (int v = 0; v < n; v++)
            {
                lastPilot[v] = -1;
                lastPresence[v] = -1;
                lastLife[v] = -1;
            }
            int count = _eventCount;
            int old = 0;
            while (old < count && _eventTimes[old] < cutTime)
            {
                int v = _eventVehicles[old];
                int kind = _eventKinds[old];
                if (v >= 0 && v < n)
                {
                    if (kind == _EVENT_PILOT) lastPilot[v] = old;
                    else if (kind == _EVENT_LEFT || kind == _EVENT_RETURNED) lastPresence[v] = old;
                    else if (kind == _EVENT_DESTROYED || kind == _EVENT_RESPAWNED) lastLife[v] = old;
                }
                old++;
            }
            int kept = 0;
            for (int e = 0; e < count; e++)
            {
                if (e < old)
                {
                    int v = _eventVehicles[e];
                    if (v < 0 || v >= n || (lastPilot[v] != e && lastPresence[v] != e && lastLife[v] != e)) continue;
                }
                _eventTimes[kept] = _eventTimes[e];
                _eventKinds[kept] = _eventKinds[e];
                _eventVehicles[kept] = _eventVehicles[e];
                _eventOthers[kept] = _eventOthers[e];
                _eventTexts[kept] = _eventTexts[e];
                kept++;
            }
            _eventCount = kept;
        }

        /// <summary>The weapons that ended before it, and their samples.</summary>
        private void DropOldWeapons(float cutTime)
        {
            int first = 0;
            while (first < _trackCount && _trackEnds[first] >= 0f && _trackEnds[first] < cutTime) first++;
            if (first == 0) return;
            int keep = _trackCount - first;
            System.Array.Copy(_trackKinds, first, _trackKinds, 0, keep);
            System.Array.Copy(_trackNames, first, _trackNames, 0, keep);
            System.Array.Copy(_trackLaunchers, first, _trackLaunchers, 0, keep);
            System.Array.Copy(_trackStarts, first, _trackStarts, 0, keep);
            System.Array.Copy(_trackEnds, first, _trackEnds, 0, keep);
            System.Array.Copy(_trackExploded, first, _trackExploded, 0, keep);
            System.Array.Copy(_trackEndPositions, first, _trackEndPositions, 0, keep);
            System.Array.Copy(_trackReleaseTimes, first, _trackReleaseTimes, 0, keep);
            System.Array.Copy(_trackReleasePositions, first, _trackReleasePositions, 0, keep);
            System.Array.Copy(_trackReleaseVelocities, first, _trackReleaseVelocities, 0, keep);
            System.Array.Copy(_trackDrags, first, _trackDrags, 0, keep);
            System.Array.Copy(_trackFixedSteps, first, _trackFixedSteps, 0, keep);
            _trackCount = keep;
            for (int i = 0; i < _flyingCount; i++) _flyingTracks[i] -= first;

            int kept = 0;
            for (int s = 0; s < _weaponSampleCount; s++)
            {
                int track = _weaponSampleTracks[s];
                if (track < first) continue;
                _weaponSampleTimes[kept] = _weaponSampleTimes[s];
                _weaponSampleTracks[kept] = track - first;
                _weaponSamplePositions[kept] = _weaponSamplePositions[s];
                _weaponSampleRotations[kept] = _weaponSampleRotations[s];
                kept++;
            }
            _weaponSampleCount = kept;
        }

        /// <summary>Whether the table watching live reads a capture that isn't the recording, which clips are taken from.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal bool _IsLive() => _isLive;

        /// <summary>Puts the last recording back.</summary>
        /// <remarks>Called by TV_Player and TV_CompactWriter before they read it.</remarks>
        internal void _StopLive()
        {
            if (!_isLive) return;
            StopCapture();
            _isLive = false;
            _spare = PackRecording();
            UnpackRecording(_kept);
            _kept = null;
            foreach (TV_BulletSource source in bulletSources) source._RestoreRecording();
        }

        /// <summary>The ones that grow, so the last recording's aren't written over.</summary>
        private void MakeLiveArrays()
        {
            _changeFrames = new int[_INITIAL_CHANGE_CAPACITY];
            _changeVehicles = new int[_INITIAL_CHANGE_CAPACITY];
            _changeIndices = new int[_INITIAL_CHANGE_CAPACITY];
            _changeValues = new float[_INITIAL_CHANGE_CAPACITY];
            _eventTimes = new float[_INITIAL_EVENT_CAPACITY];
            _eventKinds = new int[_INITIAL_EVENT_CAPACITY];
            _eventVehicles = new int[_INITIAL_EVENT_CAPACITY];
            _eventOthers = new int[_INITIAL_EVENT_CAPACITY];
            _eventTexts = new string[_INITIAL_EVENT_CAPACITY];
            _trackKinds = new int[_INITIAL_TRACK_CAPACITY];
            _trackNames = new string[_INITIAL_TRACK_CAPACITY];
            _trackLaunchers = new int[_INITIAL_TRACK_CAPACITY];
            _trackStarts = new float[_INITIAL_TRACK_CAPACITY];
            _trackEnds = new float[_INITIAL_TRACK_CAPACITY];
            _trackExploded = new bool[_INITIAL_TRACK_CAPACITY];
            _trackEndPositions = new Vector3[_INITIAL_TRACK_CAPACITY];
            _trackReleaseTimes = new float[_INITIAL_TRACK_CAPACITY];
            _trackReleasePositions = new Vector3[_INITIAL_TRACK_CAPACITY];
            _trackReleaseVelocities = new Vector3[_INITIAL_TRACK_CAPACITY];
            _trackDrags = new float[_INITIAL_TRACK_CAPACITY];
            _trackFixedSteps = new float[_INITIAL_TRACK_CAPACITY];
            _weaponSampleTimes = new float[_INITIAL_WEAPON_SAMPLE_CAPACITY];
            _weaponSampleTracks = new int[_INITIAL_WEAPON_SAMPLE_CAPACITY];
            _weaponSamplePositions = new Vector3[_INITIAL_WEAPON_SAMPLE_CAPACITY];
            _weaponSampleRotations = new Quaternion[_INITIAL_WEAPON_SAMPLE_CAPACITY];
        }

        /// <summary>Everything a capture writes to, in the order UnpackRecording has it. The frames come first, for KeptFrames.</summary>
        private object[] PackRecording()
        {
            return new object[]
            {
                _frameCount, _frameTimes, _positions, _rotations, _speeds, _verticalGs, _throttles, _healths, _fuels,
                _changeCount, _changeFrames, _changeVehicles, _changeIndices, _changeValues, _lastTelemetry, _unknownTelemetry,
                _vehicleCount, _allocatedVehicles, _maxFrames, _vehicleNames, _vehicleObjectTypes, _vehicleColors, _vehicleCallsigns, _vehiclePilots,
                _vehicleRegistrations, _vehicleGroups, _vehicleCoalitions, _vehicleCountries, _vehicleFullFuels, _vehicleCentres,
                _vehicleActive, _vehiclePhysics, _vehicleBodies,
                _eventCount, _eventTimes, _eventKinds, _eventVehicles, _eventOthers, _eventTexts,
                _trackCount, _trackKinds, _trackNames, _trackLaunchers, _trackStarts, _trackEnds, _trackExploded, _trackEndPositions,
                _trackReleaseTimes, _trackReleasePositions, _trackReleaseVelocities, _trackDrags, _trackFixedSteps,
                _weaponSampleCount, _weaponSampleTimes, _weaponSampleTracks, _weaponSamplePositions, _weaponSampleRotations,
            };
        }

        private void UnpackRecording(object[] packed)
        {
            int i = 0;
            _frameCount = (int)packed[i++];
            _frameTimes = (float[])packed[i++];
            _positions = (Vector3[])packed[i++];
            _rotations = (Vector4[])packed[i++];
            _speeds = (float[])packed[i++];
            _verticalGs = (float[])packed[i++];
            _throttles = (float[])packed[i++];
            _healths = (float[])packed[i++];
            _fuels = (float[])packed[i++];
            _changeCount = (int)packed[i++];
            _changeFrames = (int[])packed[i++];
            _changeVehicles = (int[])packed[i++];
            _changeIndices = (int[])packed[i++];
            _changeValues = (float[])packed[i++];
            _lastTelemetry = (float[])packed[i++];
            _unknownTelemetry = (float[])packed[i++];
            _vehicleCount = (int)packed[i++];
            _allocatedVehicles = (int)packed[i++];
            _maxFrames = (int)packed[i++];
            _vehicleNames = (string[])packed[i++];
            _vehicleObjectTypes = (string[])packed[i++];
            _vehicleColors = (string[])packed[i++];
            _vehicleCallsigns = (string[])packed[i++];
            _vehiclePilots = (string[])packed[i++];
            _vehicleRegistrations = (string[])packed[i++];
            _vehicleGroups = (string[])packed[i++];
            _vehicleCoalitions = (string[])packed[i++];
            _vehicleCountries = (string[])packed[i++];
            _vehicleFullFuels = (float[])packed[i++];
            _vehicleCentres = (Vector3[])packed[i++];
            _vehicleActive = (bool[])packed[i++];
            _vehiclePhysics = (bool[])packed[i++];
            _vehicleBodies = (Rigidbody[])packed[i++];
            _eventCount = (int)packed[i++];
            _eventTimes = (float[])packed[i++];
            _eventKinds = (int[])packed[i++];
            _eventVehicles = (int[])packed[i++];
            _eventOthers = (int[])packed[i++];
            _eventTexts = (string[])packed[i++];
            _trackCount = (int)packed[i++];
            _trackKinds = (int[])packed[i++];
            _trackNames = (string[])packed[i++];
            _trackLaunchers = (int[])packed[i++];
            _trackStarts = (float[])packed[i++];
            _trackEnds = (float[])packed[i++];
            _trackExploded = (bool[])packed[i++];
            _trackEndPositions = (Vector3[])packed[i++];
            _trackReleaseTimes = (float[])packed[i++];
            _trackReleasePositions = (Vector3[])packed[i++];
            _trackReleaseVelocities = (Vector3[])packed[i++];
            _trackDrags = (float[])packed[i++];
            _trackFixedSteps = (float[])packed[i++];
            _weaponSampleCount = (int)packed[i++];
            _weaponSampleTimes = (float[])packed[i++];
            _weaponSampleTracks = (int[])packed[i++];
            _weaponSamplePositions = (Vector3[])packed[i++];
            _weaponSampleRotations = (Quaternion[])packed[i];
        }

        #endregion // LIVE
    }
}
