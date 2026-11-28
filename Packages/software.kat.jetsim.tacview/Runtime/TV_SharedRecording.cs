
using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// The recording that's played for everyone: sent in the compact format over its TV_RecordingChunk children, and
    /// decoded on every client, the sender's included, so everyone plays the same thing.
    /// </summary>
    /// <remarks>
    /// Each chunk carries the share's ID, so a client only puts a share together once it has every chunk of it. A late
    /// joiner gets the chunks' last synced bytes, and with them the share. Add chunks to share longer recordings.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Shared Recording")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_SharedRecording : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponentsInChildren] private TV_RecordingChunk[] chunks;
        [SerializeField, HideInInspector, GetComponent] private TV_CompactReader reader;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("The controls whose lock decides who can share, and who hear when a share is ready.")]
        [SerializeField] private TV_PlaybackControls controls;
        [Tooltip("Bytes per chunk. One serialization carries at most 280,496 bytes, and arrives at about 8 KB a second.")]
        [SerializeField] private int chunkBytes = 200000;

        private int _decodedShareId;
        private int _decodingShareId;
        private bool _hasDecoded;
        private byte[] _pending = new byte[0]; // A share that arrived while the last one was still decoding.
        private int _pendingShareId;

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

        private void OnValidate()
        {
            chunkBytes = Mathf.Clamp(chunkBytes, 1024, 280000);
        }

        #endregion // FIELD VALIDATION

        ////////////////

        #region SHARING

        /// <summary>The most bytes one share can hold, over all the chunks.</summary>
        internal int _Capacity() => chunks.Length * chunkBytes;

        /// <summary>Whether the share with this ID has been decoded, so the player can load it from the reader.</summary>
        internal bool _IsDecoded(int shareId) => _hasDecoded && _decodedShareId == shareId && reader.HasRecording;

        internal TV_CompactReader _GetReader() => reader;

        /// <summary>Whether a player may take the chunks over, which follows the controls' lock.</summary>
        internal bool _MayShare(VRCPlayerApi player) => controls._MayControl(player);

        /// <summary>Splits a compact recording over the chunks and sends it. Returns the share's ID, or 0 if it doesn't fit.</summary>
        internal int _Send(byte[] data)
        {
            int total = (data.Length + chunkBytes - 1) / chunkBytes;
            if (total == 0) total = 1;
            if (total > chunks.Length) return 0;

            // The server time makes an ID that's new, and different from anyone else sharing at about the same time.
            int shareId = Networking.GetServerTimeInMilliseconds();
            if (shareId == 0) shareId = 1;
            for (int i = 0; i < total; i++)
            {
                int start = i * chunkBytes;
                int length = Mathf.Min(chunkBytes, data.Length - start);
                var piece = new byte[length];
                Array.Copy(data, start, piece, 0, length);
                chunks[i]._Send(piece, shareId, i, total);
            }

            // Everyone plays the decoded bytes, so the sender does too.
            Decode(data, shareId);
            return shareId;
        }

        /// <remarks>Called by TV_RecordingChunk.</remarks>
        internal void _OnChunkReceived()
        {
            // The share is the one the chunks agree on: chunk 0's, if every chunk it needs has the same ID.
            int shareId = chunks[0]._GetShareId();
            int total = chunks[0]._GetTotal();
            if (shareId == 0 || total < 1 || total > chunks.Length) return;
            if (shareId == _decodedShareId && _hasDecoded) return;
            if (shareId == _decodingShareId || shareId == _pendingShareId) return;

            int length = 0;
            for (int i = 0; i < total; i++)
            {
                TV_RecordingChunk chunk = chunks[i];
                if (chunk._GetShareId() != shareId || chunk._GetIndex() != i || chunk._GetTotal() != total) return;
                length += chunk._GetData().Length;
            }

            var data = new byte[length];
            int offset = 0;
            for (int i = 0; i < total; i++)
            {
                byte[] piece = chunks[i]._GetData();
                Array.Copy(piece, 0, data, offset, piece.Length);
                offset += piece.Length;
            }
            Decode(data, shareId);
        }

        private void Decode(byte[] data, int shareId)
        {
            if (reader.IsDecoding)
            {
                // Only the newest share matters, so this replaces any that was already waiting.
                _pending = data;
                _pendingShareId = shareId;
                return;
            }
            _decodingShareId = shareId;
            _hasDecoded = false;
            reader.StartDecode(data, this, nameof(_OnDecoded));
        }

        /// <remarks>Public due to TV_CompactReader's listener event. Don't call this.</remarks>
        public void _OnDecoded()
        {
            _decodedShareId = _decodingShareId;
            _decodingShareId = 0;
            _hasDecoded = true;

            if (_pendingShareId != 0)
            {
                byte[] data = _pending;
                int shareId = _pendingShareId;
                _pending = new byte[0];
                _pendingShareId = 0;
                Decode(data, shareId);
                return;
            }
            controls._OnShareDecoded();
        }

        #endregion // SHARING
    }
}
