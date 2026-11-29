using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Saved recordings in a player object, so they persist in player object storage. Put one on an object in your
    /// VRCPlayerObject prefab, with a VRCEnablePersistence on the same object.
    /// </summary>
    /// <remarks>
    /// Holds all of a player's recordings that go in player object storage, as one list. Each player gets their own copy,
    /// owned by them. Every copy keeps the scene copy's reference to TV_SavedRecordings, and registers itself there once its
    /// owner's data has loaded, so nothing has to search the player objects.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Recording Store")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class TV_RecordingStore : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector] private TV_SavedRecordings savedRecordings_Singleton;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        private const float _RETRY_DELAY = 1f; // After a serialization that failed.
        private const float _CLOGGED_DELAY = 0.5f; // Between checks while the network is clogged.
        private VRCTweenHandle _retry;
        private bool _restored;

        #endregion // PRIVATE FIELDS

        #region SYNCED FIELDS

        /// <remarks>UdonSynced. The list of recordings, or empty for none. Never null: a null synced array fails to sync.</remarks>
        [UdonSynced] private byte[] _syncedData = new byte[0];

        #endregion // SYNCED FIELDS

        ////////////////

        #region NETWORKING OVERRIDES

        // Fires on every copy for every player whose data loads, so only the owner's restore counts for this copy.
        public override void OnPlayerRestored(VRCPlayerApi player)
        {
            if (!Networking.IsOwner(player, gameObject)) return;
            _restored = true;
            savedRecordings_Singleton._RegisterStore(this, player.playerId);
        }

        public override void OnDeserialization() => savedRecordings_Singleton._OnStoreChanged();

        public override void OnPostSerialization(SerializationResult result)
        {
            if (result.success) return;
            _retry.Kill();
            _retry = VRCTween.DelayedCall(this, nameof(_Serialize), _RETRY_DELAY);
        }

        #endregion // NETWORKING OVERRIDES

        #region STORE

        // Methods, not internal properties: U# can miss exporting another behaviour's internal property getters.
        internal byte[] _GetData() => _syncedData != null ? _syncedData : new byte[0];
        internal bool _IsRestored() => _restored;

        /// <summary>Holds the list, and sends it once the network isn't clogged.</summary>
        /// <returns>False if this isn't the local player's copy, or their data hasn't loaded yet, which would write over it.</returns>
        internal bool _Write(byte[] data)
        {
            if (!_restored || !Networking.IsOwner(gameObject)) return false;
            _syncedData = data;
            _Serialize();
            return true;
        }

        /// <summary>Sends the list once the network isn't clogged, checking twice a second until then.</summary>
        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _Serialize()
        {
            _retry.Kill();
            if (!Networking.IsOwner(gameObject)) return;
            if (Networking.IsClogged)
            {
                _retry = VRCTween.DelayedCall(this, nameof(_Serialize), _CLOGGED_DELAY);
                return;
            }
            RequestSerialization();
        }

        #endregion // STORE
    }
}
