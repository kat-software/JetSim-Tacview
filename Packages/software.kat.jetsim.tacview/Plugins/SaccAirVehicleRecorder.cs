
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

using VRRefAssist;
using SaccFlightAndVehicles;
using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Plugins
{
    /// <summary>
    /// Records a SaccFlight aircraft. It's added to the SaccEntity's extensions on build, so it hears about pilots, kills, take-offs and landings.
    /// </summary>
    [AddComponentMenu("/")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class SaccAirVehicleRecorder : TV_VehicleRecorder
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponentInChildren(true)] private SaccAirVehicle airVehicle;
        [SerializeField, HideInInspector, GetComponentInChildren(true)] private SaccEntity entity;

        #endregion // VRRefAssist

        #region PUBLIC FIELDS

        /// <remarks>Internal. Public because SaccEntity sets EntityControl on every extension. Don't use this.</remarks>
        [System.NonSerialized] public SaccEntity EntityControl;

        #endregion // PUBLIC FIELDS

        #region PRIVATE FIELDS

        /// <summary>How long after the last hit a kill still counts for the attacker. Crashing well after a fight isn't a kill.</summary>
        private const float _KILL_WINDOW = 10f;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region RECORDER

        public override float GetTrueAirSpeed() => airVehicle.AirSpeed;

        public override string PilotName => entity.Occupied ? entity.UsersName : "";

        #endregion // RECORDER

        #region SACCFLIGHT EVENTS

        /// <remarks>Public due to SaccEntity.SendEventToExtensions. Don't call this.</remarks>
        public void SFEXT_G_PilotEnter() => RecordPilot(EntityControl.UsersName);

        /// <remarks>Public due to SaccEntity.SendEventToExtensions. Don't call this.</remarks>
        public void SFEXT_G_TakeOff() => RecordTakeOff();

        /// <remarks>Public due to SaccEntity.SendEventToExtensions. Don't call this.</remarks>
        public void SFEXT_G_TouchDown() => RecordLanding();

        /// <remarks>Public due to SaccEntity.SendEventToExtensions. Don't call this.</remarks>
        public void SFEXT_G_Explode()
        {
            TV_VehicleRecorder killer = null;
            string killerPilot = "";

            SaccEntity attacker = EntityControl.LastAttacker;
            if (attacker && attacker != EntityControl && Time.time - EntityControl.LastDamageEventTime < _KILL_WINDOW)
            {
                killer = attacker.GetComponentInParent<TV_VehicleRecorder>();
                VRCPlayerApi attackingPlayer = EntityControl.LastHitByPlayer;
                killerPilot = Utilities.IsValid(attackingPlayer) ? attackingPlayer.displayName : attacker.UsersName;
            }

            RecordDestroyed(killer, killerPilot);
        }

        #endregion // SACCFLIGHT EVENTS

#if UNITY_EDITOR && !COMPILER_UDONSHARP
        #region BUILD

        /// <summary>Adds this recorder to the SaccEntity's extensions, so SaccFlight sends it its events.</summary>
        [RunOnBuild(1002)]
        private void AddToExtensions()
        {
            if (!entity) entity = GetComponentInChildren<SaccEntity>(true);
            if (!entity) return;

            UdonSharpBehaviour[] extensions = entity.ExtensionUdonBehaviours ?? new UdonSharpBehaviour[0];
            foreach (UdonSharpBehaviour extension in extensions)
                if (extension == this) return;

            var added = new UdonSharpBehaviour[extensions.Length + 1];
            extensions.CopyTo(added, 0);
            added[extensions.Length] = this;

            UnityEditor.Undo.RecordObject(entity, "Add Tacview recorder to SaccEntity extensions");
            entity.ExtensionUdonBehaviours = added;
            UnityEditor.EditorUtility.SetDirty(entity);
        }

        #endregion // BUILD
#endif
    }
}
