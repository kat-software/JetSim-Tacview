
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

        /// <summary>
        /// Gives each missile and bomb launcher's weapon object under a recorded vehicle a SaccWeaponRecorder, so its
        /// flights are recorded. Copies the launcher makes of the weapon object keep it.
        /// </summary>
        [RunOnBuild(1003)]
        public static void AddWeaponRecorders()
        {
            var recorder = Object.FindObjectOfType<TV_Recorder>(true);
            if (!recorder) return;

            var weapons = new System.Collections.Generic.List<GameObject>();
            var controllers = new System.Collections.Generic.List<UdonSharp.UdonSharpBehaviour>();
            var kinds = new System.Collections.Generic.List<TV_WeaponKind>();
            foreach (SaccAirVehicleRecorder vehicle in Object.FindObjectsOfType<SaccAirVehicleRecorder>(true))
            {
                weapons.Clear();
                controllers.Clear();
                kinds.Clear();
                vehicle.GetWeapons(weapons, controllers, kinds);

                for (int i = 0; i < weapons.Count; i++)
                {
                    GameObject weapon = weapons[i];
                    if (EditorUtility.IsPersistent(weapon))
                    {
                        Debug.LogWarning($"[Tacview] {weapon.name} on {vehicle.name} is a prefab asset, not an object in the scene, so its flights aren't recorded.", vehicle);
                        continue;
                    }

                    var weaponRecorder = weapon.GetComponent<SaccWeaponRecorder>();
                    bool added = !weaponRecorder;
                    if (added) weaponRecorder = UdonSharpUndo.AddComponent<SaccWeaponRecorder>(weapon);

                    var serialized = new SerializedObject(weaponRecorder);
                    // A name someone gave it stays.
                    SerializedProperty displayName = serialized.FindProperty("displayName");
                    if (added || displayName.stringValue == "") displayName.stringValue = weapon.name;
                    serialized.FindProperty("recorder_Singleton").objectReferenceValue = recorder;
                    serialized.FindProperty("kind").enumValueIndex = (int)kinds[i];
                    serialized.FindProperty("launcher").objectReferenceValue = vehicle;
                    serialized.FindProperty("body").objectReferenceValue = weapon.GetComponent<Rigidbody>();
                    serialized.FindProperty("controller").objectReferenceValue = controllers[i];
                    if (!serialized.hasModifiedProperties) continue;
                    serialized.ApplyModifiedProperties();
                    UdonSharpEditorUtility.CopyProxyToUdon(weaponRecorder);
                }
            }
        }
    }
}
