
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>A UI's icons, from the pack in the viewer's preferences.</summary>
    /// <remarks>
    /// Each pack is one texture with the same icons in the same places, so changing it only changes the images' texture.
    /// An image shows its icon by its UV rect. Goes on the canvas.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/UI Icons")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_UIIcons : UdonSharpBehaviour
    {
        #region ICONS

        // Places in the textures, 8 to a row from the top left.
        public const int _RESTART = 0;
        public const int _PLAY = 1;
        public const int _PAUSE = 2;
        public const int _SLOWER = 3;
        public const int _FASTER = 4;
        public const int _PREVIOUS = 5;
        public const int _NEXT = 6;
        public const int _SHOW = 7;
        public const int _HIDE = 8;
        public const int _LOCK = 9;
        public const int _UNLOCK = 10;
        public const int _PREVIEW = 11;
        public const int _EVERYONE = 12;
        public const int _EXPORT = 13;
        public const int _PREFERENCES = 14;
        public const int _LEFT = 15;
        public const int _RIGHT = 16;
        public const int _SAVE = 17;
        public const int _SAVE_AS = 18;
        public const int _LOAD = 19;
        public const int _DELETE = 20;
        public const int _COPY = 21;
        public const int _DOWNLOAD = 22;
        public const int _RECORD = 23;
        public const int _STOP = 24;
        public const int _CLOSE = 25;
        public const int _HEIGHT = 26;
        public const int _LESS = 27;
        public const int _MORE = 28;
        public const int _DOWN = 29;
        public const int _CONFIRM = 30;
        public const int _CREDITS = 31;

        #endregion // ICONS

        #region PRIVATE FIELDS

        [Tooltip("Every icon in the UI.")]
        [SerializeField] private RawImage[] images = new RawImage[0];
        [Tooltip("The packs, in the preferences' order.")]
        [SerializeField] private Texture[] packs = new Texture[0];

        [SerializeField, HideInInspector] private int defaultPack; // Set on build, as the table's preferences have it.
        private int _pack;
        private bool _set;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void OnEnable() => Load(Networking.LocalPlayer);

        #endregion // UNITY

        #region VRC OVERRIDES

        public override void OnPlayerRestored(VRCPlayerApi restored)
        {
            if (restored.isLocal) Load(restored);
        }

        public override void OnPlayerDataUpdated(VRCPlayerApi updated, PlayerData.Info[] infos)
        {
            if (updated.isLocal) Load(updated);
        }

        #endregion // VRC OVERRIDES

        #region PACKS

        private void Load(VRCPlayerApi player)
        {
            if (!_set) _SetPack(defaultPack);
            if (!Utilities.IsValid(player)) return;
            if (PlayerData.TryGetInt(player, TV_Preferences._ICONS_KEY, out int saved)) _SetPack(saved);
        }

        /// <remarks>Called by the table's TV_Preferences, before it's saved. Other UIs hear about it once it is.</remarks>
        internal void _SetPack(int pack)
        {
            _set = true;
            if (pack == _pack || pack < 0 || pack >= packs.Length) return;
            _pack = pack;
            Texture texture = packs[pack];
            foreach (RawImage image in images) image.texture = texture;
        }

        #endregion // PACKS
    }
}
