
using JetBrains.Annotations;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>Every action is synced to everyone, and does nothing for players who can't use the controls while they're locked.</remarks>
    public partial class TV_PlaybackControls
    {
        [PublicAPI]
        public bool IsLocked => _syncedLocked;

        /// <summary>Whether the local player can use the controls right now.</summary>
        [PublicAPI]
        public bool CanLocalPlayerControl => CanControl();

        /// <summary>Loads the latest recording for everyone, paused at the start.</summary>
        [PublicAPI]
        public void Show() => Show_Internal();

        [PublicAPI]
        public void Hide() => Hide_Internal();

        /// <summary>Plays or pauses. Playing from the end starts over.</summary>
        [PublicAPI]
        public void TogglePlay() => TogglePlay_Internal();

        /// <param name="time">Seconds since the recording started.</param>
        [PublicAPI]
        public void Seek(float time) => Seek_Internal(time);

        /// <param name="speed">From 0.25 to 8.</param>
        [PublicAPI]
        public void SetSpeed(float speed) => SetSpeed_Internal(speed);

        /// <summary>Only the instance owner, the master and the allow list can lock or unlock the controls.</summary>
        [PublicAPI]
        public void SetLocked(bool locked) => SetLocked_Internal(locked);
    }
}
