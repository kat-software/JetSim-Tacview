using JetBrains.Annotations;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    public partial class TV_SavedRecordings
    {
        /// <summary>How many save slots each player has: player data's first, then player objects'.</summary>
        [PublicAPI]
        public int SlotCount => SlotCount_Internal();

        /// <summary>Whether the local player's saved data has loaded, so their slots can be written.</summary>
        [PublicAPI]
        public bool IsReady => _restored;

        /// <summary>Whether something is being saved or loaded right now.</summary>
        [PublicAPI]
        public bool IsBusy => _savingSlot >= 0 || reader.IsDecoding;

        /// <summary>What the last save, load, copy or clear did, or why it didn't.</summary>
        [PublicAPI]
        public string Status => _status;

        [PublicAPI]
        public bool IsPlayerObjectSlot(int slot) => IsPlayerObjectSlot_Internal(slot);

        /// <summary>A player's recording in a slot, in the compact format. Empty for a free slot, or one that hasn't loaded.</summary>
        [PublicAPI]
        public byte[] GetRecording(VRCPlayerApi player, int slot) => GetData_Internal(player, slot);

        [PublicAPI]
        public bool HasRecording(VRCPlayerApi player, int slot) => GetData_Internal(player, slot).Length > 0;

        /// <summary>How many bytes the local player's recordings use, in player objects or in player data.</summary>
        [PublicAPI]
        public int UsedBytes(bool playerObjects) => UsedBytes_Internal(playerObjects);

        /// <summary>How many bytes recordings may use, in player objects or in player data.</summary>
        [PublicAPI]
        public int BudgetBytes(bool playerObjects) => BudgetBytes_Internal(playerObjects);

        /// <summary>The largest recording that fits in one of the local player's slots, counting what it holds now.</summary>
        [PublicAPI]
        public int SpaceFor(int slot) => SpaceFor_Internal(slot);

        /// <summary>Saves what's on the table, the preview trimmed or the shared recording, to one of the local player's slots.</summary>
        [PublicAPI]
        public bool SaveTable(int slot) => SaveTable_Internal(slot);

        /// <summary>Saves a compact recording to one of the local player's slots, if it fits in the budget.</summary>
        [PublicAPI]
        public bool SaveRecording(int slot, byte[] data) => SaveRecording_Internal(slot, data);

        /// <summary>Frees one of the local player's slots.</summary>
        [PublicAPI]
        public bool Clear(int slot) => Clear_Internal(slot);

        /// <summary>Copies a player's slot into one of the local player's, if it fits.</summary>
        [PublicAPI]
        public bool Copy(VRCPlayerApi from, int fromSlot, int toSlot) => Copy_Internal(from, fromSlot, toSlot);

        /// <summary>Opens a player's slot in the local preview, once it's decoded.</summary>
        [PublicAPI]
        public bool Load(VRCPlayerApi owner, int slot) => Load_Internal(owner, slot);

        /// <summary>Reads a slot's header alone, for PeekedStartUtc, PeekedLength and PeekedRecordedBy.</summary>
        [PublicAPI]
        public bool Peek(VRCPlayerApi owner, int slot) => Peek_Internal(owner, slot);

        [PublicAPI]
        public System.DateTime PeekedStartUtc => reader.PeekedStartUtc;

        /// <summary>Seconds. 0 for a recording saved before the format had it.</summary>
        [PublicAPI]
        public float PeekedLength => reader.PeekedLength;

        [PublicAPI]
        public string PeekedRecordedBy => reader.PeekedRecordedBy;
    }
}
