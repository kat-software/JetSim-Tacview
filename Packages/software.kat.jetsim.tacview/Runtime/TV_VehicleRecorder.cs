
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Describes one vehicle to TV_Recorder. Subclasses connect it to a vehicle system and report its events.
    /// </summary>
    public abstract class TV_VehicleRecorder : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector] private TV_Recorder recorder_Singleton;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("Please use ICAO or NATO names like: C172 or F-18C")]
        [SerializeField] private string vehicleType = "F-18C";
        [Tooltip("Tacview type tags joined with +, like Air+FixedWing or Air+Rotorcraft")]
        [SerializeField] private string objectType = "Air+FixedWing";
        [SerializeField] private ObjectColor color = ObjectColor.Cyan;

        [SerializeField] private string callsign = "Alpha 1-1";

        [Tooltip("What the recorder follows. Leave it empty to use the Rigidbody under this object, or this object if there's none.")]
        [SerializeField] private Transform trackedTransform;

        [Tooltip("The model TV_Player shows for this vehicle type on the table, in map root units. Leave it empty to use the player's fallback model.")]
        [SerializeField] private GameObject tableModel;

        private int _recordingIndex = -1;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region RECORDER

        public string VehicleType => vehicleType;
        public string ObjectType => objectType;
        public string ColorName => color.UdonEnumToString();
        public string Callsign => callsign;
        public GameObject TableModel => tableModel;

        /// <summary>The transform whose position and rotation get recorded.</summary>
        public Transform TrackedTransform
        {
            get
            {
                if (trackedTransform) return trackedTransform;
                Rigidbody body = GetComponentInChildren<Rigidbody>();
                return body ? body.transform : transform;
            }
        }

        /// <summary>Who's flying it right now, or an empty string. Defaults to the owner.</summary>
        public virtual string PilotName
        {
            get
            {
                VRCPlayerApi pilot = Networking.GetOwner(gameObject);
                return Utilities.IsValid(pilot) ? pilot.displayName : "";
            }
        }

        public abstract float GetTrueAirSpeed();

        /// <summary>This vehicle's slot in the current recording, or -1 if it isn't in one.</summary>
        public int RecordingIndex => _recordingIndex;

        /// <remarks>Public so TV_Recorder can call it. Don't call this.</remarks>
        public void _SetRecordingIndex(int index) => _recordingIndex = index;

        #endregion // RECORDER

        #region SUBCLASSES

        /// <summary>Tell the recorder someone else is flying now.</summary>
        protected void RecordPilot(string pilot) => recorder_Singleton.RecordPilot(this, pilot);

        /// <param name="killer">The vehicle that shot this one down, or null.</param>
        /// <param name="killerPilot">Who flew it, or an empty string.</param>
        protected void RecordDestroyed(TV_VehicleRecorder killer, string killerPilot) => recorder_Singleton.RecordDestroyed(this, killer, killerPilot);

        /// <summary>Tell the recorder this vehicle is back after being destroyed.</summary>
        protected void RecordRespawned() => recorder_Singleton.RecordRespawned(this);

        protected void RecordTakeOff() => recorder_Singleton.RecordTakeOff(this);

        protected void RecordLanding() => recorder_Singleton.RecordLanding(this);

        #endregion // SUBCLASSES
    }
}
