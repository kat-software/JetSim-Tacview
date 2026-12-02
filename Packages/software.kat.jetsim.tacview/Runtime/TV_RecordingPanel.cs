
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Starts, stops, saves and exports recordings, and shows whether one is running, for how long, and how long it can be.
    /// </summary>
    /// <remarks>
    /// A new recording replaces the last one in memory. If that one hasn't been saved or exported, it asks first.
    /// There can be several, such as one by the runway and one on the table. The time only updates while there's a
    /// recording, four times a second.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Recording Panel")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_RecordingPanel : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector] private TV_Recorder recorder_Singleton;

        /// <summary>Where recordings are saved, or none. Set on build.</summary>
        [SerializeField, HideInInspector] private TV_SavedRecordings savedRecordings;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("Save opens the table's Save As window, to name the recording. For a panel on the table. Otherwise Save names it after the date and saves it straight away.")]
        [SerializeField] private bool asksForName;

        [Header("UI (all optional)")]
        [Tooltip("Point its On Click at _Record.")]
        [SerializeField] private Selectable recordButton;
        [Tooltip("Point its On Click at _Stop.")]
        [SerializeField] private Selectable stopButton;
        [Tooltip("Saves the last recording. Hidden in a world without a TV_SavedRecordings. Point its On Click at _Save.")]
        [SerializeField] private Selectable saveButton;
        [Tooltip("Exports the last recording, whole, to the log for the converter. Point its On Click at _Export.")]
        [SerializeField] private Selectable exportButton;
        [Tooltip("Says whether it's recording.")]
        [SerializeField] private TextMeshProUGUI stateText;
        [Tooltip("How long it's been recording, and how long a recording can be.")]
        [SerializeField] private TextMeshProUGUI timeText;
        [Tooltip("From 0 to 1: how much of the longest recording has been recorded. Not interactable.")]
        [SerializeField] private Slider timeBar;
        [Tooltip("Blinks while recording.")]
        [SerializeField] private GameObject recordingLight;
        [Tooltip("What the last recording is, and whether it's saved.")]
        [SerializeField] private TextMeshProUGUI lastText;
        [Tooltip("Asks before replacing a recording that isn't saved. Point its buttons at _ConfirmRecord and _CancelRecord. Without it, it goes ahead.")]
        [SerializeField] private GameObject warningRoot;
        [SerializeField] private TextMeshProUGUI warningText;

        private const float _TICK_INTERVAL = 0.25f;
        private const float _BUSY_INTERVAL = 0.5f;

        private VRCTweenHandle _tick;
        private bool _lit;
        private bool _saving;
        private string _problem = ""; // Why the last save failed.

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void OnEnable()
        {
            if (warningRoot) warningRoot.SetActive(false);
            if (saveButton) saveButton.gameObject.SetActive(savedRecordings);
            Show();
        }

        private void OnDisable() => _tick.Kill();

        #endregion // UNITY

        #region CALLBACKS

        /// <remarks>Called by TV_Recorder when a recording starts or stops, is saved, or an export starts or ends.</remarks>
        internal void _OnRecorderChanged()
        {
            if (recorder_Singleton.IsRecording && warningRoot) warningRoot.SetActive(false);
            _problem = "";
            if (gameObject.activeInHierarchy) Show();
        }

        #endregion // CALLBACKS

        #region SHOWING

        /// <summary>Shows how things are, again every quarter second while recording, and until the recorder is free to record.</summary>
        private void Show()
        {
            _tick.Kill();
            bool recording = recorder_Singleton.IsRecording;
            bool ready = recorder_Singleton.CanStartRecording;
            if (recordButton) TV_Utils.SetInteractable(recordButton, ready);
            if (stopButton) TV_Utils.SetInteractable(stopButton, recording);
            if (_saving && !savedRecordings._IsSaving())
            {
                _saving = false;
                if (recorder_Singleton.HasUnsavedRecording) _problem = savedRecordings.Status;
            }
            if (saveButton) TV_Utils.SetInteractable(saveButton, ready && !_saving && recorder_Singleton.HasUnsavedRecording);
            if (exportButton) TV_Utils.SetInteractable(exportButton, ready && !_saving && recorder_Singleton.HasRecording);

            _lit = recording && !_lit;
            if (recordingLight) recordingLight.SetActive(_lit);
            if (stateText)
            {
                stateText.text = recording ? "<color=#FF5A4D>Recording</color>"
                    : recorder_Singleton.IsExporting ? "Exporting to the log…"
                    : ready ? "Ready to record" : "Getting the last recording ready…";
            }

            float most = recorder_Singleton.MaxRecordingSeconds;
            float now = recording ? recorder_Singleton.RecordingSeconds : 0f;
            if (timeText) timeText.text = TV_Utils.FormatTime(now) + " / " + TV_Utils.FormatTime(most);
            if (timeBar) timeBar.SetValueWithoutNotify(most > 0f ? now / most : 0f);
            if (lastText) lastText.text = LastText(recording);

            if (recording) _tick = VRCTween.DelayedCall(this, nameof(_Tick), _TICK_INTERVAL);
            else if (!ready || _saving) _tick = VRCTween.DelayedCall(this, nameof(_Tick), _BUSY_INTERVAL);
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _Tick() => Show();

        private string LastText(bool recording)
        {
            if (recording) return "Stops by itself at " + TV_Utils.FormatTime(recorder_Singleton.MaxRecordingSeconds) + ".";
            if (!recorder_Singleton.HasRecording) return "Nothing recorded yet.";
            if (_saving) return "Saving…";
            if (_problem != "") return "<color=#FFC24D>" + _problem + "</color>";
            return "Last recording: " + TV_Utils.FormatTime(recorder_Singleton.RecordingSeconds) + ", "
                + (recorder_Singleton.HasUnsavedRecording ? "<color=#FFC24D>not saved</color>" : "saved") + ".";
        }

        #endregion // SHOWING

        #region UI EVENTS

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Record()
        {
            if (!recorder_Singleton.CanStartRecording) return;
            if (!warningRoot || !recorder_Singleton.HasUnsavedRecording)
            {
                recorder_Singleton.StartNewRecording();
                return;
            }
            if (warningText)
                warningText.text = "Your last recording (" + TV_Utils.FormatTime(recorder_Singleton.RecordingSeconds) + ") isn't saved. A new one replaces it for good.";
            warningRoot.SetActive(true);
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _ConfirmRecord()
        {
            if (warningRoot) warningRoot.SetActive(false);
            recorder_Singleton.StartNewRecording();
            Show(); // In case it couldn't.
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _CancelRecord()
        {
            if (warningRoot) warningRoot.SetActive(false);
        }

        /// <summary>Whether recording would ask about the last recording first.</summary>
        /// <remarks>Called by TV_Keybinds.</remarks>
        internal bool _WouldAsk() => !recorder_Singleton.IsRecording && recorder_Singleton.CanStartRecording && warningRoot && recorder_Singleton.HasUnsavedRecording;

        /// <remarks>Called by TV_Keybinds.</remarks>
        internal void _Toggle()
        {
            if (recorder_Singleton.IsRecording) _Stop();
            else _Record();
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Stop() => recorder_Singleton.StopRecording();

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Save()
        {
            if (!savedRecordings || !recorder_Singleton.CanStartRecording || !recorder_Singleton.HasUnsavedRecording) return;
            _problem = "";
            if (!savedRecordings._SaveNew(asksForName)) _problem = "Couldn't save it just now. Try again in a moment.";
            _saving = savedRecordings._IsSaving();
            Show();
        }

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Export()
        {
            if (_saving || !recorder_Singleton.CanStartRecording || !recorder_Singleton.HasRecording) return;
            recorder_Singleton.ExportLastRecording(0f, float.PositiveInfinity);
            Show();
        }

        #endregion // UI EVENTS
    }
}
