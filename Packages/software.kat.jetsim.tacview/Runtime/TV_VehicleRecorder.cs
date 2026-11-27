
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using KatSoftware.Tacview.Enums;

namespace KatSoftware.Tacview.Runtime
{
    public abstract class TV_VehicleRecorder : UdonSharpBehaviour
    {
        [Tooltip("Please use ICAO or NATO names like: C172 or F-18C")]
        [SerializeField] private string vehicleType = "F-18C";
        [Tooltip("Tacview type tags joined with +, like Air+FixedWing or Air+Rotorcraft")]
        [SerializeField] private string objectType = "Air+FixedWing";
        [SerializeField] private ObjectColor color = ObjectColor.Cyan;

        [SerializeField] private string callsign = "Alpha 1-1";


        public string VehicleType => vehicleType;
        public string ObjectType => objectType;
        public string ColorName => color.UdonEnumToString();
        public string Callsign => callsign;
        public string PilotName
        {
            get
            {
                VRCPlayerApi pilot = Networking.GetOwner(gameObject);
                if (!Utilities.IsValid(pilot)) return "Unknown";
                return pilot.displayName;
            }
        }

        public abstract float GetTrueAirSpeed();
    }
}
