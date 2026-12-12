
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
        private byte[] _decodingData = new byte[0];
        private byte[] _decodedData = new byte[0]; // The share that's decoded, as it was sent, for exporting.

        // Sending: which of the share's chunks have gone out.
        private int _sendingShareId;
        private int _sendingTotal;
        private bool[] _sent = new bool[0];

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

        /// <summary>The decoded share's compact bytes, as they were sent. Empty before the first.</summary>
        internal byte[] _GetDecodedData() => _decodedData;

        /// <summary>Whether this client is still sending its share's chunks.</summary>
        [JetBrains.Annotations.PublicAPI]
        public bool IsSending => _sendingTotal > 0 && SentCount() < _sendingTotal;

        /// <summary>How much of this client's share has gone out, from 0 to 1, for a progress bar. 1 while it isn't sending.</summary>
        [JetBrains.Annotations.PublicAPI]
        public float SendProgress => _sendingTotal > 0 ? (float)SentCount() / _sendingTotal : 1f;

        /// <summary>Whether chunks of a share have started to arrive, but not all of them.</summary>
        [JetBrains.Annotations.PublicAPI]
        public bool IsReceiving
        {
            get
            {
                int total = chunks[0]._GetTotal();
                int shareId = chunks[0]._GetShareId();
                if (shareId == 0 || shareId == _sendingShareId || shareId == _decodedShareId || shareId == _decodingShareId) return false;
                return ReceivedCount(shareId, total) < total;
            }
        }

        /// <summary>How many of the newest share's chunks have arrived, from 0 to 1, for a progress bar.</summary>
        [JetBrains.Annotations.PublicAPI]
        public float ReceiveProgress
        {
            get
            {
                int total = chunks[0]._GetTotal();
                if (total < 1 || total > chunks.Length) return 1f;
                return (float)ReceivedCount(chunks[0]._GetShareId(), total) / total;
            }
        }

        [JetBrains.Annotations.PublicAPI]
        public bool IsDecoding => reader.IsDecoding;

        [JetBrains.Annotations.PublicAPI]
        public float DecodeProgress => reader.Progress;

        private int SentCount()
        {
            int count = 0;
            for (int i = 0; i < _sendingTotal; i++)
                if (_sent[i]) count++;
            return count;
        }

        private int ReceivedCount(int shareId, int total)
        {
            int count = 0;
            int end = Mathf.Min(total, chunks.Length);
            for (int i = 0; i < end; i++)
                if (chunks[i]._GetShareId() == shareId && chunks[i]._GetIndex() == i) count++;
            return count;
        }

        /// <remarks>Called by TV_RecordingChunk.</remarks>
        internal void _OnChunkSent(int index)
        {
            if (index < 0 || index >= _sendingTotal) return;
            _sent[index] = true;
            if (index + 1 < _sendingTotal && !_sent[index + 1]) chunks[index + 1]._Serialize();
        }

        /// <summary>
        /// Someone else owns a chunk the local player was sending: its owner refused to hand it over, as the controls were
        /// locked meanwhile, or another share took it. The rest won't send, so the share stops.
        /// </summary>
        /// <remarks>Called by TV_RecordingChunk.</remarks>
        internal void _OnChunkTakenOver()
        {
            if (!IsSending) return;
            _sendingTotal = 0;
            controls._OnShareFailed();
        }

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
            _sendingShareId = shareId;
            _sendingTotal = total;
            _sent = new bool[total];
            for (int i = 0; i < total; i++)
            {
                int start = i * chunkBytes;
                int length = Mathf.Min(chunkBytes, data.Length - start);
                var piece = new byte[length];
                Array.Copy(data, start, piece, 0, length);
                chunks[i]._Set(piece, shareId, i, total);
            }

            // One chunk at a time: each sends the next once it's out, so a share doesn't clog the network by itself.
            chunks[0]._Serialize();

            // Everyone plays the decoded bytes, so the sender does too, when they're at the table.
            if (controls._IsNear()) Decode(data, shareId);
            return shareId;
        }

        /// <summary>The local player came to the table, so a share that arrived meanwhile is decoded now.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _OnNear() => _OnChunkReceived();

        /// <remarks>Called by TV_RecordingChunk.</remarks>
        internal void _OnChunkReceived()
        {
            controls._OnShareProgress();
            if (!controls._IsNear()) return; // Put together and decoded when they come to the table.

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
            _decodingData = data;
            _hasDecoded = false;
            reader.StartDecode(data, this, nameof(_OnDecoded));
        }

        /// <remarks>Public due to TV_CompactReader's listener event. Don't call this.</remarks>
        public void _OnDecoded()
        {
            _decodedShareId = _decodingShareId;
            _decodedData = _decodingData;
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
