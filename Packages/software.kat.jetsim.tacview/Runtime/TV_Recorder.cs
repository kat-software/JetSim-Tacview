
using System;
using System.Globalization;

using UnityEngine;

using UdonSharp;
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
    public class TV_Recorder : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, FindObjectsOfType] private TV_VehicleRecorder[] vehicleDescriptors;
        [SerializeField, HideInInspector, FindObjectsOfType] private TV_BulletSource[] bulletSources;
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

            foreach (TV_BulletSource source in bulletSources)
                source._StartRecording(_recordingStartTime, originAnchor);

            CaptureFrame();
        }

        public void StopRecording()
        {
            if (!_isRecording) return;

            _isRecording = false;
            foreach (TV_BulletSource source in bulletSources)
                source._StopRecording();

            StartExport();
        }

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

        /// <summary>Where the starting world origin is right now. Subtracting it gives positions that don't jump when the origin moves.</summary>
        private Vector3 GetOriginOffset() => originAnchor ? originAnchor.position : Vector3.zero;

        #endregion // RECORDING

        #region EXPORT

        // The recording goes out as space separated tokens, split over log lines that look like:
        // [JetSimTacview] <recordingId> <chunk>/<total> <tokens...>
        // Text tokens are escaped with TV_Utils.EscapeToken so they never contain spaces.
        //
        // JSTV 2
        // REF <referenceLatitude> <referenceLongitude> <seaLevel> <startUtc> <gravityX> <gravityY> <gravityZ>
        // OBJ <vehicleCount>, then per vehicle: <name> <objectType> <color> <callsign> <pilot>
        // FRAMES <frameCount>, then per frame: <time>, then per vehicle: <x> <y> <z> <qx> <qy> <qz> <qw> <tas>
        // SPAWNS <spawnCount>, then per bullet: <sampleTime> <spawnTime> <deathTime> <id> <x> <y> <z> <vx> <vy> <vz> <gravityScale>
        // HITS <hitCount>, then per hit: <time> <x> <y> <z> <radius>
        // END
        //
        // Positions are Unity world positions with the floating origin offset removed. The converter does the projection,
        // works out each bullet's path from its sampled position and velocity, and ends a bullet at the closest hit.

        private const string _LOG_TAG = "[JetSimTacview] ";
        private const int _FORMAT_VERSION = 2;
        private const int _TOKENS_PER_CHUNK = 512; // About 4 KB per log line.
        private const int _RECORDS_PER_STEP = 64; // How many frames, bullets or hits get written to the log per Update.

        private const int _EXPORT_FRAMES = 0;
        private const int _EXPORT_SPAWNS = 1;
        private const int _EXPORT_HITS = 2;

        private bool _isExporting;
        private int _exportPhase;
        private int _exportIndex;
        private int _exportSource;
        private int _spawnTotal;
        private int _hitTotal;
        private int _chunkIndex;
        private int _chunkTotal;
        private int _tokenCount;
        private readonly string[] _tokens = new string[_TOKENS_PER_CHUNK];

        // The arrays of the bullet source being exported, fetched once per source.
        private int _sourceCount;
        private float[] _sourceTimes;
        private float[] _sourceSpawnTimes;
        private float[] _sourceDeathTimes;
        private uint[] _sourceIds;
        private Vector3[] _sourcePositions;
        private Vector3[] _sourceVelocities;
        private float[] _sourceScales; // Gravity scales for spawns, radii for hits.

        public bool IsExporting => _isExporting;

        private void StartExport()
        {
            _spawnTotal = 0;
            _hitTotal = 0;
            foreach (TV_BulletSource source in bulletSources)
            {
                _spawnTotal += source.SpawnCount;
                _hitTotal += source.HitCount;
            }

            int tokenTotal = 2 // JSTV 2
                + 8 // REF
                + 2 + _vehicleCount * 5 // OBJ
                + 2 + _frameCount * (1 + _vehicleCount * 8) // FRAMES
                + 2 + _spawnTotal * 11 // SPAWNS
                + 2 + _hitTotal * 5 // HITS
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

            Vector3 gravity = Physics.gravity;
            AddToken("REF");
            AddToken(TV_Utils.Format(referenceLatitude, "0.##########"));
            AddToken(TV_Utils.Format(referenceLongitude, "0.##########"));
            AddToken(TV_Utils.Format(seaLevel, "0.###"));
            AddToken(_recordingStartUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            AddToken(TV_Utils.Format(gravity.x, "0.###"));
            AddToken(TV_Utils.Format(gravity.y, "0.###"));
            AddToken(TV_Utils.Format(gravity.z, "0.###"));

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
                        AddToken("SPAWNS");
                        AddToken(_spawnTotal.ToString());
                        _exportPhase = _EXPORT_SPAWNS;
                        BeginSource(0);
                        continue;
                    }

                    WriteFrame(_exportIndex);
                }
                else if (_exportIndex == _sourceCount)
                {
                    // This source is done. Move to the next one, or to the next phase.
                    if (_exportSource + 1 < bulletSources.Length)
                    {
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

                    AddToken("END");
                    FinishExport();
                    return;
                }
                else if (_exportPhase == _EXPORT_SPAWNS) WriteSpawn(_exportIndex);
                else WriteHit(_exportIndex);

                _exportIndex++;
                written++;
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

        private void WriteSpawn(int index)
        {
            Vector3 p = _sourcePositions[index];
            Vector3 v = _sourceVelocities[index];
            AddToken(TV_Utils.Format(_sourceTimes[index], "0.###"));
            AddToken(TV_Utils.Format(_sourceSpawnTimes[index], "0.###"));
            AddToken(TV_Utils.Format(_sourceDeathTimes[index], "0.###"));
            AddToken(_sourceIds[index].ToString());
            AddToken(TV_Utils.Format(p.x, "0.##"));
            AddToken(TV_Utils.Format(p.y, "0.##"));
            AddToken(TV_Utils.Format(p.z, "0.##"));
            AddToken(TV_Utils.Format(v.x, "0.##"));
            AddToken(TV_Utils.Format(v.y, "0.##"));
            AddToken(TV_Utils.Format(v.z, "0.##"));
            AddToken(TV_Utils.Format(_sourceScales[index], "0.###"));
        }

        private void WriteHit(int index)
        {
            Vector3 p = _sourcePositions[index];
            AddToken(TV_Utils.Format(_sourceTimes[index], "0.###"));
            AddToken(TV_Utils.Format(p.x, "0.##"));
            AddToken(TV_Utils.Format(p.y, "0.##"));
            AddToken(TV_Utils.Format(p.z, "0.##"));
            AddToken(TV_Utils.Format(_sourceScales[index], "0.#"));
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
