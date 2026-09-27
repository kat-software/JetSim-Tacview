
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
        [SerializeField] private ObjectColor color = ObjectColor.Cyan;

        [SerializeField] private string callsign = "Alpha 1-1";
        
        
        private string _objectId = "ERROR"; // 64 bit identifier as hex
        public void SetObjectId(ulong vehicleId)
        {
            _objectId = vehicleId.ToString("X");
        }
        public string ObjectId => _objectId;
        
        
        public string VehicleType => "Name=" + vehicleType;
        public string Color => "Color=" + color.UdonEnumToString();
        public string Callsign => "CallSign=" + callsign;
        public string PilotName
        {
            get
            {
                VRCPlayerApi pilot = Networking.GetOwner(gameObject);
                if (!Utilities.IsValid(pilot)) return "Pilot=Unknown";
                return "Pilot=" + pilot.displayName;
            }
        }

        public string GetTrueAirSpeedString() => $"TAS={GetTrueAirSpeed():0.#}";

        protected abstract float GetTrueAirSpeed();
    }
}
