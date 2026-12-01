
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Missiles and bombs on the table, from launch to where they ended. A guided weapon moves along its samples on the
    /// same curve as the aircraft. A bomb follows its fall, worked out from its release with gravity and drag, nose along
    /// its velocity. One that exploded gets a small explosion. Models come from a pool per kind, so only the weapons in
    /// the air at the clock's time have one.
    /// </remarks>
    public partial class TV_Player
    {
        #region WEAPONS

        private const int _WEAPON_GUIDED = 0;
        private const int _WEAPON_BOMB = 1;
        private const int _WEAPON_GROUND_ATTACK = 2;
        private const float _WEAPON_EXPLOSION_RADIUS = 15f; // World metres.
        private const float _WEAPON_EXPLOSION_SECONDS = 1f;

        private int _trackCount;
        private int[] _trackKinds = new int[0];
        private bool[] _trackGroundAttack = new bool[0]; // Shown with its own model.
        private float[] _trackStarts = new float[0];
        private float[] _trackEnds = new float[0];
        private bool[] _trackExploded = new bool[0];
        private Vector3[] _trackEndPositions = new Vector3[0];
        private float[] _trackReleaseTimes = new float[0];
        private Vector3[] _trackReleasePositions = new Vector3[0];
        private Vector3[] _trackReleaseVelocities = new Vector3[0];
        private float[] _trackDrags = new float[0];
        private float[] _trackFixedSteps = new float[0];
        private Vector3 _weaponGravity;

        // Where the clock has got to among the tracks by launch, and the ones in the air or exploding then.
        private int[] _trackOrder = new int[0];
        private float _longestTrack;
        private int _trackCursor;
        private float _trackTime;
        private int[] _activeTracks = new int[0];
        private int _activeCount;

        // Guided weapons' samples, grouped by track.
        private int[] _trackSampleStarts = new int[0];
        private int[] _trackSampleCounts = new int[0];
        private float[] _weaponTimes = new float[0];
        private Vector3[] _weaponPositions = new Vector3[0];
        private Quaternion[] _weaponRotations = new Quaternion[0];

        // The recorder's samples while they're being grouped, after a load.
        private const int _GROUP_DONE = 0;
        private const int _GROUP_COUNTING = 1;
        private const int _GROUP_FILLING = 2;
        private int _groupStage;
        private int _groupCount;
        private int _grouped;
        private int[] _groupNext = new int[0];
        private int[] _looseTracks = new int[0];
        private float[] _looseTimes = new float[0];
        private Vector3[] _loosePositions = new Vector3[0];
        private Quaternion[] _looseRotations = new Quaternion[0];

        // Pools, kept between recordings.
        private Transform[] _missiles = new Transform[0];
        private Transform[] _groundMissiles = new Transform[0];
        private Transform[] _bombs = new Transform[0];
        private Transform[] _bursts = new Transform[0];
        private Renderer[] _burstRenderers = new Renderer[0];
        private int _missilesShown;
        private int _groundMissilesShown;
        private int _bombsShown;
        private int _burstsShown;

        private void GatherRecorderWeapons()
        {
            TV_Recorder r = recorder_Singleton;
            CopyTracks(r.TrackCount, r.TrackKinds, r.TrackStarts, r.TrackEnds, r.TrackExploded, r.TrackEndPositions, r.TrackReleaseTimes,
                r.TrackReleasePositions, r.TrackReleaseVelocities, r.TrackDrags, r.TrackFixedSteps, r.TrackLaunchers, r.TrackNames);
            _weaponGravity = Physics.gravity;

            // The recorder's samples are in time order among all weapons, so they're grouped by track over the next frames.
            // Copied first, since a new recording writes over the recorder's.
            int samples = r.WeaponSampleCount;
            _groupCount = samples;
            if (_looseTracks.Length < samples)
            {
                _looseTracks = new int[samples];
                _looseTimes = new float[samples];
                _loosePositions = new Vector3[samples];
                _looseRotations = new Quaternion[samples];
            }
            System.Array.Copy(r.WeaponSampleTracks, _looseTracks, samples);
            System.Array.Copy(r.WeaponSampleTimes, _looseTimes, samples);
            System.Array.Copy(r.WeaponSamplePositions, _loosePositions, samples);
            System.Array.Copy(r.WeaponSampleRotations, _looseRotations, samples);
            AllocateWeaponSamples(samples);
            System.Array.Clear(_trackSampleCounts, 0, _trackSampleCounts.Length);
            _groupStage = samples > 0 ? _GROUP_COUNTING : _GROUP_DONE;
            _grouped = 0;
            if (samples > 0) HideWeapons();
        }

        /// <summary>A chunk of counting each track's samples, or of putting them in their places.</summary>
        private void GroupChunk()
        {
            int end = _grouped + _PREPARE_CHUNK < _groupCount ? _grouped + _PREPARE_CHUNK : _groupCount;
            int[] tracks = _looseTracks;
            if (_groupStage == _GROUP_COUNTING)
            {
                for (int i = _grouped; i < end; i++) _trackSampleCounts[tracks[i]]++;
                _grouped = end;
                if (_grouped < _groupCount) return;
                int offset = 0;
                for (int t = 0; t < _trackCount; t++)
                {
                    _trackSampleStarts[t] = offset;
                    offset += _trackSampleCounts[t];
                }
                _groupNext = new int[_trackCount];
                System.Array.Copy(_trackSampleStarts, _groupNext, _trackCount);
                _groupStage = _GROUP_FILLING;
                _grouped = 0;
                return;
            }

            for (int i = _grouped; i < end; i++)
            {
                int slot = _groupNext[tracks[i]]++;
                _weaponTimes[slot] = _looseTimes[i];
                _weaponPositions[slot] = _loosePositions[i];
                _weaponRotations[slot] = _looseRotations[i];
            }
            _grouped = end;
            if (_grouped < _groupCount) return;
            _groupStage = _GROUP_DONE;
            ApplyWeapons();
        }

        private void GatherReaderWeapons(TV_CompactReader reader)
        {
            CopyTracks(reader.TrackCount, reader.TrackKinds, reader.TrackStarts, reader.TrackEnds, reader.TrackExploded, reader.TrackEndPositions,
                reader.TrackReleaseTimes, reader.TrackReleasePositions, reader.TrackReleaseVelocities, reader.TrackDrags, reader.TrackFixedSteps, reader.TrackLaunchers, reader.TrackNames);
            _weaponGravity = reader.Gravity;
            _groupStage = _GROUP_DONE;
            System.Array.Copy(reader.TrackSampleStarts, _trackSampleStarts, _trackCount);
            System.Array.Copy(reader.TrackSampleCounts, _trackSampleCounts, _trackCount);
            int samples = reader.WeaponSampleCount;
            AllocateWeaponSamples(samples);
            System.Array.Copy(reader.WeaponSampleTimes, _weaponTimes, samples);
            System.Array.Copy(reader.WeaponSamplePositions, _weaponPositions, samples);
            System.Array.Copy(reader.WeaponSampleRotations, _weaponRotations, samples);
        }

        private void CopyTracks(int count, int[] kinds, float[] starts, float[] ends, bool[] exploded, Vector3[] endPositions, float[] releaseTimes,
            Vector3[] releasePositions, Vector3[] releaseVelocities, float[] drags, float[] steps, int[] launchers, string[] names)
        {
            if (_trackKinds.Length < count)
            {
                _trackKinds = new int[count];
                _trackGroundAttack = new bool[count];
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
            }
            _trackCount = count;
            System.Array.Copy(kinds, _trackKinds, count);
            System.Array.Copy(launchers, _trackLaunchers, count);
            System.Array.Copy(starts, _trackStarts, count);
            System.Array.Copy(ends, _trackEnds, count);
            System.Array.Copy(exploded, _trackExploded, count);
            System.Array.Copy(endPositions, _trackEndPositions, count);
            System.Array.Copy(releaseTimes, _trackReleaseTimes, count);
            System.Array.Copy(releasePositions, _trackReleasePositions, count);
            System.Array.Copy(releaseVelocities, _trackReleaseVelocities, count);
            System.Array.Copy(drags, _trackDrags, count);
            System.Array.Copy(steps, _trackFixedSteps, count);
            // Recordings from before ground attack missiles had a kind of their own only have their names to go by.
            for (int t = 0; t < count; t++)
                _trackGroundAttack[t] = groundMissileModel && (kinds[t] == _WEAPON_GROUND_ATTACK || (kinds[t] != _WEAPON_BOMB && names[t].StartsWith("AGM")));
        }

        /// <summary>The tracks by launch time. They come in that order already, so the insertion sort has nothing to do.</summary>
        private void PrepareWeapons()
        {
            if (_trackOrder.Length < _trackCount)
            {
                _trackOrder = new int[_trackCount];
                _activeTracks = new int[_trackCount];
            }
            for (int t = 0; t < _trackCount; t++)
            {
                float start = _trackStarts[t];
                int j = t;
                while (j > 0 && _trackStarts[_trackOrder[j - 1]] > start)
                {
                    _trackOrder[j] = _trackOrder[j - 1];
                    j--;
                }
                _trackOrder[j] = t;
            }
            _longestTrack = 0f;
            for (int t = 0; t < _trackCount; t++) _longestTrack = Mathf.Max(_longestTrack, _trackEnds[t] - _trackStarts[t]);
            PrepareWeaponTrails();
            _trackTime = float.PositiveInfinity; // So the first time starts from the beginning.
        }

        private void AllocateWeaponSamples(int count)
        {
            if (_weaponTimes.Length >= count) return;
            _weaponTimes = new float[count];
            _weaponPositions = new Vector3[count];
            _weaponRotations = new Quaternion[count];
        }

        /// <summary>Shows the weapons in the air at the clock's time, and the explosions of the ones that just hit.</summary>
        private void ApplyWeapons()
        {
            if (_groupStage != _GROUP_DONE) return;
            int missiles = 0;
            int groundMissiles = 0;
            int bombs = 0;
            int bursts = 0;
            float time = _time;

            // Forward, only the launches since the last time join the ones in the air. Back, all the ones that may still show.
            if (time < _trackTime)
            {
                float from = time - _longestTrack - Mathf.Max(_WEAPON_EXPLOSION_SECONDS, ribbonSeconds);
                int low = 0;
                int high = _trackCount;
                while (low < high)
                {
                    int middle = (low + high) / 2;
                    if (_trackStarts[_trackOrder[middle]] < from) low = middle + 1;
                    else high = middle;
                }
                _trackCursor = low;
                _activeCount = 0;
                HideLaterWeaponTrails(time);
            }
            _trackTime = time;
            bool trails = ShowsWeaponTrails();
            if (_weaponTrailMaterial) _weaponTrailMaterial.SetFloat(_ribbonNowId, time);
            while (_trackCursor < _trackCount && _trackStarts[_trackOrder[_trackCursor]] <= time) _activeTracks[_activeCount++] = _trackOrder[_trackCursor++];

            int active = _activeCount;
            int kept = 0;
            int wanted = -1;
            for (int i = 0; i < active; i++)
            {
                int t = _activeTracks[i];
                float end = _trackEnds[t];
                float over = _trackExploded[t] ? end + _WEAPON_EXPLOSION_SECONDS : end;
                if (time >= (trails ? Mathf.Max(over, end + ribbonSeconds) : over))
                {
                    HideWeaponTrail(t);
                    continue;
                }
                _activeTracks[kept++] = t;
                if (trails && _trackTrails[t] < 0) wanted = t; // The newest one first.

                if (time < end)
                {
                    bool isBomb = _trackKinds[t] == _WEAPON_BOMB;
                    bool isGroundAttack = _trackGroundAttack[t];
                    if (!isGroundAttack && !(isBomb ? bombModel : missileModel)) continue;

                    Vector3 position;
                    Quaternion rotation;
                    if (isBomb)
                    {
                        float since = Mathf.Max(time - _trackReleaseTimes[t], 0f);
                        position = BombPosition(t, since);
                        rotation = Quaternion.LookRotation(BombVelocity(t, since), Vector3.up);
                    }
                    else if (!GuidedPose(t, time, out position, out rotation)) continue;

                    Vector3 place = (position - _worldCentre) * _inverseScale - _shift;
                    if (_zoomed && !IsOverTable(place)) continue;
                    Transform model = isBomb ? PooledWeapon(_WEAPON_BOMB, bombs++)
                        : isGroundAttack ? PooledWeapon(_WEAPON_GROUND_ATTACK, groundMissiles++) : PooledWeapon(_WEAPON_GUIDED, missiles++);
                    model.localPosition = place;
                    model.localRotation = rotation;
                    continue;
                }

                if (!explosionPrefab || time >= over || !_trackExploded[t]) continue;
                Vector3 burstPlace = (_trackEndPositions[t] - _worldCentre) * _inverseScale - _shift;
                if (_zoomed && !IsOverTable(burstPlace)) continue;
                float s = (time - end) / _WEAPON_EXPLOSION_SECONDS;
                Transform burst = PooledBurst(bursts);
                burst.localPosition = burstPlace;
                burst.localScale = Vector3.one * (2f * _WEAPON_EXPLOSION_RADIUS * _inverseScale * _objectScale * (1f - (1f - s) * (1f - s)));
                Renderer burstRenderer = _burstRenderers[bursts];
                if (burstRenderer)
                {
                    Color color = _explosionColor;
                    color.a *= 1f - s;
                    _propertyBlock.SetColor(fadeColorProperty, color);
                    burstRenderer.SetPropertyBlock(_propertyBlock);
                }
                bursts++;
            }

            _activeCount = kept;
            _weaponTrailWanted = wanted;
            if (wanted >= 0) enabled = true;
            if (missiles < _missilesShown) HidePooled(_missiles, missiles, _missilesShown);
            if (groundMissiles < _groundMissilesShown) HidePooled(_groundMissiles, groundMissiles, _groundMissilesShown);
            if (bombs < _bombsShown) HidePooled(_bombs, bombs, _bombsShown);
            if (bursts < _burstsShown) HidePooled(_bursts, bursts, _burstsShown);
            _missilesShown = missiles;
            _groundMissilesShown = groundMissiles;
            _bombsShown = bombs;
            _burstsShown = bursts;
        }

        /// <summary>A guided weapon between its samples, on a Hermite curve with tangents from the samples on either side.</summary>
        private bool GuidedPose(int track, float time, out Vector3 position, out Quaternion rotation)
        {
            int first = _trackSampleStarts[track];
            int count = _trackSampleCounts[track];
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (count == 0) return false;

            int last = first + count - 1;
            if (time <= _weaponTimes[first] || count == 1)
            {
                position = _weaponPositions[first];
                rotation = _weaponRotations[first];
                return true;
            }
            if (time >= _weaponTimes[last])
            {
                position = _weaponPositions[last];
                rotation = _weaponRotations[last];
                return true;
            }

            // The last sample at or before the time.
            int low = first;
            int high = last;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (_weaponTimes[middle] <= time) low = middle;
                else high = middle - 1;
            }
            int a = low;
            int b = a + 1;
            int before = a > first ? a - 1 : a;
            int after = b < last ? b + 1 : b;
            float t0 = _weaponTimes[a];
            float t1 = _weaponTimes[b];
            float length = t1 - t0;
            float s = length > 0f ? (time - t0) / length : 0f;
            Vector3 p0 = _weaponPositions[a];
            Vector3 p1 = _weaponPositions[b];
            float spanIn = t1 - _weaponTimes[before];
            float spanOut = _weaponTimes[after] - t0;
            Vector3 m0 = spanIn > 0f ? (p1 - _weaponPositions[before]) * (length / spanIn) : Vector3.zero;
            Vector3 m1 = spanOut > 0f ? (_weaponPositions[after] - p0) * (length / spanOut) : Vector3.zero;
            float s2 = s * s;
            float s3 = s2 * s;
            position = (2f * s3 - 3f * s2 + 1f) * p0 + (s3 - 2f * s2 + s) * m0 + (3f * s2 - 2f * s3) * p1 + (s3 - s2) * m1;
            rotation = Quaternion.Slerp(_weaponRotations[a], _weaponRotations[b], s);
            return true;
        }

        /// <summary>Unity's drag step solved for a number of steps, as the converter's Weapons class and SaccFlight's CCIP predictor do.</summary>
        private Vector3 BombPosition(int track, float since)
        {
            float dt = _trackFixedSteps[track] > 0f ? _trackFixedSteps[track] : 0.02f;
            float n = since / dt;
            float a = 1f - _trackDrags[track] * dt;
            Vector3 v0 = _trackReleaseVelocities[track];
            if (Mathf.Abs(1f - a) < 1e-7f) return _trackReleasePositions[track] + dt * (n * v0 + _weaponGravity * (dt * n * (n + 1f) / 2f));
            float sum = a * (1f - Mathf.Pow(a, n)) / (1f - a);
            return _trackReleasePositions[track] + dt * (v0 * sum + _weaponGravity * (dt * a / (1f - a) * (n - sum)));
        }

        private Vector3 BombVelocity(int track, float since)
        {
            float dt = _trackFixedSteps[track] > 0f ? _trackFixedSteps[track] : 0.02f;
            float n = since / dt;
            float a = 1f - _trackDrags[track] * dt;
            Vector3 v0 = _trackReleaseVelocities[track];
            if (Mathf.Abs(1f - a) < 1e-7f) return v0 + _weaponGravity * (dt * n);
            return v0 * Mathf.Pow(a, n) + _weaponGravity * (dt * a * (1f - Mathf.Pow(a, n)) / (1f - a));
        }

        private Transform PooledWeapon(int kind, int index)
        {
            bool bomb = kind == _WEAPON_BOMB;
            bool groundAttack = kind == _WEAPON_GROUND_ATTACK;
            Transform[] pool = bomb ? _bombs : groundAttack ? _groundMissiles : _missiles;
            if (index >= pool.Length)
            {
                var grown = new Transform[pool.Length + 4];
                pool.CopyTo(grown, 0);
                int grownCount = grown.Length;
                for (int i = pool.Length; i < grownCount; i++)
                {
                    GameObject prefab = bomb ? bombModel : groundAttack ? groundMissileModel : missileModel;
                    GameObject model = Instantiate(prefab);
                    model.name = (bomb ? "Replay Bomb " : groundAttack ? "Replay Ground Missile " : "Replay Missile ") + i;
                    model.transform.SetParent(_mapRoot, false);
                    model.transform.localScale = prefab.transform.localScale * (_inverseScale * _objectScale);
                    AddWeaponOutline(model, prefab);
                    model.SetActive(false);
                    grown[i] = model.transform;
                }
                pool = grown;
                if (bomb) _bombs = pool;
                else if (groundAttack) _groundMissiles = pool;
                else _missiles = pool;
            }
            Transform pooled = pool[index];
            if (!pooled.gameObject.activeSelf) pooled.gameObject.SetActive(true);
            return pooled;
        }

        private Transform PooledBurst(int index)
        {
            if (index >= _bursts.Length)
            {
                var grown = new Transform[_bursts.Length + 4];
                var renderers = new Renderer[grown.Length];
                _bursts.CopyTo(grown, 0);
                _burstRenderers.CopyTo(renderers, 0);
                int grownCount = grown.Length;
                for (int i = _bursts.Length; i < grownCount; i++)
                {
                    GameObject burst = Instantiate(explosionPrefab);
                    burst.name = "Replay Weapon Explosion " + i;
                    burst.transform.SetParent(_mapRoot, false);
                    burst.SetActive(false);
                    grown[i] = burst.transform;
                    renderers[i] = burst.GetComponentInChildren<Renderer>(true);
                }
                _bursts = grown;
                _burstRenderers = renderers;

                // The same colour deaths fade from, in case there's been no death to set it.
                Renderer first = renderers.Length > 0 ? renderers[0] : null;
                if (first && first.sharedMaterial && first.sharedMaterial.HasProperty(fadeColorProperty))
                    _explosionColor = first.sharedMaterial.GetColor(fadeColorProperty);
            }
            Transform pooled = _bursts[index];
            if (!pooled.gameObject.activeSelf) pooled.gameObject.SetActive(true);
            return pooled;
        }

        /// <summary>Turns off the pooled objects that were shown last time but aren't now.</summary>
        private static void HidePooled(Transform[] pool, int shown, int shownBefore)
        {
            int end = Mathf.Min(shownBefore, pool.Length);
            for (int i = shown; i < end; i++)
                pool[i].gameObject.SetActive(false);
        }

        private void ClearWeapons()
        {
            _trackCount = 0;
            _groupStage = _GROUP_DONE;
            HideWeapons();
        }

        private void HideWeapons()
        {
            HideWeaponTrails();
            HidePooled(_missiles, 0, _missilesShown);
            HidePooled(_groundMissiles, 0, _groundMissilesShown);
            HidePooled(_bombs, 0, _bombsShown);
            HidePooled(_bursts, 0, _burstsShown);
            _missilesShown = 0;
            _groundMissilesShown = 0;
            _bombsShown = 0;
            _burstsShown = 0;
        }

        #endregion // WEAPONS
    }
}
