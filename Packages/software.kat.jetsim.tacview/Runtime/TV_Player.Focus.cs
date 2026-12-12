
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Two slots, like Tacview's, each holding an aircraft or a weapon. Zoomed in, the table's middle follows what's in the
    /// slots instead of all the aircraft: the one, or the middle of the two. A weapon stays where it was launched before then,
    /// and where it ended after. With both full and fitting on, the zoom fits both, every frame; see TV_Player.Zoom.
    /// </remarks>
    public partial class TV_Player
    {
        #region FOCUS SLOTS

        /// <summary>An empty slot.</summary>
        public const int _NO_TARGET = -1;

        /// <summary>A weapon's target is this plus its track. Below it, it's an aircraft's slot.</summary>
        public const int _WEAPON_TARGET = 1 << 16;

        private int _slot0 = _NO_TARGET;
        private int _slot1 = _NO_TARGET;
        private bool _fitSlots; // Zooms to fit; see TV_Player.Zoom.

        private void SetSlots_Internal(int first, int second)
        {
            if (first == _slot0 && second == _slot1) return;
            _slot0 = first;
            _slot1 = second;
            _focusPair = -1; // Starts at the new place, rather than easing there.
            ForgetBandits(); // The distance line is between the slots.
            if ((_shown & TV_Preferences._ADVANTAGE) != 0 || _namesOutsideFocus) WriteLabelsAgain(); // It's against the other slot's, or only the slots' are in full.
            if (_isLoaded && (_zoomed || _fitSlots))
            {
                _pair = -1;
                ApplyTime(); // It fits the new slots.
            }
            else if (_isLoaded) ApplyTime(); // The distance line moves, even while paused.
        }

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetFitSlots(bool fit)
        {
            if (fit == _fitSlots) return;
            _fitSlots = fit;
            _fitPair = -1;
            if (!_isLoaded) return;
            _pair = -1;
            ApplyTime(); // Fitting, it fits.
            Rezoom(); // Or goes back to the busy area's.
        }

        /// <summary>Whether a target is an aircraft or a weapon in the loaded recording.</summary>
        private bool IsTarget(int target)
        {
            if (target < 0) return false;
            if (target < _WEAPON_TARGET) return target < _vehicleCount;
            return target - _WEAPON_TARGET < _trackCount && _groupStage == _GROUP_DONE;
        }

        private bool HasSlots() => IsTarget(_slot0) || IsTarget(_slot1);

        /// <summary>Where a target is at a frame, in the world.</summary>
        private Vector3 TargetAt(int target, int frame)
        {
            if (target < _WEAPON_TARGET) return _positions[frame * _vehicleCount + target];
            return WeaponAt(target - _WEAPON_TARGET, _frameTimes[frame]);
        }

        /// <summary>Where a weapon is at a time, in the world: where it was launched before then, and where it ended after.</summary>
        private Vector3 WeaponAt(int track, float time)
        {
            time = Mathf.Clamp(time, _trackStarts[track], _trackEnds[track]);
            if (_trackKinds[track] == _WEAPON_BOMB)
            {
                float release = _trackReleaseTimes[track];
                return BombPosition(track, Mathf.Max(time - release, 0f));
            }
            Quaternion rotation;
            Vector3 position;
            if (GuidedPose(track, time, out position, out rotation)) return position;
            return _trackEndPositions[track];
        }

        /// <summary>The middle of what's in the slots at a frame, and the lowest of them, in the world.</summary>
        private Vector3 SlotsAt(int frame, out float lowest)
        {
            Vector3 sum = Vector3.zero;
            int count = 0;
            lowest = float.PositiveInfinity;
            if (IsTarget(_slot0))
            {
                Vector3 place = TargetAt(_slot0, frame);
                sum += place;
                lowest = Mathf.Min(lowest, place.y);
                count++;
            }
            if (IsTarget(_slot1))
            {
                Vector3 place = TargetAt(_slot1, frame);
                sum += place;
                lowest = Mathf.Min(lowest, place.y);
                count++;
            }
            return count > 0 ? sum / count : _worldCentre;
        }

        /// <summary>How many targets there can be at most now, for the array _GetTargets fills.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal int _GetTargetRoom() => _isLoaded ? _vehicleCount + _trackCount : 0;

        /// <summary>
        /// What can go in a slot now: every aircraft, then the ground units and ships, then the weapons in the air at the
        /// clock's time. Fills the targets and returns how many there are, at most its length.
        /// </summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal int _GetTargets(int[] targets)
        {
            if (!_isLoaded) return 0;
            int most = targets.Length;
            int count = 0;
            for (int i = 0; i < _vehicleCount && count < most; i++)
                if (_labelled[i]) targets[count++] = i;
            for (int i = 0; i < _vehicleCount && count < most; i++)
                if (!_labelled[i]) targets[count++] = i;
            if (_groupStage != _GROUP_DONE) return count;
            float time = _time;
            for (int t = 0; t < _trackCount && count < most; t++)
                if (_trackStarts[t] <= time && time < _trackEnds[t]) targets[count++] = _WEAPON_TARGET + t;
            return count;
        }

        /// <summary>What a target is called: an aircraft's pilot and callsign, or a weapon and who launched it.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal string _TargetName(int target)
        {
            if (!IsTarget(target)) return "";
            if (target < _WEAPON_TARGET) return VehicleName(target);
            int track = target - _WEAPON_TARGET;
            string kind = _trackKinds[track] == _WEAPON_BOMB ? "Bomb" : _trackKinds[track] == _WEAPON_GROUND_ATTACK ? "Ground Missile" : "Missile";
            int launcher = _trackLaunchers[track];
            return launcher >= 0 && launcher < _vehicleCount ? kind + " from " + VehicleName(launcher) : kind;
        }

        /// <summary>A short name for a slot's button.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal string _TargetShortName(int target)
        {
            if (!IsTarget(target)) return "";
            if (target < _WEAPON_TARGET) return _callsigns[target];
            int track = target - _WEAPON_TARGET;
            return _trackKinds[track] == _WEAPON_BOMB ? "Bomb" : "Missile";
        }

        /// <summary>Whether a vehicle is an aircraft, or could be one, when the recording doesn't say what it is.</summary>
        /// <remarks>Called by TV_Graph.</remarks>
        internal bool _IsAircraft(int vehicle) => _isLoaded && vehicle >= 0 && vehicle < _vehicleCount && _labelled[vehicle];

        /// <summary>Who flies an aircraft now, or its callsign while nobody does.</summary>
        /// <remarks>Called by TV_Graph.</remarks>
        internal string _PilotName(int vehicle)
        {
            string pilot = _currentPilots[vehicle];
            return string.IsNullOrEmpty(pilot) ? _callsigns[vehicle] : pilot;
        }

        /// <summary>An aircraft's callsign and type, as its label has them.</summary>
        /// <remarks>Called by TV_Graph.</remarks>
        internal string _CallsignAndType(int vehicle) => _callsigns[vehicle] + "  " + _vehicleTypes[vehicle];

        /// <summary>An aircraft's side, by its colour's name, so two of one side can be told apart.</summary>
        /// <remarks>Called by TV_Graph.</remarks>
        internal string _SideOf(int vehicle) => _colorNames[vehicle];

        private string VehicleName(int vehicle)
        {
            string pilot = _currentPilots[vehicle];
            string callsign = _callsigns[vehicle];
            return string.IsNullOrEmpty(pilot) ? callsign : pilot + "  " + callsign;
        }

        /// <summary>The names and colours of a list of targets, as _TargetName's and _TargetColor's.</summary>
        /// <remarks>Called by TV_PlaybackControls, which would otherwise call across twice a row.</remarks>
        internal void _GetTargetLooks(int[] targets, int count, string[] names, Color[] colors)
        {
            for (int i = 0; i < count; i++)
            {
                int target = targets[i];
                names[i] = _TargetName(target);
                colors[i] = _TargetColor(target);
            }
        }

        /// <summary>A target's side colour: an aircraft's own, or its launcher's.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal Color _TargetColor(int target)
        {
            if (!IsTarget(target)) return Color.white;
            int vehicle = target < _WEAPON_TARGET ? target : _trackLaunchers[target - _WEAPON_TARGET];
            return vehicle >= 0 && vehicle < _iconColors.Length ? _iconColors[vehicle] : Color.white;
        }

        #endregion // FOCUS SLOTS
    }
}
