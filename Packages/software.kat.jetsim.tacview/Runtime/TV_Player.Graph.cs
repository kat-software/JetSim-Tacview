
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// What TV_Graph plots: any value a label can show, at any frame, worked out the same way and in the same units, and
    /// (KE + PE) / mass as well. That's ½v² + gh, in kJ/kg, since the mass cancels out.
    /// </remarks>
    public partial class TV_Player
    {
        #region GRAPH VALUES

        // What can be plotted, by number. TV_Graph has their names and units in the same order.
        public const int _GRAPH_ENERGY = 0; // (KE + PE) / mass, kJ/kg.
        public const int _GRAPH_IAS = 1; // Knots.
        public const int _GRAPH_TAS = 2;
        public const int _GRAPH_MACH = 3;
        public const int _GRAPH_ALTITUDE = 4; // Feet.
        public const int _GRAPH_VERTICAL_SPEED = 5; // Feet a minute.
        public const int _GRAPH_AOA = 6; // Degrees.
        public const int _GRAPH_G = 7;
        public const int _GRAPH_TURN_RATE = 8; // Degrees a second.
        public const int _GRAPH_TURN_RADIUS = 9; // Feet.
        public const int _GRAPH_KE = 10; // Feet, as labels have them.
        public const int _GRAPH_PE = 11;
        public const int _GRAPH_SE = 12;
        public const int _GRAPH_FUEL = 13; // Percent.
        public const int _GRAPH_HP = 14;
        public const int _GRAPH_BANDIT = 15; // Nautical miles to the nearest other aircraft.
        public const int _GRAPH_ADVANTAGE = 16; // Percent, offensive above 0 and defensive below.
        public const int _GRAPH_COUNT = 17;

        /// <remarks>Called by TV_Graph.</remarks>
        internal int _GetFrameCount() => _isLoaded ? _frameCount : 0;

        /// <remarks>Called by TV_Graph.</remarks>
        internal float _GetFrameTime(int frame) => _frameTimes[frame];

        /// <remarks>Called by TV_Graph.</remarks>
        internal int _GetVehicleCount() => _isLoaded ? _vehicleCount : 0;

        /// <summary>Whether it's showing the live capture, which grows, and drops its oldest part.</summary>
        /// <remarks>Called by TV_Graph.</remarks>
        internal bool _IsLive() => _live;

        /// <summary>The last frame at or before a time, or the first.</summary>
        /// <remarks>Called by TV_Graph.</remarks>
        internal int _FrameAt(float time)
        {
            int low = 0;
            int high = _frameCount - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (_frameTimes[middle] <= time) low = middle;
                else high = middle - 1;
            }
            return low;
        }

        /// <summary>A value of a vehicle's at a frame, or NaN where it isn't known.</summary>
        /// <remarks>Called by TV_Graph.</remarks>
        internal float _GraphValue(int what, int vehicle, int frame)
        {
            int n = _vehicleCount;
            int slot = frame * n + vehicle;
            Vector3 here = _positions[slot];
            float altitude = here.y - _seaLevel;
            switch (what)
            {
                case _GRAPH_ALTITUDE:
                case _GRAPH_PE:
                    return altitude * _FEET;
                case _GRAPH_FUEL:
                    return _fuels[slot] * 100f;
                case _GRAPH_HP:
                    return _healths[slot] * 100f;
                case _GRAPH_BANDIT:
                    return NearestAt(vehicle, frame) / _NAUTICAL_MILE;
                case _GRAPH_ADVANTAGE:
                    return AdvantageAt(vehicle, AdversaryAt(vehicle, frame), frame) * 100f;
            }
            float airSpeed = _speeds[slot];
            if (airSpeed > _TELEPORT_SPEED) return float.NaN; // A jump, such as a respawn, rather than a speed.
            float mach = TV_Flight.Mach(airSpeed, altitude);
            switch (what)
            {
                case _GRAPH_ENERGY: return TV_Flight.EnergyPerMass(airSpeed, altitude) / 1000f;
                case _GRAPH_IAS: return TV_Flight.CalibratedAirspeed(mach, altitude) * _KNOTS;
                case _GRAPH_TAS: return airSpeed * _KNOTS;
                case _GRAPH_MACH: return mach;
                case _GRAPH_KE: return TV_Flight.KineticHeight(airSpeed) * _FEET;
                case _GRAPH_SE: return (TV_Flight.KineticHeight(airSpeed) + altitude) * _FEET;
            }
            Vector3 velocity;
            Vector3 acceleration;
            MotionAt(vehicle, frame, out velocity, out acceleration);
            bool flying = velocity.magnitude >= _SLOW;
            Vector4 turn = _rotations[slot];
            Quaternion rotation = new Quaternion(turn.x, turn.y, turn.z, turn.w);
            switch (what)
            {
                case _GRAPH_VERTICAL_SPEED: return velocity.y * _FEET_PER_MINUTE;
                case _GRAPH_AOA: return flying ? TV_Flight.AngleOfAttack(velocity, rotation) : float.NaN;
                case _GRAPH_G:
                    float recorded = _verticalGs != null ? _verticalGs[slot] : float.NaN;
                    return float.IsNaN(recorded) ? TV_Flight.LoadFactor(acceleration, rotation) : recorded;
                case _GRAPH_TURN_RATE: return flying ? TV_Flight.TurnRate(velocity, acceleration) : float.NaN;
                case _GRAPH_TURN_RADIUS: return TV_Flight.TurnRadius(velocity, acceleration) * _FEET;
            }
            return float.NaN;
        }

        /// <summary>Metres to the nearest other vehicle at a frame.</summary>
        private float NearestAt(int vehicle, int frame)
        {
            int n = _vehicleCount;
            int row = frame * n;
            Vector3 here = _positions[row + vehicle];
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                if (i == vehicle) continue;
                nearest = Mathf.Min(nearest, Vector3.Distance(here, _positions[row + i]));
            }
            return float.IsInfinity(nearest) ? float.NaN : nearest;
        }

        #endregion // GRAPH VALUES
    }
}
