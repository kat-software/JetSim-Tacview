
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Synced controls for a TV_Player: show or hide the recording, play, pause, scrub, speed, and a lock.
    /// </summary>
    /// <remarks>
    /// The state is synced as the recording time at a server timestamp, plus whether it's playing and how fast, so each
    /// client works out the current time itself and nothing streams while it plays. While it plays, clients check four times
    /// a second that their player hasn't drifted from that.
    /// Locked, only the instance owner and the allow list can use the controls, and the master while the instance owner
    /// isn't there. Ownership requests from anyone
    /// else are refused, so a locked state can't be taken over.
    /// After recording, the recorder can preview their recording on the table. The preview is local: the controls drive
    /// the player directly and sync nothing, and the shared state waits until the preview closes.
    /// Live shows what's happening in the world now, and whether the table is live is synced. Each client shows its own
    /// recorder's capture, which the recorder keeps whether the local player is recording or not, so only the table's view
    /// needs to be the same for things to be in the same place: the zoom, the follow mode, the focus slots and fitting
    /// them. Labels and the rest of the looks stay each player's own, and so do going back in the capture, pausing and the
    /// speed.
    /// From the preview, Play for everyone sends the trimmed recording through a TV_SharedRecording, and the shared
    /// replay shows that recording once each client has decoded it.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Playback Controls")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public partial class TV_PlaybackControls : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector] private TV_Recorder recorder_Singleton;
        [SerializeField, HideInInspector] private TV_CompactWriter compactWriter_Singleton;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [SerializeField] private TV_Player player;
        [Tooltip("Sends the recording played for everyone, and decodes it on each client.")]
        [SerializeField] private TV_SharedRecording share;
        [Tooltip("Saves what's on this table to persistence slots, and loads them back. Optional.")]
        [SerializeField] private TV_SavedRecordings savedRecordings;
        [Tooltip("Whose players choose between the table's view, which everyone sees, and their own. Without one, everyone sees the table's.")]
        [SerializeField] private TV_Preferences preferences;

        [Header("Walking away")]
        [Tooltip("The space around the table. While the local player isn't in it, the table does nothing for them. Without one, it always runs.")]
        [SerializeField] private TV_TableZone zone;
        [Tooltip("Turned off while the local player is away, such as the canvas. Optional.")]
        [SerializeField] private GameObject uiRoot;

        [Header("Lock")]
        [Tooltip("Whether the controls start locked.")]
        [SerializeField] private bool startLocked;
        [Tooltip("Display names that can use the controls while they're locked, besides the instance owner, and the master while the instance owner isn't there.")]
        [SerializeField] private string[] allowList = new string[0];

        [Header("UI (all optional)")]
        [Tooltip("The timeline, from 0 to 1. Point its On Value Changed at _OnTimelineChanged.")]
        [SerializeField] private Slider timeline;
        [SerializeField] private TextMeshProUGUI timeText;
        [SerializeField] private TextMeshProUGUI speedText;
        [Tooltip("Zooms the table in or out from the fit, from all the way out at 0, through the fit at 0.5, to all the way in at 1. Point its On Value Changed at _OnZoomChanged.")]
        [SerializeField] private Slider zoomSlider;
        [SerializeField] private TextMeshProUGUI zoomText;
        [Tooltip("Says whether the zoomed in view follows the aircraft's height, such as the text of a button whose On Click is _ToggleFollowHeight.")]
        [SerializeField] private TextMeshProUGUI followHeightText;
        [Tooltip("Play or pause, whichever a click does.")]
        [SerializeField] private RawImage playIcon;
        [Tooltip("Show or hide, whichever a click does.")]
        [SerializeField] private RawImage shownIcon;
        [SerializeField] private TextMeshProUGUI shownText;
        [Tooltip("Lock or unlock, whichever a click does.")]
        [SerializeField] private RawImage lockIcon;
        [SerializeField] private TextMeshProUGUI lockText;
        [Tooltip("Greyed out for players who can't lock the controls, and in the preview and live, which the lock has nothing to do with. Leave it out of the next list.")]
        [SerializeField] private Selectable lockButton;
        [Tooltip("Greyed out for players who can't use the controls while they're locked.")]
        [SerializeField] private Selectable[] lockedSelectables = new Selectable[0];
        [Tooltip("Shown while locked.")]
        [SerializeField] private GameObject lockedIndicator;
        [Tooltip("Shown while unlocked.")]
        [SerializeField] private GameObject unlockedIndicator;
        [Tooltip("Shown while you're previewing your own recording, which only you can see.")]
        [SerializeField] private GameObject previewIndicator;
        [Tooltip("Opens and closes the preview. Point its On Click at _TogglePreview. It can only be clicked once you have a recording to preview.")]
        [SerializeField] private Selectable previewButton;
        [Tooltip("Shown while the table is live.")]
        [SerializeField] private GameObject liveIndicator;
        [Tooltip("The Live button's text: Stop Live while following live, otherwise Live.")]
        [SerializeField] private TextMeshProUGUI liveText;

        [Header("Trim (preview only)")]
        [Tooltip("Where the kept part starts, from 0 to 1 like the timeline. Point its On Value Changed at _OnTrimChanged.")]
        [SerializeField] private Slider trimStartSlider;
        [Tooltip("Where the kept part ends, from 0 to 1. Point its On Value Changed at _OnTrimChanged.")]
        [SerializeField] private Slider trimEndSlider;
        [Tooltip("Shown only while previewing, such as the parent of the trim sliders.")]
        [SerializeField] private GameObject trimHandles;
        [Tooltip("The kept part on the trim bar. Stretched between the handles.")]
        [SerializeField] private RectTransform trimKept;
        [Tooltip("Darken the timeline and the trim bar before the kept part. Stretched from their left edge.")]
        [SerializeField] private RectTransform[] trimShadesBefore = new RectTransform[0];
        [Tooltip("Darken the timeline and the trim bar after the kept part. Stretched to their right edge.")]
        [SerializeField] private RectTransform[] trimShadesAfter = new RectTransform[0];
        [Tooltip("How long the kept part is.")]
        [SerializeField] private TextMeshProUGUI trimText;

        [Header("Sharing")]
        [Tooltip("Plays the preview for everyone. Point its On Click at _PlayForEveryone.")]
        [SerializeField] private Selectable playForEveryoneButton;
        [Tooltip("Says when the shared recording is on its way, or loading, or too long to send.")]
        [SerializeField] private TextMeshProUGUI statusText;

        [Header("Timeline marks")]
        [Tooltip("Spans the timeline from start to end. Marks are put in it at their times. Optional.")]
        [SerializeField] private RectTransform marksRoot;
        [Tooltip("Copied for each kill. A small UI object, such as a red tick. Optional.")]
        [SerializeField] private GameObject killMark;
        [Tooltip("Copied for each take-off. Optional.")]
        [SerializeField] private GameObject takeOffMark;
        [Tooltip("Copied for each landing. Optional.")]
        [SerializeField] private GameObject landingMark;
        [Tooltip("Copied for each missile launch.")]
        [SerializeField] private GameObject missileMark;
        [Tooltip("Copied for each bomb release.")]
        [SerializeField] private GameObject bombMark;
        [Tooltip("Copied for each time someone starts shooting, after 2 seconds without any.")]
        [SerializeField] private GameObject gunMark;

        [Header("Export and progress")]
        [Tooltip("Exports the preview, or the shared recording, to the log for the converter. Point its On Click at _ExportToLog.")]
        [SerializeField] private Selectable exportButton;
        [Tooltip("From 0 to 1: how far encoding, sending, receiving, loading or exporting has got. Not interactable.")]
        [SerializeField] private Slider progressBar;
        [Tooltip("Shown while something is in progress, such as the parent of the progress bar.")]
        [SerializeField] private GameObject progressRoot;
        [Tooltip("What's in progress, such as \"Sending\".")]
        [SerializeField] private TextMeshProUGUI progressText;

        private const float _MAX_SPEED = 8f; // Either way.
        private const float _LEAST_SPEED = 0.001f; // Anything slower is 0.
        private float _speedStep = 0.25f; // The viewer's preference.
        private const float _TICK_INTERVAL = 0.25f; // How often the time text and the drift check run while playing.
        private const float _MAX_DRIFT = 0.25f; // Seconds of recording time before a client seeks back into step.
        private const float _MIN_TRIM = 1f; // Seconds the trim keeps at least, so the handles can't cross.
        private const float _MARK_GAP = 0.002f; // How close, as a share of the timeline, two marks of one kind can be before the second is left out.
        private const float _TWEEN_MATCH = 0.001f; // How close, as a share of the timeline, a value must be to the tween's to be the tween's.

        private VRCPlayerApi _localPlayer;
        internal const int _NEAR_ZONE = 1;
        internal const int _NEAR_TABLET = 2;
        private int _nearBy; // In the zone, or with the tablet.
        private bool _near; // Either.
        private int _loadedShareId; // The share the player last loaded, to catch new ones.
        private bool _previewing;
        private bool _live; // Showing what's happening now, as the synced state says, unless previewing.
        private const float _SKIP = 10f; // Seconds the skip buttons go.
        private const float _CLIP = 30f; // Seconds a clip is at first.
        private const float _LIVE_TICK = 0.1f;
        private float _clipStart; // The part of the live capture to save, export or play for everyone.
        private float _clipEnd;
        private bool _clipSet; // Once the viewer moves a handle. Until then it's the last 30 seconds watched.
        private float[] _markTimes = new float[0];
        private int _markedEvents = -1; // What the marks were made of, in live.
        private int _markedWeapons = -1;
        private bool _sharing; // Encoding the preview to play it for everyone.
        private bool _previewSaved; // The preview shows a saved recording, from _previewReader, rather than the local player's last.
        private TV_CompactReader _previewReader;
        private byte[] _previewBytes = new byte[0];
        private bool _tableEncoding; // Encoding what's on the table for a listener: to share, save or export it.
        private UdonSharpBehaviour _tableListener;
        private string _tableEvent;
        private byte[] _tableEncoded = new byte[0];
        private float _encodedStart; // The part of the preview that was encoded.
        private float _encodedEnd;
        private string _status = "";
        private const float _PROGRESS_INTERVAL = 0.1f;
        private const float _KILL_LEAD = 2f; // Seconds before a kill that jumping to it lands, to see it coming.
        private const float _JUMP_MARGIN = 0.05f; // So a jump doesn't land where it already is.
        private GameObject[] _marks = new GameObject[0];
        private int _markCount;
        private float _markGap;
        private int _marksVersion = -1; // What of the player's the marks were made for.
        private VRCTweenHandle _progressTick;
        private TV_CompactReader _loading; // Whose recording is being opened in the preview, the last time.
        private VRCTweenHandle _tick;
        private VRCTweenHandle _timelineTween;
        private VRCTweenHandle _permissions;
        private const float _LEFT_DELAY = 1f;
        private float _ownZoom = 1f; // The local player's, relative to the fit, kept while the table's view shows.
        private bool _ownFollow;
        private bool _defaultFollow;
        private bool _showsTable; // Whether the table's view was last applied, rather than the local player's own.
        private float _shownZoom = -1f; // The table's, as last applied.
        private bool _shownFollow;
        // The playback state last applied, so a change to the view alone doesn't seek the replay.
        private bool _appliedShown;
        private int _appliedShareId = -1;
        private bool _appliedPlaying;
        private float _appliedSpeed;
        private float _appliedAnchorTime;
        private int _appliedAnchorMs;
        private bool _appliedLocked;
        private bool _appliedLive;
        private float _timelineFrom; // Where the timeline tween started and ends, as shares of the timeline.
        private float _timelineTo;

        #endregion // PRIVATE FIELDS

        #region SYNCED FIELDS

        /// <remarks>UdonSynced</remarks>
        [UdonSynced] private bool _syncedShown;
        /// <remarks>UdonSynced. The shared recording to show, from TV_SharedRecording. 0 before anyone shares one.</remarks>
        [UdonSynced] private int _syncedShareId;
        /// <remarks>UdonSynced</remarks>
        [UdonSynced] private bool _syncedPlaying;
        /// <remarks>UdonSynced</remarks>
        [UdonSynced] private float _syncedSpeed = 1f;
        /// <remarks>UdonSynced. The recording time at <see cref="_syncedAnchorServerMs"/>.</remarks>
        [UdonSynced] private float _syncedAnchorTime;
        /// <remarks>UdonSynced. Networking.GetServerTimeInMilliseconds when the anchor time was set.</remarks>
        [UdonSynced] private int _syncedAnchorServerMs;
        /// <remarks>UdonSynced</remarks>
        [UdonSynced] private bool _syncedLocked;
        /// <remarks>UdonSynced. The table shows live, rather than the shared recording, which waits.</remarks>
        [UdonSynced] private bool _syncedLive;

        // The table's view, which everyone who hasn't turned it off sees on the shared replay. Until someone changes it, it's
        // the world's defaults.
        /// <remarks>UdonSynced</remarks>
        [UdonSynced] private bool _syncedViewSet;
        /// <remarks>UdonSynced. TV_Preferences' settings and declutter level.</remarks>
        [UdonSynced] private int _syncedLabels;
        /// <remarks>UdonSynced. TV_Preferences' display bits, only those everyone sees.</remarks>
        [UdonSynced] private int _syncedDisplay;
        /// <remarks>UdonSynced. TV_Preferences' looks bits, likewise.</remarks>
        [UdonSynced] private int _syncedLooks;
        /// <remarks>UdonSynced. TV_Preferences' map scale and height, which live shares too, as they decide where things are.</remarks>
        [UdonSynced] private int _syncedMap;
        /// <remarks>UdonSynced</remarks>
        [UdonSynced] private float _syncedZoom = 1f; // Relative to the fit, which each client works out.
        /// <remarks>UdonSynced</remarks>
        [UdonSynced] private bool _syncedFollow;
        /// <remarks>UdonSynced. The focus slots: see TV_Player.GetSlot.</remarks>
        [UdonSynced] private int _syncedSlot0 = TV_Player._NO_TARGET;
        /// <remarks>UdonSynced</remarks>
        [UdonSynced] private int _syncedSlot1 = TV_Player._NO_TARGET;

        #endregion // SYNCED FIELDS

        ////////////////

        #region UNITY

        private void Start()
        {
            _localPlayer = Networking.LocalPlayer;
            _defaultFollow = player.FollowsHeight;
            if (zone) zone._SetRadius(player.ViewRadius);
            if (Networking.IsOwner(gameObject))
            {
                _syncedLocked = startLocked;
                RequestSerialization();
            }
            player._SetMarksListener(this);
            if (!_IsNear()) Sleep();
            else recorder_Singleton._ShowTable(this); // A table without a zone, the only one.
            UpdateFollowHeightUI();
            ApplyState();
            ApplyView();
        }

        private void OnDisable()
        {
            _tick.Kill();
            _timelineTween.Kill();
            if (_permissions.IsValid) _permissions.Kill();
        }

        private void OnEnable()
        {
            if (_localPlayer != null) UpdatePermissionUI(); // Nobody's leaving was seen while it was off.
            if (player.IsPlaying) StartTimers();
        }

        #endregion // UNITY

        #region NETWORKING OVERRIDES

        public override void OnDeserialization()
        {
            ApplyView();
            if (PlaybackChanged()) ApplyState();
        }

        private bool PlaybackChanged() => _syncedShown != _appliedShown || _syncedShareId != _appliedShareId || _syncedPlaying != _appliedPlaying || _syncedSpeed != _appliedSpeed
            || _syncedAnchorTime != _appliedAnchorTime || _syncedAnchorServerMs != _appliedAnchorMs || _syncedLocked != _appliedLocked || _syncedLive != _appliedLive;

        public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi requestedOwner)
        {
            return !_syncedLocked || IsPrivileged(requestingPlayer);
        }

        // The master or the instance owner may have changed, which changes who can use locked controls.
        public override void OnPlayerLeft(VRCPlayerApi _)
        {
            UpdatePermissionUI();
            // Whoever left can still be the instance owner during this.
            if (_permissions.IsValid) _permissions.Kill();
            _permissions = VRCTween.DelayedCall(this, nameof(_UpdatePermissions), _LEFT_DELAY);
        }
        public override void OnPlayerJoined(VRCPlayerApi _) => UpdatePermissionUI();
        public override void OnMasterTransferred(VRCPlayerApi _) => UpdatePermissionUI();

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _UpdatePermissions() => UpdatePermissionUI();

        #endregion // NETWORKING OVERRIDES

        #region ACTIONS

        private void Show_Internal()
        {
            if (!CanControl()) return;
            _syncedShown = true;
            _syncedPlaying = false;
            SetAnchor(0f);
            Commit();
        }

        private void Hide_Internal()
        {
            if (!CanControl()) return;
            _syncedShown = false;
            _syncedPlaying = false;
            Commit();
        }

        private void TogglePlay_Internal()
        {
            if (IsLocal())
            {
                if (player.Speed == 0f)
                {
                    player.SetSpeed(1f);
                    player.Play();
                }
                else if (player.IsPlaying) player.Pause();
                else player.Play();
                StartTimers();
                return;
            }

            if (!CanControl() || !_syncedShown) return;
            SettleEnd();

            float time = ExpectedTime();
            if (_syncedSpeed == 0f)
            {
                // It looks paused, so playing is what's wanted.
                SetAnchor(time);
                _syncedSpeed = 1f;
                _syncedPlaying = true;
            }
            else if (_syncedPlaying)
            {
                SetAnchor(time);
                _syncedPlaying = false;
            }
            else
            {
                SetAnchor(!Ended(time) ? time : _syncedSpeed > 0f ? 0f : player.Duration);
                _syncedPlaying = true;
            }
            Commit();
        }

        private void Seek_Internal(float time)
        {
            if (IsLocal())
            {
                player.Seek(time);
                StartTimers();
                return;
            }

            if (!CanControl() || !_syncedShown) return;
            SettleEnd();
            SetAnchor(Mathf.Clamp(time, 0f, player.Duration));
            Commit();
        }

        private void SetSpeed_Internal(float speed)
        {
            if (IsLocal())
            {
                player.SetSpeed(ClampSpeed(speed));
                StartTimers();
                return;
            }

            if (!CanControl()) return;
            SettleEnd();
            SetAnchor(ExpectedTime());
            _syncedSpeed = ClampSpeed(speed);
            Commit();
        }

        private static float ClampSpeed(float speed) => Mathf.Abs(speed) < _LEAST_SPEED ? 0f : Mathf.Clamp(speed, -_MAX_SPEED, _MAX_SPEED);

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetSpeedStep(float step) => _speedStep = step;

        /// <summary>The next multiple of the viewer's step, so the speed goes through 0 and the usual one.</summary>
        private float SteppedSpeed(int by)
        {
            float steps = CurrentSpeed() / _speedStep;
            return (by > 0 ? Mathf.Floor(steps + _LEAST_SPEED) + 1f : Mathf.Ceil(steps - _LEAST_SPEED) - 1f) * _speedStep;
        }

        private void SetLocked_Internal(bool locked)
        {
            if (!IsPrivileged(_localPlayer)) return;
            _syncedLocked = locked;
            Commit();
        }

        /// <summary>
        /// A replay that ran to the end, or back to the start, has stopped, though the synced state still says playing.
        /// Settle that first, so scrubbing back afterwards doesn't start it again.
        /// </summary>
        private void SettleEnd()
        {
            if (!_syncedPlaying || !player.IsLoaded || !Ended(ExpectedTime())) return;
            SetAnchor(_syncedSpeed > 0f ? player.Duration : 0f);
            _syncedPlaying = false;
        }

        /// <summary>Whether there's nothing left to play at a time, the way it's playing.</summary>
        private bool Ended(float time) => _syncedSpeed > 0f ? time >= player.Duration : _syncedSpeed < 0f && time <= 0f;

        /// <summary>Takes ownership if needed, sends the state, and applies it here.</summary>
        private void Commit()
        {
            if (!Networking.IsOwner(gameObject)) Networking.SetOwner(_localPlayer, gameObject);
            RequestSerialization();
            ApplyState();
        }

        private void SetAnchor(float time)
        {
            _syncedAnchorTime = time;
            _syncedAnchorServerMs = Networking.GetServerTimeInMilliseconds();
        }

        #endregion // ACTIONS

        #region PREVIEW

        /// <summary>The preview or live, whose time, pausing and speed the local player drives without syncing them.</summary>
        private bool IsLocal() => _previewing || _live;

        private bool CanPreview() => recorder_Singleton.HasRecording && !recorder_Singleton.IsRecording;

        /// <summary>Puts the local player's last recording on the table, just for them, paused at the start.</summary>
        private void OpenPreview_Internal()
        {
            if (_previewing || !CanPreview()) return;
            EndLive();
            _previewing = true;
            _previewSaved = false;
            player.LoadLastRecording();
            // A lead-in from live before the recording isn't part of it.
            if (player.FirstTime < 0f) player.SetTrim(0f, player.Duration);
            player.SetSpeed(1f);
            StartTimers();
            UpdatePermissionUI();
            UpdateTrimUI();
            UpdateMarks();
        }

        /// <summary>Sets the part of the preview to keep, at least a second long.</summary>
        private void SetTrim_Internal(float start, float end)
        {
            if (_live)
            {
                SetClip(start, end);
                return;
            }
            if (!_previewing) return;
            float duration = player.Duration;
            float least = Mathf.Min(_MIN_TRIM, duration);
            start = Mathf.Clamp(start, 0f, duration - least);
            end = Mathf.Clamp(end, start + least, duration);
            player.SetTrim(start, end);
            StartTimers();
            UpdateTrimUI();
        }

        /// <summary>Back to the shared replay, at the synced time.</summary>
        private void ClosePreview_Internal()
        {
            if (!_previewing) return;
            _previewing = false;
            _previewSaved = false;
            _loadedShareId = 0; // The preview replaced what the player had loaded.
            ApplyState();
            UpdateTrimUI();
        }

        /// <summary>
        /// Sends the preview's trimmed recording to everyone, then shows it with the synced controls. Encoding takes a few
        /// frames, and sending a few seconds more.
        /// </summary>
        private void PlayForEveryone_Internal()
        {
            if (!IsLocal() || !CanControl() || _sharing) return;
            // Set first: an untrimmed saved recording needs no encoding, so the listener runs straight away.
            _sharing = true;
            _status = "Getting the recording ready to send…";
            if (!_StartTableEncode(this, nameof(_OnShareEncoded)))
            {
                _sharing = false;
                _status = "";
                return;
            }
            UpdateStatusUI();
            StartProgress();
        }

        /// <remarks>Public due to the table encode's listener event. Don't call this.</remarks>
        public void _OnShareEncoded()
        {
            _sharing = false;
            if (!CanControl()) return; // Locked while it encoded.
            EndLive(); // A clip from it.
            _syncedLive = false;

            byte[] data = _tableEncoded;
            int shareId = share._Send(data);
            if (shareId == 0)
            {
                _status = "Too long to send: " + (data.Length / 1000) + " KB of " + (share._Capacity() / 1000) + " KB. Trim it shorter.";
                UpdateStatusUI();
                return;
            }

            _syncedShareId = shareId;
            _syncedShown = true;
            _syncedPlaying = false;
            SetAnchor(0f);
            _status = "";
            _previewing = false;
            _loadedShareId = 0;
            Commit();
            StartProgress();
        }

        /// <summary>
        /// Exports the preview's trimmed recording at full rate, or else the local player's new recording that isn't saved yet,
        /// whole, or else the shared recording as it was sent, to the log for the converter. It only writes this client's log, so it works for anyone, locked or not.
        /// </summary>
        private void ExportToLog_Internal()
        {
            if (!CanExport()) return;
            bool started;
            if (_live) started = _StartTableEncode(this, nameof(_OnClipEncoded));
            else if (_previewing && !_previewSaved) started = recorder_Singleton.ExportLastRecording(player.TrimStart, player.TrimEnd);
            else if (_previewing) started = _StartTableEncode(this, nameof(_OnExportEncoded)); // A saved recording, trimmed.
            else if (HasNew()) started = recorder_Singleton.ExportLastRecording(0f, float.PositiveInfinity); // Before the shared one, as Save does.
            else if (HasShared())
            {
                string id = share._GetReader().StartUtc.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture) + "-shared";
                started = recorder_Singleton.ExportCompact(share._GetDecodedData(), id);
            }
            else started = false;
            if (started) StartProgress();
        }

        /// <remarks>Public due to the table encode's listener event. Don't call this.</remarks>
        public void _OnExportEncoded()
        {
            string id = _previewReader.StartUtc.AddSeconds(player.TrimStart).ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture) + "-saved";
            if (recorder_Singleton.ExportCompact(_tableEncoded, id)) StartProgress();
        }

        /// <remarks>Public due to the table encode's listener event. Don't call this.</remarks>
        public void _OnClipEncoded()
        {
            string id = recorder_Singleton.StartUtc.AddSeconds(_encodedStart).ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture) + "-clip";
            if (recorder_Singleton.ExportCompact(_tableEncoded, id)) StartProgress();
        }

        /// <summary>Whether what would be saved is the local player's own new recording, in the preview or not.</summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal bool _SavesOwn() => SavesNew() || (_previewing && !_previewSaved);

        /// <summary>The preview was saved to a slot: exports the same part of it at full quality. It's under way already if it was exported right before.</summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal void _OnOwnSaved()
        {
            recorder_Singleton._MarkSaved();
            if (recorder_Singleton.ExportLastRecording(_encodedStart, _encodedEnd)) StartProgress();
        }

        private bool CanExport() => !recorder_Singleton.IsExporting && !_tableEncoding && (HasTable() || HasNew());

        /// <summary>Puts a decoded saved recording on the table, just for the local player, paused at the start.</summary>
        private bool OpenDecodedPreview(TV_CompactReader reader, byte[] data)
        {
            if (_tableEncoding || !reader.HasRecording) return false;
            EndLive();
            _previewing = true;
            _previewSaved = true;
            _previewReader = reader;
            _previewBytes = data;
            player._LoadDecoded(reader);
            player.SetSpeed(1f);
            StartTimers();
            UpdatePermissionUI();
            UpdateTrimUI();
            UpdateMarks();
            return true;
        }

        /// <summary>Makes the table live for everyone, instead of the shared replay. From a preview, it closes it.</summary>
        private void OpenLive_Internal()
        {
            if (_live || _tableEncoding || _sharing) return;
            if (_syncedLive)
            {
                ClosePreview_Internal(); // It's live already, behind the preview.
                return;
            }
            if (!CanControl()) return;
            _previewing = false;
            _previewSaved = false;
            _syncedLive = true;
            Commit();
        }

        /// <summary>Shows live here, from the synced state. ApplyState starts the timers and the UI.</summary>
        private void StartLive()
        {
            _live = true;
            _clipSet = false;
            _markedEvents = -1;
            player._SetLive(true);
            ClearMarks();
        }

        /// <summary>The part of the live capture a clip is of, at least a second long, inside what can be watched.</summary>
        private void SetClip(float start, float end)
        {
            float first = player.FirstTime;
            float last = player._GetLiveTime();
            float least = Mathf.Min(_MIN_TRIM, last - first);
            start = Mathf.Clamp(start, first, last - least);
            end = Mathf.Clamp(end, start + least, last);
            _clipStart = start;
            _clipEnd = end;
            _clipSet = true;
            UpdateTrimUI();
        }

        /// <summary>Ten times a second in live: the timeline, the clip and the marks follow the capture as it grows.</summary>
        private void LiveTick()
        {
            float first = player.FirstTime;
            float last = player._GetLiveTime();
            if (!_clipSet)
            {
                _clipEnd = Mathf.Max(player.CurrentTime, first);
                _clipStart = Mathf.Max(_clipEnd - _CLIP, first);
            }
            else
            {
                // The capture drops its oldest part now and then.
                _clipStart = Mathf.Clamp(_clipStart, first, last);
                _clipEnd = Mathf.Clamp(_clipEnd, _clipStart, last);
            }
            UpdateTimeUI();
            UpdateTrimUI();
            if (player.EventCount != _markedEvents || player._GetWeaponCount() != _markedWeapons) _marksVersion = -1;
            UpdateMarks();
            PlaceMarks();
        }

        /// <summary>Back to the shared replay, at the synced time, for everyone.</summary>
        private void CloseLive_Internal()
        {
            if (!_live || !CanControl()) return;
            _syncedLive = false;
            Commit();
        }

        private void EndLive()
        {
            if (!_live) return;
            _live = false;
            player._SetLive(false);
            _loadedShareId = 0; // Live replaced what the player had loaded.
            _marksVersion = -1;
        }

        private bool IsTrimmed() => player.TrimStart > 0f || player.TrimEnd < player.Duration;

        #endregion // PREVIEW

        #region TABLE ENCODING

        private bool _savesShared; // Rather than a new recording that isn't in the preview.
        private bool _savesNewWhole; // The new recording, whole, whatever is in the preview.

        /// <summary>Whether there's a recording on the table to share, save or export: the preview, or a decoded shared recording.</summary>
        private bool HasTable() => IsLocal() || HasShared();

        private bool HasShared() => !_live && _syncedShown && share._IsDecoded(_syncedShareId);

        /// <summary>Whether the local player has stopped a recording that isn't saved yet.</summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal bool _HasNew() => HasNew();

        private bool HasNew() => recorder_Singleton.HasUnsavedRecording && CanPreview();

        private bool SavesNew() => (IsLocal() ? _savesNewWhole : !_savesShared) && HasNew();

        /// <summary>Whether there's something to save: a new recording, or what's on the table.</summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal bool _CanSave() => HasTable() || HasNew();

        /// <summary>Whether it's either a new recording or the shared one that can be saved. The preview is neither.</summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal bool _CanChooseShared() => !IsLocal() && HasNew() && HasShared();

        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal void _ChooseShared(bool shared)
        {
            _savesShared = shared;
            _savesNewWhole = false;
        }

        /// <summary>Saves the new recording, whole, even with something else in the preview, until _ChooseShared or _EndNewWhole.</summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal void _ChooseNewWhole()
        {
            _savesShared = false;
            _savesNewWhole = true;
        }

        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal void _EndNewWhole() => _savesNewWhole = false;

        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal bool _SavesShared() => !IsLocal() && !SavesNew();

        /// <summary>What would be saved, in words.</summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal string _DescribeSave()
        {
            if (SavesNew()) return "Your new recording, " + TV_Utils.FormatTime(recorder_Singleton.RecordingSeconds);
            if (_live) return "A clip from live, " + TV_Utils.FormatTime(_clipEnd - _clipStart);
            if (!_previewing) return "The shared recording, " + TV_Utils.FormatTime(player.Duration);
            return (_previewSaved ? "The recording in the preview, " : "Your new recording, ") + TV_Utils.FormatTime(player.TrimEnd - player.TrimStart);
        }

        /// <summary>
        /// Gets what's on the table, or else the new recording, in the compact format, then sends the listener the event,
        /// and _GetTableEncoded has it. The preview is encoded at its trim, and a new recording that isn't in it whole, over
        /// a few frames. An untrimmed saved recording and the shared recording are already encoded, so the event comes
        /// straight away. Returns false if it can't start.
        /// </summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal bool _StartTableEncode(UdonSharpBehaviour listener, string doneEvent)
        {
            if (_tableEncoding || compactWriter_Singleton.IsEncoding) return false;
            bool savesNew = SavesNew();
            if (!savesNew && (_savesNewWhole || !HasTable())) return false;
            if (!savesNew && _live)
            {
                // From the capture as it goes on, which leaves the last recording alone.
                if (!compactWriter_Singleton._StartEncodeLive(_clipStart, _clipEnd, this, nameof(_OnTableEncoded))) return false;
                _tableEncoding = true;
                _encodedStart = _clipStart;
                _encodedEnd = _clipEnd;
                _tableListener = listener;
                _tableEvent = doneEvent;
                StartProgress();
                return true;
            }
            if (!savesNew && (!_previewing || (_previewSaved && !IsTrimmed())))
            {
                _tableEncoded = _previewing ? _previewBytes : share._GetDecodedData();
                listener.SendCustomEvent(doneEvent);
                return true;
            }

            float start = savesNew ? 0f : player.TrimStart;
            float end = savesNew ? recorder_Singleton.RecordingSeconds : player.TrimEnd;
            bool started = !savesNew && _previewSaved
                ? compactWriter_Singleton.StartEncodeDecoded(_previewReader, start, end, this, nameof(_OnTableEncoded))
                : compactWriter_Singleton.StartEncode(start, end, this, nameof(_OnTableEncoded));
            if (!started) return false;
            _tableEncoding = true;
            _encodedStart = start;
            _encodedEnd = end;
            _tableListener = listener;
            _tableEvent = doneEvent;
            StartProgress();
            return true;
        }

        /// <remarks>Public due to TV_CompactWriter's listener event. Don't call this.</remarks>
        public void _OnTableEncoded()
        {
            _tableEncoding = false;
            _tableEncoded = compactWriter_Singleton.Encoded;
            _tableListener.SendCustomEvent(_tableEvent);
        }

        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal byte[] _GetTableEncoded() => _tableEncoded;

        /// <remarks>Called by TV_SavedRecordings.</remarks>
        /// <returns>False if it couldn't open, as the table's recording is being encoded.</returns>
        internal bool _OpenDecodedPreview(TV_CompactReader reader, byte[] data) => OpenDecodedPreview(reader, data);

        /// <summary>
        /// Whether a reader may start on a recording to open in the preview: not while the table's recording is being encoded,
        /// which can read from the preview's reader. A preview from that reader closes, as its recording is about to be
        /// written over, and saving it would save whatever the reader holds by then.
        /// </summary>
        /// <remarks>Called by TV_SavedRecordings and TV_UrlLoader, before they start the reader.</remarks>
        internal bool _PrepareLoad(TV_CompactReader reader)
        {
            if (_tableEncoding) return false;
            if (_previewSaved && _previewReader == reader) ClosePreview_Internal();
            return true;
        }

        /// <summary>Whether the preview shows a recording this reader decoded.</summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal bool _IsPreviewingFrom(TV_CompactReader reader) => _previewing && _previewSaved && _previewReader == reader;

        #endregion // TABLE ENCODING

        #region PROGRESS

        /// <summary>What's in progress here, or an empty string: getting a share ready, sending it, receiving one, loading one, opening another recording, or exporting.</summary>
        private string GetProgressStage()
        {
            if (_sharing) return "Getting it ready to send";
            if (_tableEncoding) return "Getting the recording ready";
            if (share.IsSending) return "Sending to everyone";
            if (share.IsReceiving) return "Receiving the shared recording";
            if (share.IsDecoding) return "Loading the shared recording";
            if (IsLoading()) return "Loading the recording";
            if (recorder_Singleton.IsExporting) return "Exporting to the log";
            return "";
        }

        private float ProgressValue()
        {
            if (_sharing || _tableEncoding) return compactWriter_Singleton.Progress;
            if (share.IsSending) return share.SendProgress;
            if (share.IsReceiving) return share.ReceiveProgress;
            if (share.IsDecoding) return share.DecodeProgress;
            if (IsLoading()) return _loading.Progress;
            if (recorder_Singleton.IsExporting) return recorder_Singleton.ExportProgress;
            return 1f;
        }

        /// <summary>Updates the progress UI ten times a second while something is in progress.</summary>
        private void StartProgress()
        {
            _progressTick.Kill();
            if (_IsNear()) _ProgressTick();
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _ProgressTick()
        {
            string stage = GetProgressStage();
            if (progressRoot) progressRoot.SetActive(stage != "");
            if (progressBar) progressBar.SetValueWithoutNotify(ProgressValue());
            if (progressText) progressText.text = stage;
            if (exportButton) TV_Utils.SetInteractable(exportButton, CanExport());
            if (stage != "") _progressTick = VRCTween.DelayedCall(this, nameof(_ProgressTick), _PROGRESS_INTERVAL);
        }

        private bool IsLoading() => _loading && _loading.IsDecoding;

        /// <remarks>Called by TV_SavedRecordings and TV_UrlLoader once a reader started on a recording to open.</remarks>
        internal void _OnLoadStarted(TV_CompactReader reader)
        {
            _loading = reader;
            StartProgress();
        }

        /// <remarks>Called by TV_SharedRecording when a chunk arrives.</remarks>
        internal void _OnShareProgress() => StartProgress();

        /// <remarks>Called by TV_SharedRecording when sending stopped partway. The progress bar's tick hides it.</remarks>
        internal void _OnShareFailed()
        {
            _status = "Couldn't send it to everyone. The controls may have been locked meanwhile.";
            UpdateStatusUI();
        }

        #endregion // PROGRESS

        #region MARKS

        /// <summary>Puts a mark on the timeline for each kill, take-off, landing, missile, bomb and burst of shooting, when the player's recording changes.</summary>
        private void UpdateMarks()
        {
            if (!marksRoot) return;
            int version = player._GetMarksVersion();
            if (version == _marksVersion) return;
            _marksVersion = version;
            float duration = player.IsLoaded ? player.Duration : 0f;
            int events = player.EventCount;
            _markedEvents = events;
            _markedWeapons = player._GetWeaponCount();

            ClearMarks();
            if (duration <= 0f) return;
            if (_live) duration = float.MaxValue; // It grows, so they're all kept, and placed as it does.

            float[] times = player.EventTimes;
            int[] kinds = player.EventKinds;
            int weapons = player._GetWeaponCount();
            int bursts = player._GetBurstCount();
            if (_marks.Length < events + weapons + bursts)
            {
                _marks = new GameObject[events + weapons + bursts];
                _markTimes = new float[events + weapons + bursts];
            }
            // A mark of the same kind closer than this to the last one would sit on it, and a big recording has thousands.
            _markGap = _live ? 0f : duration * _MARK_GAP;
            // The kills last, so they're over the others.
            float lastGun = float.MinValue, lastMissile = float.MinValue, lastBomb = float.MinValue;
            if (gunMark)
            {
                float[] burstTimes = player._GetBurstTimes();
                for (int i = 0; i < bursts; i++) AddMark(gunMark, burstTimes[i], duration, ref lastGun);
            }
            for (int i = 0; i < weapons; i++)
            {
                if (player._IsBomb(i)) AddMark(bombMark, player._GetWeaponTime(i), duration, ref lastBomb);
                else AddMark(missileMark, player._GetWeaponTime(i), duration, ref lastMissile);
            }
            float lastTakeOff = float.MinValue, lastLanding = float.MinValue, lastKill = float.MinValue;
            for (int e = 0; e < events; e++)
            {
                int kind = kinds[e];
                if (kind == 2) AddMark(takeOffMark, times[e], duration, ref lastTakeOff);
                else if (kind == 3) AddMark(landingMark, times[e], duration, ref lastLanding);
            }
            for (int e = 0; e < events; e++)
                if (kinds[e] == 1) AddMark(killMark, times[e], duration, ref lastKill);
        }

        private void ClearMarks()
        {
            for (int i = 0; i < _markCount; i++) Destroy(_marks[i]);
            _markCount = 0;
        }

        private void AddMark(GameObject template, float time, float duration, ref float last)
        {
            if (!template || time < 0f || time > duration) return;
            if (time >= last && time - last < _markGap) return;
            last = time;
            GameObject mark = Instantiate(template);
            mark.SetActive(true);
            var rect = (RectTransform)mark.transform;
            rect.SetParent(marksRoot, false);
            rect.anchoredPosition = new Vector2(0f, rect.anchoredPosition.y);
            _markTimes[_markCount] = time;
            _marks[_markCount++] = mark;
            PlaceMark(_markCount - 1);
        }

        /// <summary>Where a mark is along the timeline, from its first frame to its end, or to live.</summary>
        private void PlaceMark(int i)
        {
            float first = player.FirstTime;
            float span = (_live ? player._GetLiveTime() : player.Duration) - first;
            var rect = (RectTransform)_marks[i].transform;
            float x = span > 0f ? Mathf.Clamp01((_markTimes[i] - first) / span) : 0f;
            _marks[i].SetActive(_markTimes[i] >= first && _markTimes[i] <= first + span);
            rect.anchorMin = new Vector2(x, rect.anchorMin.y);
            rect.anchorMax = new Vector2(x, rect.anchorMax.y);
        }

        private void PlaceMarks()
        {
            for (int i = 0; i < _markCount; i++) PlaceMark(i);
        }

        /// <remarks>Called by TV_Player once it knows when there was shooting.</remarks>
        internal void _OnMarksReady()
        {
            if (_IsNear()) UpdateMarks();
        }

        /// <summary>Where jumping to a kill lands: 2 seconds before it, but not before the trim.</summary>
        private float KillLanding(float kill) => Mathf.Max(kill - _KILL_LEAD, player.TrimStart);

        /// <summary>Seeks to just before the next kill whose landing point is ahead of the current time, if there is one.</summary>
        private void NextKill_Internal()
        {
            if (!player.IsLoaded) return;
            float now = player.CurrentTime;
            float kill = player.NextKillTime(now);
            while (kill >= 0f && KillLanding(kill) <= now + _JUMP_MARGIN) kill = player.NextKillTime(kill);
            if (kill >= 0f) Seek_Internal(KillLanding(kill));
        }

        /// <summary>Seeks to just before the last kill whose landing point is behind the current time, if there is one.</summary>
        private void PreviousKill_Internal()
        {
            if (!player.IsLoaded) return;
            float now = player.CurrentTime;
            float kill = player.PreviousKillTime(now + _KILL_LEAD + _JUMP_MARGIN);
            while (kill >= 0f && KillLanding(kill) >= now - _JUMP_MARGIN) kill = player.PreviousKillTime(kill);
            if (kill >= 0f) Seek_Internal(KillLanding(kill));
        }

        #endregion // MARKS

        #region WALKING AWAY

        /// <summary>Whether the local player is close enough for the table to run.</summary>
        /// <remarks>Called by TV_SharedRecording and TV_SavedRecordings.</remarks>
        internal bool _IsNear() => _near || !zone;

        /// <remarks>Called by TV_Tablet.</remarks>
        internal float _GetViewRadius() => player.ViewRadius;

        /// <summary>
        /// The local player came to the table or left it. Away, only synced state and received bytes are kept; a share is
        /// decoded, and the replay caught up, once they're back. What they started themselves, such as a share, a save or
        /// an export, still finishes.
        /// </summary>
        /// <remarks>Called by TV_TableZone and TV_Tablet, with which of them it's by.</remarks>
        internal void _SetNearBy(int by, bool near) => SetNear(near ? _nearBy | by : _nearBy & ~by);

        private void SetNear(int nearBy)
        {
            _nearBy = nearBy;
            bool near = nearBy != 0;
            if (near == _near) return;
            _near = near;
            if (!near)
            {
                recorder_Singleton._HideTable(this);
                Sleep();
                return;
            }
            recorder_Singleton._ShowTable(this);
            if (uiRoot) uiRoot.SetActive(true);
            player._SetAwake(true);
            share._OnNear();
            if (_previewing)
            {
                StartTimers();
                UpdatePermissionUI();
                UpdateTrimUI();
                UpdateMarks();
            }
            else ApplyState(); // Live may have started or ended while they were away.
            StartProgress();
            if (savedRecordings) savedRecordings._OnNear();
        }

        /// <summary>Another table came on view, so this one sleeps until the local player comes back to it.</summary>
        /// <remarks>Called by TV_Recorder.</remarks>
        internal void _Yield()
        {
            if (!_near) return;
            _near = false;
            Sleep();
        }

        private void Sleep()
        {
            _tick.Kill();
            _timelineTween.Kill();
            _progressTick.Kill();
            player._SetAwake(false);
            if (uiRoot) uiRoot.SetActive(false);
        }

        #endregion // WALKING AWAY

        #region CALLBACKS

        /// <remarks>Called by TV_SharedRecording once a share has been decoded here.</remarks>
        internal void _OnShareDecoded() => ApplyState();

        /// <summary>Whether a player can use the controls, and so share: anyone while unlocked, otherwise the privileged.</summary>
        /// <remarks>Called by TV_SharedRecording.</remarks>
        internal bool _MayControl(VRCPlayerApi requester) => !_syncedLocked || IsPrivileged(requester);

        /// <remarks>Called by TV_Recorder.</remarks>
        internal void _OnRecordingStarted()
        {
            // The recorder doesn't start one while the writer is encoding, so a share in progress is never lost. A
            // saved recording in the preview doesn't read the recorder's arrays, so it stays.
            if (!_previewSaved) ClosePreview_Internal();
            UpdatePermissionUI();
        }

        /// <remarks>Called by TV_Recorder.</remarks>
        internal void _OnRecordingStopped() => UpdatePermissionUI();

        /// <remarks>Called by TV_Recorder once the last recording is saved or exported.</remarks>
        internal void _OnRecordingSaved() => UpdatePermissionUI();

        #endregion // CALLBACKS

        #region STATE

        /// <summary>Where the replay should be now, from the synced anchor.</summary>
        private float ExpectedTime()
        {
            float time = _syncedAnchorTime;
            if (_syncedPlaying)
            {
                int elapsedMs = Networking.GetServerTimeInMilliseconds() - _syncedAnchorServerMs;
                time += elapsedMs * 0.001f * _syncedSpeed;
            }
            return Mathf.Clamp(time, 0f, player.IsLoaded ? player.Duration : time);
        }

        /// <summary>Makes the player match the synced state, live or the shared replay, unless the local player is previewing.</summary>
        private void ApplyState()
        {
            if (!_IsNear()) return; // Done when they're back.
            _appliedShown = _syncedShown;
            _appliedShareId = _syncedShareId;
            _appliedPlaying = _syncedPlaying;
            _appliedSpeed = _syncedSpeed;
            _appliedAnchorTime = _syncedAnchorTime;
            _appliedAnchorMs = _syncedAnchorServerMs;
            _appliedLocked = _syncedLocked;
            _appliedLive = _syncedLive;
            if (_previewing)
            {
                UpdatePermissionUI();
                return;
            }
            if (_syncedLive)
            {
                if (!_live) StartLive();
                StartTimers();
                UpdatePermissionUI();
                UpdateTrimUI();
                UpdateStatusUI();
                return;
            }
            EndLive();

            if (!_syncedShown)
            {
                if (player.IsLoaded) player.Unload();
            }
            else
            {
                // The share loads once this client has decoded it. Until then the table waits, with the clock running on.
                if (share._IsDecoded(_syncedShareId))
                {
                    if (!player.IsLoaded || _loadedShareId != _syncedShareId)
                    {
                        _loadedShareId = _syncedShareId;
                        player._LoadDecoded(share._GetReader());
                    }
                }
                else if (player.IsLoaded) player.Unload();

                player.SetSpeed(_syncedSpeed);
                float time = ExpectedTime();
                player.Seek(time);
                if (_syncedPlaying && !Ended(time)) player.Play();
                else player.Pause();
            }

            StartTimers();
            UpdatePermissionUI();
            UpdateTrimUI();
            UpdateStatusUI();
            UpdateMarks();
        }

        /// <summary>
        /// While the player plays, a tween slides the timeline to the end, and a tick updates the time text and keeps the
        /// player in step with the synced clock.
        /// </summary>
        private void StartTimers()
        {
            _tick.Kill();
            _timelineTween.Kill();
            if (!_IsNear()) return;
            UpdateTimeUI();
            if (_live)
            {
                LiveTick();
                _tick = VRCTween.DelayedCall(this, nameof(_Tick), _LIVE_TICK);
                return;
            }
            if (!player.IsPlaying) return;

            _tick = VRCTween.DelayedCall(this, nameof(_Tick), _TICK_INTERVAL);
            StartTimelineTween();
        }

        /// <summary>Slides the timeline from the player's time to the end, or back to the start. Restarted every tick, so it catches up after a hitch.</summary>
        private void StartTimelineTween()
        {
            _timelineTween.Kill();
            if (!timeline) return;

            float speed = player.Speed;
            float end = speed < 0f ? player.TrimStart : player.TrimEnd;
            _timelineFrom = player.CurrentTime / player.Duration;
            _timelineTo = end / player.Duration;
            timeline.SetValueWithoutNotify(_timelineFrom);
            if (speed == 0f) return;
            _timelineTween = VRCTween.TweenValue(timeline, _timelineTo, (end - player.CurrentTime) / speed, VRCTweenEase.Linear);
        }

        /// <summary>Whether the timeline is where the tween put it, rather than where someone dragged it.</summary>
        private bool IsTweenedValue()
        {
            if (!_timelineTween.IsActive) return false;
            float duration = _timelineTween.Duration;
            float progress = duration > 0f ? Mathf.Clamp01(_timelineTween.Elapsed / duration) : 1f;
            return Mathf.Abs(timeline.value - Mathf.Lerp(_timelineFrom, _timelineTo, progress)) < _TWEEN_MATCH;
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _Tick()
        {
            if (_live)
            {
                LiveTick();
                _tick = VRCTween.DelayedCall(this, nameof(_Tick), _LIVE_TICK);
                return;
            }
            if (!player.IsPlaying)
            {
                UpdateTimeUI();
                return;
            }

            float expected = ExpectedTime();
            if (!_previewing && Mathf.Abs(player.CurrentTime - expected) > _MAX_DRIFT)
            {
                player.Seek(expected);
                StartTimers();
                return;
            }

            UpdateTimeText();
            StartTimelineTween();
            _tick = VRCTween.DelayedCall(this, nameof(_Tick), _TICK_INTERVAL);
        }

        #endregion // STATE

        #region VIEW

        /// <summary>
        /// Whether the local player sees the table's zoom, follow mode and focus slots now: they haven't turned the table's
        /// view off, and it's the shared replay or live, not the preview.
        /// </summary>
        private bool TableView() => (!preferences || preferences._WantsTableView()) && !_previewing;

        /// <summary>The whole of the table's view, labels and looks too, which is the shared replay's.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal bool _IsTableView() => TableView() && !_live;

        /// <summary>Only the part of the table's view that decides where things are on it, which is live's.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal bool _IsLiveTableView() => TableView() && _live;

        /// <remarks>Called by TV_Preferences.</remarks>
        internal bool _IsLocalView() => IsLocal();

        /// <remarks>Called by TV_Preferences.</remarks>
        internal bool _MayChangeView() => CanControl();

        /// <remarks>Called by TV_Preferences.</remarks>
        internal bool _HasTableView() => _syncedViewSet;

        /// <remarks>Called by TV_Preferences.</remarks>
        internal int _GetTableLabels() => _syncedLabels;

        /// <remarks>Called by TV_Preferences.</remarks>
        internal int _GetTableDisplay() => _syncedDisplay;

        /// <remarks>Called by TV_Preferences.</remarks>
        internal int _GetTableLooks() => _syncedLooks;

        /// <remarks>Called by TV_Preferences.</remarks>
        internal int _GetTableMap() => _syncedMap;

        /// <summary>Changes the table's map scale and height for everyone, in the shared replay and live, for someone who can use the controls.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetTableMap(int map)
        {
            if (!CanControl()) return;
            StartView();
            _syncedMap = map;
            CommitView();
        }

        /// <summary>Changes the table's labels and looks for everyone, for someone who can use the controls.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetTableView(int labels, int display, int looks, bool reset)
        {
            if (!CanControl()) return;
            StartView();
            _syncedLabels = labels;
            _syncedDisplay = display;
            _syncedLooks = looks;
            if (reset)
            {
                if (preferences) _syncedMap = preferences._DefaultMap();
                _syncedZoom = 1f;
                _syncedFollow = _defaultFollow;
                _syncedSlot0 = TV_Player._NO_TARGET;
                _syncedSlot1 = TV_Player._NO_TARGET;
            }
            CommitView();
        }

        /// <remarks>Called by TV_Preferences when the local player turns the table's view on or off.</remarks>
        internal void _OnViewModeChanged()
        {
            ApplyView();
            UpdatePermissionUI();
        }

        /// <summary>The first change to the table's view starts from the world's defaults.</summary>
        private void StartView()
        {
            if (_syncedViewSet) return;
            _syncedViewSet = true;
            _syncedZoom = 1f;
            _syncedFollow = _defaultFollow;
            _syncedSlot0 = TV_Player._NO_TARGET;
            _syncedSlot1 = TV_Player._NO_TARGET;
            if (!preferences) return;
            _syncedLabels = preferences._DefaultLabels();
            _syncedDisplay = preferences._DefaultDisplay();
            _syncedLooks = preferences._DefaultLooks();
            _syncedMap = preferences._DefaultMap();
        }

        private void CommitView()
        {
            if (!Networking.IsOwner(gameObject)) Networking.SetOwner(_localPlayer, gameObject);
            RequestSerialization();
            ApplyView();
        }

        /// <summary>
        /// The zoom, the follow mode, the focus slots and the preferences: the table's, or the local player's own. The
        /// player's are only set when the table's change, or when it changes between the two, so anything else that set them
        /// stays.
        /// </summary>
        private void ApplyView()
        {
            bool table = TableView();
            bool entering = table && !_showsTable;
            bool leaving = !table && _showsTable;
            if (table != _showsTable)
            {
                _showsTable = table;
                if (table)
                {
                    _ownZoom = player.Zoom;
                    _ownFollow = player.FollowsHeight;
                    _shownZoom = -1f; // So it's set.
                }
                else
                {
                    player.SetZoom(_ownZoom);
                    player.SetFollowHeight(_ownFollow);
                }
            }
            if (table)
            {
                float zoom = _syncedViewSet ? _syncedZoom : 1f;
                bool follow = _syncedViewSet ? _syncedFollow : _defaultFollow;
                if (zoom != _shownZoom || follow != _shownFollow)
                {
                    _shownZoom = zoom;
                    _shownFollow = follow;
                    player.SetZoom(zoom);
                    player.SetFollowHeight(follow);
                }
            }
            ApplySlots(table, entering, leaving);
            _zoomShown = -1f;
            ShowZoom();
            UpdateFollowHeightUI();
            if (preferences) preferences._OnTableView();
        }

        #endregion // VIEW

        #region PERMISSIONS

        private bool CanControl() => !_syncedLocked || IsPrivileged(_localPlayer);

        private bool IsPrivileged(VRCPlayerApi requester)
        {
            if (!Utilities.IsValid(requester)) return false;
            if (requester.isInstanceOwner) return true;
            // There's no instance owner in some kinds of instance, and nobody else could unlock it after one leaves.
            if (requester.isMaster && !Utilities.IsValid(Networking.InstanceOwner)) return true;
            return System.Array.IndexOf(allowList, requester.displayName) >= 0;
        }

        #endregion // PERMISSIONS

        #region UI

        private void UpdateTimeUI()
        {
            UpdateSlotUI();
            if (liveText) liveText.text = !_live ? "Live" : player._IsFollowingLive() ? "Stop Live" : "Live";
            if (_live)
            {
                float first = player.FirstTime;
                float edge = player._GetLiveTime();
                bool following = player._IsFollowingLive();
                if (timeline) timeline.SetValueWithoutNotify(edge > first ? (player.CurrentTime - first) / (edge - first) : 1f);
                if (playIcon) playIcon.uvRect = TV_Utils.IconRect(player.IsPlaying && player.Speed != 0f ? TV_UIIcons._PAUSE : TV_UIIcons._PLAY);
                if (timeText) timeText.text = following ? "<color=#FF5A4D>Live</color>" : "-" + TV_Utils.FormatTime(edge - player.CurrentTime);
                if (speedText) speedText.text = (player.Speed * 100f).ToString("0") + "%";
                return;
            }
            float duration = player.IsLoaded ? player.Duration : 0f;
            float time = player.IsLoaded ? player.CurrentTime : 0f;
            if (timeline) timeline.SetValueWithoutNotify(duration > 0f ? time / duration : 0f);
            if (playIcon) playIcon.uvRect = TV_Utils.IconRect(player.IsPlaying && player.Speed != 0f ? TV_UIIcons._PAUSE : TV_UIIcons._PLAY);
            UpdateTimeText();
        }

        private void UpdateTimeText()
        {
            if (timeText) timeText.text = _TimeText();
            if (speedText) speedText.text = _SpeedText();
        }

        /// <summary>What the time text says: the time and how long it is, or in live, how far behind live it is.</summary>
        /// <remarks>Called by TV_Graph, for its own.</remarks>
        internal string _TimeText()
        {
            if (_live) return player._IsFollowingLive() ? "<color=#FF5A4D>Live</color>" : "-" + TV_Utils.FormatTime(player._GetLiveTime() - player.CurrentTime);
            float duration = player.IsLoaded ? player.Duration : 0f;
            float time = player.IsLoaded ? player.CurrentTime : 0f;
            return TV_Utils.FormatTime(time) + " / " + TV_Utils.FormatTime(duration);
        }

        /// <remarks>Called by TV_Graph, for its own.</remarks>
        internal string _SpeedText() => ((IsLocal() ? player.Speed : _syncedSpeed) * 100f).ToString("0") + "%";

        /// <summary>Where the clock is along the timeline, from 0 to 1: from the first frame to the end, or to live.</summary>
        /// <remarks>Called by TV_Graph, for its own timeline.</remarks>
        internal float _TimelineShare()
        {
            if (!player.IsLoaded) return 0f;
            float first = _live ? player.FirstTime : 0f;
            float end = _live ? player._GetLiveTime() : player.Duration;
            return end > first ? Mathf.Clamp01((player.CurrentTime - first) / (end - first)) : 1f;
        }

        /// <summary>A seek from another timeline, from 0 to 1 like this one, if the local player may.</summary>
        /// <remarks>Called by TV_Graph, for its own timeline.</remarks>
        internal void _SeekShare(float share)
        {
            if (!(IsLocal() || CanControl()) || !player.IsLoaded) return;
            float first = player.FirstTime;
            Seek_Internal(first + share * ((_live ? player._GetLiveTime() : player.Duration) - first));
        }

        private void UpdatePermissionUI()
        {
            if (!_IsNear()) return;
            bool canControl = IsLocal() || CanControl();
            foreach (Selectable selectable in lockedSelectables)
                TV_Utils.SetInteractable(selectable, canControl);
            if (lockButton) TV_Utils.SetInteractable(lockButton, !_previewing && IsPrivileged(_localPlayer));
            if (lockedIndicator) lockedIndicator.SetActive(_syncedLocked);
            if (unlockedIndicator) unlockedIndicator.SetActive(!_syncedLocked);
            if (shownIcon) shownIcon.uvRect = TV_Utils.IconRect(_syncedShown ? TV_UIIcons._HIDE : TV_UIIcons._SHOW);
            if (shownText) shownText.text = _syncedShown ? "Hide" : "Show";
            if (lockIcon) lockIcon.uvRect = TV_Utils.IconRect(_syncedLocked ? TV_UIIcons._UNLOCK : TV_UIIcons._LOCK);
            if (lockText) lockText.text = _syncedLocked ? "Unlock" : "Lock";
            if (previewIndicator) previewIndicator.SetActive(_previewing);
            if (liveIndicator) liveIndicator.SetActive(_live);
            if (previewButton) TV_Utils.SetInteractable(previewButton, _previewing || CanPreview());
            if (exportButton) TV_Utils.SetInteractable(exportButton, CanExport());
            if (zoomSlider) zoomSlider.interactable = !TableView() || CanControl();
            UpdateSlotUI();
            UpdateStatusUI();
            if (savedRecordings) savedRecordings._OnTableChanged();
            ApplyView(); // The preview has the local player's own, and the lock decides who changes the table's.
        }

        private void UpdateStatusUI()
        {
            if (playForEveryoneButton) TV_Utils.SetInteractable(playForEveryoneButton, IsLocal() && !_sharing && CanControl());
            if (!statusText) return;

            string status = _status;
            if (status == "" && !_previewing && !_live && _syncedShown)
            {
                if (_syncedShareId == 0) status = "Nothing's been shared yet.";
                else if (!share._IsDecoded(_syncedShareId)) status = "Loading the shared recording…";
            }
            statusText.text = status;
        }

        private void UpdateTrimUI()
        {
            if (trimHandles) trimHandles.SetActive(IsLocal());
            // Shares of the timeline, which goes from the first frame to the end, or to live.
            float first = _live ? player.FirstTime : 0f;
            float span = IsLocal() ? (_live ? player._GetLiveTime() : player.Duration) - first : 0f;
            float keptStart = _live ? _clipStart : player.TrimStart;
            float keptEnd = _live ? _clipEnd : player.TrimEnd;
            float start = span > 0f ? Mathf.Clamp01((keptStart - first) / span) : 0f;
            float end = span > 0f ? Mathf.Clamp01((keptEnd - first) / span) : 1f;
            foreach (RectTransform shade in trimShadesBefore) shade.anchorMax = new Vector2(start, 1f);
            foreach (RectTransform shade in trimShadesAfter) shade.anchorMin = new Vector2(end, 0f);
            if (!IsLocal()) return;

            if (trimStartSlider) trimStartSlider.SetValueWithoutNotify(start);
            if (trimEndSlider) trimEndSlider.SetValueWithoutNotify(end);
            if (trimKept)
            {
                trimKept.anchorMin = new Vector2(start, 0f);
                trimKept.anchorMax = new Vector2(end, 1f);
            }
            if (_live)
            {
                if (trimText) trimText.text = "Clip: " + TV_Utils.FormatTime(keptEnd - keptStart) + ", to save, export or play for everyone";
                return;
            }
            if (trimText) trimText.text = "Keeping " + TV_Utils.FormatTime(player.TrimStart) + " to " + TV_Utils.FormatTime(player.TrimEnd) + " (" + TV_Utils.FormatTime(player.TrimEnd - player.TrimStart) + ")";
        }

        #endregion // UI

        #region UI EVENTS

        /// <remarks>Public for the timeline's On Value Changed. Don't call this.</remarks>
        public void _OnTimelineChanged()
        {
            if (!timeline) return;
            // The timeline tween sets the value with a notify, which isn't a seek.
            if (IsTweenedValue()) return;
            if (!(IsLocal() || CanControl()) || !player.IsLoaded)
            {
                UpdateTimeUI();
                return;
            }
            float first = player.FirstTime;
            Seek_Internal(first + timeline.value * ((_live ? player._GetLiveTime() : player.Duration) - first));
        }

        /// <remarks>Public for a UI slider. Don't call this.</remarks>
        public void _OnZoomChanged() => ZoomView(ZoomAt(zoomSlider.value));

        /// <summary>
        /// The zoom relative to the fit at a place along the slider: the fit in the middle, zooming out to the left and in
        /// to the right, so less is further out, each step further than the one before it. Half a slider from the middle is a zoom of _MAX_ZOOM, or
        /// 1 / _MAX_ZOOM, to the power of the distance squared.
        /// </summary>
        private static float ZoomAt(float value)
        {
            float from = 2f * value - 1f; // 1 all the way in, -1 all the way out.
            return Mathf.Pow(TV_Player._MAX_ZOOM, from * Mathf.Abs(from));
        }

        private static float SliderAt(float zoom)
        {
            float power = Mathf.Clamp(Mathf.Log(zoom) / Mathf.Log(TV_Player._MAX_ZOOM), -1f, 1f);
            return 0.5f + 0.5f * Mathf.Sign(power) * Mathf.Sqrt(Mathf.Abs(power));
        }

        /// <summary>The local player's own zoom, or the table's for everyone if they can change it.</summary>
        private void ZoomView(float zoom)
        {
            if (!TableView())
            {
                player.SetZoom(zoom);
                ShowZoom();
                return;
            }
            if (CanControl())
            {
                StartView();
                _syncedZoom = zoom;
                CommitView();
                return;
            }
            ApplyView(); // Or puts it back, for someone who can't change the table's.
        }

        /// <summary>Moves the zoom by a part of its slider.</summary>
        /// <remarks>Called by TV_Keybinds.</remarks>
        internal void _ZoomBy(float share)
        {
            float zoom = Mathf.Clamp(player.Zoom * Mathf.Pow(TV_Player._MAX_ZOOM, share), 1f / TV_Player._MAX_ZOOM, TV_Player._MAX_ZOOM);
            if (zoomSlider) zoomSlider.value = SliderAt(zoom); // It tells _OnZoomChanged.
            else ZoomView(zoom);
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _ToggleFollowHeight()
        {
            if (!TableView()) player.SetFollowHeight(!player.FollowsHeight);
            else if (CanControl())
            {
                StartView();
                _syncedFollow = !_syncedFollow;
                CommitView();
                return;
            }
            ApplyView();
        }

        private void UpdateFollowHeightUI()
        {
            if (followHeightText) followHeightText.text = player.FollowsHeight ? "Following Height" : "Follow Height";
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _TogglePlay() => TogglePlay_Internal();

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Restart() => Seek_Internal(0f);

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Faster() => SetSpeed_Internal(SteppedSpeed(1));

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Slower() => SetSpeed_Internal(SteppedSpeed(-1));

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _ToggleShown()
        {
            if (_live) return;
            if (_syncedShown) Hide_Internal();
            else Show_Internal();
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _ToggleLock()
        {
            if (!_previewing) SetLocked_Internal(!_syncedLocked); // Nothing to do with what's only here.
        }

        /// <remarks>Public for the trim sliders' On Value Changed. Don't call this.</remarks>
        public void _OnTrimChanged()
        {
            if (!IsLocal() || !trimStartSlider || !trimEndSlider)
            {
                UpdateTrimUI();
                return;
            }

            if (_live)
            {
                float first = player.FirstTime;
                float span = player._GetLiveTime() - first;
                float from = first + trimStartSlider.value * span;
                float to = first + trimEndSlider.value * span;
                float shortest = Mathf.Min(_MIN_TRIM, span);
                bool clipStartMoved = !Mathf.Approximately(from, _clipStart);
                if (clipStartMoved) from = Mathf.Min(from, to - shortest);
                else to = Mathf.Max(to, from + shortest);
                SetClip(from, to);
                Seek_Internal(clipStartMoved ? _clipStart : _clipEnd); // The view shows where the moved handle is.
                return;
            }

            // Whichever handle moved pushes against the other one, never past it.
            float duration = player.Duration;
            float start = trimStartSlider.value * duration;
            float end = trimEndSlider.value * duration;
            float least = Mathf.Min(_MIN_TRIM, duration);
            bool startMoved = !Mathf.Approximately(start, player.TrimStart);
            if (startMoved) start = Mathf.Min(start, end - least);
            else end = Mathf.Max(end, start + least);
            SetTrim_Internal(start, end);
            Seek_Internal(startMoved ? player.TrimStart : player.TrimEnd); // The view shows where the moved handle is.
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _PlayForEveryone() => PlayForEveryone_Internal();

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _ExportToLog() => ExportToLog_Internal();

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _NextKill() => NextKill_Internal();

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _PreviousKill() => PreviousKill_Internal();

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _TogglePreview()
        {
            if (_previewing) ClosePreview_Internal();
            else OpenPreview_Internal();
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _ToggleLive()
        {
            if (!_live) OpenLive_Internal();
            else if (player._IsFollowingLive()) CloseLive_Internal();
            else GoLive_Internal();
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Back10() => Skip(-_SKIP);

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Forward10() => Skip(_SKIP);

        private void Skip(float seconds)
        {
            if (!player.IsLoaded) return;
            Seek_Internal((IsLocal() ? player.CurrentTime : ExpectedTime()) + seconds);
        }

        private void GoLive_Internal()
        {
            if (!_live) return;
            player._GoLive();
            StartTimers();
        }

        private float CurrentSpeed() => IsLocal() ? player.Speed : _syncedSpeed;

        #endregion // UI EVENTS
    }
}
