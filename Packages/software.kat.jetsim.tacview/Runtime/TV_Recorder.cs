
using System;
using System.Globalization;

using UnityEngine;

using UdonSharp;
using VRC.SDKBase;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Records vehicles and bullets into plain arrays, then writes the recording to the log in chunks when it stops.
    /// The JetSim Tacview converter in the package repo's Tools folder turns those log lines into an ACMI file.
    /// </summary>
    [Singleton]
    [AddComponentMenu("/")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class TV_Recorder : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, FindObjectsOfType] private TV_VehicleRecorder[] vehicleDescriptors;
        [SerializeField, HideInInspector, FindObjectsOfType] private TV_BulletSource[] bulletSources;
        [SerializeField, HideInInspector, FindObjectsOfType] private TV_PlaybackControls[] playbackControls;
        [SerializeField, HideInInspector, FindObjectsOfType] private TV_RecordingPanel[] recordingPanels;
        [SerializeField, HideInInspector] private TV_CompactWriter compactWriter_Singleton; // Only in worlds that share recordings.
        [SerializeField, HideInInspector] private Transform[] vehicleTransforms;
        [SerializeField, HideInInspector] private Transform[] vehicleCentres;
        [SerializeField, HideInInspector] private Vector3[] vehicleCentreOffsets;

        [RunOnBuild(1001)] // After field automation
        private void RunOnBuild()
        {
            int descriptorCount = vehicleDescriptors.Length;
            vehicleTransforms = new Transform[descriptorCount];
            vehicleCentres = new Transform[descriptorCount];
            vehicleCentreOffsets = new Vector3[descriptorCount];
            for (int i = 0; i < descriptorCount; i++)
            {
                vehicleTransforms[i] = vehicleDescriptors[i].TrackedTransform;
                vehicleCentres[i] = vehicleDescriptors[i].Centre;
                vehicleCentreOffsets[i] = CentreOffset(vehicleTransforms[i], vehicleCentres[i]);
            }
        }

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Header("Settings")]
        [SerializeField] private float framesPerSecond = 4f;
        [Tooltip("The recording stops on its own once it gets this long.")]
        [SerializeField] private float maxRecordingMinutes = 30f;

        [Header("World")]
        [Tooltip("Latitude of the world origin in degrees. Positive is north.")]
        [SerializeField] private double referenceLatitude;
        [Tooltip("Longitude of the world origin in degrees. Positive is east.")]
        [SerializeField] private double referenceLongitude;
        [Tooltip("World height of sea level in meters. Match it to the sea level your flight system uses for altitude.")]
        [SerializeField] private float seaLevel = -10f;
        [Tooltip("A transform that stays where the world origin started, like the anchor on a floating origin manager. Positions are recorded relative to it, so a recording doesn't jump when the origin moves. Leave it empty if the world never moves.")]
        [SerializeField] private Transform originAnchor;

        [Header("Live")]
        [Tooltip("How far back a table watching live can go, while nobody's recording. It keeps up to half again as much, and drops the oldest part when that's full.")]
        [SerializeField] private float liveBufferMinutes = 10f;

        [Header("Tacview")]
        [Tooltip("The title of every recording, like the world's name.")]
        [SerializeField] private string title = "";
        [Tooltip("Comments on every recording.")]
        [SerializeField] private string comments = "";

        private float _secondsPerFrame;
        private float _recordingTimer;

        // A frame is taken on a physics step, at its time. Vehicles that scripts move are between two places then: where they
        // were after the last rendered frame, and where they are after this one, when the frame is finished.
        private bool _framePending;
        private float _pendingTime;
        private float _lastRenderTime; // When scripts last finished moving things.
        private Rigidbody[] _vehicleBodies; // Each tracked transform's, or null.
        private bool[] _vehiclePhysics; // Whether physics moved it, as of the pending frame.
        private bool _isRecording;
        private bool _unsaved; // The last recording hasn't been saved or exported.
        private double _recordingStartTime; // A float would be 4 ms coarse after 9 hours in the instance, which is a metre of flight.
        private DateTime _recordingStartUtc;
        private string _recordedBy = "";
        private string _recordingId;

        private int _vehicleCount;
        private int _maxFrames;
        private int _frameCount;
        // Made when the first recording starts, so a world where nobody records pays nothing for them.
        private float[] _frameTimes = new float[0];
        private Vector3[] _positions = new Vector3[0]; // [frame * _vehicleCount + vehicle]
        private Vector4[] _rotations = new Vector4[0]; // Quaternions, as vectors so trails can copy them into a mesh.
        private float[] _speeds = new float[0];
        private float[] _verticalGs = new float[0]; // Only for the export, like the rest of the telemetry. NaN where it isn't known.
        private float[] _throttles = new float[0];
        private float[] _healths = new float[0]; // 0 to 1, like the fuel. In the compact format too.
        private float[] _fuels = new float[0];
        private float[] _vehicleFullFuels = new float[0]; // In kg.
        private Vector3[] _vehicleCentres = new Vector3[0]; // From the tracked transform's pivot, along its axes, in metres.

        // What changes now and then, as changes.
        private const int _INITIAL_CHANGE_CAPACITY = 256;
        private int _changeCount;
        private int[] _changeFrames = new int[_INITIAL_CHANGE_CAPACITY];
        private int[] _changeVehicles = new int[_INITIAL_CHANGE_CAPACITY];
        private int[] _changeIndices = new int[_INITIAL_CHANGE_CAPACITY];
        private float[] _changeValues = new float[_INITIAL_CHANGE_CAPACITY];
        private float[] _lastTelemetry; // [vehicle * _TELEMETRY_COUNT + index]
        private readonly float[] _telemetry = new float[TV_VehicleRecorder._TELEMETRY_COUNT];
        private float[] _unknownTelemetry; // All NaN.
        /// <summary>How much each has to change by to count, by index.</summary>
        private readonly float[] _telemetryThresholds = { 0f, 0f, 0f, 0.01f, 0.01f, 0.01f, 0.02f, 0.01f, 0.01f, 0.001f, 0.001f };

        private const float _JUMP = 100f; // Metres in one rendered frame that are a teleport.

        private string[] _vehicleRegistrations;
        private string[] _vehicleGroups;
        private string[] _vehicleCoalitions;
        private string[] _vehicleCountries;

        private string[] _vehicleNames;
        private string[] _vehicleObjectTypes;
        private string[] _vehicleColors;
        private string[] _vehicleCallsigns;
        private string[] _vehiclePilots;
        private bool[] _vehicleActive; // Whether each tracked object was active at the last capture.
        private int _allocatedVehicles = -1; // How many vehicles the frame arrays were made for.

        // Vehicle events: pilot changes, kills, take-offs and landings.
        private const int _EVENT_PILOT = 0;
        private const int _EVENT_DESTROYED = 1;
        private const int _EVENT_TAKEOFF = 2;
        private const int _EVENT_LANDING = 3;
        private const int _EVENT_LEFT = 4; // The vehicle's object turned off, so it leaves Tacview.
        private const int _EVENT_RETURNED = 5;
        private const int _EVENT_RESPAWNED = 6; // Back after being destroyed.
        private const int _EVENT_FLARES = 7; // How many goes where the killer does.
        private const int _EVENT_CHAFF = 8;
        private const int _EVENT_HIT = 9; // By the vehicle where the killer goes, or -1.
        private const int _INITIAL_EVENT_CAPACITY = 64;

        private int _eventCount;
        private float[] _eventTimes = new float[_INITIAL_EVENT_CAPACITY];
        private int[] _eventKinds = new int[_INITIAL_EVENT_CAPACITY];
        private int[] _eventVehicles = new int[_INITIAL_EVENT_CAPACITY];
        private int[] _eventOthers = new int[_INITIAL_EVENT_CAPACITY]; // The killer's slot, or -1. How many, for flares and chaff.
        private string[] _eventTexts = new string[_INITIAL_EVENT_CAPACITY];

        private TV_PlaybackControls _shownTable; // The table whose replay is on view. Only one's is.

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

        private void OnValidate()
        {
            framesPerSecond = Mathf.Clamp(framesPerSecond, 0.1f, 60f);
            maxRecordingMinutes = Mathf.Clamp(maxRecordingMinutes, 0.1f, 240f);
            liveBufferMinutes = Mathf.Clamp(liveBufferMinutes, 0.5f, 60f);
        }

        #endregion // FIELD VALIDATION

        ////////////////

        #region UNITY

        // Off until there's something to do, which unregisters its Update, FixedUpdate and PostLateUpdate. Calls and
        // events from other behaviours still reach it.
        private void Start() => enabled = IsCapturing || _isExporting;

        private void Update()
        {
            if (_isExporting)
            {
                if (_compactText != null) CompactExportStep();
                else ExportStep();
            }
            if (!IsCapturing)
            {
                if (!_isExporting) enabled = false;
                return;
            }
            if (_flyingCount > 0) WeaponStep();
        }

        private void FixedUpdate()
        {
            if (!IsCapturing) return;
            if (_flyingCount > 0) WeaponPhysicsStep();

            _recordingTimer += Time.fixedDeltaTime;
            if (_recordingTimer < _secondsPerFrame || _framePending) return;
            _recordingTimer -= _secondsPerFrame;
            // It has room for a lead-in from live as well, so it can't stop by being full first.
            if (_isRecording && Now() > maxRecordingMinutes * 60f)
            {
                StopRecording_Internal();
                return;
            }
            if (_isLive && _frameCount == _maxFrames)
            {
                // Full: the oldest part goes, unless a clip of it is being encoded, when this frame waits.
                if (compactWriter_Singleton && compactWriter_Singleton.IsEncoding) return;
                DropOldest();
            }
            BeginFrame();
        }

        public override void PostLateUpdate()
        {
            if (!IsCapturing) return;
            float now = Now();
            if (_framePending) FinishFrame(now);
            if (_flyingCount > 0) WeaponRenderStep(now);
            _lastRenderTime = now;
        }

        #endregion // UNITY

        #region RECORDING

        private void StartNewRecording_Internal()
        {
            if (_isExporting || _isRecording) return;
            // A new recording would write over the arrays the writer is still reading, and the share would be lost.
            if (compactWriter_Singleton && compactWriter_Singleton.IsEncoding) return;

            // The tables that watch live go on with the recording, which starts with what they could go back in, before 0.
            bool watched = _isLive && _watchers > 0;
            double liveStart = _recordingStartTime;
            _StopLive();
            // Nothing's made before the first recording, and vehicles may have been registered since. With room for that.
            if (_allocatedVehicles != vehicleDescriptors.Length) AllocateFrames(maxRecordingMinutes + liveBufferMinutes);

            _isRecording = true;
            _unsaved = false;
            _recordingStartUtc = DateTime.UtcNow;
            VRCPlayerApi local = Networking.LocalPlayer;
            _recordedBy = Utilities.IsValid(local) ? local.displayName : "";
            _recordingId = _recordingStartUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            if (watched && _spare != null && (int)_spare[0] > 1 && (int)_spare[16] == _vehicleCount)
            {
                double now = Time.timeAsDouble;
                CopyEnd(_spare, (float)(liveStart - now), true);
                _recordingStartTime = now;
                StartCapture(true);
                // The recording's own first frame, at 0, where everything that reads it starts.
                BeginFrame();
                _pendingTime = 0f;
                FinishFrame(0f);
            }
            else StartCapture(false);

            // A new recording writes over the arrays a preview of the last one reads.
            foreach (TV_PlaybackControls controls in playbackControls)
                controls._OnRecordingStarted();
            UpdatePanels();
        }

        /// <summary>Starts over, for a recording or to be watched live.</summary>
        /// <param name="goOn">Going on from what's in the arrays already, at the same times, rather than from nothing.</param>
        private void StartCapture(bool goOn)
        {
            _capture++;
            enabled = true;
            _recordingTimer = 0f;
            _framePending = false;
            if (!goOn)
            {
                _frameCount = 0;
                _eventCount = 0;
                _changeCount = 0;
                int telemetrySlots = _lastTelemetry.Length;
                for (int i = 0; i < telemetrySlots; i++) _lastTelemetry[i] = float.NaN;
                ResetWeapons();
                _recordingStartTime = Time.timeAsDouble;
            }
            _lastRenderTime = Now();

            // The static info only needs to be stored once per recording.
            for (int i = 0; i < _vehicleCount; i++)
            {
                TV_VehicleRecorder descriptor = vehicleDescriptors[i];
                _vehicleNames[i] = descriptor.VehicleType;
                _vehicleObjectTypes[i] = descriptor.ObjectType;
                _vehicleColors[i] = descriptor.ColorName;
                _vehicleCallsigns[i] = descriptor.Callsign;
                _vehiclePilots[i] = descriptor.PilotName;
                _vehicleRegistrations[i] = descriptor.Registration;
                _vehicleGroups[i] = descriptor.Group;
                _vehicleCoalitions[i] = descriptor.Coalition;
                _vehicleCountries[i] = descriptor.Country;
                _vehicleFullFuels[i] = descriptor.FullFuelKilograms;
                _vehicleCentres[i] = vehicleCentreOffsets[i];
                descriptor._SetRecordingIndex(i);

                // A vehicle that's turned off at the start isn't in the recording until it turns on. Going on, the next
                // frame sees what changed.
                if (goOn) continue;
                _vehicleActive[i] = vehicleTransforms[i].gameObject.activeInHierarchy;
                if (!_vehicleActive[i]) AddEvent(_EVENT_LEFT, i, -1, "", 0f);
            }

            foreach (TV_BulletSource source in bulletSources)
                source._StartRecording(_recordingStartTime, originAnchor, goOn);

            // The first frame, where everything is now. Going on, the next one comes on time, from a physics step.
            if (goOn) return;
            BeginFrame();
            _pendingTime = 0f;
            FinishFrame(0f);
        }

        private void StopRecording_Internal()
        {
            if (!_isRecording) return;

            StopCapture();
            _isRecording = false;
            _unsaved = true;
            _stoppedAt = Time.timeAsDouble;

            foreach (TV_PlaybackControls controls in playbackControls)
                controls._OnRecordingStopped();
            UpdatePanels();
        }

        private void StopCapture()
        {
            EndAllFlights();
            _framePending = false;
            foreach (TV_BulletSource source in bulletSources)
                source._StopRecording();
            for (int i = 0; i < _vehicleCount; i++)
                vehicleDescriptors[i]._SetRecordingIndex(-1);
        }

        private void UpdatePanels()
        {
            foreach (TV_RecordingPanel panel in recordingPanels) panel._OnRecorderChanged();
        }

        /// <remarks>Called by TV_SavedRecordings once the last recording is in a save slot.</remarks>
        internal void _MarkSaved()
        {
            _unsaved = false;
            UpdatePanels();
            // The tables' Save and Export follow it too.
            foreach (TV_PlaybackControls controls in playbackControls)
                controls._OnRecordingSaved();
        }

        /// <summary>
        /// Where everything is on a physics step. A body that physics moves here is exactly where it is at the step's time;
        /// its transform has no interpolation or extrapolation in it during a step. Everything else is still where scripts
        /// left it after the last rendered frame.
        /// </summary>
        private void BeginFrame()
        {
            if (_frameCount == _maxFrames)
            {
                StopRecording_Internal();
                return;
            }

            Vector3 originOffset = GetOriginOffset();
            int slot = _frameCount * _vehicleCount;
            _framePending = true;
            _pendingTime = (float)(Time.fixedTimeAsDouble - _recordingStartTime);

            for (int i = 0; i < _vehicleCount; i++)
            {
                _positions[slot] = vehicleCentres[i].position - originOffset;
                Quaternion turn = vehicleTransforms[i].rotation;
                _rotations[slot] = new Vector4(turn.x, turn.y, turn.z, turn.w);
                // Others' vehicles can have physics on too, but their position is synced and set by scripts.
                Rigidbody body = _vehicleBodies[i];
                _vehiclePhysics[i] = body && !body.isKinematic && Networking.IsOwner(body.gameObject);
                slot++;
            }
        }

        /// <summary>Finishes the pending frame once scripts have moved everything for this rendered frame.</summary>
        private void FinishFrame(float now)
        {
            _framePending = false;
            Vector3 originOffset = GetOriginOffset();
            int slot = _frameCount * _vehicleCount;
            _frameTimes[_frameCount] = _pendingTime;
            float span = now - _lastRenderTime;
            float blend = span > 0f ? Mathf.Clamp01((_pendingTime - _lastRenderTime) / span) : 1f;

            for (int i = 0; i < _vehicleCount; i++)
            {
                Transform tracked = vehicleTransforms[i];

                // Without this, a turned off vehicle would sit at its last position for the rest of the recording.
                bool active = tracked.gameObject.activeInHierarchy;
                if (active != _vehicleActive[i])
                {
                    _vehicleActive[i] = active;
                    AddEvent(active ? _EVENT_RETURNED : _EVENT_LEFT, i, -1, "", _pendingTime);
                }

                if (!_vehiclePhysics[i])
                {
                    // Not across a respawn or a teleport, which would put it somewhere it never was.
                    Vector3 here = vehicleCentres[i].position - originOffset;
                    bool jumped = (here - _positions[slot]).sqrMagnitude > _JUMP * _JUMP;
                    _positions[slot] = jumped ? here : Vector3.Lerp(_positions[slot], here, blend);
                    Vector4 was = _rotations[slot];
                    Quaternion turn = jumped ? tracked.rotation : Quaternion.Slerp(new Quaternion(was.x, was.y, was.z, was.w), tracked.rotation, blend);
                    _rotations[slot] = new Vector4(turn.x, turn.y, turn.z, turn.w);
                }
                _speeds[slot] = active ? vehicleDescriptors[i].GetTrueAirSpeed() : 0f;
                CaptureTelemetry(i, slot, active);
                slot++;
            }

            _frameCount++;
        }

        private float Now() => (float)(Time.timeAsDouble - _recordingStartTime);

        /// <summary>What Tacview can show besides the flight. It's only in the export, except health and fuel, which the compact format has too.</summary>
        private void CaptureTelemetry(int vehicle, int slot, bool active)
        {
            float[] values = _telemetry;
            Array.Copy(_unknownTelemetry, values, TV_VehicleRecorder._TELEMETRY_COUNT);
            if (active) vehicleDescriptors[vehicle].GetTelemetry(values);
            _verticalGs[slot] = values[TV_VehicleRecorder._TELEMETRY_VERTICAL_G];
            _throttles[slot] = values[TV_VehicleRecorder._TELEMETRY_THROTTLE];
            if (!active)
            {
                // It holds what it had.
                bool first = _frameCount == 0;
                _healths[slot] = first ? float.NaN : _healths[slot - _vehicleCount];
                _fuels[slot] = first ? float.NaN : _fuels[slot - _vehicleCount];
                return;
            }
            _healths[slot] = values[TV_VehicleRecorder._TELEMETRY_HEALTH];
            _fuels[slot] = values[TV_VehicleRecorder._TELEMETRY_FUEL];

            int last = vehicle * TV_VehicleRecorder._TELEMETRY_COUNT;
            for (int i = TV_VehicleRecorder._TELEMETRY_AFTERBURNER; i < TV_VehicleRecorder._TELEMETRY_COUNT; i++)
            {
                float value = values[i];
                float before = _lastTelemetry[last + i];
                bool unknown = float.IsNaN(value);
                if (unknown == float.IsNaN(before) && (unknown || Mathf.Abs(value - before) < _telemetryThresholds[i])) continue;
                _lastTelemetry[last + i] = value;
                AddChange(vehicle, i, value);
            }
        }

        private void AddChange(int vehicle, int index, float value) => AddChangeAt(_frameCount, vehicle, index, value);

        private void AddChangeAt(int frame, int vehicle, int index, float value)
        {
            if (_changeCount == _changeFrames.Length) GrowChanges();
            _changeFrames[_changeCount] = frame;
            _changeVehicles[_changeCount] = vehicle;
            _changeIndices[_changeCount] = index;
            _changeValues[_changeCount] = value;
            _changeCount++;
        }

        private void GrowChanges()
        {
            int capacity = _changeFrames.Length * 2;
            var frames = new int[capacity];
            var vehicles = new int[capacity];
            var indices = new int[capacity];
            var values = new float[capacity];
            _changeFrames.CopyTo(frames, 0);
            _changeVehicles.CopyTo(vehicles, 0);
            _changeIndices.CopyTo(indices, 0);
            _changeValues.CopyTo(values, 0);
            _changeFrames = frames;
            _changeVehicles = vehicles;
            _changeIndices = indices;
            _changeValues = values;
        }

        /// <summary>Where the starting world origin is right now. Subtracting it gives positions that don't jump when the origin moves.</summary>
        private Vector3 GetOriginOffset() => originAnchor ? originAnchor.position : Vector3.zero;

        /// <summary>Makes the frame arrays for the registered vehicles. They're sized for the longest recording up front, so recording never allocates.</summary>
        private void AllocateFrames(float minutes)
        {
            _secondsPerFrame = 1f / framesPerSecond;
            _vehicleCount = vehicleDescriptors.Length;
            _allocatedVehicles = _vehicleCount;
            _maxFrames = Mathf.CeilToInt(minutes * 60f * framesPerSecond) + 1;

            int slots = _maxFrames * _vehicleCount;
            _frameTimes = new float[_maxFrames];
            _positions = new Vector3[slots];
            _rotations = new Vector4[slots];
            _speeds = new float[slots];
            _verticalGs = new float[slots];
            _throttles = new float[slots];
            _healths = new float[slots];
            _fuels = new float[slots];
            _lastTelemetry = new float[_vehicleCount * TV_VehicleRecorder._TELEMETRY_COUNT];
            _unknownTelemetry = new float[TV_VehicleRecorder._TELEMETRY_COUNT];
            for (int i = 0; i < TV_VehicleRecorder._TELEMETRY_COUNT; i++) _unknownTelemetry[i] = float.NaN;

            _vehicleNames = new string[_vehicleCount];
            _vehicleObjectTypes = new string[_vehicleCount];
            _vehicleColors = new string[_vehicleCount];
            _vehicleCallsigns = new string[_vehicleCount];
            _vehiclePilots = new string[_vehicleCount];
            _vehicleRegistrations = new string[_vehicleCount];
            _vehicleGroups = new string[_vehicleCount];
            _vehicleCoalitions = new string[_vehicleCount];
            _vehicleCountries = new string[_vehicleCount];
            _vehicleFullFuels = new float[_vehicleCount];
            _vehicleCentres = new Vector3[_vehicleCount];
            _vehicleActive = new bool[_vehicleCount];
            _vehiclePhysics = new bool[_vehicleCount];
            _vehicleBodies = new Rigidbody[_vehicleCount];
            for (int i = 0; i < _vehicleCount; i++)
                _vehicleBodies[i] = vehicleTransforms[i].GetComponentInParent<Rigidbody>();
        }

        #endregion // RECORDING

        #region VEHICLES

        private void RegisterVehicle_Internal(TV_VehicleRecorder vehicle)
        {
            if (!vehicle) return;
            foreach (TV_VehicleRecorder registered in vehicleDescriptors)
                if (registered == vehicle) return;

            int count = vehicleDescriptors.Length;
            var descriptors = new TV_VehicleRecorder[count + 1];
            var transforms = new Transform[count + 1];
            var centres = new Transform[count + 1];
            var offsets = new Vector3[count + 1];
            vehicleDescriptors.CopyTo(descriptors, 0);
            vehicleTransforms.CopyTo(transforms, 0);
            vehicleCentres.CopyTo(centres, 0);
            vehicleCentreOffsets.CopyTo(offsets, 0);
            descriptors[count] = vehicle;
            transforms[count] = vehicle.TrackedTransform;
            centres[count] = vehicle.Centre;
            offsets[count] = CentreOffset(transforms[count], centres[count]);

            _StopLive(); // So it starts again with the new one.
            // A recording in progress keeps using its first _vehicleCount slots, so the new one waits for the next recording.
            vehicleDescriptors = descriptors;
            vehicleTransforms = transforms;
            vehicleCentres = centres;
            vehicleCentreOffsets = offsets;
        }

        private void UnregisterVehicle_Internal(TV_VehicleRecorder vehicle)
        {
            if (_isRecording) return;
            _StopLive();

            int index = -1;
            int descriptorCount = vehicleDescriptors.Length;
            for (int i = 0; i < descriptorCount; i++)
                if (vehicleDescriptors[i] == vehicle) index = i;
            if (index < 0) return;

            int count = vehicleDescriptors.Length - 1;
            var descriptors = new TV_VehicleRecorder[count];
            var transforms = new Transform[count];
            var centres = new Transform[count];
            var offsets = new Vector3[count];
            for (int i = 0, j = 0; i <= count; i++)
            {
                if (i == index) continue;
                descriptors[j] = vehicleDescriptors[i];
                transforms[j] = vehicleTransforms[i];
                centres[j] = vehicleCentres[i];
                offsets[j] = vehicleCentreOffsets[i];
                j++;
            }

            vehicleDescriptors = descriptors;
            vehicleTransforms = transforms;
            vehicleCentres = centres;
            vehicleCentreOffsets = offsets;
        }

        /// <summary>
        /// On build for the ones in the scene, because SaccFlight moves a vehicle's root to its centre of mass once it starts,
        /// and then a root that's tracked has no offset left.
        /// </summary>
        private Vector3 CentreOffset(Transform tracked, Transform centre) => Quaternion.Inverse(tracked.rotation) * (centre.position - tracked.position);

        private void AddVehicleEvent(int kind, TV_VehicleRecorder vehicle, TV_VehicleRecorder other, string text)
        {
            if (!IsCapturing || !vehicle) return;

            int index = vehicle.RecordingIndex;
            if (index < 0) return;

            AddEvent(kind, index, other ? other.RecordingIndex : -1, text, Now());
        }

        private void AddCountermeasures(int kind, TV_VehicleRecorder vehicle, int count)
        {
            if (!IsCapturing || !vehicle || vehicle.RecordingIndex < 0) return;
            AddEvent(kind, vehicle.RecordingIndex, count, "", Now());
        }

        private void AddEvent(int kind, int vehicleIndex, int otherIndex, string text, float time)
        {
            if (!IsCapturing) return;
            if (_eventCount == _eventTimes.Length) GrowEvents();

            _eventTimes[_eventCount] = time;
            _eventKinds[_eventCount] = kind;
            _eventVehicles[_eventCount] = vehicleIndex;
            _eventOthers[_eventCount] = otherIndex;
            _eventTexts[_eventCount] = text;
            _eventCount++;
        }

        private void GrowEvents()
        {
            int capacity = _eventTimes.Length * 2;

            var times = new float[capacity];
            var kinds = new int[capacity];
            var vehicles = new int[capacity];
            var others = new int[capacity];
            var texts = new string[capacity];

            _eventTimes.CopyTo(times, 0);
            _eventKinds.CopyTo(kinds, 0);
            _eventVehicles.CopyTo(vehicles, 0);
            _eventOthers.CopyTo(others, 0);
            _eventTexts.CopyTo(texts, 0);

            _eventTimes = times;
            _eventKinds = kinds;
            _eventVehicles = vehicles;
            _eventOthers = others;
            _eventTexts = texts;
        }

        #endregion // VEHICLES

        #region TABLES

        /// <summary>
        /// Puts a table's replay on view, and sends the table that had it to sleep, as if the local player had walked away from
        /// it. The shaders that place the aircraft read the world's globals, so only one table's replay can show.
        /// </summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _ShowTable(TV_PlaybackControls table)
        {
            if (_shownTable && _shownTable != table) _shownTable._Yield();
            _shownTable = table;
        }

        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _HideTable(TV_PlaybackControls table)
        {
            if (_shownTable == table) _shownTable = null;
        }

        #endregion // TABLES

        #region EXPORT

        // The recording goes out as space separated tokens, split over log lines that look like:
        // [JetSimTacview] <recordingId> <chunk>/<total> <tokens...>
        // Text tokens are escaped with TV_Utils.EscapeToken so they never contain spaces.
        //
        // JSTV 1
        // REF <referenceLatitude> <referenceLongitude> <seaLevel> <startUtc> <gravityX> <gravityY> <gravityZ> <recordedBy> <title> <comments>
        // OBJ <vehicleCount>, then per vehicle: <name> <objectType> <color> <callsign> <pilot> <registration> <group> <coalition> <country> <fullFuelKilograms>
        //   <centreX> <centreY> <centreZ>, which is the recorded point from the model's pivot, along the vehicle's axes
        // FRAMES <frameCount>, then per frame: <time>, then per vehicle: <x> <y> <z> <qx> <qy> <qz> <qw> <tas> <verticalG> <throttle>
        //   the last two are - where they aren't known
        // CHANGES <changeCount>, then per change of other telemetry: <frame> <vehicle> <index> <value>, which holds from that frame on
        //   the indices are TV_VehicleRecorder's, and a value that isn't known any more is -
        // SPAWNS <spawnCount>, then per bullet: <sampleTime> <spawnTime> <deathTime> <id> <x> <y> <z> <vx> <vy> <vz> <gravityScale> <vehicle> <gun>
        //   vehicle is the one that fired it or -1, and gun counts across all vehicles
        // HITS <hitCount>, then per hit: <time> <x> <y> <z> <radius>
        // EVENTS <eventCount>, then per event: <time> <kind> <vehicle> <otherVehicle> <text>
        //   kind 0 is a new pilot (text), 1 destroyed (otherVehicle is the killer or -1, text its pilot), 2 take-off, 3 landing,
        //   4 the vehicle's object turned off, 5 it turned back on, 6 respawned, 7 flares and 8 chaff (otherVehicle is how many),
        //   9 hit (otherVehicle is the attacker or -1). A pilot event without a text is the pilot leaving.
        // WEAPONS <trackCount>, then per track: <kind> <name> <launcher> <start> <end> <exploded> <endX> <endY> <endZ>
        //   <releaseTime> <releaseX> <releaseY> <releaseZ> <releaseVX> <releaseVY> <releaseVZ> <drag> <fixedStep>
        //   kind 0 is guided and 2 guided ground attack, sampled below; 1 a bomb, whose fall is worked out from the release; launcher is a vehicle or -1
        // WSAMPLES <sampleCount>, then per guided weapon sample: <time> <track> <x> <y> <z> <qx> <qy> <qz> <qw>
        // TRIM <start> <end>, only if trimmed: the part to keep, which the converter cuts the recording to
        // END
        //
        // A compact recording (one shared or saved) goes out as its bytes in base64, over the same kind of lines:
        // JSTVC 1 <base64 pieces...>
        //
        // This is the full quality recording: positions and times to a millimetre and a tenth of a millisecond, rotations to a
        // float's own precision, and every recorded bullet. The compact format rounds and thins all of that.
        // Positions are Unity world positions with the floating origin offset removed. The converter does the projection,
        // works out each bullet's path from its sampled position and velocity, and ends a bullet at the closest hit.

        private const string _LOG_TAG = "[JetSimTacview] ";
        private const int _FORMAT_VERSION = 1;
        private const int _TOKENS_PER_CHUNK = 512; // About 5 KB per log line.
        // About one chunk per Update. Udon spends 3 to 5 us per token, so that's 1.5 to 2.5 ms a frame,
        // and a 30 minute recording of 8 aircraft exports in about 15 seconds at 90 fps.
        private const int _TOKENS_PER_STEP = _TOKENS_PER_CHUNK;

        private const int _EXPORT_FRAMES = 0;
        private const int _EXPORT_SPAWNS = 1;
        private const int _EXPORT_HITS = 2;
        private const int _EXPORT_EVENTS = 3;
        private const int _EXPORT_WEAPONS = 4;
        private const int _EXPORT_WEAPON_SAMPLES = 5;
        private const int _EXPORT_CHANGES = 6;

        private bool _isExporting;
        private int _exportPhase;
        private int _exportIndex;
        private int _exportSource;
        private int _spawnTotal;
        private int _hitTotal;
        private int _chunkIndex;
        private int _chunkTotal;
        private int _tokenCount;
        private int _tokensWritten;
        private readonly string[] _tokens = new string[_TOKENS_PER_CHUNK];

        // The arrays of the bullet source being exported, fetched once per source.
        private int _sourceCount;
        private float[] _sourceTimes;
        private float[] _sourceSpawnTimes;
        private float[] _sourceDeathTimes;
        private uint[] _sourceIds;
        private Vector3[] _sourcePositions;
        private Vector3[] _sourceVelocities;
        private int[] _sourceGuns;
        private int _sourceVehicle;
        private int _sourceGunBase; // Guns of the sources before this one.
        private float[] _sourceScales; // Gravity scales for spawns, radii for hits.

        private const int _COMPACT_CHARACTERS_PER_CHUNK = 4096; // About as long as a text chunk.

        private float _exportTrimStart;
        private float _exportTrimEnd;
        private bool _exportTrimmed;
        private string _exportId;
        private string _compactText; // Base64, while exporting a compact recording.

        /// <summary>Starts exporting the last recording to the log, cut to a time range unless it's the whole recording.</summary>
        private bool ExportLastRecording_Internal(float trimStart, float trimEnd)
        {
            if (_isExporting || _isRecording || KeptFrames == 0) return false;
            _StopLive(); // The export reads the arrays. Live goes on after it.
            _exportTrimStart = trimStart;
            _exportTrimEnd = trimEnd;
            // A lead-in from live, before 0, isn't the recording's, so the converter cuts it off too.
            bool trimmed = trimStart > Mathf.Max(_frameTimes[0], 0f) || trimEnd < _frameTimes[_frameCount - 1];
            _exportTrimmed = trimmed || _frameTimes[0] < 0f;
            if (_exportTrimmed) _exportTrimStart = Mathf.Max(trimStart, 0f);
            // The log puts a recording's chunks back together by its ID, so a trimmed export needs its own.
            _exportId = trimmed ? _recordingId + "-trimmed" : _recordingId;
            _compactText = null;
            StartExport();
            return true;
        }

        /// <summary>Starts exporting a compact recording to the log, one chunk a frame.</summary>
        private bool ExportCompact_Internal(byte[] data, string recordingId)
        {
            if (_isExporting || data.Length == 0) return false;
            _compactText = Convert.ToBase64String(data);
            _exportId = recordingId;
            _chunkTotal = (_compactText.Length + _COMPACT_CHARACTERS_PER_CHUNK - 1) / _COMPACT_CHARACTERS_PER_CHUNK;
            _chunkIndex = 0;
            _isExporting = true;
            enabled = true;
            UpdatePanels();
            return true;
        }

        private void CompactExportStep()
        {
            int start = _chunkIndex * _COMPACT_CHARACTERS_PER_CHUNK;
            string piece = _compactText.Substring(start, Mathf.Min(_COMPACT_CHARACTERS_PER_CHUNK, _compactText.Length - start));
            _chunkIndex++;
            Debug.Log(_LOG_TAG + _exportId + " " + _chunkIndex + "/" + _chunkTotal + " " + (_chunkIndex == 1 ? "JSTVC 1 " : "") + piece);
            if (_chunkIndex < _chunkTotal) return;

            _compactText = null;
            _isExporting = false;
            UpdatePanels();
        }

        private void StartExport()
        {
            _spawnTotal = 0;
            _hitTotal = 0;
            foreach (TV_BulletSource source in bulletSources)
            {
                _spawnTotal += source.SpawnCount;
                _hitTotal += source.HitCount;
            }

            int tokenTotal = 2 // JSTV
                + 11 // REF
                + 2 + _vehicleCount * 13 // OBJ
                + 2 + _frameCount * (1 + _vehicleCount * 10) // FRAMES
                + 2 + _changeCount * 4 // CHANGES
                + 2 + _spawnTotal * 13 // SPAWNS
                + 2 + _hitTotal * 5 // HITS
                + 2 + _eventCount * 5 // EVENTS
                + 2 + _trackCount * 18 // WEAPONS
                + 2 + _weaponSampleCount * 9 // WSAMPLES
                + (_exportTrimmed ? 3 : 0) // TRIM
                + 1; // END

            _chunkTotal = (tokenTotal + _TOKENS_PER_CHUNK - 1) / _TOKENS_PER_CHUNK;
            _chunkIndex = 0;
            _tokenCount = 0;
            _exportPhase = _EXPORT_FRAMES;
            _exportIndex = 0;
            _isExporting = true;
            enabled = true;

            WriteHeader();
            UpdatePanels();
        }

        private void WriteHeader()
        {
            AddToken("JSTV");
            AddToken(_FORMAT_VERSION.ToString());

            Vector3 gravity = Physics.gravity;
            AddToken("REF");
            AddToken(TV_Utils.Format(referenceLatitude, "0.##########"));
            AddToken(TV_Utils.Format(referenceLongitude, "0.##########"));
            AddToken(TV_Utils.Format(seaLevel, "0.###"));
            AddToken(_recordingStartUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            AddToken(TV_Utils.Format(gravity.x, "0.#####"));
            AddToken(TV_Utils.Format(gravity.y, "0.#####"));
            AddToken(TV_Utils.Format(gravity.z, "0.#####"));
            AddToken(TV_Utils.EscapeToken(_recordedBy));
            AddToken(TV_Utils.EscapeToken(title));
            AddToken(TV_Utils.EscapeToken(comments));

            AddToken("OBJ");
            AddToken(_vehicleCount.ToString());
            for (int i = 0; i < _vehicleCount; i++)
            {
                AddToken(TV_Utils.EscapeToken(_vehicleNames[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleObjectTypes[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleColors[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleCallsigns[i]));
                AddToken(TV_Utils.EscapeToken(_vehiclePilots[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleRegistrations[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleGroups[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleCoalitions[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleCountries[i]));
                AddToken(TV_Utils.Format(_vehicleFullFuels[i], "0.###"));
                Vector3 centre = _vehicleCentres[i];
                AddToken(TV_Utils.Format(centre.x, "0.###"));
                AddToken(TV_Utils.Format(centre.y, "0.###"));
                AddToken(TV_Utils.Format(centre.z, "0.###"));
            }

            AddToken("FRAMES");
            AddToken(_frameCount.ToString());
        }

        /// <summary>Writes a slice of the recording each frame, so a long recording doesn't freeze the game.</summary>
        private void ExportStep()
        {
            int stepEnd = _tokensWritten + _TOKENS_PER_STEP;

            while (_tokensWritten < stepEnd)
            {
                if (_exportPhase == _EXPORT_FRAMES)
                {
                    if (_exportIndex == _frameCount)
                    {
                        AddToken("CHANGES");
                        AddToken(_changeCount.ToString());
                        _exportPhase = _EXPORT_CHANGES;
                        _exportIndex = 0;
                        continue;
                    }

                    WriteFrame(_exportIndex);
                }
                else if (_exportPhase == _EXPORT_CHANGES)
                {
                    if (_exportIndex == _changeCount)
                    {
                        AddToken("SPAWNS");
                        AddToken(_spawnTotal.ToString());
                        _exportPhase = _EXPORT_SPAWNS;
                        _sourceGunBase = 0;
                        BeginSource(0);
                        continue;
                    }

                    WriteChange(_exportIndex);
                }
                else if (_exportPhase == _EXPORT_EVENTS)
                {
                    if (_exportIndex == _eventCount)
                    {
                        AddToken("WEAPONS");
                        AddToken(_trackCount.ToString());
                        _exportPhase = _EXPORT_WEAPONS;
                        _exportIndex = 0;
                        continue;
                    }

                    WriteEvent(_exportIndex);
                }
                else if (_exportPhase == _EXPORT_WEAPONS)
                {
                    if (_exportIndex == _trackCount)
                    {
                        AddToken("WSAMPLES");
                        AddToken(_weaponSampleCount.ToString());
                        _exportPhase = _EXPORT_WEAPON_SAMPLES;
                        _exportIndex = 0;
                        continue;
                    }

                    WriteTrack(_exportIndex);
                }
                else if (_exportPhase == _EXPORT_WEAPON_SAMPLES)
                {
                    if (_exportIndex == _weaponSampleCount)
                    {
                        if (_exportTrimmed)
                        {
                            AddToken("TRIM");
                            AddToken(TV_Utils.Format(_exportTrimStart, "0.####"));
                            AddToken(TV_Utils.Format(_exportTrimEnd, "0.####"));
                        }
                        AddToken("END");
                        FinishExport();
                        return;
                    }

                    WriteWeaponSample(_exportIndex);
                }
                else if (_exportIndex == _sourceCount)
                {
                    // This source is done. Move to the next one, or to the next phase.
                    if (_exportSource + 1 < bulletSources.Length)
                    {
                        if (_exportPhase == _EXPORT_SPAWNS) _sourceGunBase += bulletSources[_exportSource].GunCount;
                        BeginSource(_exportSource + 1);
                        continue;
                    }

                    if (_exportPhase == _EXPORT_SPAWNS)
                    {
                        AddToken("HITS");
                        AddToken(_hitTotal.ToString());
                        _exportPhase = _EXPORT_HITS;
                        BeginSource(0);
                        continue;
                    }

                    AddToken("EVENTS");
                    AddToken(_eventCount.ToString());
                    _exportPhase = _EXPORT_EVENTS;
                    _exportIndex = 0;
                    continue;
                }
                else if (_exportPhase == _EXPORT_SPAWNS) WriteSpawn(_exportIndex);
                else WriteHit(_exportIndex);

                _exportIndex++;
            }
        }

        /// <summary>Fetches the arrays of a bullet source for the current phase.</summary>
        private void BeginSource(int index)
        {
            _exportSource = index;
            _exportIndex = 0;

            if (index >= bulletSources.Length)
            {
                _sourceCount = 0;
                return;
            }

            TV_BulletSource source = bulletSources[index];
            if (_exportPhase == _EXPORT_SPAWNS)
            {
                _sourceCount = source.SpawnCount;
                _sourceTimes = source.SpawnSampleTimes;
                _sourceSpawnTimes = source.SpawnTimes;
                _sourceDeathTimes = source.DeathTimes;
                _sourceIds = source.SpawnIds;
                _sourcePositions = source.SpawnPositions;
                _sourceVelocities = source.SpawnVelocities;
                _sourceScales = source.SpawnGravityScales;
                _sourceGuns = source.SpawnGuns;
                _sourceVehicle = source.VehicleIndex;
            }
            else
            {
                _sourceCount = source.HitCount;
                _sourceTimes = source.HitTimes;
                _sourcePositions = source.HitPositions;
                _sourceScales = source.HitRadii;
            }
        }

        private void WriteFrame(int frame)
        {
            AddToken(TV_Utils.Format(_frameTimes[frame], "0.####"));

            int slot = frame * _vehicleCount;
            for (int i = 0; i < _vehicleCount; i++)
            {
                Vector3 p = _positions[slot];
                Vector4 q = _rotations[slot];
                AddToken(TV_Utils.Format(p.x, "0.###"));
                AddToken(TV_Utils.Format(p.y, "0.###"));
                AddToken(TV_Utils.Format(p.z, "0.###"));
                AddToken(TV_Utils.Format(q.x, "0.########"));
                AddToken(TV_Utils.Format(q.y, "0.########"));
                AddToken(TV_Utils.Format(q.z, "0.########"));
                AddToken(TV_Utils.Format(q.w, "0.########"));
                AddToken(TV_Utils.Format(_speeds[slot], "0.###"));
                AddToken(Known(_verticalGs[slot], "0.###"));
                AddToken(Known(_throttles[slot], "0.###"));
                slot++;
            }
        }

        private void WriteChange(int index)
        {
            AddToken(_changeFrames[index].ToString());
            AddToken(_changeVehicles[index].ToString());
            AddToken(_changeIndices[index].ToString());
            AddToken(Known(_changeValues[index], "0.####"));
        }

        /// <summary>A number, or - for one that isn't known.</summary>
        private static string Known(float value, string format) => float.IsNaN(value) ? "-" : TV_Utils.Format(value, format);

        private void WriteSpawn(int index)
        {
            Vector3 p = _sourcePositions[index];
            Vector3 v = _sourceVelocities[index];
            AddToken(TV_Utils.Format(_sourceTimes[index], "0.####"));
            AddToken(TV_Utils.Format(_sourceSpawnTimes[index], "0.####"));
            AddToken(TV_Utils.Format(_sourceDeathTimes[index], "0.####"));
            AddToken(_sourceIds[index].ToString());
            AddToken(TV_Utils.Format(p.x, "0.###"));
            AddToken(TV_Utils.Format(p.y, "0.###"));
            AddToken(TV_Utils.Format(p.z, "0.###"));
            AddToken(TV_Utils.Format(v.x, "0.###"));
            AddToken(TV_Utils.Format(v.y, "0.###"));
            AddToken(TV_Utils.Format(v.z, "0.###"));
            AddToken(TV_Utils.Format(_sourceScales[index], "0.####"));
            AddToken(_sourceVehicle.ToString());
            AddToken((_sourceGunBase + _sourceGuns[index]).ToString());
        }

        private void WriteHit(int index)
        {
            Vector3 p = _sourcePositions[index];
            AddToken(TV_Utils.Format(_sourceTimes[index], "0.####"));
            AddToken(TV_Utils.Format(p.x, "0.###"));
            AddToken(TV_Utils.Format(p.y, "0.###"));
            AddToken(TV_Utils.Format(p.z, "0.###"));
            AddToken(TV_Utils.Format(_sourceScales[index], "0.#"));
        }

        private void WriteEvent(int index)
        {
            AddToken(TV_Utils.Format(_eventTimes[index], "0.####"));
            AddToken(_eventKinds[index].ToString());
            AddToken(_eventVehicles[index].ToString());
            AddToken(_eventOthers[index].ToString());
            AddToken(TV_Utils.EscapeToken(_eventTexts[index]));
        }

        private void WriteTrack(int track)
        {
            Vector3 end = _trackEndPositions[track];
            Vector3 release = _trackReleasePositions[track];
            Vector3 velocity = _trackReleaseVelocities[track];
            AddToken(_trackKinds[track].ToString());
            AddToken(TV_Utils.EscapeToken(_trackNames[track]));
            AddToken(_trackLaunchers[track].ToString());
            AddToken(TV_Utils.Format(_trackStarts[track], "0.###"));
            AddToken(TV_Utils.Format(_trackEnds[track], "0.###"));
            AddToken(_trackExploded[track] ? "1" : "0");
            AddToken(TV_Utils.Format(end.x, "0.###"));
            AddToken(TV_Utils.Format(end.y, "0.###"));
            AddToken(TV_Utils.Format(end.z, "0.###"));
            AddToken(TV_Utils.Format(_trackReleaseTimes[track], "0.####"));
            AddToken(TV_Utils.Format(release.x, "0.###"));
            AddToken(TV_Utils.Format(release.y, "0.###"));
            AddToken(TV_Utils.Format(release.z, "0.###"));
            AddToken(TV_Utils.Format(velocity.x, "0.###"));
            AddToken(TV_Utils.Format(velocity.y, "0.###"));
            AddToken(TV_Utils.Format(velocity.z, "0.###"));
            AddToken(TV_Utils.Format(_trackDrags[track], "0.######"));
            AddToken(TV_Utils.Format(_trackFixedSteps[track], "0.########"));
        }

        private void WriteWeaponSample(int sample)
        {
            Vector3 p = _weaponSamplePositions[sample];
            Quaternion q = _weaponSampleRotations[sample];
            AddToken(TV_Utils.Format(_weaponSampleTimes[sample], "0.####"));
            AddToken(_weaponSampleTracks[sample].ToString());
            AddToken(TV_Utils.Format(p.x, "0.###"));
            AddToken(TV_Utils.Format(p.y, "0.###"));
            AddToken(TV_Utils.Format(p.z, "0.###"));
            AddToken(TV_Utils.Format(q.x, "0.########"));
            AddToken(TV_Utils.Format(q.y, "0.########"));
            AddToken(TV_Utils.Format(q.z, "0.########"));
            AddToken(TV_Utils.Format(q.w, "0.########"));
        }

        private void AddToken(string token)
        {
            _tokens[_tokenCount] = token;
            _tokenCount++;
            _tokensWritten++;
            if (_tokenCount == _TOKENS_PER_CHUNK) FlushChunk();
        }

        private void FlushChunk()
        {
            _chunkIndex++;
            Debug.Log(_LOG_TAG + _exportId + " " + _chunkIndex + "/" + _chunkTotal + " " + string.Join(" ", _tokens));
            _tokenCount = 0;
        }

        private void FinishExport()
        {
            if (_tokenCount > 0)
            {
                // Clear what's left of the previous chunk. Join turns the nulls into extra spaces, which the converter skips.
                for (int i = _tokenCount; i < _TOKENS_PER_CHUNK; i++)
                    _tokens[i] = null;
                FlushChunk();
            }

            _isExporting = false;
            _MarkSaved(); // The log has it.
        }

        #endregion // EXPORT
    }
}
