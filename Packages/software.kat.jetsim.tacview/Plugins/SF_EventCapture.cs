
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;

using KatSoftware.Tacview.Runtime;

namespace KatSoftware.Tacview.Plugins
{
    [AddComponentMenu("")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class SF_EventCapture : UdonSharpBehaviour
    {
        [SerializeField, HideInInspector] private TV_Recorder recorder;
        
        public ParticleSystem gunParticle;

        private float _timer;
        private void Update()
        {
            _timer += Time.deltaTime;
            if (_timer < 0.21f) return;
            _timer = 0f;
            
            DetectShootingEvents();

            if (!recorder.IsRecording)
            {
                if (_trackedBullets.Count > 0) _trackedBullets.Clear();
                return;
            }

            // Assumes the particle system simulates in world space.
            int particles = gunParticle.GetParticles(_particleBuffer);

            for (int i = 0; i < particles; i++)
            {
                // Unity gives every particle its own seed, and it stays the same for the particle's whole life.
                uint seed = _particleBuffer[i].randomSeed;
                DataToken key = new DataToken(seed);

                bool isNew = !_trackedBullets.Remove(key);
                _seenBullets.SetValue(key, true);

                string entry = GetBulletId(seed) + "," + recorder.CaptureSimpleTransform(_particleBuffer[i].position);
                if (isNew) entry += ",Type=Projectile+Bullet";
                recorder.AddEntry(entry);
            }

            // Whatever is left wasn't seen this time, so it timed out or hit something.
            DataList removedBullets = _trackedBullets.GetKeys();
            int removedCount = removedBullets.Count;
            for (int i = 0; i < removedCount; i++)
                recorder.AddEntry("-" + GetBulletId(removedBullets[i].UInt));

            _trackedBullets.Clear();
            DataDictionary swap = _trackedBullets;
            _trackedBullets = _seenBullets;
            _seenBullets = swap;
        }

        private DataDictionary _trackedBullets = new DataDictionary(); // Seeds of the bullets that were alive last time.
        private DataDictionary _seenBullets = new DataDictionary();

        /// <summary>Bullet ids start above 32 bits so they can't collide with the recorder's counted ids.</summary>
        private string GetBulletId(uint seed) => (_BULLET_ID_OFFSET + seed).ToString("X");
        private const ulong _BULLET_ID_OFFSET = 0x100000000UL;

        private bool _isShooting;
        private bool _wasShootingLastFrame;
        private void DetectShootingEvents()
        {
            int count = gunParticle.particleCount;
            _isShooting = count > 0;
            
            if (_isShooting)
            {
                if (!_wasShootingLastFrame)
                {
                    OnStartShooting();
                }
            }
            else
            {
                if (_wasShootingLastFrame)
                {
                    OnStopShooting();
                }
            }

            _wasShootingLastFrame = _isShooting;
        }

        private void OnStartShooting()
        {
            //recorder.AddEntry($"0,Event=Bookmark|{descriptor.ObjectId}|Shooting");
        }

        private void OnStopShooting()
        {
            //recorder.AddEntry($"0,Event=Bookmark|{descriptor.ObjectId}|Shooting");
        }

        private const int _MAX_BULLET_COUNT = 405;
        private readonly uint[] _bulletIdBuffer = new uint[_MAX_BULLET_COUNT];
        private readonly ParticleSystem.Particle[] _particleBuffer = new ParticleSystem.Particle[_MAX_BULLET_COUNT];
    }
}
