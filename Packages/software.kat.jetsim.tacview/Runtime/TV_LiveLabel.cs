
using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// What a table's label says about an aircraft, live, for one vehicle: put it in a cockpit, on a wall or on a HUD. It
    /// needs nothing but the vehicle's recorder, no table and no TV_Recorder.
    /// </summary>
    /// <remarks>
    /// It looks at the vehicle a few times a second and keeps the last two seconds of where it was. The velocity is over the
    /// last half second, and the acceleration is the change from the half second before, so it's a quarter of a second
    /// behind; a replay's label can look ahead and isn't. The airspeed, vertical g, fuel and health are the flight system's,
    /// through the vehicle recorder, as the recorder records them. Lines and units are the label's, as Tacview names them.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Live Label")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_LiveLabel : UdonSharpBehaviour
    {
        #region VRRefAssist

        /// <summary>Every vehicle, for the distance to the nearest other one. Set on build.</summary>
        [SerializeField, HideInInspector, FindObjectsOfType] private TV_VehicleRecorder[] vehicles;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("The vehicle it's about: its SaccFlight or generic vehicle recorder.")]
        [SerializeField] private TV_VehicleRecorder target;
        [Tooltip("What it says, a line each, in this order.")]
        [SerializeField] private TV_LabelLines lines = TV_LabelLines.PilotName | TV_LabelLines.CallsignAndType | TV_LabelLines.IndicatedAirspeed
            | TV_LabelLines.Altitude | TV_LabelLines.GForce | TV_LabelLines.FuelPercent | TV_LabelLines.Health;
        [Tooltip("The world height of sea level, which altitude and potential energy are from.")]
        [SerializeField] private float seaLevel;
        [Tooltip("Seconds between updates.")]
        [SerializeField] private float interval = 0.1f;
        [Tooltip("Where the lines go.")]
        [SerializeField] private TextMeshProUGUI text;

        private const int _KEPT = 21; // Places, two seconds of them at the usual interval.
        private const int _SPAN = 5; // Places back that the velocity is over.
        private const float _NAUTICAL_MILE = 1852f;

        private Vector3[] _places = new Vector3[_KEPT];
        private float[] _times = new float[_KEPT];
        private int _newest = -1;
        private int _count;
        private float[] _telemetry = new float[TV_VehicleRecorder._TELEMETRY_COUNT];
        private float _wait;

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

        private void OnValidate() => interval = Mathf.Max(interval, 0.02f);

        #endregion // FIELD VALIDATION

        ////////////////

        #region UNITY

        private void OnEnable()
        {
            _count = 0;
            _wait = 0f;
        }

        private void Update()
        {
            _wait -= Time.deltaTime;
            if (_wait > 0f) return;
            _wait = interval;
            if (!target) return;
            Remember();
            if (text) text.text = Lines();
        }

        #endregion // UNITY

        #region PUBLIC API

        /// <summary>The vehicle it's about.</summary>
        public TV_VehicleRecorder Target
        {
            get => target;
            set
            {
                target = value;
                _count = 0;
            }
        }

        #endregion // PUBLIC API

        #region INTERNAL

        private Transform Tracked() => target.Centre ? target.Centre : target.TrackedTransform;

        private void Remember()
        {
            _newest = (_newest + 1) % _KEPT;
            _places[_newest] = Tracked().position;
            _times[_newest] = Time.time;
            if (_count < _KEPT) _count++;
        }

        /// <summary>A place this many back from the newest.</summary>
        private int Back(int steps) => (_newest - steps + _KEPT * 2) % _KEPT;

        private Vector3 VelocityAt(int back)
        {
            int from = Back(back + _SPAN);
            int to = Back(back);
            float span = _times[to] - _times[from];
            return span > 0f ? (_places[to] - _places[from]) / span : Vector3.zero;
        }

        private string Lines()
        {
            int shown = (int)lines;
            string result = "";
            if ((shown & (int)TV_LabelLines.PilotName) != 0)
            {
                string pilot = target.PilotName;
                result = Add(result, string.IsNullOrEmpty(pilot) ? "Unoccupied" : pilot);
            }
            if ((shown & (int)TV_LabelLines.CallsignAndType) != 0) result = Add(result, target.Callsign + "  " + target.VehicleType);

            for (int i = 0; i < _telemetry.Length; i++) _telemetry[i] = float.NaN;
            target.GetTelemetry(_telemetry);
            Transform tracked = Tracked();
            Vector3 here = tracked.position;
            Quaternion rotation = tracked.rotation;
            bool moving = _count > _SPAN * 2;
            Vector3 velocity = moving ? VelocityAt(0) : Vector3.zero;
            Vector3 acceleration = Vector3.zero;
            if (moving)
            {
                float span = _times[Back(0)] - _times[Back(_SPAN)];
                acceleration = span > 0f ? (velocity - VelocityAt(_SPAN)) / span : Vector3.zero;
                if (acceleration.sqrMagnitude > TV_Flight._MAX_ACCELERATION * TV_Flight._MAX_ACCELERATION) acceleration = Vector3.zero;
            }
            float airSpeed = target.GetTrueAirSpeed();
            if (float.IsNaN(airSpeed) || airSpeed < 0f) airSpeed = velocity.magnitude;
            float altitude = here.y - seaLevel;
            float mach = TV_Flight.Mach(airSpeed, altitude);
            bool flying = velocity.magnitude >= TV_Flight._SLOW;

            if ((shown & ((int)TV_LabelLines.IndicatedAirspeed | (int)TV_LabelLines.CalibratedAirspeed)) != 0)
            {
                string calibrated = (TV_Flight.CalibratedAirspeed(mach, altitude) * TV_Flight._KNOTS).ToString("0");
                if ((shown & (int)TV_LabelLines.IndicatedAirspeed) != 0) result = Add(result, "IAS " + calibrated);
                if ((shown & (int)TV_LabelLines.CalibratedAirspeed) != 0) result = Add(result, "CAS " + calibrated);
            }
            if ((shown & (int)TV_LabelLines.TrueAirspeed) != 0) result = Add(result, "TAS " + (airSpeed * TV_Flight._KNOTS).ToString("0"));
            if ((shown & (int)TV_LabelLines.Mach) != 0) result = Add(result, "Mach " + mach.ToString("0.00"));
            if ((shown & (int)TV_LabelLines.Altitude) != 0) result = Add(result, "ALT " + (altitude * TV_Flight._FEET).ToString("0"));
            if ((shown & (int)TV_LabelLines.VerticalSpeed) != 0) result = Add(result, "VS " + (velocity.y * TV_Flight._FEET_PER_MINUTE).ToString("+0;-0;0"));
            if ((shown & (int)TV_LabelLines.AngleOfAttack) != 0) result = Add(result, "AoA " + (flying ? TV_Flight.AngleOfAttack(velocity, rotation).ToString("0.0") : "–"));
            if ((shown & (int)TV_LabelLines.GForce) != 0)
            {
                float g = _telemetry[TV_VehicleRecorder._TELEMETRY_VERTICAL_G];
                if (float.IsNaN(g)) g = TV_Flight.LoadFactor(acceleration, rotation);
                result = Add(result, "G " + g.ToString("0.0"));
            }
            if ((shown & (int)TV_LabelLines.TurnRate) != 0) result = Add(result, "TRT " + (flying ? TV_Flight.TurnRate(velocity, acceleration).ToString("0.0") : "–"));
            if ((shown & (int)TV_LabelLines.TurnRadius) != 0)
            {
                float radius = TV_Flight.TurnRadius(velocity, acceleration);
                result = Add(result, "TRD " + (float.IsNaN(radius) ? "–" : (radius * TV_Flight._FEET).ToString("0")));
            }
            float kinetic = TV_Flight.KineticHeight(airSpeed);
            if ((shown & (int)TV_LabelLines.KineticEnergy) != 0) result = Add(result, "KE " + (kinetic * TV_Flight._FEET).ToString("0"));
            if ((shown & (int)TV_LabelLines.PotentialEnergy) != 0) result = Add(result, "PE " + (altitude * TV_Flight._FEET).ToString("0"));
            if ((shown & (int)TV_LabelLines.SpecificEnergy) != 0) result = Add(result, "SE " + ((altitude + kinetic) * TV_Flight._FEET).ToString("0"));

            float fuel = _telemetry[TV_VehicleRecorder._TELEMETRY_FUEL];
            if (!float.IsNaN(fuel))
            {
                float full = target.FullFuelKilograms;
                if ((shown & (int)TV_LabelLines.FuelPounds) != 0 && full > 0f) result = Add(result, "Fuel " + (fuel * full * TV_Flight._POUNDS).ToString("0"));
                if ((shown & (int)TV_LabelLines.FuelPercent) != 0 || ((shown & (int)TV_LabelLines.FuelPounds) != 0 && full <= 0f))
                    result = Add(result, "Fuel " + (fuel * 100f).ToString("0") + "%");
            }
            float health = _telemetry[TV_VehicleRecorder._TELEMETRY_HEALTH];
            if ((shown & (int)TV_LabelLines.Health) != 0 && !float.IsNaN(health))
            {
                float percent = health * 100f;
                if (percent > 0f && percent < 1f) percent = 1f;
                result = Add(result, "HP " + percent.ToString("0") + "%");
            }
            if ((shown & (int)TV_LabelLines.BanditDistance) != 0)
            {
                float nearest = Nearest(here);
                result = Add(result, "DTB " + (float.IsNaN(nearest) ? "–" : (nearest / _NAUTICAL_MILE).ToString("0.0")));
            }
            return result;
        }

        private float Nearest(Vector3 here)
        {
            float nearest = float.PositiveInfinity;
            if (vehicles == null) return float.NaN;
            foreach (TV_VehicleRecorder vehicle in vehicles)
            {
                if (!vehicle || vehicle == target || !vehicle.gameObject.activeInHierarchy) continue;
                Transform other = vehicle.Centre ? vehicle.Centre : vehicle.TrackedTransform;
                if (!other) continue;
                nearest = Mathf.Min(nearest, Vector3.Distance(here, other.position));
            }
            return float.IsInfinity(nearest) ? float.NaN : nearest;
        }

        private string Add(string result, string line) => result.Length == 0 ? "<noparse>" + line + "</noparse>" : result + "\n<noparse>" + line + "</noparse>";

        #endregion // INTERNAL
    }
}
