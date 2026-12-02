
using UdonSharp;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Records a missile or bomb, in any flight system. Put it on the weapon object: turning on starts its flight in the
    /// recording, and turning off ends it.
    /// </summary>
    /// <remarks>
    /// Guided weapons are sampled while they fly. Bombs fall with gravity and their rigidbody's drag, so only their
    /// release and their end are recorded, and the fall in between is worked out. A subclass can end the flight sooner
    /// than the object turning off, such as when its explosion starts, by overriding _HasExploded.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Weapon Recorder")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_WeaponRecorder : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector] private TV_Recorder recorder_Singleton;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("Guided weapons are sampled as they fly, ground attack missiles too, which have their own model on the table. Bombs fall with gravity and drag, so only where they start and end is recorded.")]
        [SerializeField] private TV_WeaponKind kind = TV_WeaponKind.Guided;
        [Tooltip("Shown in Tacview, such as AIM-9.")]
        [SerializeField] private string displayName = "Missile";
        [Tooltip("The vehicle that fires it, if any.")]
        [SerializeField] private TV_VehicleRecorder launcher;
        [Tooltip("The weapon's rigidbody. A bomb needs one, for its velocity and drag.")]
        [SerializeField] private Rigidbody body;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void OnEnable()
        {
            if (recorder_Singleton) recorder_Singleton._WeaponStarted(this); // Nothing without a TV_Recorder in the world.
        }

        private void OnDisable()
        {
            if (recorder_Singleton) recorder_Singleton._WeaponEnded(this, false);
        }

        #endregion // UNITY

        #region RECORDER

        // Methods, not internal properties: U# can miss exporting another behaviour's internal property getters.
        internal int _GetKind() => (int)kind;
        internal string _GetName() => displayName;
        internal int _GetLauncher() => launcher ? launcher.RecordingIndex : -1;
        internal bool _IsPhysics() => body && !body.isKinematic;
#if UNITY_6000_0_OR_NEWER // Unity 6 renamed them, and Udon there only has the new names.
        internal Vector3 _GetVelocity() => body ? body.linearVelocity : Vector3.zero;
        internal float _GetDrag() => body ? body.linearDamping : 0f;
#else
        internal Vector3 _GetVelocity() => body ? body.velocity : Vector3.zero;
        internal float _GetDrag() => body ? body.drag : 0f;
#endif

        /// <summary>Whether the flight has ended in an explosion while the object stays on. Checked every frame while it flies.</summary>
        public virtual bool _HasExploded() => false;

        #endregion // RECORDER
    }
}
