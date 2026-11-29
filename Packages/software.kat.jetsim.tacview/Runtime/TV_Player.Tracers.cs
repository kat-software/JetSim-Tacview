
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Bullets fly a straight line plus gravity, so a replay doesn't move them in Udon. Each one is emitted into a particle
    /// system on the table as the clock passes its spawn time, at its position and velocity for that moment, and lives
    /// until its death time. A particle system has one gravity modifier, so there's one copy of the tracer prefab per
    /// gravity scale. The systems simulate at the replay's speed, and a seek clears them and emits the bullets alive then.
    /// </remarks>
    public partial class TV_Player
    {
        #region TRACERS

        private const float _CATCH_UP = 0.5f; // Seconds of clock a step may cover and still emit as it goes, instead of starting over.

        // The loaded recording's bullets, and their order by spawn time.
        private int _bulletCount;
        private float[] _bulletSampleTimes = new float[0];
        private float[] _bulletSpawnTimes = new float[0];
        private float[] _bulletDeathTimes = new float[0];
        private Vector3[] _bulletPositions = new Vector3[0]; // At the sample time, in the world.
        private Vector3[] _bulletVelocities = new Vector3[0];
        private float[] _bulletGravityScales = new float[0];
        private int[] _bulletOrder = new int[0];
        private int[] _bulletSystems = new int[0]; // Which tracer system each bullet goes in.
        private Vector3 _bulletGravity; // The recording's gravity, before each bullet's gravity scale.
        private float _longestBullet;

        // One tracer system per gravity scale, kept between recordings.
        private ParticleSystem[] _tracerSystems = new ParticleSystem[0];
        private float[] _tracerScales = new float[0];

        private int _nextBullet; // Into _bulletOrder: the next bullet to emit while playing.
        private float _tracerTime; // The clock when the tracers were last brought up to date.
        private bool _tracersStale; // A seek: start over instead of emitting as the clock goes.

        /// <summary>Copies the bullets from every bullet source of the recorder's last recording.</summary>
        private void GatherRecorderBullets()
        {
            TV_BulletSource[] sources = recorder_Singleton.BulletSources;
            int count = 0;
            foreach (TV_BulletSource source in sources) count += source.SpawnCount;
            AllocateBullets(count);

            int offset = 0;
            foreach (TV_BulletSource source in sources)
            {
                int n = source.SpawnCount;
                System.Array.Copy(source.SpawnSampleTimes, 0, _bulletSampleTimes, offset, n);
                System.Array.Copy(source.SpawnTimes, 0, _bulletSpawnTimes, offset, n);
                System.Array.Copy(source.DeathTimes, 0, _bulletDeathTimes, offset, n);
                System.Array.Copy(source.SpawnPositions, 0, _bulletPositions, offset, n);
                System.Array.Copy(source.SpawnVelocities, 0, _bulletVelocities, offset, n);
                System.Array.Copy(source.SpawnGravityScales, 0, _bulletGravityScales, offset, n);
                offset += n;
            }
            _bulletCount = count;
            _bulletGravity = Physics.gravity;
        }

        private void GatherReaderBullets(TV_CompactReader reader)
        {
            int count = reader.BulletCount;
            AllocateBullets(count);
            System.Array.Copy(reader.BulletSampleTimes, _bulletSampleTimes, count);
            System.Array.Copy(reader.BulletSpawnTimes, _bulletSpawnTimes, count);
            System.Array.Copy(reader.BulletDeathTimes, _bulletDeathTimes, count);
            System.Array.Copy(reader.BulletPositions, _bulletPositions, count);
            System.Array.Copy(reader.BulletVelocities, _bulletVelocities, count);
            System.Array.Copy(reader.BulletGravityScales, _bulletGravityScales, count);
            _bulletCount = count;
            _bulletGravity = reader.Gravity;
        }

        private void AllocateBullets(int count)
        {
            if (_bulletSpawnTimes.Length >= count) return;
            _bulletSampleTimes = new float[count];
            _bulletSpawnTimes = new float[count];
            _bulletDeathTimes = new float[count];
            _bulletPositions = new Vector3[count];
            _bulletVelocities = new Vector3[count];
            _bulletGravityScales = new float[count];
            _bulletOrder = new int[count];
            _bulletSystems = new int[count];
        }

        /// <summary>Sorts the bullets by spawn time, finds each one's tracer system, and clears the systems.</summary>
        private void PrepareTracers()
        {
            int count = _bulletCount;
            if (!tracerPrefab) count = 0;

            // Insertion sort, since bullets come nearly in spawn order already: by source, or by sample time.
            _longestBullet = 0f;
            for (int i = 0; i < count; i++)
            {
                float spawn = _bulletSpawnTimes[i];
                int j = i;
                while (j > 0 && _bulletSpawnTimes[_bulletOrder[j - 1]] > spawn)
                {
                    _bulletOrder[j] = _bulletOrder[j - 1];
                    j--;
                }
                _bulletOrder[j] = i;
                _longestBullet = Mathf.Max(_longestBullet, _bulletDeathTimes[i] - spawn);
                _bulletSystems[i] = TracerSystemFor(_bulletGravityScales[i]);
            }
            _bulletCount = count;

            // Gravity is in world units, so each system's is the bullet's scale over the table's.
            float physicsGravity = Physics.gravity.magnitude;
            float ratio = physicsGravity > 0f ? _bulletGravity.magnitude / physicsGravity : 0f;
            int systemCount = _tracerSystems.Length;
            for (int s = 0; s < systemCount; s++)
            {
                ParticleSystem.MainModule main = _tracerSystems[s].main;
                main.gravityModifierMultiplier = _tracerScales[s] * ratio * _inverseScale;
                _tracerSystems[s].Clear();
            }

            _tracersStale = true;
            UpdateTracerSpeed();
        }

        private int TracerSystemFor(float gravityScale)
        {
            int scaleCount = _tracerScales.Length;
            for (int s = 0; s < scaleCount; s++)
                if (Mathf.Approximately(_tracerScales[s], gravityScale)) return s;

            int count = _tracerSystems.Length;
            var systems = new ParticleSystem[count + 1];
            var scales = new float[count + 1];
            _tracerSystems.CopyTo(systems, 0);
            _tracerScales.CopyTo(scales, 0);

            GameObject copy = Instantiate(tracerPrefab.gameObject);
            copy.name = "Replay Tracers " + count;
            copy.SetActive(_awake); // The prefab may be a turned-off object in the scene.
            Transform tracers = copy.transform;
            tracers.SetParent(_mapRoot, false);
            tracers.localPosition = Vector3.zero;
            tracers.localRotation = Quaternion.identity;
            ParticleSystem system = copy.GetComponent<ParticleSystem>();
            if (_awake) system.Play(); // Emitted particles only move while the system plays. Paused, its speed is 0.
            systems[count] = system;
            scales[count] = gravityScale;
            _tracerSystems = systems;
            _tracerScales = scales;
            return count;
        }

        /// <summary>Emits the bullets the clock has passed, or after a seek, clears the tracers and emits the ones alive now.</summary>
        private void ApplyTracers()
        {
            if (_bulletCount == 0) return;

            float time = _time;
            if (_tracersStale || time < _tracerTime || time - _tracerTime > _CATCH_UP)
            {
                int systemCount = _tracerSystems.Length;
                for (int s = 0; s < systemCount; s++) _tracerSystems[s].Clear();

                // The first bullet that spawns after now, then back over the ones that may still be alive.
                int next = FirstBulletAfter(time);
                for (int k = next - 1; k >= 0; k--)
                {
                    int b = _bulletOrder[k];
                    if (_bulletSpawnTimes[b] < time - _longestBullet) break;
                    if (_bulletDeathTimes[b] > time) Emit(b, time);
                }
                _nextBullet = next;
                _tracersStale = false;
            }
            else
            {
                while (_nextBullet < _bulletCount && _bulletSpawnTimes[_bulletOrder[_nextBullet]] <= time)
                {
                    int b = _bulletOrder[_nextBullet];
                    if (_bulletDeathTimes[b] > time) Emit(b, time);
                    _nextBullet++;
                }
            }
            _tracerTime = time;
        }

        private int FirstBulletAfter(float time)
        {
            int low = 0;
            int high = _bulletCount;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (_bulletSpawnTimes[_bulletOrder[middle]] <= time) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        /// <summary>Emits a bullet where it is at a time, flying on from there until its death time.</summary>
        private void Emit(int bullet, float time)
        {
            float since = time - _bulletSampleTimes[bullet];
            Vector3 gravity = _bulletGravity * _bulletGravityScales[bullet];
            Vector3 position = _bulletPositions[bullet] + _bulletVelocities[bullet] * since + gravity * (0.5f * since * since);
            Vector3 velocity = _bulletVelocities[bullet] + gravity * since;

            var emit = new ParticleSystem.EmitParams();
            emit.position = (position - _worldCentre) * _inverseScale;
            emit.velocity = velocity * _inverseScale;
            emit.startLifetime = _bulletDeathTimes[bullet] - time;
            _tracerSystems[_bulletSystems[bullet]].Emit(emit, 1);
        }

        /// <summary>The tracers fly at the replay's speed, and stop while it's paused.</summary>
        private void UpdateTracerSpeed()
        {
            float speed = _isPlaying ? _speed : 0f;
            int systemCount = _tracerSystems.Length;
            for (int s = 0; s < systemCount; s++)
            {
                ParticleSystem.MainModule main = _tracerSystems[s].main;
                main.simulationSpeed = speed;
            }
        }

        private void SetTracersAwake(bool awake)
        {
            foreach (ParticleSystem system in _tracerSystems)
            {
                if (!awake) system.Clear();
                system.gameObject.SetActive(awake);
                if (awake) system.Play();
            }
            _tracersStale = true;
        }

        private void ClearTracers()
        {
            _bulletCount = 0;
            int systemCount = _tracerSystems.Length;
            for (int s = 0; s < systemCount; s++) _tracerSystems[s].Clear();
        }

        #endregion // TRACERS
    }
}
