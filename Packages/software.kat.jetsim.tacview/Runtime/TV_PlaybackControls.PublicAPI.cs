
using JetBrains.Annotations;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Every action is synced to everyone, and does nothing for players who can't use the controls while they're locked.
    /// In the preview, play, pause, seek and speed only change the local player's table, and work while locked.
    /// </remarks>
    public partial class TV_PlaybackControls
    {
        [PublicAPI]
        public bool IsLocked => _syncedLocked;

        /// <summary>Whether the local player can use the controls right now.</summary>
        [PublicAPI]
        public bool CanLocalPlayerControl => _previewing || CanControl();

        /// <summary>Whether the local player is previewing their own recording, which only they can see.</summary>
        [PublicAPI]
        public bool IsPreviewing => _previewing;

        /// <summary>Whether the preview shows a saved recording, loaded by TV_SavedRecordings, rather than your last one.</summary>
        [PublicAPI]
        public bool IsPreviewingSaved => _previewing && _previewSaved;

        /// <summary>Whether the local player has a finished recording to preview.</summary>
        [PublicAPI]
        public bool CanLocalPlayerPreview => CanPreview();

        /// <summary>
        /// Shows the local player's last recording on the table, just for them, with controls that sync nothing.
        /// Does nothing while recording. Starting a new recording closes the preview.
        /// </summary>
        [PublicAPI]
        public void OpenPreview() => OpenPreview_Internal();

        /// <summary>Goes back to the shared replay, at the synced time.</summary>
        [PublicAPI]
        public void ClosePreview() => ClosePreview_Internal();

        /// <summary>
        /// Sets the part of the preview to keep, at least a second long. Playback stays inside it, and sharing, exporting or
        /// saving the preview keeps only that part. Does nothing outside the preview.
        /// </summary>
        /// <param name="start">Seconds since the recording started.</param>
        /// <param name="end">Seconds since the recording started.</param>
        [PublicAPI]
        public void SetTrim(float start, float end) => SetTrim_Internal(start, end);

        /// <summary>
        /// Sends the preview's trimmed recording to everyone and shows it, paused at the start, with the synced controls.
        /// Only from the preview, and only for players who can use the controls.
        /// </summary>
        [PublicAPI]
        public void PlayForEveryone() => PlayForEveryone_Internal();

        /// <summary>Whether the preview is being got ready to send.</summary>
        [PublicAPI]
        public bool IsSharing => _sharing;

        /// <summary>
        /// Exports the preview's trimmed recording at full rate, or else a new recording that isn't saved yet, or else the
        /// shared recording, to this client's log for the converter. Works for anyone, locked or not, since it only writes
        /// the local log.
        /// </summary>
        [PublicAPI]
        public void ExportToLog() => ExportToLog_Internal();

        /// <summary>
        /// What's in progress here, for a progress bar's label: getting a share ready, sending it, receiving one, loading
        /// one, or exporting. An empty string when nothing is.
        /// </summary>
        [PublicAPI]
        public string ProgressStage => GetProgressStage();

        /// <summary>Seeks to 2 seconds before the next kill, so it's seen coming. In the preview, or for everyone if not.</summary>
        [PublicAPI]
        public void NextKill() => NextKill_Internal();

        /// <summary>Seeks to 2 seconds before the previous kill.</summary>
        [PublicAPI]
        public void PreviousKill() => PreviousKill_Internal();

        /// <summary>How far whatever is in progress has got, from 0 to 1. 1 when nothing is.</summary>
        [PublicAPI]
        public float Progress => ProgressValue();

        /// <summary>
        /// Shows what's happening in the world now, just for the local player, whether they're recording or not. It's about
        /// 0.6 seconds behind. The shared replay waits until it's closed.
        /// </summary>
        [PublicAPI]
        public void OpenLive() => OpenLive_Internal();

        [PublicAPI]
        public void CloseLive() => CloseLive_Internal();

        [PublicAPI]
        public bool IsLive => _live;

        /// <summary>Whether the local player sees the table's view, which everyone at it shares, rather than their own.</summary>
        [PublicAPI]
        public bool IsTableView => TableView();

        /// <summary>In live, back to where it's happening now, after going back in it.</summary>
        [PublicAPI]
        public void GoLive() => GoLive_Internal();

        /// <summary>Ten seconds back, or on. Past the end of live, it goes live.</summary>
        [PublicAPI]
        public void SkipBack() => Skip(-_SKIP);

        [PublicAPI]
        public void SkipForward() => Skip(_SKIP);

        /// <summary>Shows the shared recording for everyone, paused at the start.</summary>
        [PublicAPI]
        public void Show() => Show_Internal();

        [PublicAPI]
        public void Hide() => Hide_Internal();

        /// <summary>Plays or pauses. Playing from the end starts over, and at a speed of 0 it plays at the usual one.</summary>
        [PublicAPI]
        public void TogglePlay() => TogglePlay_Internal();

        /// <param name="time">Seconds since the recording started.</param>
        [PublicAPI]
        public void Seek(float time) => Seek_Internal(time);

        /// <param name="speed">From -8, backwards, to 8. At 0 it stands still.</param>
        [PublicAPI]
        public void SetSpeed(float speed) => SetSpeed_Internal(speed);

        /// <summary>Only the instance owner, the allow list, and the master while the instance owner isn't there can lock or unlock the controls.</summary>
        [PublicAPI]
        public void SetLocked(bool locked) => SetLocked_Internal(locked);
    }
}
