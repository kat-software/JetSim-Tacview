
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// The space around a replay table. The table only does anything while the local player is in it.
    /// </summary>
    /// <remarks>
    /// Goes on a trigger collider. Coming close is only ever heard from the trigger, so it costs nothing while the player is
    /// away. Getting into a station inside it, such as a cockpit, doesn't exit the trigger, so while the player is close it
    /// also checks every couple of seconds that they still are.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Table Zone")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Collider))]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_TableZone : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponent] private Collider zone;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("The table's controls.")]
        [SerializeField] private TV_PlaybackControls controls;

        private const float _CHECK_INTERVAL = 2f;
        private const float _MARGIN = 1f; // Metres outside the zone that still count as in it, for the check.

        private bool _near;
        private VRCTweenHandle _check;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void OnDisable() => SetNear(false);

        #endregion // UNITY

        #region VRC OVERRIDES

        public override void OnPlayerTriggerEnter(VRCPlayerApi player)
        {
            if (player.isLocal) SetNear(true);
        }
        public override void OnPlayerTriggerExit(VRCPlayerApi player)
        {
            if (player.isLocal) SetNear(false);
        }

        #endregion // VRC OVERRIDES

        #region INTERNAL

        private void SetNear(bool near)
        {
            if (_near == near) return;
            _near = near;
            _check.Kill();
            if (near) _check = VRCTween.DelayedCall(this, nameof(_Check), _CHECK_INTERVAL);
            controls._SetNear(near);
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _Check()
        {
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!_near || !Utilities.IsValid(player)) return;
            Vector3 position = player.GetPosition();
            if ((zone.ClosestPoint(position) - position).sqrMagnitude > _MARGIN * _MARGIN)
            {
                SetNear(false);
                return;
            }
            _check = VRCTween.DelayedCall(this, nameof(_Check), _CHECK_INTERVAL);
        }

        #endregion // INTERNAL
    }
}
