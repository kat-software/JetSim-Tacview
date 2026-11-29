using System;
using System.Globalization;
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Saves recordings in the compact format to persistence slots, within a storage budget, and loads them back onto the
    /// table. Slots are in player data, and in player objects when the world has TV_RecordingSlots.
    /// </summary>
    /// <remarks>
    /// Saving takes what's on the table: the preview, trimmed, or the shared recording. Loading a slot opens it in the
    /// preview, so trimming a saved recording is loading it, trimming it and saving it again. Everyone can read
    /// everyone's slots, so any player can load or copy another's while they're in the instance.
    /// </remarks>
    [Singleton]
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Saved Recordings")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class TV_SavedRecordings : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponent] private TV_CompactReader reader;
        /// <summary>How many TV_RecordingSlots the player object prefab has. Counted on build.</summary>
        [SerializeField, HideInInspector] private int playerObjectSlots;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("The controls of the table that saved recordings are taken from and loaded onto.")]
        [SerializeField] private TV_PlaybackControls controls;

        [Header("Storage")]
        [Tooltip("How many recordings player data holds, as long as they fit in its budget.")]
        [SerializeField] private int playerDataSlots = 4;
        [Tooltip("How many bytes of player data recordings may use, of the 100,000 each player has in this world. The rest is left for whatever else the world saves.")]
        [SerializeField] private int maxPlayerDataBytes = 51200;
        [Tooltip("How many bytes of player object data recordings may use, of the 100,000 each player has. Needs TV_RecordingSlots in the player object prefab.")]
        [SerializeField] private int maxPlayerObjectBytes;

        [Header("UI (all optional)")]
        [Tooltip("Whose recordings are shown: yours or another player's.")]
        [SerializeField] private TextMeshProUGUI ownerText;
        [Tooltip("The selected slot: what's in it, or that it's free.")]
        [SerializeField] private TextMeshProUGUI slotText;
        [Tooltip("How much of the storage budget your recordings use.")]
        [SerializeField] private TextMeshProUGUI storageText;
        [Tooltip("What the last save, load, copy or clear did, or why it didn't.")]
        [SerializeField] private TextMeshProUGUI statusText;
        [Tooltip("Saves what's on the table to your selected slot. Point its On Click at _Save.")]
        [SerializeField] private Selectable saveButton;
        [Tooltip("Opens the selected slot in the preview. Point its On Click at _Load.")]
        [SerializeField] private Selectable loadButton;
        [Tooltip("Frees your selected slot. Point its On Click at _Clear.")]
        [SerializeField] private Selectable clearButton;
        [Tooltip("Copies another player's selected slot into your first free one. Point its On Click at _Copy.")]
        [SerializeField] private Selectable copyButton;

        /// <summary>Each store's size per player, from HappyRobot's VRChat Data Sizes Calculator.</summary>
        public const int _STORE_LIMIT = 100000;
        private const string _KEY_PREFIX = "JetSimTacview-Recording-";

        private VRCPlayerApi _localPlayer;
        private bool _restored; // The local player's player data has loaded, so it's safe to write.
        private int _browsedId = -1; // The player whose slots are shown, by player ID, or -1 for the local player.
        private int _selected;
        private int _savingSlot = -1; // The slot waiting for the table's recording to be encoded.
        private byte[] _loadingData = new byte[0];
        private string _status = "";

        // Every player's player object slots, as they register once their owner's data has loaded.
        private TV_RecordingSlot[] _slots = new TV_RecordingSlot[0];
        private int[] _slotOwners = new int[0]; // Player IDs.
        private int[] _slotIndices = new int[0];
        private int _slotCount;

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

#if UNITY_EDITOR
        private void OnValidate()
        {
            playerDataSlots = Mathf.Max(0, playerDataSlots);
            maxPlayerDataBytes = Mathf.Clamp(maxPlayerDataBytes, 0, _STORE_LIMIT);
            maxPlayerObjectBytes = Mathf.Clamp(maxPlayerObjectBytes, 0, _STORE_LIMIT);
        }
