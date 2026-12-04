using JetBrains.Annotations;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    public partial class TV_Player
    {
        /// <summary>Whether a recording is on the table.</summary>
        [PublicAPI]
        public bool IsLoaded => _isLoaded;

        [PublicAPI]
        public bool IsPlaying => _isPlaying;

        /// <summary>The replay's time in seconds since the recording started.</summary>
        [PublicAPI]
        public float CurrentTime => _time;

        [PublicAPI]
        public float Duration => _duration;

        /// <summary>When the first frame is. 0 but for a live capture that has dropped its oldest part.</summary>
        [PublicAPI]
        public float FirstTime => _isLoaded && _frameCount > 0 ? _frameTimes[0] : 0f;

        [PublicAPI]
        public float Speed => _speed;

        /// <summary>Where the kept part of the recording starts, in seconds. Playback and seeks stay between the trim times.</summary>
        [PublicAPI]
        public float TrimStart => _trimStart;

        /// <summary>Where the kept part ends. The whole recording until something trims it.</summary>
        [PublicAPI]
        public float TrimEnd => _trimEnd;

        /// <summary>
        /// Puts the recorder's last recording on the table, paused at the start. If it's still recording,
        /// the replay ends at the frames recorded so far.
        /// </summary>
        [PublicAPI]
        public void LoadLastRecording() => LoadLastRecording_Internal();

        /// <summary>Clears the table.</summary>
        [PublicAPI]
        public void Unload()
        {
            if (!_live) Unload_Internal();
        }

        /// <summary>Plays from the current time, or from the start if it's at the end.</summary>
        [PublicAPI]
        public void Play() => Play_Internal();

        [PublicAPI]
        public void Pause()
        {
            _liveFollowing = false;
            SetPlaying(false);
        }

        /// <param name="time">Seconds since the recording started. Clamped to the recording.</param>
        [PublicAPI]
        public void Seek(float time) => Seek_Internal(time);

        /// <summary>The loaded recording's events, in time order: 0 pilot, 1 destroyed, 2 take-off, 3 landing, 4 left, 5 returned, 6 respawned, 7 flares, 8 chaff, 9 hit.</summary>
        [PublicAPI]
        public int EventCount => _isLoaded ? _eventCount : 0;

        [PublicAPI]
        public float[] EventTimes => _eventTimes;

        [PublicAPI]
        public int[] EventKinds => _eventKinds;

        /// <summary>When the first kill after a time is, or -1 if there's none.</summary>
        [PublicAPI]
        public float NextKillTime(float after) => NextKillTime_Internal(after);

        /// <summary>When the last kill before a time is, or -1 if there's none.</summary>
        [PublicAPI]
        public float PreviousKillTime(float before) => PreviousKillTime_Internal(before);

        /// <summary>Keeps playback between two times. Loading a recording resets it to the whole recording.</summary>
        /// <param name="start">Seconds since the recording started, clamped to the recording.</param>
        /// <param name="end">Clamped between start and the end of the recording.</param>
        [PublicAPI]
        public void SetTrim(float start, float end) => SetTrim_Internal(start, end);

        /// <summary>The local player's zoom, relative to the fit: 1 shows just what fits, 2 twice as close.</summary>
        [PublicAPI]
        public float Zoom => _viewerZoom;

        /// <summary>How far the table is zoomed in now, from 1 for the whole map: the fit times <see cref="Zoom"/>.</summary>
        [PublicAPI]
        public float ShownZoom => _zoom;

        /// <summary>The zoom that shows where most of the loaded recording's aircraft fly. With fitting off, it's what <see cref="Zoom"/> is relative to.</summary>
        [PublicAPI]
        public float BusyZoom => _busyZoom;

        /// <summary>
        /// Zooms the table in on the middle of the aircraft, following it, or out, relative to the fit, which fitting changes
        /// as it goes without changing this. Only for the local player.
        /// </summary>
        /// <param name="zoom">From 1 / <see cref="_MAX_ZOOM"/> to <see cref="_MAX_ZOOM"/>; 1 is the fit. The zoom shown stays between 1, the whole map, and <see cref="_MAX_ZOOM"/>.</param>
        [PublicAPI]
        public void SetZoom(float zoom) => SetZoom_Internal(zoom);

        /// <summary>How far from its middle the table shows things, in metres, as its table's inspector sets it.</summary>
        [PublicAPI]
        public float ViewRadius => table.ViewRadius;

        /// <summary>Whether the zoomed in view follows the aircraft up and down too, rather than only sideways.</summary>
        [PublicAPI]
        public bool FollowsHeight => followHeight;

        /// <summary>Zoomed in, keeps the lowest aircraft just above the table, so the ground sinks under it. Only for the local player.</summary>
        [PublicAPI]
        public void SetFollowHeight(bool follow) => SetFollowHeight_Internal(follow);

        /// <summary>
        /// What's in a focus slot: an aircraft's index, <see cref="_WEAPON_TARGET"/> plus a weapon's track, or
        /// <see cref="_NO_TARGET"/>. Zoomed in, the table follows what's in the slots, or all the aircraft when both are empty.
        /// </summary>
        /// <param name="slot">0 or 1.</param>
        [PublicAPI]
        public int GetSlot(int slot) => slot == 0 ? _slot0 : _slot1;

        /// <summary>Puts aircraft or weapons in both focus slots. Only for the local player; see <see cref="GetSlot"/>.</summary>
        [PublicAPI]
        public void SetSlots(int first, int second) => SetSlots_Internal(first, second);

        /// <param name="speed">How many recorded seconds play per second, from -8, backwards, to 8. At 0 it stands still.</param>
        [PublicAPI]
        public void SetSpeed(float speed) => SetSpeed_Internal(speed);
    }
}
