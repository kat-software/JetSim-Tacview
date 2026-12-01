
// TV_Defines sets JETSIM_TACVIEW_SACCFLIGHT when SaccFlight is in the project, so the package compiles without it.
#if JETSIM_TACVIEW_SACCFLIGHT
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

using VRRefAssist;
using SaccFlightAndVehicles;
using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Plugins
{
    /// <summary>
    /// Records a SaccFlight aircraft. It's added to the SaccEntity's extensions on build, so it hears about pilots, kills, respawns, take-offs and landings.
    /// </summary>
    [AddComponentMenu("/")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class SaccAirVehicleRecorder : TV_VehicleRecorder
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponentInChildren(true)] private SaccAirVehicle airVehicle;
        [SerializeField, HideInInspector, GetComponentInChildren(true)] private SaccEntity entity;
        [SerializeField, HideInInspector, GetComponentInChildren(true, true)] private DFUNC_Gear gear;
        [SerializeField, HideInInspector, GetComponentInChildren(true, true)] private DFUNC_Flaps flaps;
        [SerializeField, HideInInspector, GetComponentInChildren(true, true)] private DFUNC_Brake brake;
        [SerializeField, HideInInspector, GetComponentInChildren(true, true)] private DFUNC_Hook hook;
        [SerializeField, HideInInspector] private DFUNC_Flares[] countermeasures = new DFUNC_Flares[0]; // Set on build.

        #endregion // VRRefAssist

        #region PUBLIC FIELDS

        /// <remarks>Internal. Public because SaccEntity sets EntityControl on every extension. Don't use this.</remarks>
        [System.NonSerialized] public SaccEntity EntityControl;

        #endregion // PUBLIC FIELDS

        #region PRIVATE FIELDS

        /// <summary>How long after the last hit a kill still counts for the attacker. Crashing well after a fight isn't a kill.</summary>
        private const float _KILL_WINDOW = 10f;

        /// <summary>
        /// Hits closer together than this are recorded as one. SaccFlight sends others the damage five times a second, so
        /// recordings made on any client have about the same hits.
        /// </summary>
        private const float _HIT_INTERVAL = 0.2f;
        private const int _MAX_DROPPED = 8; // Countermeasures at once.

        private SaccEntity _lastAttacker;
        private float _lastHitTime = float.NegativeInfinity;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region RECORDER

        protected override Transform FindCentre() => entity.CenterOfMass;

        public override float GetTrueAirSpeed() => airVehicle.AirSpeed;

        /// <remarks>
        /// Only what SaccFlight keeps right on every client: synced values, and switches it flips with network events. Angle
        /// of attack isn't here, because others only get the larger of its two parts without a sign.
        /// </remarks>
        public override void GetTelemetry(float[] values)
        {
            values[_TELEMETRY_VERTICAL_G] = airVehicle.VertGs;
            values[_TELEMETRY_THROTTLE] = airVehicle.EngineOutput;
            values[_TELEMETRY_AFTERBURNER] = airVehicle.AfterburnerOn ? 1f : 0f;
            bool onGround = airVehicle.Taxiing;
            values[_TELEMETRY_ON_GROUND] = onGround ? 1f : 0f;
            if (airVehicle.FullHealth > 0f) values[_TELEMETRY_HEALTH] = Mathf.Clamp01(airVehicle.Health / airVehicle.FullHealth);
            if (airVehicle.FullFuel > 0f) values[_TELEMETRY_FUEL] = Mathf.Clamp01(airVehicle.Fuel / airVehicle.FullFuel);
            if (gear) values[_TELEMETRY_LANDING_GEAR] = gear.GearUp ? 0f : 1f;
            if (flaps) values[_TELEMETRY_FLAPS] = flaps.Flaps ? 1f : 0f;
            // The same input is the wheel brakes on the ground.
            if (brake) values[_TELEMETRY_AIR_BRAKES] = onGround ? 0f : brake.BrakeInput;
            if (hook) values[_TELEMETRY_TAILHOOK] = hook.HookDown ? 1f : 0f;
        }

        public override string PilotName => entity.Occupied ? entity.UsersName : "";

        #endregion // RECORDER

        #region SACCFLIGHT EVENTS

        /// <remarks>Public due to SaccEntity.SendEventToExtensions. Don't call this.</remarks>
        public void SFEXT_G_PilotEnter() => RecordPilot(EntityControl.UsersName);

        /// <remarks>Public due to SaccEntity.SendEventToExtensions. Don't call this.</remarks>
        public void SFEXT_G_PilotExit() => RecordPilot("");

        /// <remarks>Public due to SaccEntity.SendEventToExtensions. Don't call this. It's for every weapon, not only bullets.</remarks>
        public void SFEXT_G_BulletHit()
        {
            SaccEntity attacker = EntityControl.LastAttacker;
            float now = Time.time;
            if (attacker == _lastAttacker && now - _lastHitTime < _HIT_INTERVAL) return;
            _lastAttacker = attacker;
            _lastHitTime = now;
            RecordHit(attacker && attacker != EntityControl ? attacker.GetComponentInParent<TV_VehicleRecorder>() : null);
        }

        /// <remarks>Public due to SaccEntity.SendEventToExtensions. Don't call this.</remarks>
        public void SFEXT_G_LaunchFlare()
        {
            if (countermeasures.Length == 0) return;

            // The event doesn't say which launcher it was, so it's the one that launched just now.
            DFUNC_Flares launcher = countermeasures[0];
            foreach (DFUNC_Flares countermeasure in countermeasures)
                if ((float)countermeasure.GetProgramVariable("FlareLaunchTime") == Time.time) launcher = countermeasure;

            int count = launcher.SequentialLaunch ? 1 : Mathf.Clamp(launcher.FlareParticles.Length, 1, _MAX_DROPPED);
            if (launcher.FlareType == 0) RecordChaff(count);
            else RecordFlares(count);
        }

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

        /// <remarks>Public due to SaccEntity.SendEventToExtensions. Don't call this.</remarks>
        public void SFEXT_G_ReAppear() => RecordRespawned();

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

        [RunOnBuild(1001)]
        private void FindCountermeasures()
        {
            countermeasures = GetComponentsInChildren<DFUNC_Flares>(true);
            UnityEditor.EditorUtility.SetDirty(this);
        }

        /// <summary>
        /// Points a TV_ParticleBulletSource under this vehicle at SaccFlight's tracers, if it doesn't have any guns yet.
        /// GunParticle_other plays for everyone, the pilot included, so every player records the same bullets.
        /// GunParticle_pilot also fires for the pilot, so recording it too would count the pilot's bullets twice.
        /// It's only used for TV_BulletHitRelay, since it's the one that sends collision messages.
        /// </summary>
        [RunOnBuild(1001)] // Before the bullet source sets up its markers.
        private void FillInGuns()
        {
            var source = GetComponentInChildren<TV_ParticleBulletSource>(true);
            if (!source) return;

            var guns = new System.Collections.Generic.List<ParticleSystem>();
            var hits = new System.Collections.Generic.List<ParticleSystem>();
            foreach (ParticleSystem system in GetComponentsInChildren<ParticleSystem>(true))
            {
                if (system.name != "GunParticle_other") continue;
                guns.Add(system);

                ParticleSystem.SubEmittersModule subEmitters = system.subEmitters;
                int subEmitterCount = subEmitters.subEmittersCount;
                for (int i = 0; i < subEmitterCount; i++)
                    if (subEmitters.GetSubEmitterType(i) == ParticleSystemSubEmitterType.Death && subEmitters.GetSubEmitterSystem(i))
                        hits.Add(subEmitters.GetSubEmitterSystem(i));
            }

            if (guns.Count > 0) source.SetGunsIfEmpty(guns.ToArray(), hits.ToArray());
        }

        /// <summary>
        /// The weapon objects of this vehicle's missile and bomb launchers, for the editor's build step to give each a
        /// SaccWeaponRecorder: guided for DFUNC_AAM, guided ground attack for DFUNC_AGM, a bomb for DFUNC_Bomb.
        /// </summary>
        public void GetWeapons(System.Collections.Generic.List<GameObject> weapons, System.Collections.Generic.List<UdonSharpBehaviour> controllers,
            System.Collections.Generic.List<TV_WeaponKind> kinds)
        {
            foreach (DFUNC_AAM aam in GetComponentsInChildren<DFUNC_AAM>(true))
                Add(aam.AAM, aam.AAM ? aam.AAM.GetComponent<SAV_AAMController>() : null, TV_WeaponKind.Guided);
            foreach (DFUNC_AGM agm in GetComponentsInChildren<DFUNC_AGM>(true))
                Add(agm.AGM, agm.AGM ? agm.AGM.GetComponent<SAV_AGMController>() : null, TV_WeaponKind.GuidedGroundAttack);
            foreach (DFUNC_Bomb bomb in GetComponentsInChildren<DFUNC_Bomb>(true))
                Add(bomb.Bomb, bomb.Bomb ? bomb.Bomb.GetComponent<SAV_BombController>() : null, TV_WeaponKind.Bomb);

            void Add(GameObject weapon, UdonSharpBehaviour controller, TV_WeaponKind kind)
            {
                if (!weapon || !controller) return;
                weapons.Add(weapon);
                controllers.Add(controller);
                kinds.Add(kind);
            }
        }

        #endregion // BUILD
#endif
    }
}
#else
using UdonSharp;
using UnityEngine;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Plugins
{
    /// <summary>
    /// Stands in while SaccFlight isn't in the project. U# needs a class for every program asset, and the real one needs SaccFlight.
    /// </summary>
    [AddComponentMenu("/")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class SaccAirVehicleRecorder : TV_VehicleRecorder
    {
        public override float GetTrueAirSpeed() => 0f;

#if UNITY_EDITOR && !COMPILER_UDONSHARP
        public void GetWeapons(System.Collections.Generic.List<GameObject> weapons, System.Collections.Generic.List<UdonSharpBehaviour> controllers,
            System.Collections.Generic.List<TV_WeaponKind> kinds) { }
#endif
    }
}
#endif
