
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

        private bool _isLive; // Capturing only to be watched.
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
            if (_allocatedVehicles != vehicleDescriptors.Length) AllocateFrames();
            _spare = null;

            _isLive = true;
            StartCapture();
        }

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
            _rotations = (Quaternion[])packed[i++];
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
