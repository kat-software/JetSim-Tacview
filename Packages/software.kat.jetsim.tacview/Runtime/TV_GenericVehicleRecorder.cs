
using UdonSharp;
using UnityEngine;

using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Records any vehicle without a flight system integration: position, rotation and speed, but no pilots or events.
    /// </summary>
    /// <remarks>
    /// The speed is the Rigidbody's if there is one, otherwise how far the tracked transform moved since the last call.
    /// Without wind it's ground speed, which Tacview shows as true airspeed.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Generic Vehicle Recorder")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_GenericVehicleRecorder : TV_VehicleRecorder
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponentInChildren(true)] private Rigidbody body;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        private Transform _tracked;
        private Vector3 _lastPosition;
        private float _lastTime = -1f;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region RECORDER

        public override float GetTrueAirSpeed()
        {
            if (body)
            {
                // Unity 6 renamed velocity, and Udon only exposes the name of the Unity version it runs on.
#if UNITY_6000_0_OR_NEWER
                return body.linearVelocity.magnitude;
#else
                return body.velocity.magnitude;
#endif
            }

            // A floating origin shift between two calls shows up as one fast frame. Use a Rigidbody to avoid that.
            if (!_tracked) _tracked = TrackedTransform;
            Vector3 position = _tracked.position;
            float now = Time.time;
            float speed = _lastTime < 0f || now <= _lastTime ? 0f : Vector3.Distance(position, _lastPosition) / (now - _lastTime);
            _lastPosition = position;
            _lastTime = now;
            return speed;
        }

        #endregion // RECORDER
    }
}
