
using UdonSharp;
using UnityEngine;

using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Stores the bullets one gun fires during a recording. TV_Recorder starts and stops it, and reads the arrays when it exports.
    /// </summary>
    /// <remarks>
    /// Only spawns and hits are stored. Bullets fly a straight line plus gravity, so the converter works out the path in between.
    /// The data stays in the source until export, so recording a bullet never calls into another behaviour.
    /// </remarks>
    public abstract class TV_BulletSource : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponentInParent(dontOverride: false, suppressErrors: true)] private TV_VehicleRecorder vehicle;

        /// <remarks>The relays that report this source's hits. The editor's TV_BulletSetup sets them on build.</remarks>
        [SerializeField, HideInInspector] private TV_BulletHitRelay[] hitRelays = new TV_BulletHitRelay[0];

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        private const int _INITIAL_CAPACITY = 256;

        private bool _isRecording;
        private double _recordingStartTime;
        private int _vehicleIndex = -1;
        private Transform _originAnchor;

        private int _spawnCount;
        private float[] _spawnSampleTimes = new float[_INITIAL_CAPACITY]; // When the position and velocity were sampled.
        private float[] _spawnTimes = new float[_INITIAL_CAPACITY];
        private float[] _deathTimes = new float[_INITIAL_CAPACITY];
        private uint[] _spawnIds = new uint[_INITIAL_CAPACITY];
        private Vector3[] _spawnPositions = new Vector3[_INITIAL_CAPACITY];
        private Vector3[] _spawnVelocities = new Vector3[_INITIAL_CAPACITY];
        private float[] _spawnGravityScales = new float[_INITIAL_CAPACITY];
        private int[] _spawnGuns = new int[_INITIAL_CAPACITY];
        private int _gunCount;

        private int _hitCount;
        private float[] _hitTimes = new float[_INITIAL_CAPACITY];
        private Vector3[] _hitPositions = new Vector3[_INITIAL_CAPACITY];
        private float[] _hitRadii = new float[_INITIAL_CAPACITY];

        #endregion // PRIVATE FIELDS

        ////////////////

        #region RECORDER

        /// <remarks>Public so TV_Recorder can call it. Don't call this.</remarks>
        /// <param name="goOn">Going on from what's in the arrays already, rather than from nothing.</param>
        public void _StartRecording(double recordingStartTime, Transform originAnchor, bool goOn)
        {
            _recordingStartTime = recordingStartTime;
            _originAnchor = originAnchor;
            _vehicleIndex = vehicle ? vehicle.RecordingIndex : -1;
            if (!goOn)
            {
                _gunCount = 0;
                _spawnCount = 0;
                _hitCount = 0;
            }
            _isRecording = true;
            foreach (TV_BulletHitRelay relay in hitRelays) relay._SetRecording(true);
            OnRecordingStarted();
        }

        /// <remarks>Public so TV_Recorder can call it. Don't call this.</remarks>
        public void _StopRecording()
        {
            _isRecording = false;
            foreach (TV_BulletHitRelay relay in hitRelays) relay._SetRecording(false);
            OnRecordingStopped();
        }

        private object[] _kept; // The last recording, while another is captured to be watched live.
        private object[] _spare; // The other one's arrays, between times.

        /// <remarks>Public so TV_Recorder can call it. Don't call this.</remarks>
        public void _KeepRecording()
        {
            _kept = Pack();
            if (_spare != null)
            {
                Unpack(_spare);
                _spare = null;
                return;
            }
            _spawnSampleTimes = new float[_INITIAL_CAPACITY];
            _spawnTimes = new float[_INITIAL_CAPACITY];
            _deathTimes = new float[_INITIAL_CAPACITY];
            _spawnIds = new uint[_INITIAL_CAPACITY];
            _spawnPositions = new Vector3[_INITIAL_CAPACITY];
            _spawnVelocities = new Vector3[_INITIAL_CAPACITY];
            _spawnGravityScales = new float[_INITIAL_CAPACITY];
            _spawnGuns = new int[_INITIAL_CAPACITY];
            _hitTimes = new float[_INITIAL_CAPACITY];
            _hitPositions = new Vector3[_INITIAL_CAPACITY];
            _hitRadii = new float[_INITIAL_CAPACITY];
        }

        /// <remarks>Public so TV_Recorder can call it. Don't call this.</remarks>
        public void _RestoreRecording()
        {
            _spare = Pack();
            Unpack(_kept);
            _kept = null;
        }

        private object[] Pack() => new object[]
        {
            _spawnCount, _spawnSampleTimes, _spawnTimes, _deathTimes, _spawnIds, _spawnPositions, _spawnVelocities, _spawnGravityScales, _spawnGuns, _gunCount,
            _hitCount, _hitTimes, _hitPositions, _hitRadii, _vehicleIndex,
        };

        private void Unpack(object[] packed)
        {
            _spawnCount = (int)packed[0];
            _spawnSampleTimes = (float[])packed[1];
            _spawnTimes = (float[])packed[2];
            _deathTimes = (float[])packed[3];
            _spawnIds = (uint[])packed[4];
            _spawnPositions = (Vector3[])packed[5];
            _spawnVelocities = (Vector3[])packed[6];
            _spawnGravityScales = (float[])packed[7];
            _spawnGuns = (int[])packed[8];
            _gunCount = (int)packed[9];
            _hitCount = (int)packed[10];
            _hitTimes = (float[])packed[11];
            _hitPositions = (Vector3[])packed[12];
            _hitRadii = (float[])packed[13];
            _vehicleIndex = (int)packed[14];
        }

        /// <summary>
        /// The bullets and hits of another capture from a time on, in the new one's times, for a capture that goes on from
        /// it: the recording set aside, or the spare live capture.
        /// </summary>
        /// <remarks>Public so TV_Recorder can call it. Don't call this.</remarks>
        public void _CopyEnd(float time, float shift, bool fromSpare)
        {
            object[] other = fromSpare ? _spare : _kept;
            if (other == null) return;
            time -= shift; // In the other's times.
            int spawns = (int)other[0];
            float[] samples = (float[])other[1];
            int cut = 0;
            while (cut < spawns && samples[cut] < time) cut++;
            int keep = spawns - cut;
            while (_spawnTimes.Length < keep) GrowSpawns();
            System.Array.Copy(samples, cut, _spawnSampleTimes, 0, keep);
            System.Array.Copy((float[])other[2], cut, _spawnTimes, 0, keep);
            System.Array.Copy((float[])other[3], cut, _deathTimes, 0, keep);
            System.Array.Copy((uint[])other[4], cut, _spawnIds, 0, keep);
            System.Array.Copy((Vector3[])other[5], cut, _spawnPositions, 0, keep);
            System.Array.Copy((Vector3[])other[6], cut, _spawnVelocities, 0, keep);
            System.Array.Copy((float[])other[7], cut, _spawnGravityScales, 0, keep);
            System.Array.Copy((int[])other[8], cut, _spawnGuns, 0, keep);
            _spawnCount = keep;
            _gunCount = (int)other[9];
            if (shift != 0f)
                for (int i = 0; i < keep; i++)
                {
                    _spawnSampleTimes[i] += shift;
                    _spawnTimes[i] += shift;
                    _deathTimes[i] += shift;
                }

            int hits = (int)other[10];
            float[] hitTimes = (float[])other[11];
            cut = 0;
            while (cut < hits && hitTimes[cut] < time) cut++;
            keep = hits - cut;
            while (_hitTimes.Length < keep) GrowHits();
            System.Array.Copy(hitTimes, cut, _hitTimes, 0, keep);
            System.Array.Copy((Vector3[])other[12], cut, _hitPositions, 0, keep);
            System.Array.Copy((float[])other[13], cut, _hitRadii, 0, keep);
            _hitCount = keep;
            if (shift != 0f)
                for (int i = 0; i < keep; i++) _hitTimes[i] += shift;
        }

        /// <summary>Forgets the bullets sampled and the hits before a time, for a live capture that's full.</summary>
        /// <remarks>Public so TV_Recorder can call it. Don't call this.</remarks>
        public void _DropBefore(float time)
        {
            int cut = 0;
            while (cut < _spawnCount && _spawnSampleTimes[cut] < time) cut++;
            if (cut > 0)
            {
                int keep = _spawnCount - cut;
                System.Array.Copy(_spawnSampleTimes, cut, _spawnSampleTimes, 0, keep);
                System.Array.Copy(_spawnTimes, cut, _spawnTimes, 0, keep);
                System.Array.Copy(_deathTimes, cut, _deathTimes, 0, keep);
                System.Array.Copy(_spawnIds, cut, _spawnIds, 0, keep);
                System.Array.Copy(_spawnPositions, cut, _spawnPositions, 0, keep);
                System.Array.Copy(_spawnVelocities, cut, _spawnVelocities, 0, keep);
                System.Array.Copy(_spawnGravityScales, cut, _spawnGravityScales, 0, keep);
                System.Array.Copy(_spawnGuns, cut, _spawnGuns, 0, keep);
                _spawnCount = keep;
            }
            cut = 0;
            while (cut < _hitCount && _hitTimes[cut] < time) cut++;
            if (cut == 0) return;
            int hits = _hitCount - cut;
            System.Array.Copy(_hitTimes, cut, _hitTimes, 0, hits);
            System.Array.Copy(_hitPositions, cut, _hitPositions, 0, hits);
            System.Array.Copy(_hitRadii, cut, _hitRadii, 0, hits);
            _hitCount = hits;
        }

        public int SpawnCount => _spawnCount;
        public float[] SpawnSampleTimes => _spawnSampleTimes;
        public float[] SpawnTimes => _spawnTimes;
        public float[] DeathTimes => _deathTimes;
        public uint[] SpawnIds => _spawnIds;
        public Vector3[] SpawnPositions => _spawnPositions;
        public Vector3[] SpawnVelocities => _spawnVelocities;
        public float[] SpawnGravityScales => _spawnGravityScales;
        /// <summary>Which of this source's guns fired each bullet, from 0.</summary>
        public int[] SpawnGuns => _spawnGuns;
        /// <summary>One more than the highest gun that has fired.</summary>
        public int GunCount => _gunCount;
        /// <summary>The slot in the recording of the vehicle the guns are on, or -1.</summary>
        public int VehicleIndex => _vehicleIndex;

        public int HitCount => _hitCount;
        public float[] HitTimes => _hitTimes;
        public Vector3[] HitPositions => _hitPositions;
        public float[] HitRadii => _hitRadii;

        #endregion // RECORDER

        #region SUBCLASSES

        protected bool IsRecording => _isRecording;

        /// <summary>Seconds since the recording started.</summary>
        protected float RecordingTime => (float)(Time.timeAsDouble - _recordingStartTime);

        /// <summary>Starts the subclass's sampling loops. It should stop them once IsRecording turns false.</summary>
        protected abstract void OnRecordingStarted();

        /// <summary>Puts back whatever recording turned on, so the guns cost what they did without it.</summary>
        protected virtual void OnRecordingStopped() { }

        /// <summary>Turns a world position into one that doesn't jump when the floating origin moves.</summary>
        protected Vector3 RemoveOriginOffset(Vector3 worldPosition) => _originAnchor ? worldPosition - _originAnchor.position : worldPosition;

        /// <param name="sampleTime">Recording time of the position and velocity.</param>
        /// <param name="position">Position at sampleTime, with the origin offset removed.</param>
        /// <param name="gravityScale">The particle system's gravity modifier.</param>
        /// <param name="gun">Which of this source's guns fired it, from 0.</param>
        protected void AddSpawn(uint id, float sampleTime, float spawnTime, float deathTime, Vector3 position, Vector3 velocity, float gravityScale, int gun)
        {
            if (_spawnCount == _spawnTimes.Length) GrowSpawns();

            _spawnIds[_spawnCount] = id;
            _spawnSampleTimes[_spawnCount] = sampleTime;
            _spawnTimes[_spawnCount] = spawnTime;
            _deathTimes[_spawnCount] = deathTime;
            _spawnPositions[_spawnCount] = position;
            _spawnVelocities[_spawnCount] = velocity;
            _spawnGravityScales[_spawnCount] = gravityScale;
            _spawnGuns[_spawnCount] = gun;
            if (gun >= _gunCount) _gunCount = gun + 1;
            _spawnCount++;
        }

        /// <summary>A bullet hit something here. The converter ends the closest bullet within radius meters.</summary>
        /// <remarks>Public so hit relays on other objects can call it.</remarks>
        public void _AddHit(float time, Vector3 position, float radius)
        {
            if (!_isRecording) return;
            if (_hitCount == _hitTimes.Length) GrowHits();

            _hitTimes[_hitCount] = time;
            _hitPositions[_hitCount] = position;
            _hitRadii[_hitCount] = radius;
            _hitCount++;
        }

        /// <summary>A bullet hit something at this world position just now.</summary>
        /// <remarks>Public so hit relays on other objects can call it.</remarks>
        public void _AddWorldHit(Vector3 worldPosition, float radius)
        {
            if (!_isRecording) return;
            _AddHit(RecordingTime, RemoveOriginOffset(worldPosition), radius);
        }

        #endregion // SUBCLASSES

        #region INTERNAL

        private void GrowSpawns()
        {
            int capacity = _spawnTimes.Length * 2;
            _spawnSampleTimes = Grow(_spawnSampleTimes, capacity);
            _spawnTimes = Grow(_spawnTimes, capacity);
            _deathTimes = Grow(_deathTimes, capacity);
            _spawnGravityScales = Grow(_spawnGravityScales, capacity);

            uint[] ids = new uint[capacity];
            _spawnIds.CopyTo(ids, 0);
            _spawnIds = ids;

            int[] guns = new int[capacity];
            _spawnGuns.CopyTo(guns, 0);
            _spawnGuns = guns;

            _spawnPositions = Grow(_spawnPositions, capacity);
            _spawnVelocities = Grow(_spawnVelocities, capacity);
        }

        private void GrowHits()
        {
            int capacity = _hitTimes.Length * 2;
            _hitTimes = Grow(_hitTimes, capacity);
            _hitRadii = Grow(_hitRadii, capacity);
            _hitPositions = Grow(_hitPositions, capacity);
        }

        private static float[] Grow(float[] array, int capacity)
        {
            float[] grown = new float[capacity];
            array.CopyTo(grown, 0);
            return grown;
        }

        private static Vector3[] Grow(Vector3[] array, int capacity)
        {
            Vector3[] grown = new Vector3[capacity];
            array.CopyTo(grown, 0);
            return grown;
        }

        #endregion // INTERNAL
    }
}
