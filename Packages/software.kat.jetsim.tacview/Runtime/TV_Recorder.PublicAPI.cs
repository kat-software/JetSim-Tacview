
using JetBrains.Annotations;

using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    public partial class TV_Recorder
    {
        [PublicAPI]
        public bool IsRecording => _isRecording;

        /// <summary>How long the recording is, or the last one was.</summary>
        [PublicAPI]
        public float RecordingSeconds => _isRecording ? Now() : KeptSeconds();

        /// <summary>How long a recording can be. It stops by itself then.</summary>
        [PublicAPI]
        public float MaxRecordingSeconds => maxRecordingMinutes * 60f;

        /// <summary>Whether the last recording hasn't been saved or exported, so starting a new one would lose it.</summary>
        [PublicAPI]
        public bool HasUnsavedRecording => _unsaved;

        [PublicAPI]
        public bool IsExporting => _isExporting;

        /// <summary>How far the export to the log has got, from 0 to 1, for a progress bar. 1 while it isn't exporting.</summary>
        [PublicAPI]
        public float ExportProgress => _isExporting && _chunkTotal > 0 ? Mathf.Clamp01((float)_chunkIndex / _chunkTotal) : 1f;

        /// <summary>Whether a new recording can start now: not recording, exporting, or encoding the last one to share it.</summary>
        [PublicAPI]
        public bool CanStartRecording => !_isRecording && !_isExporting && !(compactWriter_Singleton && compactWriter_Singleton.IsEncoding);

        /// <summary>
        /// Starts recording every registered vehicle and bullet source. Does nothing while the last recording is still
        /// exporting, or still being encoded to play for everyone.
        /// </summary>
        [PublicAPI]
        public void StartNewRecording() => StartNewRecording_Internal();

        /// <summary>Stops recording. It stays in memory until the next one starts, to preview, share or export.</summary>
        [PublicAPI]
        public void StopRecording() => StopRecording_Internal();

        /// <summary>
        /// Writes the last recording to the log over the next frames, for the converter to turn into a Tacview file. The
        /// converter cuts it to the trim times, at full rate. Returns false while recording or exporting.
        /// </summary>
        /// <param name="trimStart">Seconds since the recording started. 0 for the start.</param>
        /// <param name="trimEnd">Seconds since the recording started. Past the end for the end.</param>
        [PublicAPI]
        public bool ExportLastRecording(float trimStart, float trimEnd) => ExportLastRecording_Internal(trimStart, trimEnd);

        /// <summary>
        /// Writes a compact recording, such as the shared one, to the log over the next frames, one log line a frame.
        /// Returns false while exporting.
        /// </summary>
        /// <param name="recordingId">Names the recording in the log, such as its start time as yyyyMMdd'T'HHmmss'Z'.</param>
        [PublicAPI]
        public bool ExportCompact(byte[] data, string recordingId) => ExportCompact_Internal(data, recordingId);

        /// <summary>Adds a vehicle that wasn't in the scene on build. It joins from the next recording on.</summary>
        [PublicAPI]
        public void RegisterVehicle(TV_VehicleRecorder vehicle) => RegisterVehicle_Internal(vehicle);

        /// <summary>Removes a vehicle. Ignored while recording, since the recording's slots are fixed.</summary>
        [PublicAPI]
        public void UnregisterVehicle(TV_VehicleRecorder vehicle) => UnregisterVehicle_Internal(vehicle);

        /// <summary>Someone else is flying the vehicle now. An empty name means nobody is.</summary>
        [PublicAPI]
        public void RecordPilot(TV_VehicleRecorder vehicle, string pilot) => AddVehicleEvent(_EVENT_PILOT, vehicle, null, pilot);

        /// <param name="killer">The vehicle that shot it down, or null.</param>
        /// <param name="killerPilot">Who flew the killer, or an empty string.</param>
        [PublicAPI]
        public void RecordDestroyed(TV_VehicleRecorder vehicle, TV_VehicleRecorder killer, string killerPilot) => AddVehicleEvent(_EVENT_DESTROYED, vehicle, killer, killerPilot);

        /// <summary>The vehicle is back after being destroyed. Until then the replay keeps it hidden.</summary>
        [PublicAPI]
        public void RecordRespawned(TV_VehicleRecorder vehicle) => AddVehicleEvent(_EVENT_RESPAWNED, vehicle, null, "");

        [PublicAPI]
        public void RecordTakeOff(TV_VehicleRecorder vehicle) => AddVehicleEvent(_EVENT_TAKEOFF, vehicle, null, "");

        [PublicAPI]
        public void RecordLanding(TV_VehicleRecorder vehicle) => AddVehicleEvent(_EVENT_LANDING, vehicle, null, "");

        /// <summary>The vehicle dropped flares.</summary>
        /// <param name="count">How many at once.</param>
        [PublicAPI]
        public void RecordFlares(TV_VehicleRecorder vehicle, int count) => AddCountermeasures(_EVENT_FLARES, vehicle, count);

        /// <summary>The vehicle dropped chaff.</summary>
        /// <param name="count">How many bundles at once.</param>
        [PublicAPI]
        public void RecordChaff(TV_VehicleRecorder vehicle, int count) => AddCountermeasures(_EVENT_CHAFF, vehicle, count);

        /// <summary>A weapon hit the vehicle and did damage.</summary>
        /// <param name="attacker">The vehicle that fired it, or null.</param>
        [PublicAPI]
        public void RecordHit(TV_VehicleRecorder vehicle, TV_VehicleRecorder attacker) => AddVehicleEvent(_EVENT_HIT, vehicle, attacker, "");

        #region READING

        // For TV_Player and other readers of the last recording. The arrays are the recorder's own, so don't change them,
        // and read the counts again after the next recording starts, because it writes over the same arrays. While the local
        // player watches live, these are the live capture's.
        // Frame data is indexed [frame * VehicleCount + vehicle]. Positions have the floating origin offset removed.

        /// <summary>Whether there's a recording to read: one in progress, or the last one.</summary>
        [PublicAPI]
        public bool HasRecording => KeptFrames > 0;

        [PublicAPI]
        public string RecordingId => _recordingId;

        [PublicAPI]
        public int VehicleCount => _vehicleCount;

        /// <summary>Frames recorded so far. It keeps growing while recording.</summary>
        [PublicAPI]
        public int FrameCount => _frameCount;

        /// <summary>Seconds since the recording started, per frame.</summary>
        [PublicAPI]
        public float[] FrameTimes => _frameTimes;

        [PublicAPI]
        public Vector3[] Positions => _positions;

        [PublicAPI]
        public Quaternion[] Rotations => _rotations;

        /// <summary>True airspeed in m/s.</summary>
        [PublicAPI]
        public float[] Speeds => _speeds;

        /// <summary>In g, up through the cockpit, or NaN where it isn't known.</summary>
        [PublicAPI]
        public float[] VerticalGs => _verticalGs;

        /// <summary>From 0 to 1, or NaN where it isn't known.</summary>
        [PublicAPI]
        public float[] Healths => _healths;

        /// <summary>Of a full tank, from 0 to 1, or NaN where it isn't known.</summary>
        [PublicAPI]
        public float[] Fuels => _fuels;

        /// <summary>What each vehicle's full tank weighs in kg, or 0.</summary>
        [PublicAPI]
        public float[] VehicleFullFuels => _vehicleFullFuels;

        /// <summary>Each vehicle's recorded point from its model's pivot, in metres along its own axes.</summary>
        [PublicAPI]
        public Vector3[] VehicleCentres => _vehicleCentres;

        [PublicAPI]
        public string[] VehicleNames => _vehicleNames;

        [PublicAPI]
        public string[] VehicleCallsigns => _vehicleCallsigns;

        /// <summary>Who flew each vehicle when the recording started. Later changes are pilot events.</summary>
        [PublicAPI]
        public string[] VehiclePilots => _vehiclePilots;

        [PublicAPI]
        public int EventCount => _eventCount;

        [PublicAPI]
        public float[] EventTimes => _eventTimes;

        /// <summary>0 pilot, 1 destroyed, 2 take-off, 3 landing, 4 the vehicle turned off, 5 it turned back on, 6 respawned, 7 flares, 8 chaff, 9 hit.</summary>
        [PublicAPI]
        public int[] EventKinds => _eventKinds;

        [PublicAPI]
        public int[] EventVehicles => _eventVehicles;

        /// <summary>The killer's vehicle for destroyed events, the attacker's for hits, how many for flares and chaff, otherwise -1.</summary>
        [PublicAPI]
        public int[] EventOthers => _eventOthers;

        [PublicAPI]
        public string[] EventTexts => _eventTexts;

        [PublicAPI]
        public TV_BulletSource[] BulletSources => bulletSources;

        // Missiles and bombs: one track per flight, indexed [track]. Guided weapons' samples are indexed [sample], in time order.

        [PublicAPI]
        public int TrackCount => _trackCount;

        /// <summary>0 guided, 1 bomb.</summary>
        [PublicAPI]
        public int[] TrackKinds => _trackKinds;

        [PublicAPI]
        public string[] TrackNames => _trackNames;

        /// <summary>The launching vehicle's slot, or -1.</summary>
        [PublicAPI]
        public int[] TrackLaunchers => _trackLaunchers;

        [PublicAPI]
        public float[] TrackStarts => _trackStarts;

        /// <summary>When the flight ended, or -1 while it still flies.</summary>
        [PublicAPI]
        public float[] TrackEnds => _trackEnds;

        [PublicAPI]
        public bool[] TrackExploded => _trackExploded;

        [PublicAPI]
        public Vector3[] TrackEndPositions => _trackEndPositions;

        /// <summary>A bomb's release: when, where, how fast, its drag and the fixed timestep it fell with.</summary>
        [PublicAPI]
        public float[] TrackReleaseTimes => _trackReleaseTimes;

        [PublicAPI]
        public Vector3[] TrackReleasePositions => _trackReleasePositions;

        [PublicAPI]
        public Vector3[] TrackReleaseVelocities => _trackReleaseVelocities;

        [PublicAPI]
        public float[] TrackDrags => _trackDrags;

        [PublicAPI]
        public float[] TrackFixedSteps => _trackFixedSteps;

        [PublicAPI]
        public int WeaponSampleCount => _weaponSampleCount;

        [PublicAPI]
        public float[] WeaponSampleTimes => _weaponSampleTimes;

        [PublicAPI]
        public int[] WeaponSampleTracks => _weaponSampleTracks;

        [PublicAPI]
        public Vector3[] WeaponSamplePositions => _weaponSamplePositions;

        [PublicAPI]
        public Quaternion[] WeaponSampleRotations => _weaponSampleRotations;

        [PublicAPI]
        public double ReferenceLatitude => referenceLatitude;

        [PublicAPI]
        public double ReferenceLongitude => referenceLongitude;

        /// <summary>The world height of Tacview's sea level, in metres.</summary>
        [PublicAPI]
        public float SeaLevel => seaLevel;

        /// <summary>When the recording started, in UTC.</summary>
        [PublicAPI]
        public System.DateTime StartUtc => _isLive ? _liveStartUtc : _recordingStartUtc;
        /// <summary>The display name of the player who made the last recording.</summary>
        public string RecordedBy => _isLive ? _liveBy : _recordedBy;

        [PublicAPI]
        public string[] VehicleObjectTypes => _vehicleObjectTypes;

        [PublicAPI]
        public string[] VehicleColors => _vehicleColors;

        #endregion // READING
    }
}
