
using JetBrains.Annotations;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    public partial class TV_Recorder
    {
        [PublicAPI]
        public bool IsRecording => _isRecording;

        [PublicAPI]
        public bool IsExporting => _isExporting;

        /// <summary>Starts recording every registered vehicle and bullet source. Does nothing while the last recording is still exporting.</summary>
        [PublicAPI]
        public void StartNewRecording() => StartNewRecording_Internal();

        /// <summary>Stops recording and writes the recording to the log over the next frames.</summary>
        [PublicAPI]
        public void StopRecording() => StopRecording_Internal();

        /// <summary>Adds a vehicle that wasn't in the scene on build. It joins from the next recording on.</summary>
        [PublicAPI]
        public void RegisterVehicle(TV_VehicleRecorder vehicle) => RegisterVehicle_Internal(vehicle);

        /// <summary>Removes a vehicle. Ignored while recording, since the recording's slots are fixed.</summary>
        [PublicAPI]
        public void UnregisterVehicle(TV_VehicleRecorder vehicle) => UnregisterVehicle_Internal(vehicle);

        /// <summary>Someone else is flying the vehicle now.</summary>
        [PublicAPI]
        public void RecordPilot(TV_VehicleRecorder vehicle, string pilot) => AddVehicleEvent(_EVENT_PILOT, vehicle, null, pilot);

        /// <param name="killer">The vehicle that shot it down, or null.</param>
        /// <param name="killerPilot">Who flew the killer, or an empty string.</param>
        [PublicAPI]
        public void RecordDestroyed(TV_VehicleRecorder vehicle, TV_VehicleRecorder killer, string killerPilot) => AddVehicleEvent(_EVENT_DESTROYED, vehicle, killer, killerPilot);

        [PublicAPI]
        public void RecordTakeOff(TV_VehicleRecorder vehicle) => AddVehicleEvent(_EVENT_TAKEOFF, vehicle, null, "");

        [PublicAPI]
        public void RecordLanding(TV_VehicleRecorder vehicle) => AddVehicleEvent(_EVENT_LANDING, vehicle, null, "");
    }
}
