
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Recordings only store the Destroyed event. The explosion and the plane fading out are worked out from it, the same
    /// way as the converter's Deaths class does for Tacview, so keep the two in step.
    /// </remarks>
    public partial class TV_Player
    {
        #region DEATHS

        private const float _PLANE_FADE = 1f; // Seconds for a destroyed plane to fade out.
        private const float _EXPLOSION_DURATION = 1.5f;
        private const float _EXPLOSION_RADIUS = 60f; // World metres when fully grown.
        private const float _TELEPORT_SPEED = 1500f; // Moving faster than this between frames is a respawn.

        private const int _EVENT_DESTROYED = 1;
        private const int _EVENT_RETURNED = 5;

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

        // One explosion per death, kept between recordings.
        private Transform[] _explosions = new Transform[0];
        private Renderer[] _explosionRenderers = new Renderer[0];
        private bool[] _explosionActive = new bool[0];
        private Color _explosionColor = Color.white;

        /// <summary>Finds the deaths in the loaded recording, and places an explosion at each.</summary>
        private void PrepareDeaths()
        {
            _deathCount = 0;
            for (int e = 0; e < _eventCount; e++)
                if (_eventKinds[e] == _EVENT_DESTROYED && _eventVehicles[e] >= 0 && _eventVehicles[e] < _vehicleCount)
                    _deathCount++;

            if (_deathTimes.Length < _deathCount)
            {
                _deathTimes = new float[_deathCount];
                _deathVehicles = new int[_deathCount];
                _respawnTimes = new float[_deathCount];
            }
            if (explosionPrefab && _explosions.Length < _deathCount) GrowExplosions();

            int d = 0;
            for (int e = 0; e < _eventCount; e++)
            {
                int vehicle = _eventVehicles[e];
                if (_eventKinds[e] != _EVENT_DESTROYED || vehicle < 0 || vehicle >= _vehicleCount) continue;

                float time = _eventTimes[e];
                _deathTimes[d] = time;
                _deathVehicles[d] = vehicle;
                _respawnTimes[d] = RespawnTime(vehicle, time);

                if (d < _explosions.Length)
                {
                    Transform explosion = _explosions[d];
                    explosion.SetParent(_mapRoot, false);
                    explosion.localPosition = (PositionAt(vehicle, time) - _worldCentre) * _inverseScale;
                }
                d++;
            }

            for (int i = 0; i < _explosions.Length; i++)
                SetExplosionActive(i, false);
        }

        private void GrowExplosions()
        {
            var explosions = new Transform[_deathCount];
            var renderers = new Renderer[_deathCount];
            var active = new bool[_deathCount];
            _explosions.CopyTo(explosions, 0);
            _explosionRenderers.CopyTo(renderers, 0);
            _explosionActive.CopyTo(active, 0);

            for (int i = _explosions.Length; i < _deathCount; i++)
            {
                GameObject explosion = Instantiate(explosionPrefab);
                explosion.name = "Replay Explosion " + i;
                explosion.SetActive(false);
                explosions[i] = explosion.transform;
                renderers[i] = explosion.GetComponentInChildren<Renderer>(true);
            }

            Renderer first = renderers.Length > 0 ? renderers[0] : null;
            if (first && first.sharedMaterial && first.sharedMaterial.HasProperty(fadeColorProperty))
                _explosionColor = first.sharedMaterial.GetColor(fadeColorProperty);

            _explosions = explosions;
            _explosionRenderers = renderers;
            _explosionActive = active;
        }

        /// <summary>Where the vehicle was at a time, on a straight line between the frames on either side.</summary>
        private Vector3 PositionAt(int vehicle, float time)
        {
            int n = _vehicleCount;
            int after = 0;
            while (after < _frameCount && _frameTimes[after] < time) after++;
            if (after == 0) return _positions[vehicle];
            if (after == _frameCount) return _positions[(_frameCount - 1) * n + vehicle];

            float t0 = _frameTimes[after - 1];
            float t1 = _frameTimes[after];
            float s = t1 > t0 ? (time - t0) / (t1 - t0) : 0f;
            return Vector3.Lerp(_positions[(after - 1) * n + vehicle], _positions[after * n + vehicle], s);
        }

        /// <summary>The first frame the plane jumps faster than any plane flies, or it turns back on, after dying.</summary>
        private float RespawnTime(int vehicle, float deathTime)
        {
            float respawn = float.PositiveInfinity;
            for (int e = 0; e < _eventCount; e++)
                if (_eventKinds[e] == _EVENT_RETURNED && _eventVehicles[e] == vehicle && _eventTimes[e] > deathTime && _eventTimes[e] < respawn)
                    respawn = _eventTimes[e];

            int n = _vehicleCount;
            for (int f = 1; f < _frameCount; f++)
            {
                float time = _frameTimes[f];
                if (time <= deathTime) continue;
                if (time >= respawn) break;
                float dt = time - _frameTimes[f - 1];
                float moved = Vector3.Distance(_positions[f * n + vehicle], _positions[(f - 1) * n + vehicle]);
                if (dt > 0f && moved > _TELEPORT_SPEED * dt) return time;
            }
            return respawn;
        }

        /// <summary>Works out how faded each plane is, and grows and fades the explosions, at the clock's time.</summary>
        private void ApplyDeaths()
        {
            System.Array.Copy(_fullAlpha, _planeAlpha, _vehicleCount);
            if (_deathCount == 0) return;

            float fullScale = 2f * _EXPLOSION_RADIUS * _inverseScale; // The explosion model is a sphere 1 unit across.
            for (int d = 0; d < _deathCount; d++)
            {
                float since = _time - _deathTimes[d];
                if (since >= 0f && _time < _respawnTimes[d])
                {
                    int vehicle = _deathVehicles[d];
                    float alpha = Mathf.Max(1f - since / _PLANE_FADE, 0f);
                    if (alpha < _planeAlpha[vehicle]) _planeAlpha[vehicle] = alpha;
                }

                if (d >= _explosions.Length) continue;
                bool active = since >= 0f && since < _EXPLOSION_DURATION;
                SetExplosionActive(d, active);
                if (!active) continue;

                float s = since / _EXPLOSION_DURATION;
                float grown = 1f - (1f - s) * (1f - s);
                _explosions[d].localScale = Vector3.one * (fullScale * grown);
                Renderer explosionRenderer = _explosionRenderers[d];
                if (!explosionRenderer) continue;
                Color color = _explosionColor;
                color.a *= 1f - s;
                _propertyBlock.SetColor(fadeColorProperty, color);
                explosionRenderer.SetPropertyBlock(_propertyBlock);
            }
        }

        private void SetExplosionActive(int index, bool active)
        {
            if (_explosionActive[index] == active) return;
            _explosionActive[index] = active;
            _explosions[index].gameObject.SetActive(active);
        }

        /// <summary>
        /// Fades a model's renderers through the fade colour property, starting from its first material's colour.
        /// Opaque materials ignore the alpha, so those planes just vanish at the end.
        /// </summary>
        private void SetModelAlpha(int vehicle, float alpha)
        {
            _modelAlpha[vehicle] = alpha;
            Renderer[] renderers = _modelRenderers[vehicle];
            if (renderers == null || !_modelFades[vehicle]) return;

            Color color = _modelColors[vehicle];
            color.a *= alpha;
            _propertyBlock.SetColor(fadeColorProperty, color);
            foreach (Renderer modelRenderer in renderers)
                modelRenderer.SetPropertyBlock(_propertyBlock);
        }

        #endregion // DEATHS
    }
}
