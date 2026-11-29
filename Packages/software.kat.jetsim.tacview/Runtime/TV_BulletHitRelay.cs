
using UdonSharp;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Goes on a gun particle system that sends collision messages, like SaccFlight's GunParticle_pilot.
    /// Records a hit when one of its bullets hits a vehicle.
    /// </summary>
    /// <remarks>
    /// Udon can't read ParticleCollisionEvents, so the hit is placed at the vehicle's rigidbody with a wide radius.
    /// Hits on static things are skipped, because TV_ParticleBulletSource already finds those with raycasts.
    /// Don't turn collision messages on for a gun that doesn't send them already. Flight systems like SaccFlight
    /// apply damage from them, so every hit would count twice.
    /// </remarks>
    [AddComponentMenu("/")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_BulletHitRelay : UdonSharpBehaviour
    {
        [Tooltip("The bullet source that records this gun.")]
        [SerializeField] private TV_BulletSource source;

        private const float _VEHICLE_HIT_RADIUS = 40f;
        private bool _recording;

        /// <remarks>Called by TV_BulletSource, so a hit outside a recording only costs this one check.</remarks>
        internal void _SetRecording(bool recording) => _recording = recording;

        private void OnParticleCollision(GameObject other)
        {
            if (!_recording || !other) return;

            Rigidbody body = other.GetComponentInParent<Rigidbody>();
            if (!body) return;

            source._AddWorldHit(body.position, _VEHICLE_HIT_RADIUS);
        }
    }
}
