
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Bullets fly a straight line plus gravity, so a replay doesn't move them in Udon. Each one is emitted into a particle
    /// system on the table as the clock passes its spawn time, at its position and velocity for that moment, and lives
    /// until its death time. A particle system has one gravity modifier, so there's one copy of the tracer prefab per
    /// gravity scale. The systems simulate at the replay's speed, and a seek clears them and emits the bullets alive then.
    /// Backwards, a bullet is emitted as the clock passes its death, and flies back the way it came: turning its velocity
    /// around is all that takes, since gravity bends the same path either way.
    /// After a load, missiles are grouped and bullets sorted over the next frames, about 1 ms a frame. They show once that's done.
    /// </remarks>
    public partial class TV_Player
    {
        #region TRACERS

        private const float _TRACER_WIDTH = 0.3f; // Metres, as SaccFlight's. The prefab's renderer stretches them.
        private const float _MIN_TRACER_WIDTH = 0.0008f; // Map units, so they still show zoomed out.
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
        private int[] _mergedOrder = new int[0]; // Where runs merge to, before it swaps with _bulletOrder.
        private Vector3 _bulletGravity; // The recording's gravity, before each bullet's gravity scale.
        private float _longestBullet;
        private float _tracerWidth; // In map units.

        // One tracer system per gravity scale, kept between recordings.
        private ParticleSystem[] _tracerSystems = new ParticleSystem[0];
        private float[] _tracerScales = new float[0];

        private int _nextBullet; // Into _bulletOrder: the next bullet to emit while playing.
        private float _tracerTime; // The clock when the tracers were last brought up to date.
        private bool _tracersStale; // A seek: start over instead of emitting as the clock goes.

        // Getting the bullets ready: they're sorted into runs, then pairs of runs merge until there's one. Bullets come
        // nearly in spawn order until the next gun's or burst's, which starts a new run.
        private const float _PREPARE_MILLISECONDS = 1f; // On top of the replay itself.
        private const int _PREPARE_CHUNK = 16; // Bullets between clock checks.
        private const int _EXACT_SYSTEMS = 8; // Tracer systems for exact gravity scales, before they're rounded.
        private const float _GRAVITY_STEPS = 8f; // Per 1 g, that tracer systems are made for after that.
        private const int _MAX_SHIFT = 16; // How many places back a bullet moves within its run. Past that, it starts a new one.
        private System.Diagnostics.Stopwatch _prepareWatch;
        private bool _preparing;
        private int _prepared; // Bullets sorted within their runs.
        private int _run; // The run being sorted, or the left one of the pair being merged.
        private int _runCount;
        private int[] _runStarts = new int[16]; // And where the last one ends.
        private int _mergeLeft;
        private int _mergeRight;
        private int _mergeOut;

        // When shooting starts: the first bullet after a while without any.
        private const float _BURST_GAP = 2f;
        private int _burstCursor; // Bullets looked at, in spawn order.
        private int _burstCount;
        private float[] _burstTimes = new float[16];

        // The timeline's marks.
        private TV_PlaybackControls _marksListener;
        private int _marksVersion;

        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _SetMarksListener(TV_PlaybackControls listener) => _marksListener = listener;
        internal int _GetMarksVersion() => _marksVersion;
        internal int _GetBurstCount() => _preparing ? 0 : _burstCount;
        internal float[] _GetBurstTimes() => _burstTimes;
        internal int _GetWeaponCount() => _trackCount;
        internal float _GetWeaponTime(int weapon) => _trackKinds[weapon] == _WEAPON_BOMB ? _trackReleaseTimes[weapon] : _trackStarts[weapon];
        internal bool _IsBomb(int weapon) => _trackKinds[weapon] == _WEAPON_BOMB;

        /// <summary>A chunk of looking for where shooting starts.</summary>
        private void BurstChunk()
        {
            int end = _burstCursor + _PREPARE_CHUNK < _bulletCount ? _burstCursor + _PREPARE_CHUNK : _bulletCount;
            for (int i = _burstCursor; i < end; i++)
            {
                float spawn = _bulletSpawnTimes[_bulletOrder[i]];
                if (i > 0 && spawn - _bulletSpawnTimes[_bulletOrder[i - 1]] < _BURST_GAP) continue;
                if (_burstCount == _burstTimes.Length)
                {
                    var grown = new float[_burstCount * 2];
                    _burstTimes.CopyTo(grown, 0);
                    _burstTimes = grown;
                }
                _burstTimes[_burstCount++] = spawn;
            }
            _burstCursor = end;
        }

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
            _mergedOrder = new int[count];
        }

        /// <summary>Clears the tracers, and starts getting the loaded bullets ready.</summary>
        private void PrepareTracers()
        {
            if (!tracerPrefab) _bulletCount = 0;
            _longestBullet = 0f;
            _prepared = 0;
            _burstCursor = 0;
            _burstCount = 0;
            _marksVersion++;
            _runCount = 1;
            _runStarts[0] = 0;
            _preparing = _bulletCount > 0 || _groupStage != _GROUP_DONE;
            _tracersStale = true;
            foreach (ParticleSystem system in _tracerSystems) system.Clear();
            if (!_preparing) return;

            if (_prepareWatch == null) _prepareWatch = new System.Diagnostics.Stopwatch();
        }

        /// <summary>Groups the weapons' samples, sorts the bullets by spawn time and finds each one's tracer system, a little at a time.</summary>
        private void Prepare()
        {
            _prepareWatch.Restart();
            do
            {
                if (_groupStage != _GROUP_DONE) GroupChunk();
                else if (_prepared < _bulletCount) SortChunk();
                else if (_runCount > 1) MergeChunk();
                else if (_burstCursor < _bulletCount) BurstChunk();
                else
                {
                    _preparing = false;
                    _marksVersion++;
                    if (_marksListener) _marksListener._OnMarksReady();
                    SetTracerGravity();
                    UpdateTracerSpeed();
                    ApplyTracers();
                    return;
                }
            } while (_prepareWatch.Elapsed.TotalMilliseconds < _PREPARE_MILLISECONDS);
        }

        /// <summary>An insertion sort within each run.</summary>
        private void SortChunk()
        {
            int[] order = _bulletOrder;
            int end = _prepared + _PREPARE_CHUNK < _bulletCount ? _prepared + _PREPARE_CHUNK : _bulletCount;
            for (int i = _prepared; i < end; i++)
            {
                int start = _runStarts[_runCount - 1];
                float spawn = _bulletSpawnTimes[i];
                if (i - start >= _MAX_SHIFT && _bulletSpawnTimes[order[i - _MAX_SHIFT]] > spawn)
                {
                    start = i;
                    StartRun(i);
                }
                int j = i;
                while (j > start && _bulletSpawnTimes[order[j - 1]] > spawn)
                {
                    order[j] = order[j - 1];
                    j--;
                }
                order[j] = i;
                _longestBullet = Mathf.Max(_longestBullet, _bulletDeathTimes[i] - spawn);
                _bulletSystems[i] = TracerSystemFor(_bulletGravityScales[i]);
            }
            _prepared = end;
            if (_prepared < _bulletCount) return;
            _runStarts[_runCount] = _bulletCount;
            _run = 0;
            StartMerge();
        }

        private void StartRun(int bullet)
        {
            if (_runCount + 1 >= _runStarts.Length) // With room for where the last one ends.
            {
                var grown = new int[_runStarts.Length * 2];
                _runStarts.CopyTo(grown, 0);
                _runStarts = grown;
            }
            _runStarts[_runCount++] = bullet;
        }

        /// <summary>Starts merging the pair of runs from _run on.</summary>
        private void StartMerge()
        {
            if (_run >= _runCount) return;
            _mergeLeft = _runStarts[_run];
            _mergeRight = _runStarts[_run + 1];
            _mergeOut = _mergeLeft;
        }

        private void MergeChunk()
        {
            int count = _runCount;
            if (_run >= count)
            {
                // Every pair is merged, so there are half as many runs.
                int[] merged = _mergedOrder;
                _mergedOrder = _bulletOrder;
                _bulletOrder = merged;
                int half = (count + 1) / 2;
                for (int i = 0; i < half; i++) _runStarts[i] = _runStarts[i * 2];
                _runStarts[half] = _bulletCount;
                _runCount = half;
                _run = 0;
                StartMerge();
                return;
            }

            int leftEnd = _runStarts[_run + 1];
            int rightEnd = _run + 2 <= count ? _runStarts[_run + 2] : leftEnd; // A last run without a partner merges with nothing.
            int left = _mergeLeft;
            int right = _mergeRight;
            int slot = _mergeOut;
            int[] order = _bulletOrder;
            int[] into = _mergedOrder;
            for (int i = 0; i < _PREPARE_CHUNK && left < leftEnd && right < rightEnd; i++)
            {
                int a = order[left];
                int b = order[right];
                if (_bulletSpawnTimes[b] < _bulletSpawnTimes[a])
                {
                    into[slot++] = b;
                    right++;
                }
                else
                {
                    into[slot++] = a;
                    left++;
                }
            }
            if (left < leftEnd && right < rightEnd)
            {
                _mergeLeft = left;
                _mergeRight = right;
                _mergeOut = slot;
                return;
            }

            // One of them is used up.
            System.Array.Copy(order, left, into, slot, leftEnd - left);
            System.Array.Copy(order, right, into, slot + leftEnd - left, rightEnd - right);
            _run += 2;
            StartMerge();
        }

        /// <summary>Gravity is in world units, so each system's is the bullet's scale over the table's.</summary>
        private void SetTracerGravity()
        {
            float physicsGravity = Physics.gravity.magnitude;
            float ratio = physicsGravity > 0f ? _bulletGravity.magnitude / physicsGravity : 0f;
            int systemCount = _tracerSystems.Length;
            for (int s = 0; s < systemCount; s++)
            {
                ParticleSystem.MainModule main = _tracerSystems[s].main;
                main.gravityModifierMultiplier = _tracerScales[s] * ratio * _particleScale * _heightScale; // It only pulls down, so it stretches with heights.
            }
            // As much bigger as the aircraft are, and never so thin they're lost, scaled likewise.
            _tracerWidth = Mathf.Max(_TRACER_WIDTH * _particleScale * _objectScale, _MIN_TRACER_WIDTH * _preferredScale);
        }

        /// <summary>
        /// The tracer system for a gravity scale. Past the first few scales, it's rounded to an eighth of a g, so a file with
        /// a scale for each bullet, such as an older conversion from another game, doesn't make a system for each.
        /// </summary>
        private int TracerSystemFor(float gravityScale)
        {
            int scaleCount = _tracerScales.Length;
            for (int s = 0; s < scaleCount; s++)
                if (Mathf.Approximately(_tracerScales[s], gravityScale)) return s;
            if (scaleCount >= _EXACT_SYSTEMS)
            {
                gravityScale = Mathf.Round(gravityScale * _GRAVITY_STEPS) / _GRAVITY_STEPS;
                for (int s = 0; s < scaleCount; s++)
                    if (Mathf.Approximately(_tracerScales[s], gravityScale)) return s;
            }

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
            tracers.localPosition = -_shift;
            tracers.localScale = Vector3.one * (_inverseScale / _particleScale);
            tracers.localRotation = Quaternion.identity;
            ParticleSystem system = copy.GetComponent<ParticleSystem>();
            AddCutMaterial(copy.GetComponent<Renderer>().material);
            UpdateCut();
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
            if (_bulletCount == 0 || _preparing) return;

            float time = _time;
            bool back = _speed < 0f;
            float passed = back ? _tracerTime - time : time - _tracerTime;
            if (_tracersStale || passed < 0f || passed > _CATCH_UP)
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
            else if (back)
            {
                // The ones that died since, in the world's time, are alive again.
                if (passed > 0f)
                {
                    for (int k = FirstBulletAfter(time) - 1; k >= 0; k--)
                    {
                        int b = _bulletOrder[k];
                        if (_bulletSpawnTimes[b] < time - _longestBullet) break;
                        if (_bulletDeathTimes[b] > time && _bulletDeathTimes[b] <= _tracerTime) Emit(b, time);
                    }
                }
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

        /// <summary>Emits a bullet where it is at a time, flying on from there until its death time, or back until its spawn.</summary>
        private void Emit(int bullet, float time)
        {
            float since = time - _bulletSampleTimes[bullet];
            Vector3 gravity = _bulletGravity * _bulletGravityScales[bullet];
            Vector3 position = _bulletPositions[bullet] + _bulletVelocities[bullet] * since + gravity * (0.5f * since * since);
            Vector3 velocity = _bulletVelocities[bullet] + gravity * since;

            float life = _bulletDeathTimes[bullet] - time;
            if (_speed < 0f)
            {
                velocity = -velocity;
                life = time - _bulletSpawnTimes[bullet];
            }
            Vector3 place = MapPlace(position, _inverseScale);
            // Only if it could come into view, and no longer than it takes to cross it. Its shader fades it.
            Vector3 local = place - _shift;
            float speed = Mathf.Max(Stretched(velocity).magnitude * _inverseScale, 0.001f);
            float outside = Mathf.Sqrt(local.x * local.x + local.z * local.z);
            if (outside > _viewRadius + speed * life) return;
            life = Mathf.Min(life, (outside + _viewRadius) / speed);

            // At the scale the systems were laid out at, which their transforms scale to the zoom's.
            var emit = new ParticleSystem.EmitParams();
            emit.position = MapPlace(position, _particleScale);
            emit.velocity = Stretched(velocity) * _particleScale;
            emit.startLifetime = life;
            emit.startSize = _tracerWidth;
            _tracerSystems[_bulletSystems[bullet]].Emit(emit, 1);
        }

        /// <summary>The tracers fly at the replay's speed, and stop while it's paused.</summary>
        private void UpdateTracerSpeed()
        {
            float speed = _isPlaying ? Mathf.Abs(_speed) : 0f;
            int systemCount = _tracerSystems.Length;
            for (int s = 0; s < systemCount; s++)
            {
                ParticleSystem.MainModule main = _tracerSystems[s].main;
                main.simulationSpeed = speed;
            }
            SetDecoySpeed(_speed > 0f ? speed : 0f); // Backwards, they're placed each frame instead.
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
            _burstCount = 0;
            _marksVersion++;
            _preparing = false;
            int systemCount = _tracerSystems.Length;
            for (int s = 0; s < systemCount; s++) _tracerSystems[s].Clear();
        }

        #endregion // TRACERS
    }
}
