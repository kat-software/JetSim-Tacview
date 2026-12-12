using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Loads a recording from a URL onto the table: the .jstc file the converter writes next to each .acmi, hosted
    /// somewhere VRChat loads strings from. It opens in the preview, like a saved recording.
    /// </summary>
    /// <remarks>
    /// The download's bytes are the compact format as they are, so there's nothing to decode first. Only the player who
    /// loads it downloads it. From the preview they can play it for everyone, which sends it like any other share.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/URL Loader")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class TV_UrlLoader : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponent] private TV_CompactReader reader;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("The controls of the table the recording opens on.")]
        [SerializeField] private TV_PlaybackControls controls;
        [Tooltip("Recordings anyone can load with LoadPreset, such as ones hosted with the world.")]
        [SerializeField] private VRCUrl[] presetUrls = new VRCUrl[0];

        [Header("UI (all optional)")]
        [Tooltip("Where players paste a recording's URL. Point its On End Edit at _LoadFromField.")]
        [SerializeField] private VRCUrlInputField urlField;
        [Tooltip("Says when it's downloading or loading, or why it couldn't.")]
        [SerializeField] private TextMeshProUGUI statusText;

        [Tooltip("Turns while it's downloading. Optional.")]
        [SerializeField] private RectTransform spinner;

        private const float _SPIN_INTERVAL = 0.08f;
        private const string _BUSY_SAVING = "Wait until the table's recording is saved, then load it again.";
        private const float _SPIN_STEP = 45f; // Degrees, the dots' distance.
        private VRCTweenHandle _spin;
        private bool _downloading;
        private byte[] _data = new byte[0];
        private string _status = "";

        #endregion // PRIVATE FIELDS

        ////////////////

        #region VRC OVERRIDES

        public override void OnStringLoadSuccess(IVRCStringDownload result)
        {
            _downloading = false;
            _Spin();
            byte[] data = result.ResultBytes;
            if (data == null || data.Length == 0)
            {
                SetStatus("That URL is empty.");
                return;
            }
            if (!controls._PrepareLoad(reader))
            {
                SetStatus(_BUSY_SAVING);
                return;
            }
            _data = data;
            SetStatus("Loading the recording…");
            reader.StartDecode(data, this, nameof(_OnDecoded));
            controls._OnLoadStarted(reader);
        }

        public override void OnStringLoadError(IVRCStringDownload result)
        {
            _downloading = false;
            _Spin();
            SetStatus("Couldn't download it: " + result.Error);
        }

        #endregion // VRC OVERRIDES

        #region LOADING

        /// <summary>Downloads a recording, then opens it in the preview once it's decoded. Returns false while it's busy.</summary>
        private bool LoadUrl_Internal(VRCUrl url)
        {
            if (_downloading || reader.IsDecoding || url == null || url.Get() == "") return false;
            _downloading = true;
            SetStatus("Downloading the recording…");
            _Spin();
            VRCStringDownloader.LoadUrl(url, this);
            return true;
        }

        private bool LoadPreset_Internal(int index)
        {
            if (index < 0 || index >= presetUrls.Length) return false;
            return LoadUrl_Internal(presetUrls[index]);
        }

        /// <remarks>Public due to TV_CompactReader's listener event. Don't call this.</remarks>
        public void _OnDecoded()
        {
            if (!reader.HasRecording)
            {
                SetStatus("That isn't a recording this table can read.");
                return;
            }
            if (!controls._OpenDecodedPreview(reader, _data))
            {
                SetStatus(_BUSY_SAVING);
                return;
            }
            SetStatus("");
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _LoadFromField()
        {
            if (urlField) LoadUrl_Internal(urlField.GetUrl());
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _Spin()
        {
            if (_spin.IsValid) _spin.Kill();
            if (!spinner) return;
            spinner.gameObject.SetActive(_downloading);
            if (!_downloading) return;
            spinner.Rotate(0f, 0f, -_SPIN_STEP);
            _spin = VRCTween.DelayedCall(this, nameof(_Spin), _SPIN_INTERVAL);
        }

        /// <remarks>Called by TV_Keybinds.</remarks>
        internal bool _IsTyping() => urlField && urlField.isFocused;

        private void SetStatus(string status)
        {
            _status = status;
            if (statusText) statusText.text = status;
        }

        #endregion // LOADING
    }
}
