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

        [PublicAPI]
        public float Speed => _speed;

        /// <summary>
        /// Puts the recorder's last recording on the table, paused at the start. If it's still recording,
        /// the replay ends at the frames recorded so far.
        /// </summary>
        [PublicAPI]
        public void LoadLastRecording() => LoadLastRecording_Internal();

        /// <summary>Clears the table.</summary>
        [PublicAPI]
        public void Unload() => Unload_Internal();

        /// <summary>Plays from the current time, or from the start if it's at the end.</summary>
        [PublicAPI]
        public void Play() => Play_Internal();

        [PublicAPI]
        public void Pause() => SetPlaying(false);

        /// <param name="time">Seconds since the recording started. Clamped to the recording.</param>
        [PublicAPI]
        public void Seek(float time) => Seek_Internal(time);

        /// <param name="speed">How many recorded seconds play per second, from 0.25 to 8.</param>
        [PublicAPI]
        public void SetSpeed(float speed) => SetSpeed_Internal(speed);
    }
}
