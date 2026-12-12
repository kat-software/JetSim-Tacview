
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Zoomed in, the map and everything on it get bigger together, and the table's middle follows the middle of the
    /// aircraft, sideways, or with followHeight in height too. Where that is follows the same curve between frames as the
    /// aircraft do, so it's worked out once per frame pair. Anything past the viewer's radius fades out and is hidden, however
    /// high it is. At a zoom of 1 the table shows the whole map, around its world centre.
    ///
    /// The zoom shown is a fit times the viewer's own zoom, which SetZoom sets, so the viewer's is relative to the fit and
    /// fitting never changes it. With fitting on, the fit is worked out every frame from where the models are drawn then:
    /// both focus slots, or else the moving aircraft around the table's middle. Off, it's the loaded recording's busy area.
    ///
    /// Laying everything out again for a zoom is slow, so a new zoom only scales what's laid out: the shaders' placement,
    /// through the map matrices they get, the map content, and the tracer and decoy systems. What Udon places each frame
    /// uses the new scale. The next frame pair's curves are worked out at it, and only a big change lays it all out again.
    /// </remarks>
    public partial class TV_Player
    {
        #region ZOOM

        /// <summary>How far SetZoom goes, in and out.</summary>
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

        private const float _FIT_MARGIN = 1.3f; // How much more room than both focus slots need.
        private const float _FIT_SPREAD = 1.6f; // Times the moving aircraft's spread, as a root mean square: a bit more than holds 80% of a round crowd.
        private const float _FIT_PRIOR = 0.001f; // How much the busy area counts towards the spread, as a thousandth of an aircraft, so there's one with nothing moving.
        private const float _ROOM = 1.5f; // How much further out than the view vehicles are kept on, as the zoom can go out before the next pair.
        private const float _RELAYOUT = 2f; // How far the zoom goes from the tracers' and decoys' before it's all laid out again.

        private float _zoom = 1f; // As shown: the fit times the viewer's, from 1 to _MAX_ZOOM.
        private float _viewerZoom = 1f; // Relative to the fit, as SetZoom sets it.
        private float _fit = 1f; // With fitting on, the zoom that fits what's in focus now.
        private float _busyZoom = 1f; // The loaded recording's.
        private float _curveScale = 1f; // The _inverseScale the frame pair's curves were worked out at.
        private float _sizeScale = 1f; // How much bigger than real the models were made, for _inverseScale and _objectScale then.
        private float _particleScale = 1f; // The _inverseScale tracers and decoys are emitted at.
        private bool _viewScaled; // The shaders need the map matrices again.
        private bool _relaying; // Laying it out again inside ApplyTime, which does it once.
        private float[] _fitWeights = new float[0]; // How much each aircraft counts towards the spread at the pair's first frame,
        private float[] _fitNextWeights = new float[0]; // and at its second.
        private int _fitPair = -1; // The pair those are for.
        private bool _zoomed;
        private float _tableScale = 1f;
        private float _mapScale = 1f; // The viewer's, which the table's own scale is divided by: 0.5 draws the map half as big.
        private float _heightScale = 1f; // How much heights are stretched, about the world centre's.
        private Vector2 _mapHalfSize;
        private const float _FADE_SHARE = 0.2f; // Of the radius, that fades out.
        private const float _FADE_STEPS = 16f; // So what fades in Udon isn't set again every frame.
        private float _viewMetres; // The table's view radius, in the world.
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

        /// <summary>The map's size on the table, times the table's own, and how much heights are stretched.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetMapScales(float mapScale, float heightScale)
        {
            mapScale = Mathf.Max(mapScale, 0.01f);
            heightScale = Mathf.Max(heightScale, 0.01f);
            if (mapScale == _mapScale && heightScale == _heightScale) return;
            _tableScale *= _mapScale / mapScale;
            _mapScale = mapScale;
            _heightScale = heightScale;
            ApplyView();
        }

        /// <summary>A world point from the world centre, in map units at a scale, with its height stretched.</summary>
        private Vector3 MapPlace(Vector3 world, float scale)
        {
            Vector3 place = world - _worldCentre;
            place.y *= _heightScale;
            return place * scale;
        }

        /// <summary>A world offset or velocity with its height stretched.</summary>
        private Vector3 Stretched(Vector3 offset)
        {
            offset.y *= _heightScale;
            return offset;
        }

        private void SetZoom_Internal(float zoom)
        {
            zoom = Mathf.Clamp(zoom, 1f / _MAX_ZOOM, _MAX_ZOOM);
            if (zoom == _viewerZoom) return;
            _viewerZoom = zoom;
            Rezoom();
        }

        /// <summary>The zoom to show: the fit, or the busy area's, times the viewer's.</summary>
        private float WantedZoom() => Mathf.Clamp((_fitSlots ? _fit : _busyZoom) * _viewerZoom, 1f, _MAX_ZOOM);

        /// <summary>Shows the zoom wanted now, outside ApplyTime.</summary>
        private void Rezoom()
        {
            if (!_isLoaded || !_mapRoot)
            {
                ApplyView();
                return;
            }
            float zoom = WantedZoom();
            if (zoom == _zoom || KeepsUnzoomed(zoom)) return;
            // Back to the whole map, it's laid out as it was before zooming in, without following anything.
            if (zoom > _ZOOMED && CanScaleTo(zoom)) ScaleTo(zoom);
            else LayOutView();
            ApplyTime();
        }

        /// <summary>Zoomed out, a zoom that's still zoomed out shows the same, so it only needs remembering.</summary>
        private bool KeepsUnzoomed(float zoom)
        {
            if (_zoomed || zoom > _ZOOMED) return false;
            _zoom = zoom;
            return true;
        }

        /// <summary>
        /// Whether a zoom only needs what's laid out scaled, rather than laying it out again. Zoomed out, the table doesn't
        /// follow anything, and the curves are around the world centre, so zooming in lays it out.
        /// </summary>
        private bool CanScaleTo(float zoom)
        {
            if (!_zoomed) return false;
            float ratio = zoom / _tableScale / _particleScale;
            return ratio < _RELAYOUT && ratio > 1f / _RELAYOUT;
        }

        /// <summary>
        /// A zoom by scaling what's laid out. The shaders get it through their map matrices, the next time the cut is
        /// updated, and Udon places the rest at the new scale as it goes.
        /// </summary>
        private void ScaleTo(float zoom)
        {
            _zoom = zoom;
            _inverseScale = zoom / _tableScale;
            UpdateObjectScale();
            float across = 2f * _viewRadius / _inverseScale * _ROOM;
            _mapBounds = new Bounds(Vector3.zero, new Vector3(across, _MAP_HEIGHT, across));
            ScaleContent();
            Vector3 particles = Vector3.one * (_inverseScale / _particleScale);
            foreach (ParticleSystem system in _tracerSystems) system.transform.localScale = particles;
            ScaleDecoys(particles);
            _viewScaled = true;
        }

        /// <summary>
        /// The fit for where things are drawn now, and the zoom for it. Called by ApplyTime with how far along the pair it is,
        /// before anything's placed at the scale. Returns false if it laid everything out again, and applied the time itself.
        /// </summary>
        private bool FitNow(Vector3 powers)
        {
            if (!_fitSlots || _relaying) return true;
            _fit = FitFor(powers);
            float zoom = WantedZoom();
            if (zoom == _zoom || KeepsUnzoomed(zoom)) return true;
            if (CanScaleTo(zoom)) // Fitting down to the whole map, it stays zoomed in, rather than going back and forth.
            {
                ScaleTo(zoom);
                return true;
            }
            _relaying = true;
            LayOutView();
            ApplyTime();
            _relaying = false;
            return false;
        }

        /// <summary>
        /// The zoom that holds what's in focus on the table, where the models are drawn now: both focus slots, or else the
        /// moving aircraft around the table's middle, out to well past their spread.
        /// </summary>
        private float FitFor(Vector3 powers)
        {
            float reach; // In metres from the table's middle.
            if (IsTarget(_slot0) && IsTarget(_slot1) && _slot0 != _slot1)
                reach = Mathf.Max(ReachOf(_slot0, powers), ReachOf(_slot1, powers)) * _FIT_MARGIN;
            else reach = SpreadAt(powers) * _FIT_SPREAD;
            return Mathf.Clamp(ShownMetres() / Mathf.Max(reach, 1f), 1f, _MAX_ZOOM);
        }

        /// <summary>How far from the middle the table shows, in world metres, at a zoom of 1, before things fade.</summary>
        private float ShownMetres() => (_viewRadius - _viewFade) * _tableScale;

        /// <summary>How far a focus slot's target is from the table's middle now, sideways, in metres.</summary>
        private float ReachOf(int target, Vector3 powers)
        {
            Vector3 place;
            if (target < _WEAPON_TARGET) place = _curves[target].MultiplyPoint3x4(powers); // From the middle, as the shaders draw it.
            else
            {
                place = MapPlace(WeaponAt(target - _WEAPON_TARGET, _time), _curveScale);
                if (_zoomed) place -= _focusCurve.MultiplyPoint3x4(powers);
            }
            return Mathf.Sqrt(place.x * place.x + place.z * place.z) / _curveScale;
        }

        /// <summary>
        /// How far the moving aircraft are from the table's middle now, as a root mean square, in metres. The faster one is,
        /// up to the full weight's speed, the more it counts, so parked ones don't hold the zoom out, and one that's dying
        /// fades out of it. The busy area counts a little, so there's a spread with nothing moving.
        /// </summary>
        private float SpreadAt(Vector3 powers)
        {
            float s = powers.x;
            float busy = ShownMetres() / (_busyZoom * _FIT_SPREAD) * _curveScale;
            float total = _FIT_PRIOR;
            float sum = _FIT_PRIOR * busy * busy;
            int n = _vehicleCount;
            float[] from = _fitWeights;
            float[] to = _fitNextWeights;
            for (int i = 0; i < n; i++)
            {
                float w0 = from[i];
                float w1 = to[i];
                if (w0 + w1 <= 0f || !_present[i]) continue;
                float weight = (w0 + (w1 - w0) * s) * _planeAlpha[i];
                Vector3 place = _curves[i].MultiplyPoint3x4(powers);
                sum += (place.x * place.x + place.z * place.z) * weight;
                total += weight;
            }
            return Mathf.Sqrt(sum / total) / _curveScale;
        }

        /// <summary>How much each aircraft counts towards the spread at a pair's two frames. Playing on, the first is the last pair's second.</summary>
        private void WeighForFit(int pair, int next)
        {
            int n = _vehicleCount;
            if (_fitWeights.Length < n)
            {
                _fitWeights = new float[n];
                _fitNextWeights = new float[n];
                _fitPair = -1;
            }
            if (_fitPair >= 0 && pair == _fitPair + 1)
            {
                float[] was = _fitWeights;
                _fitWeights = _fitNextWeights;
                _fitNextWeights = was;
            }
            else if (pair != _fitPair) WeighAt(pair, _fitWeights);
            if (pair != _fitPair) WeighAt(next, _fitNextWeights);
            _fitPair = pair;
        }

        /// <summary>How much each aircraft counts at a frame, by its speed to the next frame, or from the one before at the last.</summary>
        private void WeighAt(int frame, float[] weights)
        {
            int n = _vehicleCount;
            int last = _frameCount - 1;
            int from = frame < last || last == 0 ? frame : frame - 1;
            int to = from < last ? from + 1 : from;
            float dt = _frameTimes[to] - _frameTimes[from];
            int rowFrom = from * n;
            int rowTo = to * n;
            float perSpeed = dt > 0f ? 1f / (dt * _FULL_WEIGHT_SPEED) : 0f;
            float teleport = _TELEPORT_SPEED / _FULL_WEIGHT_SPEED;
            for (int i = 0; i < n; i++)
            {
                float speed = Vector3.Distance(_positions[rowFrom + i], _positions[rowTo + i]) * perSpeed; // In full weight speeds.
                weights[i] = speed < teleport ? Mathf.Min(speed, 1f) : 0f;
            }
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
            _zoom = WantedZoom();
            _zoomed = _zoom > _ZOOMED;
            float zoom = _zoomed ? _zoom : 1f;
            _inverseScale = zoom / _tableScale;
            _viewRadius = _viewMetres / Mathf.Max(_mapRoot.lossyScale.x, 1e-4f);
            _viewFade = _viewRadius * _FADE_SHARE;
            _viewSquared = _viewRadius * _viewRadius;
            _wholeSquared = (_viewRadius - _viewFade) * (_viewRadius - _viewFade);
            float across = 2f * _viewRadius / _inverseScale * _ROOM;
            _mapBounds = new Bounds(Vector3.zero, new Vector3(across, _MAP_HEIGHT, across));
            if (_zoomed)
            {
                if (_focusWeights.Length < _vehicleCount) _focusWeights = new float[_vehicleCount];
            }
            _focusPair = -1;
            UpdateObjectScale();
            ScaleContent();
            _cutStale = true;
            // Everything's laid out at this scale now, or will be before it's drawn.
            _curveScale = _inverseScale;
            _sizeScale = _inverseScale * _objectScale;
            _particleScale = _inverseScale;
            foreach (ParticleSystem system in _tracerSystems) system.transform.localScale = Vector3.one;
            ScaleDecoys(Vector3.one);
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
            focus.y = lowest - Mathf.Max(lowest * _heightScale / _tableScale, _ZOOM_LIFT * share) / (_inverseScale * _heightScale); // On the table, so with heights stretched.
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
