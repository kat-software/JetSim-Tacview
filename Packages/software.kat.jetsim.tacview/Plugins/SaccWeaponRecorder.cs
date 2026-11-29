// TV_Defines sets JETSIM_TACVIEW_SACCFLIGHT when SaccFlight is in the project, so the package compiles without it.
#if JETSIM_TACVIEW_SACCFLIGHT
using UdonSharp;
using UnityEngine;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Plugins
{
    /// <summary>
    /// Records a SaccFlight missile or bomb. The SaccFlight vehicle recorder's build step adds one to each of its
    /// launchers' weapon objects, and the copies the launcher makes keep it.
    /// </summary>
    /// <remarks>
    /// A SaccFlight weapon stays on for its explosion after it hits, so the flight ends when its controller's
    /// Exploding turns true, not when the object turns off.
    /// </remarks>
    [AddComponentMenu("/")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class SaccWeaponRecorder : TV_WeaponRecorder
    {
        #region PRIVATE FIELDS

        [Tooltip("The weapon's SAV_AAMController, SAV_AGMController or SAV_BombController. Filled in on build.")]
        [SerializeField] private UdonSharpBehaviour controller;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region RECORDER

        public override bool _HasExploded() => (bool)controller.GetProgramVariable("Exploding");

        #endregion // RECORDER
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
    public class SaccWeaponRecorder : TV_WeaponRecorder
    {
        [SerializeField] private UdonSharpBehaviour controller;
    }
}
#endif
