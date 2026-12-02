
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// What labels and graphs work out from an aircraft's motion, the same for a replay and a live aircraft, in Tacview's
    /// units: knots, feet and feet a minute. Speeds and heights come in m/s and metres.
    /// </summary>
    public static class TV_Flight
    {
        public const float _KNOTS = 1.943844f; // From m/s.
        public const float _FEET = 3.28084f; // From metres.
        public const float _FEET_PER_MINUTE = 196.8504f; // From m/s.
        public const float _POUNDS = 2.204623f; // From kg.
        public const float _GRAVITY = 9.80665f;
        public const float _SEA_LEVEL_SOUND = 340.294f; // m/s.
        public const float _SLOW = 15f; // m/s. Below it, angles mean nothing.
        public const float _STRAIGHT = 0.5f; // Degrees a second. Below it, there's no turn to have a radius.
        public const float _MAX_ACCELERATION = 400f; // m/s². Beyond it, it's a teleport.

        /// <summary>The Mach number in the standard atmosphere.</summary>
        public static float Mach(float trueAirspeed, float altitude)
        {
            float kelvin = Mathf.Max(288.15f - 0.0065f * altitude, 216.65f);
            return trueAirspeed / (20.0468f * Mathf.Sqrt(kelvin));
        }

        /// <summary>
        /// In m/s, from the Mach number and altitude, with the formula Tacview documents: the pressure the aircraft's speed adds,
        /// at sea level's. It's what an airspeed indicator shows without errors of its own.
        /// </summary>
        public static float CalibratedAirspeed(float mach, float altitude)
        {
            float pressure = altitude < 11000f ? Mathf.Pow(1f - 2.25577e-5f * altitude, 5.25588f) : 0.223361f * Mathf.Exp((11000f - altitude) / 6341.62f); // Of sea level's.
            float added = pressure * (Mathf.Pow(1f + 0.2f * mach * mach, 3.5f) - 1f);
            return _SEA_LEVEL_SOUND * Mathf.Sqrt(5f * (Mathf.Pow(added + 1f, 2f / 7f) - 1f));
        }

        /// <summary>What the speed is worth as a height, in metres: kinetic energy per weight.</summary>
        public static float KineticHeight(float speed) => speed * speed / (2f * _GRAVITY);

        /// <summary>(KE + PE) / mass, in J/kg. The mass cancels out, so it's the same with a changing one.</summary>
        public static float EnergyPerMass(float speed, float altitude) => 0.5f * speed * speed + _GRAVITY * altitude;

        /// <summary>The angle of attack in degrees, from the velocity and the aircraft's rotation.</summary>
        public static float AngleOfAttack(Vector3 velocity, Quaternion rotation)
        {
            Vector3 flow = Quaternion.Inverse(rotation) * velocity;
            return Mathf.Atan2(-flow.y, flow.z) * Mathf.Rad2Deg;
        }

        /// <summary>The load up through the cockpit, in g, from the acceleration.</summary>
        public static float LoadFactor(Vector3 acceleration, Quaternion rotation) =>
            Vector3.Dot(acceleration + new Vector3(0f, _GRAVITY, 0f), rotation * Vector3.up) / _GRAVITY;

        /// <summary>How fast the flight path turns, in degrees a second.</summary>
        public static float TurnRate(Vector3 velocity, Vector3 acceleration)
        {
            float speed = velocity.magnitude;
            return speed >= _SLOW ? Vector3.Cross(velocity, acceleration).magnitude / (speed * speed) * Mathf.Rad2Deg : 0f;
        }

        /// <summary>The turn's radius in metres, or NaN when it's about straight.</summary>
        public static float TurnRadius(Vector3 velocity, Vector3 acceleration)
        {
            float rate = TurnRate(velocity, acceleration);
            return rate < _STRAIGHT ? float.NaN : velocity.magnitude / (rate * Mathf.Deg2Rad);
        }
    }
}
