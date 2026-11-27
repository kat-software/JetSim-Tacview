
using System;
using System.Globalization;

using UnityEngine;

using UdonSharp;
using VRRefAssist;

namespace KatSoftware.Tacview.Runtime
{
    /// <summary>
    /// Records vehicles and bullets into plain arrays, then writes the recording to the log in chunks when it stops.
    /// The JetSim Tacview converter in the package repo's Tools folder turns those log lines into an ACMI file.
    /// </summary>
    [Singleton]
    [AddComponentMenu("/")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_Recorder : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, FindObjectsOfType] private TV_VehicleRecorder[] vehicleDescriptors;
        [SerializeField, HideInInspector] private Rigidbody[] vehicleRigids;

        [RunOnBuild(1001)] // After field automation
        private void RunOnBuild()
        {
            vehicleRigids = new Rigidbody[vehicleDescriptors.Length];
            for (int i = 0; i < vehicleDescriptors.Length; i++)
                vehicleRigids[i] = vehicleDescriptors[i].GetComponentInChildren<Rigidbody>();
        }

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Header("Settings")]
        [SerializeField] private float framesPerSecond = 4f;
        [Tooltip("The recording stops and exports on its own once it gets this long.")]
        [SerializeField] private float maxRecordingMinutes = 30f;

        [Header("World")]
        [Tooltip("Latitude of the world origin in degrees. Positive is north.")]
        [SerializeField] private double referenceLatitude;
        [Tooltip("Longitude of the world origin in degrees. Positive is east.")]
        [SerializeField] private double referenceLongitude;
        [Tooltip("World height of sea level in meters. Match this to SeaLevel on your SaccAirVehicles.")]
        [SerializeField] private float seaLevel = -10f;
        [Tooltip("A transform that stays where the world origin started, like the anchor on a floating origin manager. Positions are recorded relative to it, so a recording doesn't jump when the origin moves. Leave it empty if the world never moves.")]
        [SerializeField] private Transform originAnchor;

        private float _secondsPerFrame;
        private float _recordingTimer;
        private bool _isRecording;
        private float _recordingStartTime;
        private DateTime _recordingStartUtc;
        private string _recordingId;

        private int _vehicleCount;
        private int _maxFrames;
        private int _frameCount;
        private float[] _frameTimes;
        private Vector3[] _positions; // [frame * _vehicleCount + vehicle]
        private Quaternion[] _rotations;
        private float[] _speeds;

        private string[] _vehicleNames;
        private string[] _vehicleObjectTypes;
        private string[] _vehicleColors;
        private string[] _vehicleCallsigns;
        private string[] _vehiclePilots;

        private int _eventCount;
        private float[] _eventTimes;
        private int[] _eventKinds;
        private uint[] _eventIds;
        private Vector3[] _eventPositions;

        private const int _EVENT_BULLET = 0;
        private const int _EVENT_REMOVED = 1;
        private const int _INITIAL_EVENT_CAPACITY = 4096;

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

        private void OnValidate()
        {
            framesPerSecond = Mathf.Clamp(framesPerSecond, 0.1f, 60f);
            maxRecordingMinutes = Mathf.Clamp(maxRecordingMinutes, 0.1f, 240f);
        }

        #endregion // FIELD VALIDATION

        ////////////////

        #region UNITY

        private void Start()
        {
            _secondsPerFrame = 1f / framesPerSecond;
            _vehicleCount = vehicleDescriptors.Length;
            _maxFrames = Mathf.CeilToInt(maxRecordingMinutes * 60f * framesPerSecond) + 1;

            int slots = _maxFrames * _vehicleCount;
            _frameTimes = new float[_maxFrames];
            _positions = new Vector3[slots];
            _rotations = new Quaternion[slots];
            _speeds = new float[slots];

            _vehicleNames = new string[_vehicleCount];
            _vehicleObjectTypes = new string[_vehicleCount];
            _vehicleColors = new string[_vehicleCount];
            _vehicleCallsigns = new string[_vehicleCount];
            _vehiclePilots = new string[_vehicleCount];

            _eventTimes = new float[_INITIAL_EVENT_CAPACITY];
            _eventKinds = new int[_INITIAL_EVENT_CAPACITY];
            _eventIds = new uint[_INITIAL_EVENT_CAPACITY];
            _eventPositions = new Vector3[_INITIAL_EVENT_CAPACITY];
        }

        private void Update()
        {
            if (_isExporting) ExportStep();
            if (!_isRecording) return;

            _recordingTimer += Time.deltaTime;
            if (_recordingTimer < _secondsPerFrame) return;
            _recordingTimer -= _secondsPerFrame;

            CaptureFrame();
        }

        #endregion // UNITY

        #region RECORDING

        public bool IsRecording => _isRecording;

        public void StartNewRecording()
        {
            if (_isExporting) return;

            _isRecording = true;
            _recordingTimer = 0f;
            _frameCount = 0;
            _eventCount = 0;
            _recordingStartTime = Time.time;
            _recordingStartUtc = DateTime.UtcNow;
            _recordingId = _recordingStartUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

            // The static info only needs to be stored once per recording.
            for (int i = 0; i < _vehicleCount; i++)
            {
                TV_VehicleRecorder descriptor = vehicleDescriptors[i];
                _vehicleNames[i] = descriptor.VehicleType;
                _vehicleObjectTypes[i] = descriptor.ObjectType;
                _vehicleColors[i] = descriptor.ColorName;
                _vehicleCallsigns[i] = descriptor.Callsign;
                _vehiclePilots[i] = descriptor.PilotName;
            }

            CaptureFrame();
        }

        public void StopRecording()
        {
            if (!_isRecording) return;

            _isRecording = false;
            StartExport();
        }

        /// <summary>Stores a bullet position. The converter adds the bullet the first time it sees its id.</summary>
        public void RecordBullet(uint id, Vector3 position) => AddEvent(_EVENT_BULLET, id, position);

        /// <summary>Marks a bullet as gone, because it timed out or hit something.</summary>
        public void RemoveBullet(uint id) => AddEvent(_EVENT_REMOVED, id, Vector3.zero);

        private void CaptureFrame()
        {
            if (_frameCount == _maxFrames)
            {
                StopRecording();
                return;
            }

            Vector3 originOffset = GetOriginOffset();
            int slot = _frameCount * _vehicleCount;
            _frameTimes[_frameCount] = Time.time - _recordingStartTime;

            for (int i = 0; i < _vehicleCount; i++)
            {
                Rigidbody rb = vehicleRigids[i];
                _positions[slot] = rb.position - originOffset;
                _rotations[slot] = rb.rotation;
                _speeds[slot] = vehicleDescriptors[i].GetTrueAirSpeed();
                slot++;
            }

            _frameCount++;
        }

        private void AddEvent(int kind, uint id, Vector3 position)
        {
            if (!_isRecording) return;

            if (_eventCount == _eventTimes.Length) GrowEvents();

            _eventTimes[_eventCount] = Time.time - _recordingStartTime;
            _eventKinds[_eventCount] = kind;
            _eventIds[_eventCount] = id;
            _eventPositions[_eventCount] = position - GetOriginOffset();
            _eventCount++;
        }

        private void GrowEvents()
        {
            int capacity = _eventTimes.Length * 2;

            float[] times = new float[capacity];
            int[] kinds = new int[capacity];
            uint[] ids = new uint[capacity];
            Vector3[] positions = new Vector3[capacity];

            _eventTimes.CopyTo(times, 0);
            _eventKinds.CopyTo(kinds, 0);
            _eventIds.CopyTo(ids, 0);
            _eventPositions.CopyTo(positions, 0);

            _eventTimes = times;
            _eventKinds = kinds;
            _eventIds = ids;
            _eventPositions = positions;
        }

        /// <summary>Where the starting world origin is right now. Subtracting it gives positions that don't jump when the origin moves.</summary>
        private Vector3 GetOriginOffset() => originAnchor ? originAnchor.position : Vector3.zero;

        #endregion // RECORDING

        #region EXPORT

        // The recording goes out as space separated tokens, split over log lines that look like:
        // [JetSimTacview] <recordingId> <chunk>/<total> <tokens...>
        // Text tokens are escaped with TV_Utils.EscapeToken so they never contain spaces.
        //
        // JSTV 1
        // REF <referenceLatitude> <referenceLongitude> <seaLevel> <startUtc>
        // OBJ <vehicleCount>, then per vehicle: <name> <objectType> <color> <callsign> <pilot>
        // FRAMES <frameCount>, then per frame: <time>, then per vehicle: <x> <y> <z> <qx> <qy> <qz> <qw> <tas>
        // EVENTS <eventCount>, then per event: <time> <kind> <id> <x> <y> <z>
        // END
        //
        // Positions are Unity world positions with the floating origin offset removed. The converter does the projection.

        private const string _LOG_TAG = "[JetSimTacview] ";
        private const int _FORMAT_VERSION = 1;
        private const int _TOKENS_PER_CHUNK = 512; // About 4 KB per log line.
        private const int _RECORDS_PER_STEP = 64; // How many frames or events get written to the log per Update.

        private const int _EXPORT_FRAMES = 0;
        private const int _EXPORT_EVENTS = 1;

        private bool _isExporting;
        private int _exportPhase;
        private int _exportIndex;
        private int _chunkIndex;
        private int _chunkTotal;
        private int _tokenCount;
        private readonly string[] _tokens = new string[_TOKENS_PER_CHUNK];

        public bool IsExporting => _isExporting;

        private void StartExport()
        {
            int tokenTotal = 2 // JSTV 1
                + 5 // REF
                + 2 + _vehicleCount * 5 // OBJ
                + 2 + _frameCount * (1 + _vehicleCount * 8) // FRAMES
                + 2 + _eventCount * 6 // EVENTS
                + 1; // END

            _chunkTotal = (tokenTotal + _TOKENS_PER_CHUNK - 1) / _TOKENS_PER_CHUNK;
            _chunkIndex = 0;
            _tokenCount = 0;
            _exportPhase = _EXPORT_FRAMES;
            _exportIndex = 0;
            _isExporting = true;

            WriteHeader();
        }

        private void WriteHeader()
        {
            AddToken("JSTV");
            AddToken(_FORMAT_VERSION.ToString());

            AddToken("REF");
            AddToken(TV_Utils.Format(referenceLatitude, "0.##########"));
            AddToken(TV_Utils.Format(referenceLongitude, "0.##########"));
            AddToken(TV_Utils.Format(seaLevel, "0.###"));
            AddToken(_recordingStartUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));

            AddToken("OBJ");
            AddToken(_vehicleCount.ToString());
            for (int i = 0; i < _vehicleCount; i++)
            {
                AddToken(TV_Utils.EscapeToken(_vehicleNames[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleObjectTypes[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleColors[i]));
                AddToken(TV_Utils.EscapeToken(_vehicleCallsigns[i]));
                AddToken(TV_Utils.EscapeToken(_vehiclePilots[i]));
            }

            AddToken("FRAMES");
            AddToken(_frameCount.ToString());
        }

        /// <summary>Writes a slice of the recording each frame, so a long recording doesn't freeze the game.</summary>
        private void ExportStep()
        {
            int written = 0;

            while (written < _RECORDS_PER_STEP)
            {
                if (_exportPhase == _EXPORT_FRAMES)
                {
                    if (_exportIndex == _frameCount)
                    {
                        AddToken("EVENTS");
                        AddToken(_eventCount.ToString());
                        _exportPhase = _EXPORT_EVENTS;
                        _exportIndex = 0;
                        continue;
                    }

                    WriteFrame(_exportIndex);
                }
                else
                {
                    if (_exportIndex == _eventCount)
                    {
                        AddToken("END");
                        FinishExport();
                        return;
                    }

                    WriteEvent(_exportIndex);
                }

                _exportIndex++;
                written++;
            }
        }

        private void WriteFrame(int frame)
        {
            AddToken(TV_Utils.Format(_frameTimes[frame], "0.###"));

            int slot = frame * _vehicleCount;
            for (int i = 0; i < _vehicleCount; i++)
            {
                Vector3 p = _positions[slot];
                Quaternion q = _rotations[slot];
                AddToken(TV_Utils.Format(p.x, "0.##"));
                AddToken(TV_Utils.Format(p.y, "0.##"));
                AddToken(TV_Utils.Format(p.z, "0.##"));
                AddToken(TV_Utils.Format(q.x, "0.#####"));
                AddToken(TV_Utils.Format(q.y, "0.#####"));
                AddToken(TV_Utils.Format(q.z, "0.#####"));
                AddToken(TV_Utils.Format(q.w, "0.#####"));
                AddToken(TV_Utils.Format(_speeds[slot], "0.#"));
                slot++;
            }
        }

        private void WriteEvent(int index)
        {
            Vector3 p = _eventPositions[index];
            AddToken(TV_Utils.Format(_eventTimes[index], "0.###"));
            AddToken(_eventKinds[index].ToString());
            AddToken(_eventIds[index].ToString());
            AddToken(TV_Utils.Format(p.x, "0.##"));
            AddToken(TV_Utils.Format(p.y, "0.##"));
            AddToken(TV_Utils.Format(p.z, "0.##"));
        }

        private void AddToken(string token)
        {
            _tokens[_tokenCount] = token;
            _tokenCount++;
            if (_tokenCount == _TOKENS_PER_CHUNK) FlushChunk();
        }

        private void FlushChunk()
        {
            _chunkIndex++;
            Debug.Log(_LOG_TAG + _recordingId + " " + _chunkIndex + "/" + _chunkTotal + " " + string.Join(" ", _tokens));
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
        }

        #endregion // EXPORT
    }
}
