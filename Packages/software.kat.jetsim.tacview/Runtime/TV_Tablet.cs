
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// The table's UI, as a tablet everyone has one of their own of: pick it up and take it along. While it's with the local
    /// player the table works as if they stood at it.
    /// </summary>
    /// <remarks>
    /// It isn't synced, so nobody sees or takes anyone else's. Let go of, it stays where it is. Left behind, it goes home,
    /// which is at the edge of what the table shows. Looking whether the player is near is once a second, or twice while
    /// it's away from home.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Tablet")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(VRC_Pickup), typeof(Rigidbody))]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_Tablet : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponent] private VRC_Pickup pickup;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("The table's controls.")]
        [SerializeField] private TV_PlaybackControls controls;
        [Tooltip("Where it is until it's taken, and goes back to. It's moved to the edge of what the table shows, the way it's from the table's middle.")]
        [SerializeField] private Transform home;
        [Tooltip("The table's middle. Leave it empty for a home that stays where it is.")]
        [SerializeField] private Transform tableMiddle;

        private const float _INSIDE = 0.15f; // Metres home is inside the edge of the view.
        private const float _HOME_REACH = 1.5f; // Metres from it that count as near, at home,
        private const float _REACH = 3f; // and away from home, where it can be put aside.
        private const float _HOME_INTERVAL = 1f;
        private const float _INTERVAL = 0.5f;
        private const float _LEFT_SECONDS = 10f; // Away from it, until it goes home.
        private const float _BRING_DISTANCE = 0.65f; // In front of the head.
        private const float _BRING_DROP = 0.12f; // And lower.

        private VRCPlayerApi _localPlayer;
        private Vector3 _homeDirection; // From the table's middle, flat and 1 long.
        private float _homeHeight;
        private float _homeScale = 1f;
        private bool _atHome = true;
        private bool _near;
        private float _left; // Seconds nobody's been near.
        private VRCTweenHandle _check;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void Start()
        {
            PrepareHome();
            GoHome();
            CheckSoon();
        }

        private void OnEnable()
        {
            if (_localPlayer != null) CheckSoon();
        }

        private void OnDisable()
        {
            _check.Kill();
            SetNear(false);
        }

        #endregion // UNITY

        #region VRC OVERRIDES

        public override void OnPickup()
        {
            _atHome = false;
            _left = 0f;
            SetNear(true);
            CheckSoon();
        }

        public override void OnDrop() => CheckSoon();

        #endregion // VRC OVERRIDES

        #region INTERNAL

        /// <summary>Preferences can come before Start.</summary>
        private void PrepareHome()
        {
            if (_localPlayer != null) return;
            _localPlayer = Networking.LocalPlayer;
            _homeScale = transform.localScale.x;
            if (!tableMiddle) return;
            Vector3 away = tableMiddle.InverseTransformPoint(home.position);
            _homeHeight = away.y;
            away.y = 0f;
            _homeDirection = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.back;
        }

        private void CheckSoon()
        {
            _check.Kill();
            _check = VRCTween.DelayedCall(this, nameof(_Check), _atHome ? _HOME_INTERVAL : _INTERVAL);
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _Check()
        {
            if (!Utilities.IsValid(_localPlayer)) return;
            bool near = pickup.IsHeld || Vector3.Distance(_localPlayer.GetPosition() + Vector3.up, transform.position) < (_atHome ? _HOME_REACH : _REACH);
            SetNear(near);
            if (near || _atHome) _left = 0f;
            else
            {
                _left += _INTERVAL;
                if (_left >= _LEFT_SECONDS) GoHome();
            }
            CheckSoon();
        }

        private void SetNear(bool near)
        {
            if (_near == near) return;
            _near = near;
            controls._SetNearBy(TV_PlaybackControls._NEAR_TABLET, near);
        }

        private void GoHome()
        {
            if (pickup.IsHeld) pickup.Drop();
            _atHome = true;
            _left = 0f;
            transform.SetPositionAndRotation(home.position, home.rotation);
        }

        /// <summary>Brings it in front of the player, or puts it back if it's with them already.</summary>
        /// <remarks>Called by TV_Keybinds.</remarks>
        internal void _Toggle()
        {
            if (!_atHome && _near) GoHome();
            else _Bring();
            _Check();
        }

        /// <remarks>Called by TV_Keybinds.</remarks>
        internal void _Bring()
        {
            if (pickup.IsHeld || !Utilities.IsValid(_localPlayer)) return;
            VRCPlayerApi.TrackingData head = _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
            Vector3 forward = head.rotation * Vector3.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) forward = _localPlayer.GetRotation() * Vector3.forward;
            forward = forward.normalized;
            Vector3 place = head.position + forward * (_BRING_DISTANCE * Mathf.Max(transform.localScale.x / _homeScale, 0.5f)) + Vector3.down * _BRING_DROP;
            transform.SetPositionAndRotation(place, Quaternion.LookRotation(place - head.position));
            _atHome = false;
            _left = 0f;
            SetNear(true);
            CheckSoon();
        }

        /// <summary>Whether it's close enough to the player to use.</summary>
        /// <remarks>Called by TV_Keybinds.</remarks>
        internal bool _IsWithPlayer() => _near;

        /// <summary>Moves home to the edge of what the table shows.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetRadius(float radius)
        {
            PrepareHome();
            if (!tableMiddle) return;
            float scale = Mathf.Max(tableMiddle.lossyScale.x, 1e-4f);
            home.position = tableMiddle.TransformPoint(_homeDirection * ((radius - _INSIDE) / scale) + new Vector3(0f, _homeHeight, 0f));
            if (_atHome) transform.SetPositionAndRotation(home.position, home.rotation);
        }

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetSize(float size)
        {
            PrepareHome();
            transform.localScale = Vector3.one * (_homeScale * size);
        }

        #endregion // INTERNAL
    }
}
