
using UdonSharp;
using UnityEngine;

using VRRefAssist;
using SaccFlightAndVehicles;
using KatSoftware.Tacview.Runtime;

namespace KatSoftware.Tacview.Plugins
{
    [AddComponentMenu("/")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class SaccAirVehicleRecorder : TV_VehicleRecorder
    {
        [SerializeField, GetComponentInChildren(true)] private SaccAirVehicle airVehicle;

        private void OnValidate()
        {
            if (!airVehicle)
                airVehicle = GetComponentInChildren<SaccAirVehicle>();
        }

        protected override float GetTrueAirSpeed() => airVehicle.AirSpeed;
    }
}
