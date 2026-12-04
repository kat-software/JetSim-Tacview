
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Two slots, like Tacview's, each holding an aircraft or a weapon. Zoomed in, the table's middle follows what's in the
    /// slots instead of all the aircraft: the one, or the middle of the two. A weapon stays where it was launched before then,
    /// and where it ended after. With both full and fitting on, the zoom changes by itself so both stay on the table. It only
    /// sets out for a new zoom once it's well off, as every change of zoom lays the table out again, and then eases there over
    /// about a second, a step each frame, like dragging the zoom slider.
    /// </remarks>
    public partial class TV_Player
    {
        #region FOCUS SLOTS

        /// <summary>An empty slot.</summary>
        public const int _NO_TARGET = -1;

        /// <summary>A weapon's target is this plus its track. Below it, it's an aircraft's slot.</summary>
        public const int _WEAPON_TARGET = 1 << 16;

        private const float _FIT_MARGIN = 1.3f; // How much more room than the two need, across.
        private const float _FIT_IN = 1.25f; // How much closer the zoom may be than it could before it zooms in.
        private const float _FIT_SECONDS = 0.3f; // How fast the zoom eases there: this long for about two thirds of the way.
        private const float _FIT_CLOSE = 0.002f; // How near it, in log zoom, is there.

        private int _slot0 = _NO_TARGET;
        private int _slot1 = _NO_TARGET;
        private bool _fitSlots;
        private bool _fitting; // Easing the zoom towards _fitZoom.
        private float _fitZoom = 1f;

        private void SetSlots_Internal(int first, int second)
        {
            if (first == _slot0 && second == _slot1) return;
            _slot0 = first;
            _slot1 = second;
            _focusPair = -1; // Starts at the new place, rather than easing there.
            if ((_shown & TV_Preferences._ADVANTAGE) != 0) WriteLabelsAgain(); // It's against the other slot's.
            if (_isLoaded && _zoomed)
            {
                _pair = -1;
                ApplyTime();
            }
            else if (_isLoaded && _fitSlots) WantFit();
        }

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetFitSlots(bool fit)
        {
            if (fit == _fitSlots) return;
            _fitSlots = fit;
            if (_isLoaded && fit) WantFit();
        }

        /// <summary>Whether a target is an aircraft or a weapon in the loaded recording.</summary>
        private bool IsTarget(int target)
        {
            if (target < 0) return false;
            if (target < _WEAPON_TARGET) return target < _vehicleCount;
            return target - _WEAPON_TARGET < _trackCount && _groupStage == _GROUP_DONE;
        }

        private bool HasSlots() => IsTarget(_slot0) || IsTarget(_slot1);

        /// <summary>Where a target is at a time, in the world.</summary>
        private Vector3 TargetAt(int target, int frame)
        {
            if (target < _WEAPON_TARGET) return _positions[frame * _vehicleCount + target];
            int track = target - _WEAPON_TARGET;
            float time = Mathf.Clamp(_frameTimes[frame], _trackStarts[track], _trackEnds[track]);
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

        /// <summary>The zoom that keeps both slots on the table at the pair, if the zoom is well off it. It's set before the next frame.</summary>
        private void WantFit()
        {
            if (!_fitSlots || !IsTarget(_slot0) || !IsTarget(_slot1) || _slot0 == _slot1) return;
            int frame = Mathf.Clamp(_pair, 0, _frameCount - 1);
            int next = Mathf.Min(frame + 1, _frameCount - 1);
            Vector3 a0 = TargetAt(_slot0, frame), b0 = TargetAt(_slot1, frame);
            Vector3 a1 = TargetAt(_slot0, next), b1 = TargetAt(_slot1, next);
            float apart = Mathf.Max(Flat(a0 - b0), Flat(a1 - b1));
            // What shows at a zoom, from the middle, in world metres: the view's radius less what fades.
            float shows = _viewRadius * (1f - _FADE_SHARE) * _tableScale;
            float fit = Mathf.Clamp(shows / Mathf.Max(apart * 0.5f * _FIT_MARGIN, 1e-3f), 1f, _MAX_ZOOM);
            // Zooming out, it goes on as they move apart. Zooming in, it waits until there's a good way to go, then goes all of it.
            if (fit < _zoom || fit > _zoom * _FIT_IN || (_fitting && fit > _zoom && fit < _fitZoom))
            {
                _fitZoom = fit;
                if (Mathf.Abs(Mathf.Log(fit / _zoom)) < _FIT_CLOSE) return;
                _fitting = true;
                enabled = true;
            }
        }

        private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        /// <summary>A step of the zoom towards the fit. Returns whether it changed the view, so the replay needs applying.</summary>
        /// <remarks>Called from Update, outside the time's own work.</remarks>
        private bool StepFit()
        {
            if (!_fitSlots || !IsTarget(_slot0) || !IsTarget(_slot1))
            {
                _fitting = false;
                return false;
            }
            float log = Mathf.Log(_zoom);
            float to = Mathf.Log(_fitZoom);
            float next = Mathf.Abs(to - log) < _FIT_CLOSE ? to : Mathf.Lerp(log, to, 1f - Mathf.Exp(-Time.deltaTime / _FIT_SECONDS));
            if (next == to) _fitting = false;
            float zoom = Mathf.Clamp(Mathf.Exp(next), 1f, _MAX_ZOOM);
            if (zoom == _zoom) return false;
            _zoom = zoom;
            return LayOutView();
        }

        /// <summary>
        /// What can go in a slot now: every aircraft, then the weapons in the air at the clock's time. Fills the targets
        /// and returns how many there are, at most its length.
        /// </summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal int _GetTargets(int[] targets)
        {
            if (!_isLoaded) return 0;
            int most = targets.Length;
            int count = 0;
            for (int i = 0; i < _vehicleCount && count < most; i++) targets[count++] = i;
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
