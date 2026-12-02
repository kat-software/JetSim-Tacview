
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

        [Tooltip("How much higher a step up is, and lower a step down.")]
        [SerializeField, Range(0f, 0.5f)] private float stepDirectionPitch = 0.1f;
        [Tooltip("How much higher the highest value's step is, and lower the lowest's.")]
        [SerializeField, Range(0f, 0.5f)] private float stepValuePitch = 0.2f;

        [Header("Haptics")]
        [Tooltip("How strong they are at 100%, from 0 to 0.5.")]
        [SerializeField, Range(0f, 0.5f)] private float hapticAmplitude = 0.3f;
        [SerializeField, Range(0.005f, 0.2f)] private float hapticDuration = 0.02f;
        [SerializeField] private float hapticFrequency = 100f;

        private const int _SLICE = 16; // Buttons a frame, at least.
        private const int _SWEEP_FRAMES = 10; // Frames to look at every button, at most, so pointing at one sounds as soon with more of them.
        private const float _RANGE = 12f;
        private const float _CHECK_INTERVAL = 1f;
        private const float _SAME_MISS = 20f; // In UI units. Both hands point at it about as well.
        private const float _BEHIND = 1000000f;
        // VRChat's UI laser, which Udon can't read, as Kat Dual Laser measured it on PC and on Quest 2: it starts this far
        // from the hand, per metre of eye height, and points along the hand's forward turned this many degrees.
#if UNITY_ANDROID
        private const float _LASER_X = 0.0079f;
        private const float _LASER_Z = 0.02125f;
        private const float _LASER_YAW = 45f;
#else
        private const float _LASER_X = 0.0185f;
        private const float _LASER_Z = 0.0506f;
        private const float _LASER_YAW = 40f;
#endif
        private readonly Vector3 _laserDirection = Quaternion.Euler(0f, _LASER_YAW, 0f) * Vector3.forward;

        private Button[] _buttons = new Button[0];
        private CanvasRenderer[] _renderers = new CanvasRenderer[0]; // Each button's background, with its tint.
        private Color[] _normals = new Color[0];
        private bool[] _tinted = new bool[0]; // Which are pointed at, pressed or disabled.
        private int _count;
        private int _slice = _SLICE;
        private int _next;
        private bool _listed;
        [SerializeField, HideInInspector] private float defaultSounds = 1f; // Set on build, as the table's preferences have them.
        [SerializeField, HideInInspector] private float defaultHaptics = 1f;
        private float _sounds = 1f;
        private float _haptics = 1f;
        private bool _set;
        private bool _leftIsActive; // The hand that last used its trigger or grip, which has the main laser.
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

            int end = _next + _slice;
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
            if (value) _leftIsActive = (int)args.handType == (int)HandType.LEFT;
        }
        public override void InputGrab(bool value, UdonInputEventArgs args)
        {
            if (value) _leftIsActive = (int)args.handType == (int)HandType.LEFT;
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
            _slice = _SLICE;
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
            _slice = Mathf.Max(_SLICE, (_count + _SWEEP_FRAMES - 1) / _SWEEP_FRAMES);
        }

        private void Tinted(Button button)
        {
            if (!button.IsInteractable() || !button.gameObject.activeInHierarchy) return; // Disabled ones are tinted too.
            Play(hoverSource, hoverClip);
            Pulse((RectTransform)button.transform);
        }

        #endregion // BUTTONS

        #region FEEDBACK

        private void Play(AudioSource source, AudioClip clip) => PlayAt(source, clip, 1f);

        private void PlayAt(AudioSource source, AudioClip clip, float pitch)
        {
            if (!source || !clip || _sounds <= 0f) return;
            source.pitch = pitch * Random.Range(1f - pitchVariation, 1f + pitchVariation);
            source.PlayOneShot(clip, volume * _sounds * Random.Range(1f - volumeVariation, 1f + volumeVariation));
        }

        /// <summary>In the hand whose laser is on a part of the UI, or the active hand if that's both or neither.</summary>
        private void Pulse(RectTransform target)
        {
            if (_haptics <= 0f) return;
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!player.IsUserInVR()) return;
            Vector3 offset = new Vector3(_LASER_X, 0f, _LASER_Z) * player.GetAvatarEyeHeightAsMeters();
            float left = Miss(player.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand), offset, target);
            float right = Miss(player.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand), offset, target);
            PulseHand(PointsLeft(left, right));
        }

        private bool PointsLeft(float leftMiss, float rightMiss) => Mathf.Abs(leftMiss - rightMiss) <= _SAME_MISS ? _leftIsActive : leftMiss < rightMiss;

        private void PulseHand(bool left) => Networking.LocalPlayer.PlayHapticEventInHand(left ? VRC_Pickup.PickupHand.Left : VRC_Pickup.PickupHand.Right,
            hapticDuration, Mathf.Min(hapticAmplitude * _haptics, 1f), hapticFrequency);

        /// <summary>How far from a part of the UI a hand's laser meets its plane, in UI units. 0 is on it.</summary>
        private float Miss(VRCPlayerApi.TrackingData hand, Vector3 offset, RectTransform target)
        {
            Vector3 origin = target.InverseTransformPoint(hand.position + hand.rotation * offset);
            Vector3 along = target.InverseTransformVector(hand.rotation * _laserDirection);
            if (origin.z >= 0f || along.z <= 0f) return _BEHIND; // From behind it, or pointing away.
            Vector3 hit = origin + along * (-origin.z / along.z);
            Rect rect = target.rect;
            float x = Mathf.Max(rect.xMin - hit.x, hit.x - rect.xMax, 0f);
            float y = Mathf.Max(rect.yMin - hit.y, hit.y - rect.yMax, 0f);
            return Mathf.Max(x, y);
        }

        private void Load(VRCPlayerApi player)
        {
            if (!_set) _SetStrengths(defaultSounds, defaultHaptics);
            if (!Utilities.IsValid(player)) return;
            if (PlayerData.TryGetInt(player, TV_Preferences._DISPLAY_KEY, out int display))
                _SetStrengths(TV_Utils.FeedbackStrength(display, TV_Preferences._SOUNDS_SHIFT), TV_Utils.FeedbackStrength(display, TV_Preferences._HAPTICS_SHIFT));
        }

        /// <summary>From 0, off, to 2.</summary>
        /// <remarks>Called by the table's TV_Preferences, before they're saved. Other UIs hear about them once they are.</remarks>
        internal void _SetStrengths(float sounds, float haptics)
        {
            _set = true;
            _sounds = sounds;
            _haptics = haptics;
        }

        /// <remarks>Called by TV_Preferences, which knows which it was.</remarks>
        internal void _Toggled(bool on) => Play(clickSource, on ? onClip : offClip);

        /// <summary>Higher for a step up, and for a higher value, from 0 to 1 of the way up.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _Stepped(bool up, float value) =>
            PlayAt(clickSource, stepClip, (up ? 1f + stepDirectionPitch : 1f - stepDirectionPitch) * (1f + (value * 2f - 1f) * stepValuePitch));

        /// <summary>A pulse at the new strength.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _Try()
        {
            if (_haptics > 0f && Networking.LocalPlayer.IsUserInVR()) PulseHand(_leftIsActive); // The hand that clicked.
        }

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
