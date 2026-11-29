
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// A weapon's flight is a track: its kind, name, launcher, start and end, and whether it exploded. Guided weapons are
    /// sampled 10 times a second while they fly, plus at launch and at the end: on a physics step if physics moves them,
    /// else once scripts have moved them. A bomb's release is taken on its first physics step, once its launch velocity is
    /// in: position, velocity, drag and the fixed timestep, all at that step's time, from which its fall is worked out. Weapons already in flight when a recording starts aren't recorded.
    /// </remarks>
    public partial class TV_Recorder
    {
        #region WEAPONS

        private const int _WEAPON_GUIDED = 0;
        private const int _WEAPON_BOMB = 1;
        private const float _WEAPON_SAMPLE_INTERVAL = 0.1f;
        private const int _MAX_WEAPONS_IN_FLIGHT = 128;
        private const int _INITIAL_TRACK_CAPACITY = 32;
        private const int _INITIAL_WEAPON_SAMPLE_CAPACITY = 512;

        private int _trackCount;
        private int[] _trackKinds = new int[_INITIAL_TRACK_CAPACITY];
        private string[] _trackNames = new string[_INITIAL_TRACK_CAPACITY];
        private int[] _trackLaunchers = new int[_INITIAL_TRACK_CAPACITY]; // The launcher's slot, or -1.
        private float[] _trackStarts = new float[_INITIAL_TRACK_CAPACITY];
        private float[] _trackEnds = new float[_INITIAL_TRACK_CAPACITY];
        private bool[] _trackExploded = new bool[_INITIAL_TRACK_CAPACITY];
        private Vector3[] _trackEndPositions = new Vector3[_INITIAL_TRACK_CAPACITY];
        // Bombs: the release.
        private float[] _trackReleaseTimes = new float[_INITIAL_TRACK_CAPACITY];
        private Vector3[] _trackReleasePositions = new Vector3[_INITIAL_TRACK_CAPACITY];
        private Vector3[] _trackReleaseVelocities = new Vector3[_INITIAL_TRACK_CAPACITY];
        private float[] _trackDrags = new float[_INITIAL_TRACK_CAPACITY];
        private float[] _trackFixedSteps = new float[_INITIAL_TRACK_CAPACITY];

        // Guided weapons' samples, in time order.
        private int _weaponSampleCount;
        private float[] _weaponSampleTimes = new float[_INITIAL_WEAPON_SAMPLE_CAPACITY];
        private int[] _weaponSampleTracks = new int[_INITIAL_WEAPON_SAMPLE_CAPACITY];
        private Vector3[] _weaponSamplePositions = new Vector3[_INITIAL_WEAPON_SAMPLE_CAPACITY];
        private Quaternion[] _weaponSampleRotations = new Quaternion[_INITIAL_WEAPON_SAMPLE_CAPACITY];

        // In flight now.
        private int _flyingCount;
        private readonly TV_WeaponRecorder[] _flying = new TV_WeaponRecorder[_MAX_WEAPONS_IN_FLIGHT];
        private readonly int[] _flyingTracks = new int[_MAX_WEAPONS_IN_FLIGHT];
        private readonly bool[] _flyingReleased = new bool[_MAX_WEAPONS_IN_FLIGHT]; // A bomb's release is taken on its first physics step.
        private float _weaponSampleTimer;
        private bool _weaponRenderSample; // A sample is due for the weapons that scripts move.

        private void ResetWeapons()
        {
            _trackCount = 0;
            _weaponSampleCount = 0;
            _flyingCount = 0;
            _weaponSampleTimer = 0f;
            _weaponRenderSample = false;
        }

        /// <remarks>Called by TV_WeaponRecorder when its object turns on.</remarks>
        internal void _WeaponStarted(TV_WeaponRecorder weapon)
        {
            if (!_isRecording || _flyingCount == _MAX_WEAPONS_IN_FLIGHT) return;
            for (int i = 0; i < _flyingCount; i++)
                if (_flying[i] == weapon) return;
            if (_trackCount == _trackKinds.Length) GrowTracks();

            int track = _trackCount++;
            float now = Now();
            _trackKinds[track] = weapon._GetKind();
            _trackNames[track] = weapon._GetName();
            _trackLaunchers[track] = weapon._GetLauncher();
            _trackStarts[track] = now;
            _trackEnds[track] = -1f;
            _trackExploded[track] = false;

            _flying[_flyingCount] = weapon;
            _flyingTracks[_flyingCount] = track;
            _flyingReleased[_flyingCount] = false;
            _flyingCount++;

            if (_trackKinds[track] == _WEAPON_GUIDED) AddWeaponSample(track, weapon.transform, now);
        }

        /// <remarks>Called by TV_WeaponRecorder when its object turns off.</remarks>
        internal void _WeaponEnded(TV_WeaponRecorder weapon, bool exploded)
        {
            for (int i = 0; i < _flyingCount; i++)
            {
                if (_flying[i] != weapon) continue;
                EndFlight(i, exploded);
                return;
            }
        }

        /// <summary>Each frame while weapons fly: ends the ones that exploded.</summary>
        private void WeaponStep()
        {
            for (int i = _flyingCount - 1; i >= 0; i--)
            {
                if (_flying[i]._HasExploded()) EndFlight(i, true);
            }
        }

        /// <summary>On a physics step: takes bombs' releases, and samples the guided weapons that physics moves.</summary>
        private void WeaponPhysicsStep()
        {
            float now = (float)(Time.fixedTimeAsDouble - _recordingStartTime);
            for (int i = 0; i < _flyingCount; i++)
            {
                int track = _flyingTracks[i];
                if (_trackKinds[track] != _WEAPON_BOMB || _flyingReleased[i]) continue;
                _flyingReleased[i] = true;
                TakeRelease(track, _flying[i], now);
            }

            _weaponSampleTimer += Time.fixedDeltaTime;
            if (_weaponSampleTimer < _WEAPON_SAMPLE_INTERVAL) return;
            _weaponSampleTimer -= _WEAPON_SAMPLE_INTERVAL;
            if (_weaponSampleTimer > _WEAPON_SAMPLE_INTERVAL) _weaponSampleTimer = 0f; // After a hitch, don't catch up.

            _weaponRenderSample = true;
            for (int i = 0; i < _flyingCount; i++)
            {
                int track = _flyingTracks[i];
                if (_trackKinds[track] == _WEAPON_GUIDED && _flying[i]._IsPhysics()) AddWeaponSample(track, _flying[i].transform, now);
            }
        }

        /// <summary>After scripts have moved everything: samples the guided weapons they move, when a sample is due.</summary>
        private void WeaponRenderStep(float now)
        {
            if (!_weaponRenderSample) return;
            _weaponRenderSample = false;
            for (int i = 0; i < _flyingCount; i++)
            {
                int track = _flyingTracks[i];
                if (_trackKinds[track] == _WEAPON_GUIDED && !_flying[i]._IsPhysics()) AddWeaponSample(track, _flying[i].transform, now);
            }
        }

        private void TakeRelease(int track, TV_WeaponRecorder weapon, float time)
        {
            _trackReleaseTimes[track] = time;
            _trackReleasePositions[track] = weapon.transform.position - GetOriginOffset();
            _trackReleaseVelocities[track] = weapon._GetVelocity();
            _trackDrags[track] = weapon._GetDrag();
            _trackFixedSteps[track] = Time.fixedDeltaTime;
        }

        private void EndFlight(int flying, bool exploded)
        {
            int track = _flyingTracks[flying];
            Transform weapon = _flying[flying].transform;
            float now = Now();

            // A bomb that ends before its first physics step is released where it ends.
            if (_trackKinds[track] == _WEAPON_BOMB && !_flyingReleased[flying]) TakeRelease(track, _flying[flying], now);
            if (_trackKinds[track] == _WEAPON_GUIDED) AddWeaponSample(track, weapon, now);

            _trackEnds[track] = now;
            _trackExploded[track] = exploded;
            _trackEndPositions[track] = weapon.position - GetOriginOffset();

            _flyingCount--;
            _flying[flying] = _flying[_flyingCount];
            _flyingTracks[flying] = _flyingTracks[_flyingCount];
            _flyingReleased[flying] = _flyingReleased[_flyingCount];
            _flying[_flyingCount] = null;
        }

        /// <summary>Ends every flight still going, when the recording stops.</summary>
        private void EndAllFlights()
        {
            while (_flyingCount > 0) EndFlight(_flyingCount - 1, false);
        }

        private void AddWeaponSample(int track, Transform weapon, float time)
        {
            if (_weaponSampleCount == _weaponSampleTimes.Length) GrowWeaponSamples();
            int s = _weaponSampleCount++;
            _weaponSampleTimes[s] = time;
            _weaponSampleTracks[s] = track;
            _weaponSamplePositions[s] = weapon.position - GetOriginOffset();
            _weaponSampleRotations[s] = weapon.rotation;
        }

        private void GrowTracks()
        {
            int capacity = _trackKinds.Length * 2;
            _trackKinds = GrowInts(_trackKinds, capacity);
            _trackLaunchers = GrowInts(_trackLaunchers, capacity);
            _trackStarts = GrowFloats(_trackStarts, capacity);
            _trackEnds = GrowFloats(_trackEnds, capacity);
            _trackReleaseTimes = GrowFloats(_trackReleaseTimes, capacity);
            _trackDrags = GrowFloats(_trackDrags, capacity);
            _trackFixedSteps = GrowFloats(_trackFixedSteps, capacity);
            _trackEndPositions = GrowVectors(_trackEndPositions, capacity);
            _trackReleasePositions = GrowVectors(_trackReleasePositions, capacity);
            _trackReleaseVelocities = GrowVectors(_trackReleaseVelocities, capacity);

            var names = new string[capacity];
            _trackNames.CopyTo(names, 0);
            _trackNames = names;
            var exploded = new bool[capacity];
            _trackExploded.CopyTo(exploded, 0);
            _trackExploded = exploded;
        }

        private void GrowWeaponSamples()
        {
            int capacity = _weaponSampleTimes.Length * 2;
            _weaponSampleTimes = GrowFloats(_weaponSampleTimes, capacity);
            _weaponSampleTracks = GrowInts(_weaponSampleTracks, capacity);
            _weaponSamplePositions = GrowVectors(_weaponSamplePositions, capacity);
            var rotations = new Quaternion[capacity];
            _weaponSampleRotations.CopyTo(rotations, 0);
            _weaponSampleRotations = rotations;
        }

        private static int[] GrowInts(int[] array, int capacity)
        {
            var grown = new int[capacity];
            array.CopyTo(grown, 0);
            return grown;
        }

        private static float[] GrowFloats(float[] array, int capacity)
        {
            var grown = new float[capacity];
            array.CopyTo(grown, 0);
            return grown;
        }

        private static Vector3[] GrowVectors(Vector3[] array, int capacity)
        {
            var grown = new Vector3[capacity];
            array.CopyTo(grown, 0);
            return grown;
        }

        #endregion // WEAPONS
    }
}
