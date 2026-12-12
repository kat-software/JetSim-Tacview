
using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDK3.Data;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Keys for desktop players, for the table and the tablet. None are bound until the player binds them in the preferences,
    /// and their choice is saved in their player data. Nobody in VR or on a phone sees any of it.
    /// </summary>
    /// <remarks>
    /// Looking at the bound keys every frame is all it does, and nothing while none are bound. Bytes are saved, two a key, in
    /// the order of the actions, so new ones go at the end.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Keybinds")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_Keybinds : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        [SerializeField] private TV_PlaybackControls controls;
        [SerializeField] private TV_Player player;
        [SerializeField] private TV_Preferences preferences;
        [Tooltip("The panel whose warning shows when a new recording would replace one that isn't saved.")]
        [SerializeField] private TV_RecordingPanel panel;
        [SerializeField] private TV_Tablet tablet;
        [SerializeField] private TV_SavedRecordings savedRecordings;
        [SerializeField] private TV_UrlLoader urlLoader;
        [SerializeField] private TV_UIFeedback feedback;

        [Header("Menu")]
        [Tooltip("Opens the menu. Hidden in VR.")]
        [SerializeField] private GameObject openButton;
        [SerializeField] private GameObject window;
        [Tooltip("Each action's key, in order.")]
        [SerializeField] private TextMeshProUGUI[] keyTexts = new TextMeshProUGUI[0];
        [Tooltip("Says what to do while a key is being bound.")]
        [SerializeField] private TextMeshProUGUI hintText;
        [Tooltip("Asks before a key is taken from another action. Point its buttons at _Rebind and _RebindCancel.")]
        [SerializeField] private GameObject askRoot;
        [SerializeField] private TextMeshProUGUI askText;
        [Tooltip("What the actions are called, in order.")]
        [SerializeField, HideInInspector] private string[] actionNames = new string[0];
        [Tooltip("What the reset button says. It asks before it resets.")]
        [SerializeField] private TextMeshProUGUI resetText;
        [Tooltip("The keys that can be bound, and what they're called.")]
        [SerializeField, HideInInspector] private int[] keys = new int[0]; // As numbers, since Udon has no arrays of key codes.
        [SerializeField, HideInInspector] private string[] keyNames = new string[0];

        public const string _RESET_LABEL = "Reset All to Unbound";
        public const string _HINT = "Click a key to change it. Some keys already do something in VRChat or a vehicle.";
        private const string _UNBOUND = "Unbound";
        private const string _KEY = "JetSimTacview-Keys";
        private const int _NONE = -1;
        private const int _BACK = 6;
        private const int _FORWARD = 7;
        private const int _ZOOM_IN = 8;
        private const int _ZOOM_OUT = 9;
        private const int _RECORD = 14;
        private const int _SAVE = 15;
        private const int _PREFERENCES = 16;
        private const int _TABLET = 17;
        private const int _LIVE = 18;
        private const float _ZOOM_RATE = 0.35f; // Of the slider a second.
        private const float _RESET_WAIT = 4f; // For the second click.

        private int[] _bound = new int[0]; // Each action's key, as its place in keys, or -1.
        private int[] _watched = new int[0]; // The bound ones, as key codes,
        private int[] _watchedActions = new int[0]; // and what they're for.
        private bool _available;
        private bool _restored;
        private bool _unsaved; // Changed before the local player's data loaded, so it's saved then, not read over.
        private int _binding = _NONE; // The action whose key is being chosen.
        private int _asking = _NONE; // The key it asks about, which another action has.
        private bool _clicking; // Pressed the mouse since it started choosing.
        private int _clickWait; // Frames until a click counts as outside, which its button hears about first.
        private const int _CLICK_FRAMES = 2;
        private bool _resetting;
        private VRCTweenHandle _reset;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void Start()
        {
            Prepare();
#if UNITY_ANDROID || UNITY_IOS
            _available = false;
#else
            _available = !Networking.LocalPlayer.IsUserInVR();
#endif
            if (openButton) openButton.SetActive(_available);
            if (window) window.SetActive(false);
            if (askRoot) askRoot.SetActive(false);
            if (hintText) hintText.text = _HINT;
            if (_restored && !_unsaved) Load();
            Apply();
        }

        private void Update()
        {
            if (_binding != _NONE)
            {
                ChooseKey();
                return;
            }
            int count = _watched.Length;
            if (count == 0)
            {
                enabled = false;
                return;
            }
            for (int i = 0; i < count; i++)
            {
                int action = _watchedActions[i];
                if (action == _ZOOM_IN || action == _ZOOM_OUT)
                {
                    if (Input.GetKey((KeyCode)_watched[i]) && controls._IsNear() && !IsTyping()) controls._ZoomBy((action == _ZOOM_IN ? _ZOOM_RATE : -_ZOOM_RATE) * Time.deltaTime);
                }
                else if (Input.GetKeyDown((KeyCode)_watched[i]) && !IsTyping()) Do(action);
            }
        }

        #endregion // UNITY

        #region VRC OVERRIDES

        public override void OnPlayerRestored(VRCPlayerApi restored)
        {
            if (!restored.isLocal) return;
            _restored = true;
            Prepare();
            if (_unsaved) Save();
            else Load();
            Apply();
        }

        #endregion // VRC OVERRIDES

        #region ACTIONS

        /// <summary>In one of the table's own text fields. Udon can't know about VRChat's chat.</summary>
        private bool IsTyping() => savedRecordings._IsTyping() || urlLoader._IsTyping();

        private void Do(int action)
        {
            if (action == _TABLET)
            {
                tablet._Toggle();
                return;
            }
            if (action == _RECORD || action == _SAVE || action == _PREFERENCES)
            {
                DoAnywhere(action);
                return;
            }
            if (!controls._IsNear()) return; // The replay isn't running.
            controls.SendCustomEvent(EventOf(action));
        }

        private void DoAnywhere(int action)
        {
            if (action == _RECORD)
            {
                // What it asks or says is on the tablet.
                if (panel._WouldAsk()) ShowTablet();
                panel._Toggle();
                return;
            }
            ShowTablet();
            if (action == _SAVE) panel._Save();
            else preferences._Open();
        }

        private void ShowTablet()
        {
            if (!controls._IsNear() || !tablet._IsWithPlayer()) tablet._Bring();
        }

        private string EventOf(int action)
        {
            switch (action)
            {
                case 0: return "_TogglePlay";
                case 1: return "_Restart";
                case 2: return "_Slower";
                case 3: return "_Faster";
                case 4: return "_PreviousKill";
                case 5: return "_NextKill";
                case _BACK: return "_Back10";
                case _FORWARD: return "_Forward10";
                case 10: return "_ToggleShown";
                case 11: return "_ToggleLock";
                case 12: return "_TogglePreview";
                case 13: return "_ToggleFollowHeight";
                case _LIVE: return "_ToggleLive";
                default: return "";
            }
        }

        #endregion // ACTIONS

        #region BINDING

        private void Prepare()
        {
            int count = keyTexts.Length;
            if (_bound.Length == count) return;
            _bound = new int[count];
            for (int i = 0; i < count; i++) _bound[i] = _NONE;
        }

        private void Load()
        {
            if (!PlayerData.TryGetBytes(Networking.LocalPlayer, _KEY, out byte[] saved) || saved == null) return;
            int count = Mathf.Min(_bound.Length, saved.Length / 2);
            for (int i = 0; i < count; i++) _bound[i] = IndexOf(saved[i * 2] | saved[i * 2 + 1] << 8);
        }

        /// <summary>Each action's key code by the action's name, 0 for none, as preferences export them.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal DataDictionary _ExportKeys()
        {
            Prepare();
            var data = new DataDictionary();
            int count = Mathf.Min(_bound.Length, actionNames.Length);
            for (int i = 0; i < count; i++) data[actionNames[i]] = _bound[i] == _NONE ? 0 : keys[_bound[i]];
            return data;
        }

        /// <summary>The keys an export had, by action name. A key that's there twice stays with the first action.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _ImportKeys(DataDictionary data)
        {
            Prepare();
            int count = Mathf.Min(_bound.Length, actionNames.Length);
            for (int i = 0; i < count; i++)
            {
                if (!data.TryGetValue(actionNames[i], TokenType.Double, out DataToken code)) continue;
                int key = (int)code.Double == 0 ? _NONE : IndexOf((int)code.Double);
                for (int j = 0; j < i && key != _NONE; j++)
                    if (_bound[j] == key) key = _NONE;
                _bound[i] = key;
            }
            Save();
            Apply();
        }

        private int IndexOf(int code)
        {
            int count = keys.Length;
            for (int i = 0; i < count; i++)
                if (keys[i] == code) return i;
            return _NONE;
        }

        private void Save()
        {
            if (!_restored)
            {
                _unsaved = true;
                return;
            }
            _unsaved = false;
            int count = _bound.Length;
            var saved = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                int code = _bound[i] == _NONE ? 0 : keys[_bound[i]];
                saved[i * 2] = (byte)(code & 255);
                saved[i * 2 + 1] = (byte)(code >> 8);
            }
            PlayerData.SetBytes(_KEY, saved);
        }

        /// <summary>What's shown, and the keys to look at.</summary>
        private void Apply()
        {
            int count = _bound.Length;
            int bound = 0;
            for (int i = 0; i < count; i++)
            {
                if (_bound[i] != _NONE) bound++;
                if (!keyTexts[i]) continue;
                keyTexts[i].text = i == _binding ? "Press a key…" : _bound[i] == _NONE ? _UNBOUND : keyNames[_bound[i]];
                keyTexts[i].color = new Color(1f, 1f, 1f, i == _binding || _bound[i] != _NONE ? 1f : 0.45f);
            }
            if (!_available) bound = 0;
            _watched = new int[bound];
            _watchedActions = new int[bound];
            int at = 0;
            for (int i = 0; i < count && at < bound; i++)
            {
                if (_bound[i] == _NONE) continue;
                _watched[at] = keys[_bound[i]];
                _watchedActions[at++] = i;
            }
            enabled = bound > 0 || _binding != _NONE;
        }

        private void Bind(int action)
        {
            _StopResetting();
            _binding = _binding == action ? _NONE : action;
            _clicking = false; // This click.
            _clickWait = 0;
            if (hintText) hintText.text = _binding == _NONE ? _HINT : "Press any key to bind it. Pressing ESC or clicking anywhere else cancels the binding.";
            if (feedback) feedback._Click();
            Apply();
        }

        private void StopBinding()
        {
            if (_binding == _NONE) return;
            _binding = _NONE;
            _asking = _NONE;
            if (askRoot) askRoot.SetActive(false);
            if (hintText) hintText.text = _HINT;
            Apply();
        }

        /// <summary>Waits for a key, or for something that cancels it.</summary>
        private void ChooseKey()
        {
            if (_clickWait > 0 && --_clickWait == 0)
            {
                StopBinding();
                return;
            }
            if (Input.GetMouseButtonUp(0) && _clicking)
            {
                // The button that was clicked, if any, hears about it this frame or the next.
                _clicking = false;
                _clickWait = _CLICK_FRAMES;
                return;
            }
            if (!Input.anyKeyDown) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                StopBinding();
                return;
            }
            if (_asking != _NONE) return; // Its own buttons answer it.
            if (Input.GetMouseButtonDown(0))
            {
                _clicking = true;
                return;
            }
            if (Input.GetMouseButtonDown(1))
            {
                StopBinding();
                return;
            }
            int count = keys.Length;
            for (int k = 0; k < count; k++)
            {
                if (!Input.GetKeyDown((KeyCode)keys[k])) continue;
                Chosen(k);
                return;
            }
        }

        /// <summary>Binds a key, or asks first if another action has it.</summary>
        private void Chosen(int key)
        {
            int owner = OwnerOf(key);
            if (owner == _NONE || owner == _binding || !askRoot)
            {
                SetKey(_binding, key);
                return;
            }
            _asking = key;
            _clicking = false;
            _clickWait = 0;
            if (askText) askText.text = "<b>" + keyNames[key] + "</b> is bound to <b>" + actionNames[owner] + "</b>. Bind it to <b>" + actionNames[_binding] + "</b> instead?";
            askRoot.SetActive(true);
        }

        private int OwnerOf(int key)
        {
            int count = _bound.Length;
            for (int i = 0; i < count; i++)
                if (_bound[i] == key) return i;
            return _NONE;
        }

        private void SetKey(int action, int key)
        {
            int owner = OwnerOf(key);
            if (owner != _NONE) _bound[owner] = _NONE;
            _bound[action] = key;
            _binding = _NONE;
            _asking = _NONE;
            if (askRoot) askRoot.SetActive(false);
            if (hintText) hintText.text = owner != _NONE && owner != action ? actionNames[action] + " is bound to " + keyNames[key] + ". " + actionNames[owner] + " is unbound now." : _HINT;
            if (feedback) feedback._On();
            Apply();
            Save();
        }

        private void Unbind(int action)
        {
            _StopResetting();
            _binding = _NONE;
            if (hintText) hintText.text = _HINT;
            if (_bound[action] != _NONE && feedback) feedback._Off();
            _bound[action] = _NONE;
            Apply();
            Save();
        }

        #endregion // BINDING

        #region UI EVENTS

        // All public for UI buttons. Don't call them.

        public void _Keybinds()
        {
            if (window && _available) window.SetActive(true);
        }

        public void _KeybindsBack()
        {
            StopBinding();
            _StopResetting();
            if (window) window.SetActive(false);
        }

        public void _Rebind()
        {
            if (_binding != _NONE && _asking != _NONE) SetKey(_binding, _asking);
        }
        public void _RebindCancel() => StopBinding();

        /// <summary>The first click asks, and the second one within a few seconds resets.</summary>
        public void _ResetKeys()
        {
            StopBinding();
            if (!_resetting)
            {
                _resetting = true;
                if (resetText) resetText.text = "Click again to unbind every key";
                _reset.Kill();
                _reset = VRCTween.DelayedCall(this, nameof(_StopResetting), _RESET_WAIT);
                Apply();
                return;
            }
            _StopResetting();
            int count = _bound.Length;
            for (int i = 0; i < count; i++) _bound[i] = _NONE;
            if (hintText) hintText.text = _HINT;
            Apply();
            Save();
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _StopResetting()
        {
            _reset.Kill();
            _resetting = false;
            if (resetText) resetText.text = _RESET_LABEL;
        }

        public void _Bind0() => Bind(0);
        public void _Unbind0() => Unbind(0);
        public void _Bind1() => Bind(1);
        public void _Unbind1() => Unbind(1);
        public void _Bind2() => Bind(2);
        public void _Unbind2() => Unbind(2);
        public void _Bind3() => Bind(3);
        public void _Unbind3() => Unbind(3);
        public void _Bind4() => Bind(4);
        public void _Unbind4() => Unbind(4);
        public void _Bind5() => Bind(5);
        public void _Unbind5() => Unbind(5);
        public void _Bind6() => Bind(6);
        public void _Unbind6() => Unbind(6);
        public void _Bind7() => Bind(7);
        public void _Unbind7() => Unbind(7);
        public void _Bind8() => Bind(8);
        public void _Unbind8() => Unbind(8);
        public void _Bind9() => Bind(9);
        public void _Unbind9() => Unbind(9);
        public void _Bind10() => Bind(10);
        public void _Unbind10() => Unbind(10);
        public void _Bind11() => Bind(11);
        public void _Unbind11() => Unbind(11);
        public void _Bind12() => Bind(12);
        public void _Unbind12() => Unbind(12);
        public void _Bind13() => Bind(13);
        public void _Unbind13() => Unbind(13);
        public void _Bind14() => Bind(14);
        public void _Unbind14() => Unbind(14);
        public void _Bind15() => Bind(15);
        public void _Unbind15() => Unbind(15);
        public void _Bind16() => Bind(16);
        public void _Unbind16() => Unbind(16);
        public void _Bind17() => Bind(17);
        public void _Unbind17() => Unbind(17);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Bind18() => Bind(18);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Unbind18() => Unbind(18);

        #endregion // UI EVENTS
    }
}
