
using UnityEditor;
using UnityEngine;

using UdonSharpEditor;
using VRRefAssist;

using KatSoftware.JetSim.Tacview.Plugins;
using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Build steps for SaccFlight vehicles that need the editor, so they can't live on the U# behaviours themselves.
    /// </summary>
    /// <remarks>Uses no SaccFlight types, so it compiles without SaccFlight. Without it there are no SaccAirVehicleRecorders to find.</remarks>
    internal static class TV_SaccFlightSetup
    {
        private const string _PILOT_GUN = "GunParticle_pilot";

        /// <summary>
        /// Adds a TV_BulletHitRelay to every SaccFlight pilot gun under a recorded vehicle. That gun already sends
        /// collision messages, so the relay can tell the bullet source when the pilot's own bullets hit a vehicle.
        /// </summary>
        [RunOnBuild(1003)] // After the bullet sources know their guns.
        public static void AddHitRelays()
        {
            foreach (SaccAirVehicleRecorder vehicle in Object.FindObjectsOfType<SaccAirVehicleRecorder>(true))
            {
                var source = vehicle.GetComponentInChildren<TV_ParticleBulletSource>(true);
                if (!source) continue;

                foreach (ParticleSystem gun in vehicle.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (gun.name != _PILOT_GUN || !gun.collision.sendCollisionMessages) continue;

                    var relay = gun.GetComponent<TV_BulletHitRelay>();
                    if (!relay) relay = UdonSharpUndo.AddComponent<TV_BulletHitRelay>(gun.gameObject);

                    var serialized = new SerializedObject(relay);
                    SerializedProperty sourceProperty = serialized.FindProperty("source");
                    if (sourceProperty.objectReferenceValue == source) continue;

                    sourceProperty.objectReferenceValue = source;
                    serialized.ApplyModifiedProperties();
                    UdonSharpEditorUtility.CopyProxyToUdon(relay);
                }
            }
        }
    }
}
