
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

                _trackedBullets.Remove(key);
                _seenBullets.SetValue(key, true);

                recorder.RecordBullet(seed, _particleBuffer[i].position);
            }

            // Whatever is left wasn't seen this time, so it timed out or hit something.
            DataList removedBullets = _trackedBullets.GetKeys();
            int removedCount = removedBullets.Count;
            for (int i = 0; i < removedCount; i++)
                recorder.RemoveBullet(removedBullets[i].UInt);

            _trackedBullets.Clear();
            DataDictionary swap = _trackedBullets;
            _trackedBullets = _seenBullets;
            _seenBullets = swap;
        }

        private DataDictionary _trackedBullets = new DataDictionary(); // Seeds of the bullets that were alive last time.
        private DataDictionary _seenBullets = new DataDictionary();

        private const int _MAX_BULLET_COUNT = 405;
        private readonly ParticleSystem.Particle[] _particleBuffer = new ParticleSystem.Particle[_MAX_BULLET_COUNT];
    }
}