#endif

        #endregion // FIELD VALIDATION

        ////////////////

        #region UNITY

        private void Start()
        {
            _localPlayer = Networking.LocalPlayer;
            UpdateUI();
        }

        #endregion // UNITY

        #region VRC OVERRIDES

        public override void OnPlayerRestored(VRCPlayerApi player)
        {
            if (player.isLocal) _restored = true;
            UpdateUI();
        }

        public override void OnPlayerDataUpdated(VRCPlayerApi player, PlayerData.Info[] infos) => UpdateUI();

        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            // Their slots leave with them.
            if (Utilities.IsValid(player))
            {
                int id = player.playerId;
                if (id == _browsedId) _browsedId = -1;
                int kept = 0;
                for (int i = 0; i < _slotCount; i++)
                {
                    if (_slotOwners[i] == id) continue;
                    _slots[kept] = _slots[i];
                    _slotOwners[kept] = _slotOwners[i];
                    _slotIndices[kept] = _slotIndices[i];
                    kept++;
                }
                for (int i = kept; i < _slotCount; i++) _slots[i] = null;
                _slotCount = kept;
            }
            UpdateUI();
        }

        #endregion // VRC OVERRIDES

        #region SLOTS

        private int PlayerDataSlotCount() => maxPlayerDataBytes > 0 ? playerDataSlots : 0;

        private int PlayerObjectSlotCount() => maxPlayerObjectBytes > 0 ? playerObjectSlots : 0;

        private int SlotCount_Internal() => PlayerDataSlotCount() + PlayerObjectSlotCount();

        private bool IsPlayerObjectSlot_Internal(int slot) => slot >= PlayerDataSlotCount();

        private bool IsSlot(int slot) => slot >= 0 && slot < SlotCount_Internal();

        private static string Key(int slot) => _KEY_PREFIX + slot;

        /// <summary>A player's copy of a player object slot, or null before it has registered.</summary>
        private TV_RecordingSlot FindSlot(VRCPlayerApi player, int slot)
        {
            int id = player.playerId;
            int index = slot - PlayerDataSlotCount();
            for (int i = 0; i < _slotCount; i++)
                if (_slotOwners[i] == id && _slotIndices[i] == index) return _slots[i];
            return null;
        }

        /// <summary>A player's recording in a slot, or an empty array for a free slot or one that hasn't loaded yet.</summary>
        private byte[] GetData_Internal(VRCPlayerApi player, int slot)
        {
            if (!Utilities.IsValid(player) || !IsSlot(slot)) return new byte[0];
            if (!IsPlayerObjectSlot_Internal(slot))
            {
                if (PlayerData.TryGetBytes(player, Key(slot), out byte[] data) && data != null) return data;
                return new byte[0];
            }

            TV_RecordingSlot playerSlot = FindSlot(player, slot);
            if (!playerSlot || !playerSlot._IsRestored()) return new byte[0];
            return playerSlot._GetData();
        }

        /// <summary>How many bytes the local player's recordings use in one store.</summary>
        private int UsedBytes_Internal(bool playerObjects)
        {
            int used = 0;
            int count = SlotCount_Internal();
            for (int slot = 0; slot < count; slot++)
                if (IsPlayerObjectSlot_Internal(slot) == playerObjects) used += GetData_Internal(_localPlayer, slot).Length;
            return used;
        }

        private int BudgetBytes_Internal(bool playerObjects) => playerObjects ? maxPlayerObjectBytes : maxPlayerDataBytes;

        /// <summary>The most a recording saved to one of the local player's slots can be: its store's free space plus what's in the slot now.</summary>
        private int SpaceFor_Internal(int slot)
        {
            if (!IsSlot(slot)) return 0;
            bool playerObjects = IsPlayerObjectSlot_Internal(slot);
            return BudgetBytes_Internal(playerObjects) - UsedBytes_Internal(playerObjects) + GetData_Internal(_localPlayer, slot).Length;
        }

        /// <summary>Writes the local player's slot. Player data sends the player's whole player data to everyone, so save only when asked.</summary>
        private bool Write(int slot, byte[] data)
        {
            if (!_restored || !IsSlot(slot)) return false;
            if (!IsPlayerObjectSlot_Internal(slot))
            {
                PlayerData.SetBytes(Key(slot), data);
                return true;
            }
            TV_RecordingSlot playerSlot = FindSlot(_localPlayer, slot);
            return playerSlot && playerSlot._Write(data);
        }

        #endregion // SLOTS

        #region ACTIONS

        /// <summary>
        /// Saves what's on the table to one of the local player's slots: the preview, trimmed, or the shared recording.
        /// Encoding the preview takes a few frames. Returns false if it can't start.
        /// </summary>
        private bool SaveTable_Internal(int slot)
        {
            if (!_restored || !IsSlot(slot) || _savingSlot >= 0 || !controls._CanEncodeTable()) return false;
            _savingSlot = slot;
            SetStatus("Getting the recording ready to save…");
            if (controls._StartTableEncode(this, nameof(_OnTableEncoded))) return true;
            _savingSlot = -1;
            SetStatus("");
            return false;
        }

        /// <remarks>Public due to TV_PlaybackControls' listener event. Don't call this.</remarks>
        public void _OnTableEncoded()
        {
            int slot = _savingSlot;
            _savingSlot = -1;
            SaveRecording_Internal(slot, controls._GetTableEncoded());
        }

        /// <summary>Saves a compact recording to one of the local player's slots, if it fits in the budget.</summary>
        private bool SaveRecording_Internal(int slot, byte[] data)
        {
            if (!IsSlot(slot) || data == null || data.Length == 0) return false;
            if (!_restored)
            {
                SetStatus("Your saved data hasn't loaded yet.");
                return false;
            }
            int space = SpaceFor_Internal(slot);
            if (data.Length > space)
            {
                SetStatus("Too big to save here: " + Kilobytes(data.Length) + ", with " + Kilobytes(space) + " free. Trim it shorter, or clear another slot.");
                return false;
            }
            if (!Write(slot, data))
            {
                SetStatus("Couldn't save to slot " + (slot + 1) + ".");
                return false;
            }
            SetStatus("Saved to slot " + (slot + 1) + ": " + Kilobytes(data.Length) + ".");
            return true;
        }

        /// <summary>Frees one of the local player's slots. Keys can't be deleted, so it holds an empty array.</summary>
        private bool Clear_Internal(int slot)
        {
            if (!Write(slot, new byte[0])) return false;
            SetStatus("Cleared slot " + (slot + 1) + ".");
            return true;
        }

        /// <summary>Copies a player's slot into one of the local player's, byte for byte. It costs what the original does.</summary>
        private bool Copy_Internal(VRCPlayerApi from, int fromSlot, int toSlot)
        {
            byte[] data = GetData_Internal(from, fromSlot);
            if (data.Length == 0) return false;
            return SaveRecording_Internal(toSlot, data);
        }

        /// <summary>Decodes a player's slot, then opens it in the preview, where it can be trimmed, shared, exported or saved again.</summary>
        private bool Load_Internal(VRCPlayerApi owner, int slot)
        {
            byte[] data = GetData_Internal(owner, slot);
            if (data.Length == 0 || reader.IsDecoding) return false;
            _loadingData = data;
            SetStatus("Loading slot " + (slot + 1) + "…");
            reader.StartDecode(data, this, nameof(_OnLoaded));
            return true;
        }

        /// <remarks>Public due to TV_CompactReader's listener event. Don't call this.</remarks>
        public void _OnLoaded()
        {
            if (!reader.HasRecording)
            {
                SetStatus("Couldn't read that recording.");
                return;
            }
            controls._OpenDecodedPreview(reader, _loadingData);
            SetStatus("");
        }

        /// <summary>Reads only a slot's header, into PeekedStartUtc, PeekedLength and PeekedRecordedBy. False for a free slot, or while loading.</summary>
        private bool Peek_Internal(VRCPlayerApi owner, int slot)
        {
            byte[] data = GetData_Internal(owner, slot);
            return data.Length > 0 && reader.Peek(data);
        }

        #endregion // ACTIONS

        #region UI

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _PreviousSlot() => SelectSlot(_selected - 1);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _NextSlot() => SelectSlot(_selected + 1);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _PreviousOwner() => BrowseNext(-1);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _NextOwner() => BrowseNext(1);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Save()
        {
            if (Browsed().isLocal) SaveTable_Internal(_selected);
        }
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Load() => Load_Internal(Browsed(), _selected);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Clear()
        {
            if (Browsed().isLocal) Clear_Internal(_selected);
        }
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Copy()
        {
            VRCPlayerApi from = Browsed();
            if (from.isLocal) return;
            int target = FirstFreeSlot();
            if (target < 0)
            {
                SetStatus("Your slots are all in use. Clear one first.");
                return;
            }
            Copy_Internal(from, _selected, target);
        }

        private void SelectSlot(int slot)
        {
            int count = SlotCount_Internal();
            if (count == 0) return;
            _selected = (slot % count + count) % count;
            UpdateUI();
        }

        /// <summary>Steps through the players in the instance, starting from the local player.</summary>
        private void BrowseNext(int step)
        {
            VRCPlayerApi[] players = new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];
            VRCPlayerApi.GetPlayers(players);
            int count = players.Length;
            if (count == 0) return;
            int current = 0;
            for (int i = 0; i < count; i++)
                if (Utilities.IsValid(players[i]) && players[i].playerId == Browsed().playerId) current = i;
            VRCPlayerApi next = players[((current + step) % count + count) % count];
            _browsedId = !Utilities.IsValid(next) || next.isLocal ? -1 : next.playerId;
            UpdateUI();
        }

        private VRCPlayerApi Browsed()
        {
            if (_browsedId < 0) return _localPlayer;
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(_browsedId);
            return Utilities.IsValid(player) ? player : _localPlayer;
        }

        private int FirstFreeSlot()
        {
            int count = SlotCount_Internal();
            for (int slot = 0; slot < count; slot++)
                if (GetData_Internal(_localPlayer, slot).Length == 0) return slot;
            return -1;
        }

        private void SetStatus(string status)
        {
            _status = status;
            UpdateUI();
        }

        private void UpdateUI()
        {
            if (!Utilities.IsValid(_localPlayer)) return;
            VRCPlayerApi owner = Browsed();
            bool mine = owner.isLocal;
            int count = SlotCount_Internal();
            if (_selected >= count) _selected = 0;
            bool used = count > 0 && GetData_Internal(owner, _selected).Length > 0;
            bool busy = _savingSlot >= 0 || reader.IsDecoding;

            if (ownerText) ownerText.text = mine ? "Your recordings" : owner.displayName + "'s recordings";
            if (slotText) slotText.text = count == 0 ? "No save slots." : SlotDescription(owner, _selected);
            if (storageText) storageText.text = StorageDescription();
            if (statusText) statusText.text = _status;
            if (saveButton) saveButton.interactable = mine && _restored && count > 0 && !busy && controls._CanEncodeTable();
            if (loadButton) loadButton.interactable = used && !busy;
            if (clearButton) clearButton.interactable = mine && _restored && used && !busy;
            if (copyButton) copyButton.interactable = !mine && _restored && used && !busy;
        }

        private string SlotDescription(VRCPlayerApi owner, int slot)
        {
            string name = "Slot " + (slot + 1) + " of " + SlotCount_Internal() + (IsPlayerObjectSlot_Internal(slot) ? " (player object)" : "");
            byte[] data = GetData_Internal(owner, slot);
            if (data.Length == 0) return name + "\nFree";
            if (!reader.Peek(data)) return name + "\n" + Kilobytes(data.Length);

            float length = reader.PeekedLength;
            string recordedBy = reader.PeekedRecordedBy;
            string when = reader.PeekedStartUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
            string line = when;
            if (length > 0f) line += ", " + Mathf.FloorToInt(length / 60f) + ":" + (Mathf.FloorToInt(length) % 60).ToString("00");
            line += ", " + Kilobytes(data.Length);
            return name + "\n" + line + (recordedBy != "" ? "\nRecorded by " + recordedBy : "");
        }

        private string StorageDescription()
        {
            string text = "";
            if (PlayerDataSlotCount() > 0) text = "Player data: " + Kilobytes(UsedBytes_Internal(false)) + " of " + Kilobytes(maxPlayerDataBytes);
            if (PlayerObjectSlotCount() > 0) text += (text != "" ? "\n" : "") + "Player objects: " + Kilobytes(UsedBytes_Internal(true)) + " of " + Kilobytes(maxPlayerObjectBytes);
            return text;
        }

        private static string Kilobytes(int bytes) => (bytes / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KB";

        #endregion // UI

        #region CALLBACKS

        /// <remarks>Called by TV_RecordingSlot when a player's slot changes.</remarks>
        internal void _OnSlotsChanged() => UpdateUI();

        /// <summary>A player's player object slot, once their data has loaded. A copy registering again replaces its entry.</summary>
        /// <remarks>Called by TV_RecordingSlot.</remarks>
        internal void _RegisterSlot(TV_RecordingSlot recordingSlot, int playerId, int index)
        {
            int at = _slotCount;
            for (int i = 0; i < _slotCount; i++)
                if (_slotOwners[i] == playerId && _slotIndices[i] == index) at = i;
            if (at == _slotCount)
            {
                if (_slotCount == _slots.Length)
                {
                    int capacity = Mathf.Max(8, _slots.Length * 2);
                    var slots = new TV_RecordingSlot[capacity];
                    var owners = new int[capacity];
                    var indices = new int[capacity];
                    Array.Copy(_slots, slots, _slotCount);
                    Array.Copy(_slotOwners, owners, _slotCount);
                    Array.Copy(_slotIndices, indices, _slotCount);
                    _slots = slots;
                    _slotOwners = owners;
                    _slotIndices = indices;
                }
                _slotCount++;
            }
            _slots[at] = recordingSlot;
            _slotOwners[at] = playerId;
            _slotIndices[at] = index;
            UpdateUI();
        }

        /// <remarks>Called by TV_PlaybackControls when what's on the table changes.</remarks>
        internal void _OnTableChanged() => UpdateUI();

        #endregion // CALLBACKS
    }
}
