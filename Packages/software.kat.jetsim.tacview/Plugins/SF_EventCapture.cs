
using UdonSharp;
using UnityEngine;

using KatSoftware.Tacview.Runtime;

namespace KatSoftware.Tacview.Plugins
{
    /// <summary>
    /// Records the bullets of a SaccFlight vehicle's guns.
    /// </summary>
    /// <remarks>
    /// New bullets are found by their age, so nothing needs to remember which bullets were seen before.
    /// Each new bullet gets a few raycasts along its path, which find where it hits the ground or a building.
    /// Hits on things that move come from the gun's death sub-emitter and from SF_BulletHitRelay.
    /// </remarks>
    [AddComponentMenu("")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class SF_EventCapture : TV_BulletSource
    {
        #region PRIVATE FIELDS

        [Tooltip("The vehicle's gun particle systems, usually GunParticle_pilot and GunParticle_other.")]
        [SerializeField] private ParticleSystem[] gunParticles;
        [Tooltip("Sub-emitters that spawn where a bullet dies, like the hit system under GunParticle_other. They show where bullets hit moving vehicles.")]
        [SerializeField] private ParticleSystem[] hitParticles;
        [Tooltip("Only every Nth bullet gets recorded, like tracers in an ammo belt. Higher is cheaper, and bursts still show up in Tacview.")]
        [SerializeField, Range(1, 10)] private int recordEveryNthBullet = 4;

        private const float _SPAWN_CHECK_INTERVAL = 0.2f;
        private const float _AGE_MARGIN = 0.05f; // Particles simulate on their own clock, so a few born right after a check could look too old. The converter drops the repeats.
        private const int _RAYCAST_SEGMENTS = 3;
        private const float _SUB_EMITTER_HIT_RADIUS = 10f; // The sub-emitter spawns right where the bullet died.

        private const int _MAX_BULLET_COUNT = 1000;
        private readonly ParticleSystem.Particle[] _particleBuffer = new ParticleSystem.Particle[_MAX_BULLET_COUNT];

        private bool _spawnLoopRunning;
        private bool _hitLoopRunning;
        private float _lastSpawnCheck;
        private float _lastHitCheck;

        private Transform[] _gunSpaces; // Null means the gun simulates in world space.
        private Transform[] _hitSpaces;
        private int[] _gunMasks;
        private float[] _gunGravityScales;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region RECORDING

        protected override void OnRecordingStarted()
        {
            int gunCount = gunParticles.Length;
            _gunSpaces = new Transform[gunCount];
            _gunMasks = new int[gunCount];
            _gunGravityScales = new float[gunCount];
            for (int g = 0; g < gunCount; g++)
            {
                ParticleSystem gun = gunParticles[g];
                _gunSpaces[g] = GetSimulationSpace(gun);
                _gunMasks[g] = gun.collision.collidesWith;
                _gunGravityScales[g] = gun.main.gravityModifierMultiplier;
            }

            _hitSpaces = new Transform[hitParticles.Length];
            for (int h = 0; h < hitParticles.Length; h++)
                _hitSpaces[h] = GetSimulationSpace(hitParticles[h]);

            _lastSpawnCheck = RecordingTime;
            _lastHitCheck = RecordingTime;

            if (!_spawnLoopRunning)
            {
                _spawnLoopRunning = true;
                SendCustomEventDelayedSeconds(nameof(_SpawnLoop), _SPAWN_CHECK_INTERVAL);
            }

            if (!_hitLoopRunning && hitParticles.Length > 0)
            {
                _hitLoopRunning = true;
                SendCustomEventDelayedFrames(nameof(_HitLoop), 1);
            }
        }

        /// <remarks>Public due to SendCustomEventDelayedSeconds. Don't call this.</remarks>
        public void _SpawnLoop()
        {
            if (!IsRecording)
            {
                _spawnLoopRunning = false;
                return;
            }

            float now = RecordingTime;
            float window = now - _lastSpawnCheck;
            _lastSpawnCheck = now;

            for (int g = 0; g < gunParticles.Length; g++)
                FindNewBullets(g, now, window);

            SendCustomEventDelayedSeconds(nameof(_SpawnLoop), _SPAWN_CHECK_INTERVAL);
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

            for (int h = 0; h < hitParticles.Length; h++)
                FindNewHits(h, now, window);

            SendCustomEventDelayedFrames(nameof(_HitLoop), 1);
        }

        #endregion // RECORDING

        #region INTERNAL

        private void FindNewBullets(int gunIndex, float now, float window)
        {
            ParticleSystem gun = gunParticles[gunIndex];
            if (gun.particleCount == 0) return;

            Transform space = _gunSpaces[gunIndex];
            float gravityScale = _gunGravityScales[gunIndex];
            Vector3 gravity = Physics.gravity * gravityScale;
            int count = gun.GetParticles(_particleBuffer);

            for (int i = 0; i < count; i++)
            {
                ParticleSystem.Particle particle = _particleBuffer[i];

                // Unity gives every particle its own seed, so this keeps the same bullets every check.
                uint seed = particle.randomSeed;
                // Udon has no uint modulo, and casting to int throws for half the seeds. A double holds every uint exactly.
                if ((double)seed % recordEveryNthBullet != 0d) continue;

                float remaining = particle.remainingLifetime;
                float age = particle.startLifetime - remaining;
                if (age >= window + _AGE_MARGIN) continue;

                Vector3 position = particle.position;
                Vector3 velocity = particle.velocity;
                if (space)
                {
                    position = space.TransformPoint(position);
                    velocity = space.TransformDirection(velocity);
                }

                float deathTime = now + FindImpactTime(position, velocity, gravity, remaining, _gunMasks[gunIndex]);
                AddSpawn(seed, now, now - age, deathTime, RemoveOriginOffset(position), velocity, gravityScale);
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
    }
}
