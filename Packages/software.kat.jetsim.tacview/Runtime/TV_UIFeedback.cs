
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Sounds and haptics for a UI's buttons: both for pointing at one, and a sound for a click. How strong they are is in
    /// the viewer's preferences.
    /// </summary>
    /// <remarks>
    /// Goes on the canvas, so it only runs while that's on, and it turns itself off while the viewer is far away. Udon hears nothing about a pointer coming onto a button, and an
    /// EventTrigger on one takes the drags that scroll the list it's in, so this reads the buttons' tint a few at a time.
    /// Only buttons with a Color Tint transition count. A click's sound is a second entry in the button's On Click.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/UI Feedback")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_UIFeedback : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        [Tooltip("Plays the hover sound. One of its own, so a click doesn't change the pitch of it.")]
        [SerializeField] private AudioSource hoverSource;
        [SerializeField] private AudioSource clickSource;

        [Header("Sounds (all optional)")]
        [SerializeField] private AudioClip hoverClip;
        [Tooltip("For a button that isn't one of the others below.")]
        [SerializeField] private AudioClip clickClip;
        [Tooltip("For closing and cancelling.")]
        [SerializeField] private AudioClip backClip;
        [Tooltip("For opening a window or a menu.")]
        [SerializeField] private AudioClip openClip;
        [Tooltip("For turning a setting on, and starting a recording.")]
        [SerializeField] private AudioClip onClip;
        [Tooltip("For turning a setting off, and stopping a recording.")]
        [SerializeField] private AudioClip offClip;
        [Tooltip("For a value going up or down.")]
        [SerializeField] private AudioClip stepClip;
        [Tooltip("How loud they are at 100%.")]
        [SerializeField, Range(0f, 0.5f)] private float volume = 0.4f;
        [Tooltip("How much the volume varies, up and down.")]
        [SerializeField, Range(0f, 0.5f)] private float volumeVariation = 0.1f;
        [Tooltip("How much the pitch varies, up and down.")]
        [SerializeField, Range(0f, 0.5f)] private float pitchVariation = 0.05f;

        [Header("Haptics")]
        [Tooltip("How strong they are at 100%, from 0 to 0.5.")]
        [SerializeField, Range(0f, 0.5f)] private float hapticAmplitude = 0.3f;
        [SerializeField, Range(0.005f, 0.2f)] private float hapticDuration = 0.02f;
        [SerializeField] private float hapticFrequency = 100f;

        private const int _SLICE = 16; // Buttons a frame.
        private const float _RANGE = 12f;
        private const float _CHECK_INTERVAL = 1f;
        private const float _SAME_AIM = 0.05f; // Both hands point at it about as well.
        private readonly Quaternion _laser = Quaternion.Euler(0f, 41f, 0f); // About how a hand's laser is turned from its tracking data.

        private Button[] _buttons = new Button[0];
        private CanvasRenderer[] _renderers = new CanvasRenderer[0]; // Each button's background, with its tint.
        private Color[] _normals = new Color[0];
        private bool[] _tinted = new bool[0]; // Which are pointed at, pressed or disabled.
        private int _count;
        private int _next;
        private bool _listed;
        private float _sounds = 1f;
        private float _haptics = 1f;
        private bool _leftUsedLast;
        private VRCTweenHandle _check;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void OnEnable()
        {
            _listed = false;
            Load(Networking.LocalPlayer);
            CheckSoon();
        }

        private void Update()
        {
            if (!_listed)
            {
                ListButtons();
                return;
            }

            int end = _next + _SLICE;
            if (end > _count) end = _count;
            for (int i = _next; i < end; i++)
            {
                bool tinted = _renderers[i].GetColor() != _normals[i];
                if (tinted == _tinted[i]) continue;
                _tinted[i] = tinted;
                if (tinted) Tinted(_buttons[i]);
            }
            _next = end < _count ? end : 0;
        }

        private void CheckSoon()
        {
            _check.Kill();
            _check = VRCTween.DelayedCall(this, nameof(_CheckRange), _CHECK_INTERVAL);
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _CheckRange()
        {
            if (!gameObject.activeInHierarchy) return; // OnEnable starts it again.
            CheckSoon();
            VRCPlayerApi player = Networking.LocalPlayer;
            if (Utilities.IsValid(player)) enabled = Vector3.Distance(player.GetPosition(), transform.position) < _RANGE;
        }

        #endregion // UNITY

        #region VRC OVERRIDES

        public override void OnPlayerRestored(VRCPlayerApi restored)
        {
            if (restored.isLocal) Load(restored);
        }

        public override void OnPlayerDataUpdated(VRCPlayerApi updated, PlayerData.Info[] infos)
        {
            if (updated.isLocal) Load(updated);
        }

        public override void InputUse(bool value, UdonInputEventArgs args)
        {
            if (value) _leftUsedLast = (int)args.handType == (int)HandType.LEFT;
        }

        #endregion // VRC OVERRIDES

        #region BUTTONS

        /// <summary>Buttons were added.</summary>
        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal void _Changed() => _listed = false;

        private void ListButtons()
        {
            _listed = true;
            _next = 0;
            _count = 0;
            Button[] found = GetComponentsInChildren<Button>(true);
            int count = found.Length;
            if (_buttons.Length < count)
            {
                _buttons = new Button[count];
                _renderers = new CanvasRenderer[count];
                _normals = new Color[count];
                _tinted = new bool[count];
            }
            foreach (Button button in found)
            {
                if ((int)button.transition != (int)Selectable.Transition.ColorTint) continue;
                Graphic graphic = button.targetGraphic;
                if (!graphic) continue;
                CanvasRenderer canvasRenderer = graphic.canvasRenderer;
                Color normal = button.colors.normalColor;
                _buttons[_count] = button;
                _renderers[_count] = canvasRenderer;
                _normals[_count] = normal;
                _tinted[_count] = canvasRenderer.GetColor() != normal;
                _count++;
            }
        }

        private void Tinted(Button button)
        {
            if (!button.IsInteractable() || !button.gameObject.activeInHierarchy) return; // Disabled ones are tinted too.
            Play(hoverSource, hoverClip);
            Pulse(button.transform.position);
        }

        #endregion // BUTTONS

        #region FEEDBACK

        private void Play(AudioSource source, AudioClip clip)
        {
            if (!source || !clip || _sounds <= 0f) return;
            source.pitch = Random.Range(1f - pitchVariation, 1f + pitchVariation);
            source.PlayOneShot(clip, volume * _sounds * Random.Range(1f - volumeVariation, 1f + volumeVariation));
        }

        /// <summary>In the hand that points at a place best. Udon isn't told which hand's laser is on the UI.</summary>
        private void Pulse(Vector3 target)
        {
            if (_haptics <= 0f) return;
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!player.IsUserInVR()) return;
            float left = Aim(player.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand), target);
            float right = Aim(player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand), target);
            bool isLeft = Mathf.Abs(left - right) < _SAME_AIM ? _leftUsedLast : left > right;
            player.PlayHapticEventInHand(isLeft ? VRC_Pickup.PickupHand.Left : VRC_Pickup.PickupHand.Right, hapticDuration, Mathf.Min(hapticAmplitude * _haptics, 1f), hapticFrequency);
        }

        /// <summary>1 when a hand points right at a place, down to -1 for the other way.</summary>
        private float Aim(VRCPlayerApi.TrackingData hand, Vector3 target) =>
            Vector3.Dot(hand.rotation * _laser * Vector3.forward, (target - hand.position).normalized);

        private void Load(VRCPlayerApi player)
        {
            if (!Utilities.IsValid(player)) return;
            if (PlayerData.TryGetInt(player, TV_Preferences._DISPLAY_KEY, out int display))
                _SetStrengths(TV_Utils.FeedbackStrength(display, TV_Preferences._SOUNDS_SHIFT), TV_Utils.FeedbackStrength(display, TV_Preferences._HAPTICS_SHIFT));
        }

        /// <summary>From 0, off, to 2.</summary>
        /// <remarks>Called by the table's TV_Preferences, before they're saved. Other UIs hear about them once they are.</remarks>
        internal void _SetStrengths(float sounds, float haptics)
        {
            _sounds = sounds;
            _haptics = haptics;
        }

        /// <remarks>Called by TV_Preferences, which knows which it was.</remarks>
        internal void _Toggled(bool on) => Play(clickSource, on ? onClip : offClip);

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _Stepped() => Play(clickSource, stepClip);

        /// <summary>A pulse at the new strength.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _Try() => Pulse(transform.position);

        #endregion // FEEDBACK

        #region UI EVENTS

        // All public for UI buttons. Don't call them.

        public void _Click() => Play(clickSource, clickClip);
        public void _Back() => Play(clickSource, backClip);
        public void _Open() => Play(clickSource, openClip);
        public void _On() => Play(clickSource, onClip);
        public void _Off() => Play(clickSource, offClip);

        #endregion // UI EVENTS
    }
}
