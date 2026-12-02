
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

        [Header("Tacview details, all optional")]
        [Tooltip("The tail number.")]
        [SerializeField] private string registration = "";
        [Tooltip("The squadron or formation.")]
        [SerializeField] private string group = "";
        [Tooltip("The side it's on, like Allies.")]
        [SerializeField] private string coalition = "";
        [Tooltip("A two letter ISO country code, like us or no.")]
        [SerializeField] private string country = "";

        [Tooltip("What a full tank weighs in kg, for Tacview, which only has fuel weights. 0 leaves fuel out of Tacview; recordings still have how full the tank is.")]
        [SerializeField] private float fullFuelKilograms;

        [Header("Objects")]
        [Tooltip("What the recorder follows. Leave it empty to use the Rigidbody under this object, or this object if there's none. The table model's pivot goes where its pivot is.")]
        [SerializeField] private Transform trackedTransform;
        [Tooltip("The point that's recorded, which the aircraft turns around. It has to move with the tracked transform. Leave it empty to use the flight system's centre of mass, or the tracked transform if there's none.")]
        [SerializeField] private Transform centre;

        [Tooltip("The model TV_Player shows for this vehicle type on the table, at its real size in metres. The table scales it with the map. Leave it empty to use the player's fallback model.")]
        [SerializeField] private GameObject tableModel;

        private int _recordingIndex = -1;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region RECORDER

        public string VehicleType => vehicleType;
        public string ObjectType => objectType;
        public string ColorName => color.UdonEnumToString();
        public string Callsign => callsign;
        public string Registration => registration;
        public string Group => group;
        public string Coalition => coalition;
        public string Country => country;
        public float FullFuelKilograms => fullFuelKilograms;
        public GameObject TableModel => tableModel;

        /// <summary>The transform whose rotation gets recorded.</summary>
        public Transform TrackedTransform
        {
            get
            {
                if (trackedTransform) return trackedTransform;
                Rigidbody body = GetComponentInChildren<Rigidbody>();
                return body ? body.transform : transform;
            }
        }

        /// <summary>The transform whose position gets recorded.</summary>
        public Transform Centre
        {
            get
            {
                if (centre) return centre;
                Transform found = FindCentre();
                return found ? found : TrackedTransform;
            }
        }

        /// <summary>The flight system's centre of mass, or null.</summary>
        protected virtual Transform FindCentre() => null;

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

        // What GetTelemetry fills in, by index, the same as the converter's TelemetryIndex.
        public const int _TELEMETRY_VERTICAL_G = 0; // In g, up through the cockpit. 1 in level flight.
        public const int _TELEMETRY_THROTTLE = 1; // 0 to 1, or more with an afterburner.
        public const int _TELEMETRY_AFTERBURNER = 2; // The rest are from 0 to 1.
        public const int _TELEMETRY_LANDING_GEAR = 3; // 1 is down.
        public const int _TELEMETRY_FLAPS = 4;
        public const int _TELEMETRY_AIR_BRAKES = 5;
        public const int _TELEMETRY_TAILHOOK = 6; // 1 is down.
        public const int _TELEMETRY_ON_GROUND = 7;
        public const int _TELEMETRY_HEALTH = 8;
        public const int _TELEMETRY_FUEL = 9; // Of a full tank. Health and fuel are in shared and saved recordings too.
        public const int _TELEMETRY_COUNT = 10;

        /// <summary>
        /// Fills in what the flight system knows about the vehicle right now, by the _TELEMETRY_ indices. The values come as
        /// NaN, and one left like that isn't written. Only fill in what's right on every client, not just the pilot's.
        /// </summary>
        public virtual void GetTelemetry(float[] values) { }

        /// <summary>This vehicle's slot in the current recording, or -1 if it isn't in one.</summary>
        public int RecordingIndex => _recordingIndex;

        /// <remarks>Public so TV_Recorder can call it. Don't call this.</remarks>
        public void _SetRecordingIndex(int index) => _recordingIndex = index;

        #endregion // RECORDER

        #region SUBCLASSES

        // Without a TV_Recorder in the world, as with only a live label, these do nothing.

        /// <summary>Tell the recorder someone else is flying now, or with an empty name, that the pilot left.</summary>
        protected void RecordPilot(string pilot)
        {
            if (recorder_Singleton) recorder_Singleton.RecordPilot(this, pilot);
        }

        /// <param name="killer">The vehicle that shot this one down, or null.</param>
        /// <param name="killerPilot">Who flew it, or an empty string.</param>
        protected void RecordDestroyed(TV_VehicleRecorder killer, string killerPilot)
        {
            if (recorder_Singleton) recorder_Singleton.RecordDestroyed(this, killer, killerPilot);
        }

        /// <summary>Tell the recorder this vehicle is back after being destroyed.</summary>
        protected void RecordRespawned()
        {
            if (recorder_Singleton) recorder_Singleton.RecordRespawned(this);
        }

        protected void RecordTakeOff()
        {
            if (recorder_Singleton) recorder_Singleton.RecordTakeOff(this);
        }

        protected void RecordLanding()
        {
            if (recorder_Singleton) recorder_Singleton.RecordLanding(this);
        }

        /// <param name="count">How many at once.</param>
        protected void RecordFlares(int count)
        {
            if (recorder_Singleton) recorder_Singleton.RecordFlares(this, count);
        }

        /// <param name="count">How many bundles at once.</param>
        protected void RecordChaff(int count)
        {
            if (recorder_Singleton) recorder_Singleton.RecordChaff(this, count);
        }

        /// <summary>Tell the recorder a weapon hit this vehicle and did damage.</summary>
        /// <param name="attacker">The vehicle that fired it, or null.</param>
        protected void RecordHit(TV_VehicleRecorder attacker)
        {
            if (recorder_Singleton) recorder_Singleton.RecordHit(this, attacker);
        }

        #endregion // SUBCLASSES
    }
}
