
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Like a live stream: it follows the capture as it grows, or the viewer goes back in it and plays it like a
    /// recording until they catch up, or go live again. Following, it's a few frames behind, so there's always a frame after the pair it's
    /// in and the curves are the replay's. Frames are the recorder's own arrays. What else comes in is added to what a load
    /// gets ready: bullets go in their place in the spawn order, and a weapon's samples in a block of its own that moves to
    /// a bigger one when it's full. New kills, pilots and the like get their parts ready again, which is rare.
    /// </remarks>
    public partial class TV_Player
    {
        #region LIVE

        private const float _LIVE_FRAMES = 2.5f; // How far behind, in the recorder's frames.
        private const float _LIVE_AHEAD = 0.5f; // Seconds a bomb's trail goes on past the last frame.
        private const float _LIVE_SNAP = 0.5f; // Seconds. Seeking this close to live goes live.
        private const float _LIVE_TRAIL_DONE = 1f; // Seconds after its end that a trail is whole.
        private const int _LIVE_ROOM = 32; // Samples a weapon has room for at first.

        private bool _live;
        private bool _liveFollowing; // At the live edge, rather than back in the capture.
        private int _liveCapture; // The recorder's capture that's loaded, or 0.
        private double _liveStart;
        private float _liveDelay;
        private int _liveSteps;
        private int[] _liveBullets = new int[0]; // How many of each source's are here.
        private int _liveSamples; // How many of the recorder's weapon samples are here.
        private int _liveSampleEnd; // Where the last block ends.
        private int[] _liveRoom = new int[0]; // Each track's block.
        private int[] _liveTrailSteps = new int[0]; // The step each track's trail was made at.
        private int _liveDone; // The tracks before it have ended.
        private int _liveTrailCursor;

        /// <summary>Whether it's at the live edge.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal bool _IsFollowingLive() => _live && _liveFollowing;

        /// <summary>Where live is now, the end of what can be watched.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal float _GetLiveTime() => _live && _isLoaded ? LiveTime() : _duration;

        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _GoLive() => GoLive_Internal();

        /// <summary>Shows what the recorder captures now, until it's turned off, which leaves nothing loaded.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _SetLive(bool live)
        {
            if (live == _live) return;
            if (live)
            {
                Unload_Internal();
                SetSpeed_Internal(1f);
                _live = true;
                _liveFollowing = true;
                WatchLive(_awake);
                UpdateEnabled();
                return;
            }
            if (_awake) WatchLive(false);
            _live = false;
            _liveCapture = 0;
            Unload_Internal();
        }

        private void WatchLive(bool watch)
        {
            recorder_Singleton._Watch(watch ? 1 : -1);
            _liveCapture = 0; // Whatever there is then is loaded again.
        }

        private float LiveTime() => _frameCount == 0 ? 0f : Mathf.Clamp((float)(Time.timeAsDouble - _liveStart) - _liveDelay, _frameTimes[0], _duration);

        /// <summary>Back to where it's happening now.</summary>
        private void GoLive_Internal()
        {
            if (!_live) return;
            _liveFollowing = true;
            SetSpeed_Internal(1f);
            _tracersStale = true;
            _decoysStale = true;
            _time = LiveTime();
            SetPlaying(true);
        }

        /// <summary>Every frame: adds what's new.</summary>
        private void LiveStep()
        {
            int capture = recorder_Singleton._GetCapture();
            if (capture == 0)
            {
                recorder_Singleton._StartLive(); // It can't while a recording is being saved or exported, so it's tried again.
                return;
            }
            if (capture != _liveCapture)
            {
                LoadLive(capture);
                return;
            }
            int frames = recorder_Singleton.FrameCount;
            if (frames != _frameCount) AddLive(frames);
        }

        private void LoadLive(int capture)
        {
            // Again after the capture dropped its oldest part, so someone watching an earlier part stays there.
            bool again = _liveCapture != 0 && _isLoaded;
            float was = _time;
            bool playing = _isPlaying;
            _liveCapture = capture;
            _liveStart = recorder_Singleton._GetCaptureStart();
            _liveDelay = _LIVE_FRAMES * recorder_Singleton._GetFrameSeconds();
            _liveSteps = 0;
            _liveSamples = 0;
            _liveSampleEnd = 0;
            _liveDone = 0;
            int sources = recorder_Singleton.BulletSources.Length;
            _liveBullets = new int[sources];

            ReadRecorder();
            // The bullets that are there now are sorted a little at a time, like a recording's. New ones go in their places.
            GatherRecorderBullets();
            TV_BulletSource[] all = recorder_Singleton.BulletSources;
            for (int s = 0; s < sources; s++) _liveBullets[s] = all[s].SpawnCount;
            _trackCount = 0;
            _weaponGravity = Physics.gravity;
            _groupStage = _GROUP_DONE;
            Load();

            _pair = -1;
            _focusPair = -1;
            AddLive(_frameCount);
            if (again && !_liveFollowing)
            {
                _time = Mathf.Clamp(was, _trimStart, LiveTime());
                SetPlaying(playing);
            }
            else
            {
                _time = LiveTime();
                SetPlaying(true);
            }
            ApplyTime();
        }

        private void AddLive(int frames)
        {
            // A pair that didn't have the frame after it yet gets it.
            if (_pair + 2 >= _frameCount) _pair = -1;
            _frameCount = frames;
            _duration = _frameTimes[frames - 1];
            _trimEnd = _duration;
            _liveSteps++;

            AddLiveEvents();
            if (tracerPrefab && !_preparing) AddLiveBullets();
            AddLiveWeapons();
            LengthenRibbon();
        }

        #endregion // LIVE

        #region LIVE EVENTS

        private void AddLiveEvents()
        {
            int count = recorder_Singleton.EventCount;
            int before = _eventCount;
            if (count == before) return;
            // They may have grown.
            _eventTimes = recorder_Singleton.EventTimes;
            _eventKinds = recorder_Singleton.EventKinds;
            _eventVehicles = recorder_Singleton.EventVehicles;
            _eventOthers = recorder_Singleton.EventOthers;
            _eventTexts = recorder_Singleton.EventTexts;
            _eventCount = count;

            bool states = false;
            bool deaths = false;
            for (int e = before; e < count; e++)
            {
                int kind = _eventKinds[e];
                if (kind == _EVENT_PILOT || kind == _EVENT_LEFT || kind == _EVENT_RETURNED) states = true;
                if (kind == _EVENT_DESTROYED || kind == _EVENT_RESPAWNED || kind == _EVENT_RETURNED) deaths = true;
            }
            if (states) PrepareEvents();
            if (deaths) PrepareDeaths();
            AddDecoys(before);
        }

        #endregion // LIVE EVENTS

        #region LIVE BULLETS

        private void AddLiveBullets()
        {
            TV_BulletSource[] sources = recorder_Singleton.BulletSources;
            int sourceCount = sources.Length;
            int systems = _tracerSystems.Length;
            for (int s = 0; s < sourceCount; s++)
            {
                TV_BulletSource source = sources[s];
                int count = source.SpawnCount;
                int seen = _liveBullets[s];
                if (count <= seen) continue;
                _liveBullets[s] = count;

                float[] sampleTimes = source.SpawnSampleTimes;
                float[] spawnTimes = source.SpawnTimes;
                float[] deathTimes = source.DeathTimes;
                Vector3[] positions = source.SpawnPositions;
                Vector3[] velocities = source.SpawnVelocities;
                float[] scales = source.SpawnGravityScales;
                for (int i = seen; i < count; i++)
                {
                    if (_bulletCount == _bulletSpawnTimes.Length) GrowBullets();
                    int b = _bulletCount;
                    _bulletSampleTimes[b] = sampleTimes[i];
                    _bulletSpawnTimes[b] = spawnTimes[i];
                    _bulletDeathTimes[b] = deathTimes[i];
                    _bulletPositions[b] = positions[i];
                    _bulletVelocities[b] = velocities[i];
                    _bulletGravityScales[b] = scales[i];
                    _bulletSystems[b] = TracerSystemFor(scales[i]);
                    _longestBullet = Mathf.Max(_longestBullet, deathTimes[i] - spawnTimes[i]);
                    PlaceBullet(b, spawnTimes[i]);
                    _bulletCount = b + 1;
                }
            }
            if (_tracerSystems.Length == systems) return;
            SetTracerGravity();
            UpdateTracerSpeed();
        }

        /// <summary>Puts a new bullet in the spawn order. It's one of the newest, so it doesn't have far to go.</summary>
        private void PlaceBullet(int bullet, float spawn)
        {
            int j = _bulletCount;
            while (j > 0 && _bulletSpawnTimes[_bulletOrder[j - 1]] > spawn)
            {
                _bulletOrder[j] = _bulletOrder[j - 1];
                j--;
            }
            _bulletOrder[j] = bullet;
            // One that was found late, after a hitch, starts in the middle of its flight.
            if (j < _nextBullet) _tracersStale = true;
        }

        private void GrowBullets()
        {
            int capacity = Mathf.Max(256, _bulletCount * 2);
            _bulletSampleTimes = GrownFloats(_bulletSampleTimes, capacity);
            _bulletSpawnTimes = GrownFloats(_bulletSpawnTimes, capacity);
            _bulletDeathTimes = GrownFloats(_bulletDeathTimes, capacity);
            _bulletGravityScales = GrownFloats(_bulletGravityScales, capacity);
            _bulletPositions = GrownVectors(_bulletPositions, capacity);
            _bulletVelocities = GrownVectors(_bulletVelocities, capacity);
            _bulletOrder = GrownInts(_bulletOrder, capacity);
            _bulletSystems = GrownInts(_bulletSystems, capacity);
            _mergedOrder = new int[capacity];
        }

        #endregion // LIVE BULLETS

        #region LIVE WEAPONS

        private void AddLiveWeapons()
        {
            TV_Recorder r = recorder_Singleton;
            int count = r.TrackCount;
            int before = _trackCount;
            if (count == before && _liveDone == count) return; // None in the air.

            if (_trackKinds.Length < count || _liveRoom.Length < count) GrowTracks(Mathf.Max(32, count * 2));
            CopyTracks(count, r.TrackKinds, r.TrackNames, r.TrackStarts, r.TrackEnds, r.TrackExploded, r.TrackEndPositions, r.TrackReleaseTimes,
                r.TrackReleasePositions, r.TrackReleaseVelocities, r.TrackDrags, r.TrackFixedSteps, r.TrackLaunchers, before);
            for (int t = before; t < count; t++)
            {
                _trackOrder[t] = t; // They come in the order they're launched.
                _trackTrails[t] = -1;
                _trackSampleCounts[t] = 0;
                _liveRoom[t] = 0;
                _liveTrailSteps[t] = -1;
            }
            bool done = true;
            for (int t = _liveDone; t < count; t++)
            {
                if (_trackEnds[t] < 0f)
                {
                    _trackEnds[t] = float.MaxValue; // Still flying.
                    done = false;
                }
                else if (done) _liveDone = t + 1;
            }
            AddLiveSamples(r);
        }

        private void AddLiveSamples(TV_Recorder r)
        {
            int samples = r.WeaponSampleCount;
            if (samples == _liveSamples) return;
            int[] tracks = r.WeaponSampleTracks;
            float[] times = r.WeaponSampleTimes;
            Vector3[] positions = r.WeaponSamplePositions;
            Quaternion[] rotations = r.WeaponSampleRotations;
            for (int i = _liveSamples; i < samples; i++)
            {
                int t = tracks[i];
                int n = _trackSampleCounts[t];
                if (n == _liveRoom[t]) MoveSamples(t, Mathf.Max(_LIVE_ROOM, n * 2));
                int slot = _trackSampleStarts[t] + n;
                _weaponTimes[slot] = times[i];
                _weaponPositions[slot] = positions[i];
                _weaponRotations[slot] = rotations[i];
                _trackSampleCounts[t] = n + 1;
            }
            _liveSamples = samples;
        }

        /// <summary>Gives a track's samples a block with more room, at the end.</summary>
        private void MoveSamples(int track, int room)
        {
            int start = _liveSampleEnd;
            if (start + room > _weaponTimes.Length)
            {
                int capacity = Mathf.Max(1024, (start + room) * 2);
                _weaponTimes = GrownFloats(_weaponTimes, capacity);
                _weaponPositions = GrownVectors(_weaponPositions, capacity);
                var rotations = new Quaternion[capacity];
                _weaponRotations.CopyTo(rotations, 0);
                _weaponRotations = rotations;
            }
            int from = _trackSampleStarts[track];
            int count = _trackSampleCounts[track];
            System.Array.Copy(_weaponTimes, from, _weaponTimes, start, count);
            System.Array.Copy(_weaponPositions, from, _weaponPositions, start, count);
            System.Array.Copy(_weaponRotations, from, _weaponRotations, start, count);
            _trackSampleStarts[track] = start;
            _liveRoom[track] = room;
            _liveSampleEnd = start + room;
        }

        /// <summary>Only what a capture adds to. CopyTracks fills in the rest.</summary>
        private void GrowTracks(int capacity)
        {
            _trackOrder = GrownInts(_trackOrder, capacity);
            _activeTracks = GrownInts(_activeTracks, capacity);
            _trackTrails = GrownInts(_trackTrails, capacity);
            _trackSampleStarts = GrownInts(_trackSampleStarts, capacity);
            _trackSampleCounts = GrownInts(_trackSampleCounts, capacity);
            _liveRoom = GrownInts(_liveRoom, capacity);
            _liveTrailSteps = GrownInts(_liveTrailSteps, capacity);
            _trackModels = GrownInts(_trackModels, capacity);
            _trackKinds = new int[capacity];
            _trackLaunchers = new int[capacity];
            _trackStarts = new float[capacity];
            _trackEnds = new float[capacity];
            _trackExploded = new bool[capacity];
            _trackEndPositions = new Vector3[capacity];
            _trackReleaseTimes = new float[capacity];
            _trackReleasePositions = new Vector3[capacity];
            _trackReleaseVelocities = new Vector3[capacity];
            _trackDrags = new float[capacity];
            _trackFixedSteps = new float[capacity];
        }

        /// <summary>Makes the trail of a weapon in the air again, as far as it's got: one a frame, each once per captured frame.</summary>
        private void RefreshLiveTrail()
        {
            int active = _activeCount;
            for (int i = 0; i < active; i++)
            {
                _liveTrailCursor = (_liveTrailCursor + 1) % active;
                int t = _activeTracks[_liveTrailCursor];
                int trail = _trackTrails[t];
                if (trail < 0 || _liveTrailSteps[t] == _liveSteps || _trackEnds[t] < _time - _LIVE_TRAIL_DONE) continue;
                _liveTrailSteps[t] = _liveSteps;
                _weaponTrails[trail].enabled = MakeWeaponTrail(t, _weaponTrailMeshes[trail]);
                return;
            }
        }

        #endregion // LIVE WEAPONS

        #region GROWING

        private static int[] GrownInts(int[] array, int capacity)
        {
            var grown = new int[capacity];
            array.CopyTo(grown, 0);
            return grown;
        }

        private static float[] GrownFloats(float[] array, int capacity)
        {
            var grown = new float[capacity];
            array.CopyTo(grown, 0);
            return grown;
        }

        private static Vector3[] GrownVectors(Vector3[] array, int capacity)
        {
            var grown = new Vector3[capacity];
            array.CopyTo(grown, 0);
            return grown;
        }

        #endregion // GROWING
    }
}
