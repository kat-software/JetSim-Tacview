
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Recordings only store when an aircraft dropped flares or chaff, and how many. Where they go is worked out from the
    /// aircraft, the same way as the converter's Decoys class does for Tacview, so keep the two in step. Like the tracers,
    /// they're particles that fly on their own: emitted as the clock passes them, or after a seek, where they are by then.
    /// </remarks>
    public partial class TV_Player
    {
        #region DECOYS

        private const int _EVENT_FLARES = 7;
        private const int _EVENT_CHAFF = 8;
        private const float _DECOY_EJECT_SPEED = 50f; // m/s
        private const float _DECOY_SPREAD = 0.3f; // How far the outermost go to the side, as a share of how far they go down.
        private const float _DECOY_DRAG = 1.5f; // Per second.
        private const float _DECOY_LIFE = 5f; // Seconds.
        private const float _DECOY_FADES = 0.6f; // Of its life, from which one fades, as the prefabs do.
        private Color _flareColor = Color.white;
        private Color _chaffColor = Color.white;
        private const int _MAX_DECOYS = 8; // At once.

        private ParticleSystem _flareSystem;
        private ParticleSystem _chaffSystem;
        private int _decoyCount;
        private int[] _decoyEvents = new int[0];
        private int _decoyCursor;
        private float _decoyTime;
        private bool _decoysStale;

        private void PrepareDecoys()
        {
            _decoyCount = 0;
            _decoysStale = true;
            if (_flareSystem) _flareSystem.Clear();
            if (_chaffSystem) _chaffSystem.Clear();

            AddDecoys(0);
        }

        /// <summary>The flares and chaff from an event on.</summary>
        private void AddDecoys(int from)
        {
            int eventCount = _eventCount;
            if (_decoyEvents.Length < eventCount) _decoyEvents = GrownInts(_decoyEvents, eventCount * 2);
            for (int e = from; e < eventCount; e++)
            {
                int kind = _eventKinds[e];
                if (kind != _EVENT_FLARES && kind != _EVENT_CHAFF) continue;
                int vehicle = _eventVehicles[e];
                if (vehicle < 0 || vehicle >= _vehicleCount) continue;
                _decoyEvents[_decoyCount++] = e;
            }
            SetDecoyGravity();
        }

        /// <summary>
        /// The particle systems, made when the table starts rather than by the first recording with flares or chaff, as
        /// making them the first time takes a while.
        /// </summary>
        private void PrepareDecoySystems()
        {
            if (flarePrefab && !_flareSystem)
            {
                _flareColor = StartColor(flarePrefab);
                _flareSystem = DecoySystem(flarePrefab, "Replay Flares");
            }
            if (chaffPrefab && !_chaffSystem)
            {
                _chaffColor = StartColor(chaffPrefab);
                _chaffSystem = DecoySystem(chaffPrefab, "Replay Chaff");
            }
        }

        private static Color StartColor(ParticleSystem prefab)
        {
            ParticleSystem.MainModule main = prefab.main;
            return main.startColor.color;
        }

        private ParticleSystem DecoySystem(ParticleSystem prefab, string systemName)
        {
            GameObject copy = Instantiate(prefab.gameObject);
            AddCutMaterial(copy.GetComponent<Renderer>().material);
            UpdateCut();
            copy.name = systemName;
            copy.SetActive(_awake);
            Transform decoys = copy.transform;
            decoys.SetParent(_mapRoot, false);
            decoys.localPosition = -_shift;
            decoys.localScale = Vector3.one * (_inverseScale / _particleScale);
            decoys.localRotation = Quaternion.identity;
            ParticleSystem system = copy.GetComponent<ParticleSystem>();
            ParticleSystem.LimitVelocityOverLifetimeModule air = system.limitVelocityOverLifetime;
            // Not its drag, which takes the same speed off a second whatever it is, and stops something this small at once.
            // Dampening takes a share of what's over the limit, 30 times a second.
            air.drag = 0f;
            air.limit = 0f;
            air.dampen = 1f - Mathf.Exp(-_DECOY_DRAG / 30f);
            if (_awake) system.Play();
            return system;
        }

        private void SetDecoyGravity()
        {
            float physicsGravity = Physics.gravity.magnitude;
            float multiplier = physicsGravity > 0f ? _bulletGravity.magnitude / physicsGravity * _particleScale * _heightScale : 0f; // It only pulls down, so it stretches with heights.
            if (_flareSystem) SetGravity(_flareSystem, multiplier);
            if (_chaffSystem) SetGravity(_chaffSystem, multiplier);
            // As much bigger as the aircraft are, by the viewer's Scale.
            if (_flareSystem) SetSize(_flareSystem, flarePrefab);
            if (_chaffSystem) SetSize(_chaffSystem, chaffPrefab);
        }

        private void SetSize(ParticleSystem system, ParticleSystem prefab)
        {
            ParticleSystem.MainModule main = system.main;
            main.startSizeMultiplier = prefab.main.startSizeMultiplier * _preferredScale;
        }

        private static void SetGravity(ParticleSystem system, float multiplier)
        {
            ParticleSystem.MainModule main = system.main;
            main.gravityModifierMultiplier = multiplier;
        }

        private void ApplyDecoys()
        {
            int count = _decoyCount;
            if (count == 0) return;
            float time = _time;
            // Drag doesn't go backwards, so they're all placed again. There are only ever a few.
            if (_decoysStale || time < _decoyTime || time - _decoyTime > _CATCH_UP)
            {
                if (_flareSystem) _flareSystem.Clear();
                if (_chaffSystem) _chaffSystem.Clear();
                _decoyCursor = 0;
                while (_decoyCursor < count && _eventTimes[_decoyEvents[_decoyCursor]] <= time - _DECOY_LIFE) _decoyCursor++;
                _decoysStale = false;
            }
            while (_decoyCursor < count)
            {
                int e = _decoyEvents[_decoyCursor];
                if (_eventTimes[e] > time) break;
                EmitDecoys(e, time);
                _decoyCursor++;
            }
            _decoyTime = time;
        }

        private void EmitDecoys(int e, float time)
        {
            ParticleSystem system = _eventKinds[e] == _EVENT_CHAFF ? _chaffSystem : _flareSystem;
            if (!system) return;

            // The aircraft then.
            int vehicle = _eventVehicles[e];
            float dropped = _eventTimes[e];
            int n = _vehicleCount;
            int low = 0;
            int high = _frameCount > 1 ? _frameCount - 2 : 0;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (_frameTimes[middle] <= dropped) low = middle;
                else high = middle - 1;
            }
            int next = low + 1 < _frameCount ? low + 1 : low;
            float length = _frameTimes[next] - _frameTimes[low];
            float s = length > 0f ? Mathf.Clamp01((dropped - _frameTimes[low]) / length) : 0f;
            Vector3 from = _positions[low * n + vehicle];
            Vector3 to = _positions[next * n + vehicle];
            Vector3 start = Vector3.Lerp(from, to, s);
            Vector3 velocity = length > 0f ? (to - from) / length : Vector3.zero;
            Vector4 r0 = _rotations[low * n + vehicle];
            Vector4 r1 = _rotations[next * n + vehicle];
            Quaternion rotation = Quaternion.Slerp(new Quaternion(r0.x, r0.y, r0.z, r0.w), new Quaternion(r1.x, r1.y, r1.z, r1.w), s);

            float since = time - dropped;
            float slowed = Mathf.Exp(-_DECOY_DRAG * since);
            Vector3 terminal = _bulletGravity / _DECOY_DRAG;
            int count = Mathf.Clamp(_eventOthers[e], 1, _MAX_DECOYS);
            for (int i = 0; i < count; i++)
            {
                float side = count > 1 ? _DECOY_SPREAD * (2f * i / (count - 1) - 1f) : 0f;
                Vector3 left = velocity + rotation * (new Vector3(side, -1f, 0f).normalized * _DECOY_EJECT_SPEED) - terminal;
                Vector3 position = start + terminal * since + left * ((1f - slowed) / _DECOY_DRAG);
                Vector3 place = MapPlace(position, _inverseScale);
                if (!IsNearView(place - _shift)) continue; // They drift in and out, and their shader fades them.

                // At the scale the systems were laid out at, which their transforms scale to the zoom's.
                var emit = new ParticleSystem.EmitParams();
                emit.position = MapPlace(position, _particleScale);
                emit.velocity = Stretched(terminal + left * slowed) * _particleScale;
                emit.startLifetime = _DECOY_LIFE - since;
                if (_speed < 0f)
                {
                    // Each is new, so its fade over its life is this one's to do.
                    Color color = _eventKinds[e] == _EVENT_CHAFF ? _chaffColor : _flareColor;
                    color.a *= Mathf.Clamp01((1f - since / _DECOY_LIFE) / (1f - _DECOY_FADES));
                    emit.startColor = color;
                }
                system.Emit(emit, 1);
            }
        }

        private void SetDecoySpeed(float speed)
        {
            if (_flareSystem) SetSimulationSpeed(_flareSystem, speed);
            if (_chaffSystem) SetSimulationSpeed(_chaffSystem, speed);
        }

        private static void SetSimulationSpeed(ParticleSystem system, float speed)
        {
            ParticleSystem.MainModule main = system.main;
            main.simulationSpeed = speed;
        }

        private void SetDecoysAwake(bool awake)
        {
            if (_flareSystem) SetSystemAwake(_flareSystem, awake);
            if (_chaffSystem) SetSystemAwake(_chaffSystem, awake);
            _decoysStale = true;
        }

        private static void SetSystemAwake(ParticleSystem system, bool awake)
        {
            if (!awake) system.Clear();
            system.gameObject.SetActive(awake);
            if (awake) system.Play();
        }

        private void ClearDecoys()
        {
            _decoyCount = 0;
            if (_flareSystem) _flareSystem.Clear();
            if (_chaffSystem) _chaffSystem.Clear();
        }

        private void ShiftDecoys(Vector3 shift)
        {
            if (_flareSystem) _flareSystem.transform.localPosition = -shift;
            if (_chaffSystem) _chaffSystem.transform.localPosition = -shift;
        }

        /// <summary>A zoom since they were laid out, as the tracers'.</summary>
        private void ScaleDecoys(Vector3 scale)
        {
            if (_flareSystem) _flareSystem.transform.localScale = scale;
            if (_chaffSystem) _chaffSystem.transform.localScale = scale;
        }

        #endregion // DECOYS
    }
}
