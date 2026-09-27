
using UdonSharp;
using UnityEngine;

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
            
            int particles = gunParticle.GetParticles(_particleBuffer);

            for (int i = 0; i < particles; i++)
            {
                var particle = _particleBuffer[i];
                float deltaLife = particle.startLifetime - particle.remainingLifetime;
                if (deltaLife < 0.1f)
                {
                    //it's probably new so give it a new ID
                    particle.randomSeed = (uint)recorder.NewObjectId;
                }
                else if (particle.remainingLifetime < 0.1f)
                {
                    uint seed = particle.randomSeed;
                    if (seed == 0) continue;
                    
                    string id = seed.ToString("X");
                    recorder.AddEntry("-" + id);
                    particle.randomSeed = 0;
                }
                else
                {
                    string id = particle.randomSeed.ToString("X");
                    var pos = particle.position;
                    TV_Recorder.GetLongLat(pos, out double latitude, out double longitude );
                    recorder.AddEntry($"{id},T={longitude:0.########}|{latitude:0.########}|{pos.y:0.##},Type=Bullet");
                }
            }
        }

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
