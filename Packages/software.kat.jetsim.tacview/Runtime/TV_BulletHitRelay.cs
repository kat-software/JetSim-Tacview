
using UdonSharp;
using UnityEngine;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Plugins
{
    /// <summary>
    /// Goes on a gun particle system that sends collision messages, like SaccFlight's GunParticle_pilot.
    /// Records a hit when one of its bullets hits a vehicle.
    /// </summary>
    /// <remarks>
    /// Udon can't read ParticleCollisionEvents, so the hit is placed at the vehicle's rigidbody with a wide radius.
    /// Hits on static things are skipped, because SF_EventCapture already finds those with raycasts.
    /// Don't turn collision messages on for a gun that doesn't send them already. SaccFlight vehicles take damage from them.
    /// </remarks>
    [AddComponentMenu("/")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class SF_BulletHitRelay : UdonSharpBehaviour
    {
        [Tooltip("The SF_EventCapture that records this gun.")]
        [SerializeField] private TV_BulletSource source;

        private const float _VEHICLE_HIT_RADIUS = 40f;

        private void OnParticleCollision(GameObject other)
        {
            if (!other) return;

            Rigidbody body = other.GetComponentInParent<Rigidbody>();
            if (!body) return;

            source._AddWorldHit(body.position, _VEHICLE_HIT_RADIUS);
        }
    }
}
