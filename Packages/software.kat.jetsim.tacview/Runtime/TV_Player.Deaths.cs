
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Recordings only store the Destroyed and Respawned events. The explosion and the plane fading out are worked out from them, the same
    /// way as the converter's Deaths class does for Tacview, so keep the two in step.
    /// </remarks>
    public partial class TV_Player
    {
        #region DEATHS

        private const float _PLANE_FADE = 1f; // Seconds for a destroyed plane to fade out.
        private const float _EXPLOSION_DURATION = 1.5f;
        private const float _EXPLOSION_RADIUS = 60f; // World metres when fully grown.

        private const int _EVENT_DESTROYED = 1;
        private const int _EVENT_RETURNED = 5;
        private const int _EVENT_RESPAWNED = 6;

        private int _eventCount;
        private float[] _eventTimes;
        private int[] _eventKinds;
        private int[] _eventVehicles;

        private int _deathCount;
        private float[] _deathTimes = new float[0];
        private int[] _deathVehicles = new int[0];
        private float[] _respawnTimes = new float[0]; // When the plane shows again, or infinity.

        private float[] _planeAlpha = new float[0]; // Worked out each ApplyTime.
        private float[] _fullAlpha = new float[0];

        // Where the clock has got to among the deaths, which are in time order.
        private int _deathCursor;
        private float _deathTime;
        private int[] _deadBy = new int[0]; // The death each vehicle is gone by, or -1.
        private int[] _latestDeaths = new int[0]; // The same, but it stays after the respawn.
        private int[] _deathsBefore = new int[0]; // For each death, what its vehicle's latest was before it, to go back.
        private int _burningFirst; // The explosions showing.
        private int _burningEnd;

        // One explosion per death, kept between recordings.
        private Transform[] _explosions = new Transform[0];
        private Renderer[] _explosionRenderers = new Renderer[0];
        private bool[] _explosionActive = new bool[0];
        private Color _explosionColor = Color.white;

        /// <summary>Finds the deaths in the loaded recording, and when each plane shows again.</summary>
        private void PrepareDeaths()
        {
            _deathCount = 0;
            int eventCount = _eventCount;
            for (int e = 0; e < eventCount; e++)
                if (IsDeath(e))
                    _deathCount++;

            if (_deathTimes.Length < _deathCount)
            {
                _deathTimes = new float[_deathCount];
                _deathVehicles = new int[_deathCount];
                _respawnTimes = new float[_deathCount];
                _deathsBefore = new int[_deathCount];
            }
            if (explosionPrefab && _explosions.Length < _deathCount) GrowExplosions();

            // Backwards, so each vehicle's next respawn is known when its death comes up.
            var next = new float[_vehicleCount];
            for (int i = 0; i < _vehicleCount; i++) next[i] = float.PositiveInfinity;
            int d = _deathCount;
            for (int e = eventCount - 1; e >= 0; e--)
            {
                int vehicle = _eventVehicles[e];
                if (vehicle < 0 || vehicle >= _vehicleCount) continue;
                int kind = _eventKinds[e];
                if (kind == _EVENT_RESPAWNED || kind == _EVENT_RETURNED) next[vehicle] = _eventTimes[e];
                if (kind != _EVENT_DESTROYED) continue;
                d--;
                _deathTimes[d] = _eventTimes[e];
                _deathVehicles[d] = vehicle;
                _respawnTimes[d] = next[vehicle];
            }

            int explosionCount = _explosions.Length;
            for (int i = 0; i < explosionCount; i++)
                SetExplosionActive(i, false);
            System.Array.Copy(_fullAlpha, _planeAlpha, _vehicleCount);
            _deadBy = new int[_vehicleCount];
            _latestDeaths = new int[_vehicleCount];
            for (int i = 0; i < _vehicleCount; i++) _latestDeaths[i] = -1;
            for (d = 0; d < _deathCount; d++)
            {
                int vehicle = _deathVehicles[d];
                int held = _latestDeaths[vehicle];
                _deathsBefore[d] = held;
                if (held < 0 || _respawnTimes[held] <= _deathTimes[d]) _latestDeaths[vehicle] = d;
            }
            for (int i = 0; i < _vehicleCount; i++) _latestDeaths[i] = -1;
            System.Array.Copy(_latestDeaths, _deadBy, _vehicleCount);
            _deathCursor = 0;
            _deathTime = float.NegativeInfinity;
            _burningFirst = 0;
            _burningEnd = 0;
        }

        private bool IsDeath(int e) => _eventKinds[e] == _EVENT_DESTROYED && _eventVehicles[e] >= 0 && _eventVehicles[e] < _vehicleCount;

        private void GrowExplosions()
        {
            var explosions = new Transform[_deathCount];
            var renderers = new Renderer[_deathCount];
            var active = new bool[_deathCount];
            _explosions.CopyTo(explosions, 0);
            _explosionRenderers.CopyTo(renderers, 0);
            _explosionActive.CopyTo(active, 0);
            _explosions = explosions;
            _explosionRenderers = renderers;
            _explosionActive = active;
        }

        /// <summary>Made when the replay first gets to its death, so a load doesn't make hundreds at once.</summary>
        private void MakeExplosion(int d)
        {
            GameObject explosion = Instantiate(explosionPrefab);
            explosion.name = "Replay Explosion " + d;
            explosion.SetActive(false);
            _explosions[d] = explosion.transform;
            Renderer explosionRenderer = explosion.GetComponentInChildren<Renderer>(true);
            _explosionRenderers[d] = explosionRenderer;
            if (explosionRenderer && explosionRenderer.sharedMaterial && explosionRenderer.sharedMaterial.HasProperty(fadeColorProperty))
                _explosionColor = explosionRenderer.sharedMaterial.GetColor(fadeColorProperty);
        }

        /// <summary>Where the vehicle was at a time, on a straight line between the frames on either side.</summary>
        private Vector3 PositionAt(int vehicle, float time)
        {
            int n = _vehicleCount;
            int after = 0;
            int high = _frameCount;
            while (after < high)
            {
                int middle = (after + high) / 2;
                if (_frameTimes[middle] < time) after = middle + 1;
                else high = middle;
            }
            if (after == 0) return _positions[vehicle];
            if (after == _frameCount) return _positions[(_frameCount - 1) * n + vehicle];

            float t0 = _frameTimes[after - 1];
            float t1 = _frameTimes[after];
            float s = t1 > t0 ? (time - t0) / (t1 - t0) : 0f;
            return Vector3.Lerp(_positions[(after - 1) * n + vehicle], _positions[after * n + vehicle], s);
        }

        /// <summary>Works out how faded each plane is, and grows and fades the explosions, at the clock's time.</summary>
        private void ApplyDeaths()
        {
            int count = _deathCount;
            if (count == 0) return;

            // Only the deaths since the last time, forward or back.
            float time = _time;
            int cursor = _deathCursor;
            if (time < _deathTime)
            {
                while (cursor > 0 && _deathTimes[cursor - 1] > time)
                {
                    cursor--;
                    _latestDeaths[_deathVehicles[cursor]] = _deathsBefore[cursor];
                }
                System.Array.Copy(_latestDeaths, _deadBy, _vehicleCount);
            }
            _deathTime = time;
            while (cursor < count && _deathTimes[cursor] <= time)
            {
                // One that dies again before it respawns has been gone since the first time.
                int vehicle = _deathVehicles[cursor];
                int held = _latestDeaths[vehicle];
                if (held < 0 || _respawnTimes[held] <= _deathTimes[cursor])
                {
                    _latestDeaths[vehicle] = cursor;
                    _deadBy[vehicle] = cursor;
                }
                cursor++;
            }
            _deathCursor = cursor;

            System.Array.Copy(_fullAlpha, _planeAlpha, _vehicleCount);
            for (int i = 0; i < _vehicleCount; i++)
            {
                int d = _deadBy[i];
                if (d < 0) continue;
                if (time >= _respawnTimes[d]) _deadBy[i] = -1;
                else _planeAlpha[i] = Mathf.Max(1f - (time - _deathTimes[d]) / _PLANE_FADE, 0f);
            }
            if (_explosions.Length == 0) return;

            // The explosions still going are the last few before the cursor.
            int first = cursor;
            while (first > 0 && time - _deathTimes[first - 1] < _EXPLOSION_DURATION) first--;
            for (int d = _burningFirst; d < _burningEnd; d++)
                if (d < first || d >= cursor) SetExplosionActive(d, false);
            _burningFirst = first;
            _burningEnd = cursor;
            if (first == cursor) return;

            float fullScale = 2f * _EXPLOSION_RADIUS * _inverseScale * _objectScale; // The explosion model is a sphere 1 unit across.
            for (int d = first; d < cursor; d++)
            {
                Vector3 place = ExplosionPlace(d);
                bool over = IsOverTable(place);
                SetExplosionActive(d, over);
                if (!over) continue;
                _explosions[d].localPosition = place;
                float s = (time - _deathTimes[d]) / _EXPLOSION_DURATION;
                float grown = 1f - (1f - s) * (1f - s);
                _explosions[d].localScale = Vector3.one * (fullScale * grown);
                Renderer explosionRenderer = _explosionRenderers[d];
                if (!explosionRenderer) continue;
                Color color = _explosionColor;
                color.a *= (1f - s) * EdgeShare(place);
                _propertyBlock.SetColor(fadeColorProperty, color);
                explosionRenderer.SetPropertyBlock(_propertyBlock);
            }
        }

        private Vector3 ExplosionPlace(int d) => (PositionAt(_deathVehicles[d], _deathTimes[d]) - _worldCentre) * _inverseScale - _shift;

        private void SetExplosionActive(int index, bool active)
        {
            if (_explosionActive[index] == active) return;
            _explosionActive[index] = active;
            if (active)
            {
                if (!_explosions[index]) MakeExplosion(index);
                Transform explosion = _explosions[index];
                explosion.SetParent(_mapRoot, false);
                explosion.localPosition = ExplosionPlace(index);
            }
            _explosions[index].gameObject.SetActive(active);
        }

        /// <summary>
        /// Colours and fades a model's renderers through the fade colour property: its side's colour, or its first material's.
        /// Opaque materials ignore the alpha, so those planes just vanish at the end. A placed one's block also says which
        /// vehicle it is.
        /// </summary>
        private void SetModelAlpha(int vehicle, float alpha)
        {
            _modelAlpha[vehicle] = alpha;
            Renderer[] renderers = _modelRenderers[vehicle];
            bool placed = _placed[vehicle];
            if (renderers == null || (!_modelFades[vehicle] && !placed)) return;

            // Unfaded, untinted and not placed, it goes back to its materials' own colours.
            bool colored = _modelFades[vehicle] && (alpha < 1f || tintModels);
            MaterialPropertyBlock block = null;
            if (colored || placed)
            {
                block = _propertyBlock;
                block.Clear();
                if (placed) block.SetFloat(_vehicleId, vehicle);
                Color color = tintModels ? _sideColors[vehicle] : _modelColors[vehicle];
                color.a *= alpha;
                if (colored) block.SetColor(fadeColorProperty, color);
            }
            foreach (Renderer modelRenderer in renderers)
                modelRenderer.SetPropertyBlock(block);
            _propertyBlock.Clear();
            SetOutlineAlpha(vehicle, alpha);
        }

        #endregion // DEATHS
    }
}
