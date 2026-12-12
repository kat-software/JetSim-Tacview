
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// One synced piece of a recording shared with everyone. TV_SharedRecording splits a recording over its chunks.
    /// </summary>
    /// <remarks>
    /// Each chunk is its own synced variable, so late joiners get every chunk, not only the last one sent.
    /// </remarks>
    [AddComponentMenu("/")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class TV_RecordingChunk : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponentInParent] private TV_SharedRecording share;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        private const float _RETRY_DELAY = 1f; // After a serialization that failed.
        private const float _CLOGGED_DELAY = 0.5f; // Between checks while the network is clogged.
        private VRCTweenHandle _retry;

        #endregion // PRIVATE FIELDS

        #region SYNCED FIELDS

        /// <remarks>UdonSynced. Never null: a null synced array fails to sync.</remarks>
        [UdonSynced] private byte[] _syncedData = new byte[0];
        /// <remarks>UdonSynced. Which share this piece belongs to.</remarks>
        [UdonSynced] private int _syncedShareId;
        /// <remarks>UdonSynced</remarks>
        [UdonSynced] private int _syncedIndex;
        /// <remarks>UdonSynced. How many chunks that share is split over.</remarks>
        [UdonSynced] private int _syncedTotal;

        #endregion // SYNCED FIELDS

        ////////////////

        #region NETWORKING OVERRIDES

        public override void OnDeserialization() => share._OnChunkReceived();

        // Taken back by the owner that refused it, or taken over by someone else sharing: either way it won't send this
        // player's chunk.
        public override void OnOwnershipTransferred(VRCPlayerApi player)
        {
            if (!player.isLocal) share._OnChunkTakenOver();
        }

        // The owner hears when its bytes have gone out, which is what sending progress counts, and what sends the next
        // chunk. One that didn't go out tries again a second later.
        public override void OnPostSerialization(SerializationResult result)
        {
            if (result.success)
            {
                share._OnChunkSent(_syncedIndex);
                return;
            }
            _retry.Kill();
            _retry = VRCTween.DelayedCall(this, nameof(_Serialize), _RETRY_DELAY);
        }

        // Locked controls lock the recording too, so nobody else can take a chunk over and replace it.
        public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi requestedOwner) => share._MayShare(requestingPlayer);

        #endregion // NETWORKING OVERRIDES

        #region SHARE

        // Methods, not internal properties: U# can miss exporting another behaviour's internal property getters.
        internal byte[] _GetData() => _syncedData != null ? _syncedData : new byte[0];
        internal int _GetShareId() => _syncedShareId;
        internal int _GetIndex() => _syncedIndex;
        internal int _GetTotal() => _syncedTotal;

        /// <summary>Takes ownership and holds one piece of a share, ready to send with _Serialize.</summary>
        internal void _Set(byte[] data, int shareId, int index, int total)
        {
            if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
            _syncedData = data;
            _syncedShareId = shareId;
            _syncedIndex = index;
            _syncedTotal = total;
        }

        /// <summary>Sends this chunk once the network isn't clogged, checking twice a second until then.</summary>
        /// <remarks>Public due to VRCTween.DelayedCall. TV_SharedRecording calls it to send the next chunk.</remarks>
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

        #endregion // SHARE
    }
}
