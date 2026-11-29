using JetBrains.Annotations;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    public partial class TV_SavedRecordings
    {
        /// <summary>Whether the local player's saved data has loaded, so their list can be written.</summary>
        [PublicAPI]
        public bool IsReady => _restored;

        /// <summary>Whether something is being saved or loaded right now.</summary>
        [PublicAPI]
        public bool IsBusy => _encodingAction != _ACTION_NONE || reader.IsDecoding;

        /// <summary>What the last save, load, copy or delete did, or why it didn't.</summary>
        [PublicAPI]
        public string Status => _status;

        /// <summary>How many recordings a player has saved. Recordings are numbered newest first.</summary>
        [PublicAPI]
        public int RecordingCount(VRCPlayerApi player)
        {
            ListFor(player);
            return _entryCount;
        }

        /// <summary>One of a player's recordings, in the compact format. Empty if there's no such recording.</summary>
        [PublicAPI]
        public byte[] GetRecording(VRCPlayerApi player, int index)
        {
            ListFor(player);
            return index >= 0 && index < _entryCount ? EntryData(index) : new byte[0];
        }

        /// <summary>When one of a player's recordings started, from its header.</summary>
        [PublicAPI]
        public System.DateTime GetStartUtc(VRCPlayerApi player, int index)
        {
            ListFor(player);
            return new System.DateTime(index >= 0 && index < _entryCount ? _entryTicks[index] : 0L, System.DateTimeKind.Utc);
        }

        /// <summary>How long one of a player's recordings is, in seconds. 0 for one saved before the format had it.</summary>
        [PublicAPI]
        public float GetLength(VRCPlayerApi player, int index)
        {
            ListFor(player);
            return index >= 0 && index < _entryCount ? _entrySeconds[index] : 0f;
        }

        /// <summary>Who recorded one of a player's recordings. Empty for one saved before the format had it.</summary>
        [PublicAPI]
        public string GetRecordedBy(VRCPlayerApi player, int index)
        {
            ListFor(player);
            return index >= 0 && index < _entryCount ? _entryRecordedBy[index] : "";
        }

        /// <summary>How many bytes the local player's recordings use, with the list's few bytes of bookkeeping.</summary>
        [PublicAPI]
        public int UsedBytes => UsedBytes_Internal();

        /// <summary>How many bytes recordings may use in all: player data's budget, plus player objects' when the world has a store.</summary>
        [PublicAPI]
        public int BudgetBytes => BudgetBytes_Internal();

        /// <summary>Saves what's on the table, the preview trimmed or the shared recording, as a new recording.</summary>
        [PublicAPI]
        public bool SaveTable() => EncodeTable(_ACTION_SAVE);

        /// <summary>Adds a compact recording to the local player's list, if it fits in the budget.</summary>
        [PublicAPI]
        public bool SaveRecording(byte[] data) => SaveRecording_Internal(data);

        /// <summary>Deletes one of the local player's recordings straight away, without asking.</summary>
        [PublicAPI]
        public bool Delete(int index) => Delete_Internal(index);

        /// <summary>Copies one of a player's recordings to the local player's list, if it fits.</summary>
        [PublicAPI]
        public bool Copy(VRCPlayerApi from, int index) => Copy_Internal(from, index);

        /// <summary>Opens one of a player's recordings in the local preview, once it's decoded.</summary>
        [PublicAPI]
        public bool Load(VRCPlayerApi owner, int index) => Load_Internal(owner, index);
    }
}
