
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Zoomed in, the map and everything on it get bigger together, and the table's middle follows the middle of the
    /// aircraft, sideways, or with followHeight in height too. Where that is follows the same curve between frames as the
    /// aircraft do, so it's worked out once per frame pair. Anything past the viewer's radius fades out and is hidden, however
    /// high it is. At a zoom of 1 the table shows the whole map, around its world centre. Zoom is the viewer's own and isn't synced.
    /// </remarks>
    public partial class TV_Player
    {
        #region ZOOM

        /// <summary>How far SetZoom goes.</summary>
        public const float _MAX_ZOOM = 100f;

        private const float _ZOOMED = 1.001f; // From here it counts as zoomed in.
        private const float _FULL_WEIGHT_SPEED = 50f; // m/s. Slower aircraft count less towards the middle, so parked ones don't hold it back.
        private const float _PARKED_WEIGHT = 0.001f; // So there's a middle when everything is parked.
        private const float _TELEPORT_SPEED = 1000f; // m/s. Faster than this is a respawn.
        private const float _ZOOM_LIFT = 0.08f; // Map units the lowest aircraft is kept above the table, zoomed in.
        private const float _FOCUS_EASE = 0.35f; // Per frame pair.
        private const int _BUSY_FRAMES = 32; // Frames through the recording that the busy area is found from.
        private const float _BUSY_SHARE = 0.8f; // Of the flying aircraft at those frames, that the busy area holds.
        private const float _BUSY_MARGIN = 1.25f;
        private const float _BUSY_WEIGHT = 0.5f; // An aircraft counts from half the full weight's speed.

        private float _zoom = 1f;
        private float _busyZoom = 1f; // The loaded recording's.
        private bool _zoomed;
        private float _tableScale = 1f;
        private Vector2 _mapHalfSize;
        private const float _FADE_SHARE = 0.2f; // Of the radius, that fades out.
        private const float _FADE_STEPS = 16f; // So what fades in Udon isn't set again every frame.
        private float _viewMetres; // The viewer's preference, in the world. 0 without preferences, for the whole map.
        private float _viewRadius = 2f; // In map units.
        private float _viewFade = 0.4f;
        private float _viewSquared = 4f;
        private float _wholeSquared = 2.56f; // Within it, nothing fades.
        private int _focusPair = -1; // The pair these are for.
        private Vector3 _focusBefore;
        private Vector3 _focus0;
        private Vector3 _focus1;
        private Vector3 _focusAfter;
        private float[] _focusWeights = new float[0];
        private Matrix4x4 _focusCurve;
        private Vector3 _shift; // From the world centre to what's in the middle now, in map units. Zero at a zoom of 1.

        private void SetZoom_Internal(float zoom)
        {
            zoom = Mathf.Clamp(zoom, 1f, _MAX_ZOOM);
            if (zoom == _zoom) return;
            _zoom = zoom;
            ApplyView();
        }

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetViewRadius(float metres)
        {
            if (metres == _viewMetres) return;
            _viewMetres = metres;
            ApplyView();
        }

        private void SetFollowHeight_Internal(bool follow)
        {
            if (follow == followHeight) return;
            followHeight = follow;
            ApplyView();
        }

        private void ApplyView()
        {
            if (LayOutView()) ApplyTime();
        }

        /// <summary>Everything a change of view changes, but the replay at the clock's time. Returns whether there's a replay to apply.</summary>
        private bool LayOutView()
        {
            if (!_mapRoot) return false; // Before Start, which applies it.
            ApplyZoom();
            if (!_isLoaded)
            {
                UpdateCut();
                return false;
            }
            for (int d = _burningFirst; d < _burningEnd; d++) SetExplosionActive(d, false); // They're placed again as they show.
            SetTracerGravity();
            SetDecoyGravity();
            ScaleModels();
            _tracersStale = true;
            _decoysStale = true;
            _pair = -1;
            return true;
        }

        /// <summary>The scale and the bounds for the zoom.</summary>
        private void ApplyZoom()
        {
            _zoomed = _zoom > _ZOOMED;
            float zoom = _zoomed ? _zoom : 1f;
            _inverseScale = zoom / _tableScale;
            _viewRadius = _viewMetres > 0f ? _viewMetres / Mathf.Max(_mapRoot.lossyScale.x, 1e-4f) : _mapHalfSize.magnitude / _tableScale / (1f - _FADE_SHARE);
            _viewFade = _viewRadius * _FADE_SHARE;
            _viewSquared = _viewRadius * _viewRadius;
            _wholeSquared = (_viewRadius - _viewFade) * (_viewRadius - _viewFade);
            float across = 2f * _viewRadius / _inverseScale;
            _mapBounds = new Bounds(Vector3.zero, new Vector3(across, _MAP_HEIGHT, across));
            if (_zoomed)
            {
                if (_focusWeights.Length < _vehicleCount) _focusWeights = new float[_vehicleCount];
            }
            _focusPair = -1;
            UpdateObjectScale();
            ScaleContent();
            if (!_zoomed) SetShift(Vector3.zero);
            else PlaceContent();
        }

        /// <summary>Tracers fly in their systems' own space, so the systems move instead.</summary>
        private void SetShift(Vector3 shift)
        {
            _shift = shift;
            PlaceContent();
            ShiftDecoys(shift);
            foreach (ParticleSystem system in _tracerSystems) system.transform.localPosition = -shift;
        }

        /// <summary>
        /// Where the middle is at the four frames of a pair's curve. Playing on from the last pair, or back, only one is new,
        /// and it eases towards where it should be, so the view doesn't snap when someone dies. After a seek it starts there.
        /// </summary>
        private void SetFocus(int pair, int before, int next, int after)
        {
            if (_focusPair >= 0 && pair == _focusPair + 1)
            {
                _focusBefore = _focus0;
                _focus0 = _focus1;
                _focus1 = _focusAfter;
                _focusAfter = Vector3.Lerp(_focusAfter, FocusAt(after), _FOCUS_EASE);
            }
            else if (_focusPair >= 0 && pair == _focusPair - 1)
            {
                _focusAfter = _focus1;
                _focus1 = _focus0;
                _focus0 = _focusBefore;
                _focusBefore = Vector3.Lerp(_focusBefore, FocusAt(before), _FOCUS_EASE);
            }
            else if (pair != _focusPair)
            {
                _focusBefore = FocusAt(before);
                _focus0 = FocusAt(pair);
                _focus1 = FocusAt(next);
                _focusAfter = FocusAt(after);
            }
            _focusPair = pair;
        }

        /// <summary>
        /// The world point that goes in the table's middle at a frame: the middle of what's in the focus slots, or of the
        /// aircraft, with followHeight from a little under the lowest.
        /// </summary>
        private Vector3 FocusAt(int frame)
        {
            bool slots = HasSlots();
            Vector3 focus;
            float slotsLowest = 0f;
            if (slots)
            {
                focus = SlotsAt(frame, out slotsLowest) - _worldCentre;
                slotsLowest -= _worldCentre.y;
            }
            else focus = AircraftMiddle(frame);
            if (float.IsNaN(focus.x)) return _worldCentre;

            // From the map's middle, the further in it's zoomed the further it goes.
            float share = 1f - 1f / _zoom;
            float viewRange = _viewRadius / _inverseScale;
            focus.x = Mathf.Clamp(focus.x, -_mapHalfSize.x * share, _mapHalfSize.x * share);
            focus.z = Mathf.Clamp(focus.z, -_mapHalfSize.y * share, _mapHalfSize.y * share);

            if (!followHeight) return _worldCentre + new Vector3(focus.x, 0f, focus.z);

            float lowest = slots ? slotsLowest : LowestInView(frame, focus, viewRange);
            focus.y = lowest - Mathf.Max(lowest / _tableScale, _ZOOM_LIFT * share) / _inverseScale;
            return _worldCentre + focus;
        }

        /// <summary>The middle of the aircraft at a frame, from the world centre, slower ones counting less. NaN without any.</summary>
        private Vector3 AircraftMiddle(int frame)
        {
            int n = _vehicleCount;
            int last = _frameCount - 1;
            int from = frame < last || last == 0 ? frame : frame - 1;
            int to = from < last ? from + 1 : from;
            float dt = _frameTimes[to] - _frameTimes[from];
            int row = frame * n;
            int rowFrom = from * n;
            int rowTo = to * n;
            Vector3 sum = Vector3.zero;
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                float speed = dt > 0f ? Vector3.Distance(_positions[rowFrom + i], _positions[rowTo + i]) / dt : 0f;
                float weight = _PARKED_WEIGHT;
                if (speed < _TELEPORT_SPEED) weight += Mathf.Clamp01(speed / _FULL_WEIGHT_SPEED);
                _focusWeights[i] = weight;
                sum += (_positions[row + i] - _worldCentre) * weight;
                total += weight;
            }
            return total > 0f ? sum / total : new Vector3(float.NaN, 0f, 0f);
        }

        /// <summary>
        /// The lowest aircraft in view and flying, from the world centre, which stays above the table, as high as without the
        /// zoom, or a little lift. One that's slow, or leaving the view, counts less and less, so this moves smoothly. It uses
        /// the weights AircraftMiddle just worked out.
        /// </summary>
        private float LowestInView(int frame, Vector3 focus, float viewRange)
        {
            int n = _vehicleCount;
            int row = frame * n;
            float lowest = focus.y;
            for (int i = 0; i < n; i++)
            {
                Vector3 place = _positions[row + i] - _worldCentre;
                if (place.y >= lowest) continue;
                float outside = Mathf.Max(Mathf.Abs(place.x - focus.x), Mathf.Abs(place.z - focus.z)) / viewRange;
                float counts = Mathf.Clamp01(_focusWeights[i]) * Mathf.Clamp01(3f - 2f * outside); // All of it inside, none from 1.5 on.
                lowest = Mathf.Min(lowest, Mathf.Lerp(focus.y, place.y, counts));
            }
            return lowest;
        }

        /// <summary>
        /// How far in to zoom so the table shows where most of the aircraft fly: around their middle, as the zoomed in view
        /// follows it, out to where 80% of the flying ones are, at frames through the whole recording. Parked and dead ones
        /// don't count, so a big map with a fight in one corner starts on the fight.
        /// </summary>
        private float FitBusy()
        {
            int n = _vehicleCount;
            int frames = _frameCount;
            if (n == 0 || frames < 2) return 1f;
            if (_focusWeights.Length < n) _focusWeights = new float[n];
            var distances = new float[_BUSY_FRAMES * n];
            int count = 0;
            for (int s = 0; s < _BUSY_FRAMES; s++)
            {
                int frame = (int)((frames - 1) * (s + 0.5f) / _BUSY_FRAMES);
                Vector3 middle = AircraftMiddle(frame); // It weighs each aircraft by its speed.
                if (float.IsNaN(middle.x)) continue;
                int row = frame * n;
                for (int i = 0; i < n; i++)
                {
                    if (_focusWeights[i] < _BUSY_WEIGHT) continue;
                    Vector3 place = _positions[row + i] - _worldCentre - middle;
                    distances[count++] = Mathf.Sqrt(place.x * place.x + place.z * place.z);
                }
            }
            if (count == 0) return 1f;
            // Udon has only the overloads with items, which may be null.
            System.Array.Sort(distances, (System.Array)null, 0, count);
            float busy = distances[(int)((count - 1) * _BUSY_SHARE)] * _BUSY_MARGIN;
            float whole = (_viewRadius - _viewFade) * _tableScale; // World metres in view at a zoom of 1, before it fades.
            return Mathf.Clamp(whole / Mathf.Max(busy, 1f), 1f, _MAX_ZOOM);
        }

        /// <summary>Whether a place in map units is in view.</summary>
        private bool IsOverTable(Vector3 local) =>
            local.x * local.x + local.z * local.z <= _viewSquared;

        /// <summary>The same, or half as far again outside it.</summary>
        private bool IsNearView(Vector3 local) => local.x * local.x + local.z * local.z <= _viewSquared * 2.25f;

        /// <summary>How much of what's at a place in map units shows, as ViewShare in TV_Pixels.cginc, in steps.</summary>
        private float EdgeShare(Vector3 local)
        {
            float squared = local.x * local.x + local.z * local.z;
            if (squared <= _wholeSquared) return 1f;
            float share = Mathf.Clamp01((_viewRadius - Mathf.Sqrt(squared)) / _viewFade);
            return Mathf.Ceil(share * share * (3f - 2f * share) * _FADE_STEPS) / _FADE_STEPS;
        }

        #endregion // ZOOM
    }
}
