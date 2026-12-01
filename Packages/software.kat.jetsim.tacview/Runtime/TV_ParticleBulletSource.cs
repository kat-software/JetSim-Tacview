
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;

using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Records the bullets of guns that fire particles, in any flight system.
    /// </summary>
    /// <remarks>
    /// Each gun gets a marker particle system as a Birth sub-emitter, added on build. It spawns one short-lived marker
    /// per recorded bullet with the bullet's position and velocity, so a check only reads the few markers instead of every
    /// live bullet. Unity reorders a particle system's array when particles die, so new bullets can't be found any cheaper.
    /// Each new bullet gets a few raycasts along its path, which find where it hits the ground or a building.
    /// Hits on things that move come from death sub-emitters and from TV_BulletHitRelay.
    /// </remarks>
    [AddComponentMenu("")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_ParticleBulletSource : TV_BulletSource
    {
        #region PRIVATE FIELDS

        [Tooltip("The particle systems that show every player the vehicle's bullets. Don't add a second system that fires the same bullets for one player, or that player records them twice. In SaccFlight that's GunParticle_other only, which the SaccFlight integration fills in on build when this is empty.")]
        [SerializeField] private ParticleSystem[] gunParticles;
        [Tooltip("Sub-emitters that spawn where a bullet dies, like SaccFlight's hit system under GunParticle_other. They show where bullets hit moving vehicles.")]
        [SerializeField] private ParticleSystem[] hitParticles;
        [Tooltip("Roughly every Nth bullet gets recorded, like tracers in an ammo belt. Higher is cheaper, and bursts still show up in Tacview. It's the marker sub-emitter's emit probability while recording.")]
        [SerializeField, Range(1, 10)] private int recordEveryNthBullet = 4;

        /// <summary>One marker system per gun, in the same order. Set up on build.</summary>
        [SerializeField, HideInInspector] private ParticleSystem[] bulletMarkers;
        /// <summary>Each marker system's place among its gun's sub-emitters. Set up on build.</summary>
        [SerializeField, HideInInspector] private int[] markerIndices;

        private const float _SPAWN_CHECK_INTERVAL = 0.2f;
        private const float _AGE_MARGIN = 0.05f; // Particles simulate on their own clock, so a few born right after a check could look too old. The converter drops the repeats.
        private const int _RAYCAST_SEGMENTS = 3;
        private const float _SUB_EMITTER_HIT_RADIUS = 10f; // The sub-emitter spawns right where the bullet died.

        private const int _MAX_BULLET_COUNT = 1000;
        private readonly ParticleSystem.Particle[] _particleBuffer = new ParticleSystem.Particle[_MAX_BULLET_COUNT];

        private VRCTweenHandle _spawnLoop;
        private bool _hitLoopRunning;
        private float _lastSpawnCheck;
        private float _lastHitCheck;

        private Transform[] _gunSpaces; // Null means the gun simulates in world space.
        private Transform[] _hitSpaces;
        private int[] _gunMasks;
        private float[] _gunGravityScales;
        private float[] _gunLifetimes;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void OnDisable() => _spawnLoop.Kill();

        // A vehicle's object can turn off and back on mid-recording.
        private void OnEnable()
        {
            if (IsRecording) ScheduleSpawnCheck();
        }

        #endregion // UNITY

        #region RECORDING

        protected override void OnRecordingStarted()
        {
            int gunCount = gunParticles.Length;
            _gunSpaces = new Transform[gunCount];
            _gunMasks = new int[gunCount];
            _gunGravityScales = new float[gunCount];
            _gunLifetimes = new float[gunCount];
            for (int g = 0; g < gunCount; g++)
            {
                ParticleSystem gun = gunParticles[g];
                ParticleSystem.MainModule main = gun.main;
                _gunSpaces[g] = GetSimulationSpace(gun);
                _gunMasks[g] = gun.collision.collidesWith;
                _gunGravityScales[g] = main.gravityModifierMultiplier;
                _gunLifetimes[g] = main.startLifetimeMultiplier;
            }

            _hitSpaces = new Transform[hitParticles.Length];
            int hitSystemCount = hitParticles.Length;
            for (int h = 0; h < hitSystemCount; h++)
                _hitSpaces[h] = GetSimulationSpace(hitParticles[h]);

            SetMarkers(1f / recordEveryNthBullet);
            _lastSpawnCheck = RecordingTime;
            _lastHitCheck = RecordingTime;

            ScheduleSpawnCheck();

            if (!_hitLoopRunning && hitParticles.Length > 0)
            {
                _hitLoopRunning = true;
                SendCustomEventDelayedFrames(nameof(_HitLoop), 1);
            }
        }

        protected override void OnRecordingStopped()
        {
            _spawnLoop.Kill();
            SetMarkers(0f);
        }

        /// <summary>The markers only spawn while recording: the rest of the time their sub-emitters never emit.</summary>
        private void SetMarkers(float probability)
        {
            int gunCount = gunParticles.Length;
            for (int g = 0; g < gunCount; g++)
            {
                if (markerIndices[g] < 0) continue;
                ParticleSystem.SubEmittersModule subEmitters = gunParticles[g].subEmitters;
                subEmitters.SetSubEmitterEmitProbability(markerIndices[g], probability);
            }
        }

        private void ScheduleSpawnCheck()
        {
            _spawnLoop.Kill();
            _spawnLoop = VRCTween.DelayedCall(this, nameof(_SpawnLoop), _SPAWN_CHECK_INTERVAL);
        }

        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _SpawnLoop()
        {
            if (!IsRecording) return;

            float now = RecordingTime;
            float window = now - _lastSpawnCheck;
            _lastSpawnCheck = now;

            int gunCount = gunParticles.Length;
            for (int g = 0; g < gunCount; g++)
                FindNewBullets(g, now, window);

            _spawnLoop = VRCTween.DelayedCall(this, nameof(_SpawnLoop), _SPAWN_CHECK_INTERVAL);
        }

        /// <remarks>Public due to SendCustomEventDelayedFrames. Don't call this.</remarks>
        public void _HitLoop()
        {
            if (!IsRecording)
            {
                _hitLoopRunning = false;
                return;
            }

            // Hit particles only live for a moment, so this checks every frame. It's one call per system while nothing hits.
            float now = RecordingTime;
            float window = now - _lastHitCheck;
            _lastHitCheck = now;

            int hitSystemCount = hitParticles.Length;
            for (int h = 0; h < hitSystemCount; h++)
                FindNewHits(h, now, window);

            SendCustomEventDelayedFrames(nameof(_HitLoop), 1);
        }

        #endregion // RECORDING

        #region INTERNAL

        private void FindNewBullets(int gunIndex, float now, float window)
        {
            // The markers are born with the bullet and live for 1 s, so only a handful are ever alive.
            ParticleSystem markers = bulletMarkers[gunIndex];
            if (markers.particleCount == 0) return;

            Transform space = _gunSpaces[gunIndex];
            float gravityScale = _gunGravityScales[gunIndex];
            float lifetime = _gunLifetimes[gunIndex];
            Vector3 gravity = Physics.gravity * gravityScale;
            int count = markers.GetParticles(_particleBuffer);

            for (int i = 0; i < count; i++)
            {
                ParticleSystem.Particle marker = _particleBuffer[i];

                // A marker lives longer than one check, so skip the ones the last check already saw.
                float age = marker.startLifetime - marker.remainingLifetime;
                if (age >= window + _AGE_MARGIN) continue;

                Vector3 position = marker.position;
                Vector3 velocity = marker.velocity;
                if (space)
                {
                    position = space.TransformPoint(position);
                    velocity = space.TransformDirection(velocity);
                }

                float remaining = lifetime - age;
                float deathTime = now + FindImpactTime(position, velocity, gravity, remaining, _gunMasks[gunIndex]);
                AddSpawn(marker.randomSeed, now, now - age, deathTime, RemoveOriginOffset(position), velocity, gravityScale, gunIndex);
            }
        }

        /// <summary>Follows the bullet's arc in a few straight pieces. Returns seconds until it hits something, or until it times out.</summary>
        private float FindImpactTime(Vector3 position, Vector3 velocity, Vector3 gravity, float remaining, int mask)
        {
            float step = remaining / _RAYCAST_SEGMENTS;

            for (int s = 0; s < _RAYCAST_SEGMENTS; s++)
            {
                Vector3 next = position + velocity * step + gravity * (0.5f * step * step);
                Vector3 delta = next - position;
                float length = delta.magnitude;
                if (length < 0.01f) return remaining; // Not moving, so there's no direction to cast in.

                if (Physics.Raycast(position, delta / length, out RaycastHit hit, length, mask, QueryTriggerInteraction.Ignore))
                    return step * s + step * (hit.distance / length);

                position = next;
                velocity += gravity * step;
            }

            return remaining;
        }

        private void FindNewHits(int hitIndex, float now, float window)
        {
            ParticleSystem hits = hitParticles[hitIndex];
            if (hits.particleCount == 0) return;

            Transform space = _hitSpaces[hitIndex];
            int count = hits.GetParticles(_particleBuffer);

            for (int i = 0; i < count; i++)
            {
                ParticleSystem.Particle particle = _particleBuffer[i];
                float age = particle.startLifetime - particle.remainingLifetime;
                if (age >= window + _AGE_MARGIN) continue;

                Vector3 position = particle.position;
                if (space) position = space.TransformPoint(position);
                _AddHit(now - age, RemoveOriginOffset(position), _SUB_EMITTER_HIT_RADIUS);
            }
        }

        /// <summary>The transform particle positions are relative to, or null for world space.</summary>
        private static Transform GetSimulationSpace(ParticleSystem system)
        {
            ParticleSystem.MainModule main = system.main;
            int simulationSpace = (int)main.simulationSpace;
            if (simulationSpace == (int)ParticleSystemSimulationSpace.Custom) return main.customSimulationSpace;
            if (simulationSpace == (int)ParticleSystemSimulationSpace.Local) return system.transform;
            return null;
        }

        #endregion // INTERNAL

#if UNITY_EDITOR && !COMPILER_UDONSHARP
        #region BUILD

        private const string _MARKER_NAME = "TacviewBulletMarkers";
        // Much longer than a 0.2 s check. Unity steps particles by up to 0.33 s after a hitch, which would kill a short-lived marker before Udon sees it.
        private const float _MARKER_LIFETIME = 1f;

        /// <summary>Gives every gun a marker system as a Birth sub-emitter, so a check never has to read the gun's own particles.</summary>
        /// <remarks>The markers don't render, collide or send messages, so the guns look and play the same.</remarks>
        [RunOnBuild(1002)]
        private void SetUpBulletMarkers()
        {
            bulletMarkers = new ParticleSystem[gunParticles.Length];
            markerIndices = new int[gunParticles.Length];

            int gunCount = gunParticles.Length;
            for (int g = 0; g < gunCount; g++)
            {
                ParticleSystem gun = gunParticles[g];
                markerIndices[g] = -1;
                if (!gun) continue;

                Transform existing = gun.transform.Find(_MARKER_NAME);
                ParticleSystem markers = existing ? existing.GetComponent<ParticleSystem>() : null;
                if (!markers)
                {
                    var markerObject = new GameObject(_MARKER_NAME);
                    UnityEditor.Undo.RegisterCreatedObjectUndo(markerObject, "Add Tacview bullet markers");
                    markerObject.transform.SetParent(gun.transform, false);
                    markers = markerObject.AddComponent<ParticleSystem>();
                }

                ConfigureMarkers(markers, gun);
                markerIndices[g] = AddBirthSubEmitter(gun, markers);
                bulletMarkers[g] = markers;
                UnityEditor.EditorUtility.SetDirty(gun);
                UnityEditor.EditorUtility.SetDirty(markers);
            }

            UnityEditor.EditorUtility.SetDirty(this);
        }

        private static void ConfigureMarkers(ParticleSystem markers, ParticleSystem gun)
        {
            markers.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            // Not through main.playOnAwake: that sets it on the whole hierarchy, so it'd stop the gun from ever firing.
            var serialized = new UnityEditor.SerializedObject(markers);
            serialized.FindProperty("playOnAwake").boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            ParticleSystem.MainModule gunMain = gun.main;
            ParticleSystem.MainModule main = markers.main;
            main.loop = false;
            main.maxParticles = 128;
            main.startSpeed = 0f;
            main.startLifetime = _MARKER_LIFETIME;
            main.gravityModifier = gunMain.gravityModifier;
            main.simulationSpace = gunMain.simulationSpace;
            main.customSimulationSpace = gunMain.customSimulationSpace;

            // One marker the moment its bullet is born, and nothing after.
            ParticleSystem.EmissionModule emission = markers.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.rateOverDistance = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });

            ParticleSystem.ShapeModule shape = markers.shape;
            shape.enabled = false;

            // Start with the bullet's velocity. Gravity then moves the marker the same way as the bullet.
            ParticleSystem.InheritVelocityModule inherit = markers.inheritVelocity;
            inherit.enabled = true;
            inherit.mode = ParticleSystemInheritVelocityMode.Initial;
            inherit.curveMultiplier = 1f;

            ParticleSystem.CollisionModule collision = markers.collision;
            collision.enabled = false;

            var renderer = markers.GetComponent<ParticleSystemRenderer>();
            if (!renderer) return;
            renderer.enabled = false;
            renderer.allowRoll = false; // VRWorldToolkit warns about it all the same.
        }

        /// <summary>Adds the markers as a Birth sub-emitter that never emits until a recording starts. Returns its index.</summary>
        private static int AddBirthSubEmitter(ParticleSystem gun, ParticleSystem markers)
        {
            ParticleSystem.SubEmittersModule subEmitters = gun.subEmitters;
            subEmitters.enabled = true;

            int subEmitterCount = subEmitters.subEmittersCount;
            for (int i = 0; i < subEmitterCount; i++)
            {
                if (subEmitters.GetSubEmitterSystem(i) != markers) continue;
                subEmitters.SetSubEmitterType(i, ParticleSystemSubEmitterType.Birth);
                subEmitters.SetSubEmitterProperties(i, ParticleSystemSubEmitterProperties.InheritNothing);
                subEmitters.SetSubEmitterEmitProbability(i, 0f);
                return i;
            }

            subEmitters.AddSubEmitter(markers, ParticleSystemSubEmitterType.Birth, ParticleSystemSubEmitterProperties.InheritNothing, 0f);
            return subEmitters.subEmittersCount - 1;
        }

        /// <summary>Lets a flight system integration fill in its guns on build. Does nothing if guns are already set.</summary>
        public void SetGunsIfEmpty(ParticleSystem[] guns, ParticleSystem[] hits)
        {
            if (gunParticles != null && gunParticles.Length > 0) return;

            UnityEditor.Undo.RecordObject(this, "Fill in Tacview guns");
            gunParticles = guns;
            hitParticles = hits;
            UnityEditor.EditorUtility.SetDirty(this);
        }

        #endregion // BUILD
#endif
    }
}
