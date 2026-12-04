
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
    /// away. Leaving isn't left to the trigger, which can miss it: getting into a station inside it, or the collider turning
    /// off, sends no exit. So while the table is on, it also checks the player's distance every second. A sphere is as big as
    /// what the player has the table show, and half as much again, so the table is on before they reach what it shows.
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

        private const float _CHECK_INTERVAL = 1f;
        private const float _REACH = 1.5f; // Times the radius of what the table shows.
        private const float _MARGIN = 1f; // Metres past the zone's furthest corner that still count as in it, for the check.

        private bool _near;
        private VRCTweenHandle _check;
        private float _range; // From this object to the zone's furthest corner, and the margin.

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
            if (near)
            {
                Measure();
                _check = VRCTween.DelayedCall(this, nameof(_Check), _CHECK_INTERVAL);
            }
            controls._SetNearBy(TV_PlaybackControls._NEAR_ZONE, near);
        }

        /// <summary>Done while the collider is on: its bounds are nothing when it isn't.</summary>
        private void Measure()
        {
            Bounds bounds = zone.bounds;
            _range = Vector3.Distance(transform.position, bounds.center) + (IsSphere() ? bounds.extents.x : bounds.extents.magnitude) + _MARGIN;
        }

        private bool IsSphere() => zone.GetComponent<SphereCollider>();

        /// <summary>Makes a sphere this big, in metres. Any other shape stays as the world has it.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _SetRadius(float radius)
        {
            if (!IsSphere()) return;
            zone.GetComponent<SphereCollider>().radius = radius * _REACH / Mathf.Max(transform.lossyScale.x, 1e-4f);
            if (!_near) return;
            Physics.SyncTransforms();
            Measure();
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _Check()
        {
            if (!_near) return;
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!Utilities.IsValid(player) || Vector3.Distance(player.GetPosition(), transform.position) > _range)
            {
                SetNear(false);
                return;
            }
            _check = VRCTween.DelayedCall(this, nameof(_Check), _CHECK_INTERVAL);
        }

        #endregion // INTERNAL
    }
}
