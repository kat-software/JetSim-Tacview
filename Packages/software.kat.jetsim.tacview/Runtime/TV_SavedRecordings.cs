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
    /// Saves recordings in the compact format to a list in persistence, within a storage budget, and loads them back onto
    /// the table. The list lives in player data, and in a player object too when the world has a TV_RecordingStore.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Saving takes what's on the table: the preview, trimmed, or the shared recording. Loading opens a recording in the
    /// preview, where it can be trimmed and saved again, as a new one or over the one it came from. Everyone can read
    /// everyone's saved recordings, so any player can load or copy another's while they're in the instance.
    /// </para>
    /// <para>
    /// Each store holds one array, since player data keys can't be deleted: "JSTL", a version byte, then for each
    /// recording its length as 4 bytes, lowest first, and its compact bytes. An empty array is an empty list.
    /// </para>
    /// </remarks>
    [Singleton]
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Saved Recordings")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class TV_SavedRecordings : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector, GetComponent] private TV_CompactReader reader;
        /// <summary>Whether the player object prefab has a TV_RecordingStore. Set on build.</summary>
        [SerializeField, HideInInspector] private bool hasPlayerObjectStore;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("The controls of the table that saved recordings are taken from and loaded onto.")]
        [SerializeField] private TV_PlaybackControls controls;

        [Header("Storage")]
        [Tooltip("How many bytes of player data recordings may use, of the 100,000 each player has in this world. The rest is left for whatever else the world saves.")]
        [SerializeField] private int maxPlayerDataBytes = 50000;
        [Tooltip("How many bytes of player object data recordings may use, of the 100,000 each player has. Needs a TV_RecordingStore in the player object prefab.")]
        [SerializeField] private int maxPlayerObjectBytes;

        [Header("List (optional)")]
        [Tooltip("The scroll view's content, which the rows go in, such as one with a Vertical Layout Group.")]
        [SerializeField] private RectTransform listContent;
        [Tooltip("Copied for each recording. An inactive object with a TV_SavedRecordingRow whose button calls its _Select.")]
        [SerializeField] private TV_SavedRecordingRow rowTemplate;

        [Header("UI (all optional)")]
        [Tooltip("Whose recordings are shown: yours or another player's.")]
        [SerializeField] private TextMeshProUGUI ownerText;
        [Tooltip("How much of the storage budget your recordings use.")]
        [SerializeField] private TextMeshProUGUI storageText;
        [Tooltip("What the last save, load, copy or delete did, or why it didn't.")]
        [SerializeField] private TextMeshProUGUI statusText;
        [Tooltip("Saves what's on the table as a new recording. Point its On Click at _SaveNew.")]
        [SerializeField] private Selectable saveButton;
        [Tooltip("Saves what's on the table over the recording of yours it was loaded from, after asking. Point its On Click at _Replace.")]
        [SerializeField] private Selectable replaceButton;
        [Tooltip("Opens the selected recording in the preview. Point its On Click at _Load.")]
        [SerializeField] private Selectable loadButton;
        [Tooltip("Deletes your selected recording, after asking. Point its On Click at _Delete.")]
        [SerializeField] private Selectable deleteButton;
        [Tooltip("Copies another player's selected recording to your list. Point its On Click at _Copy.")]
        [SerializeField] private Selectable copyButton;

        [Header("Confirmation (optional)")]
        [Tooltip("Shown to ask before deleting or replacing a recording. Without it, those happen straight away.")]
        [SerializeField] private GameObject modalRoot;
        [Tooltip("The question.")]
        [SerializeField] private TextMeshProUGUI modalText;
        [Tooltip("The confirm button's label, such as Delete or Replace. Point the confirm button's On Click at _ModalConfirm, and the cancel button's at _ModalCancel.")]
        [SerializeField] private TextMeshProUGUI modalConfirmText;

        /// <summary>Each store's size per player, from HappyRobot's VRChat Data Sizes Calculator.</summary>
        public const int _STORE_LIMIT = 100000;
        private const string _KEY = "JetSimTacview-Recordings";
        private const int _HEADER = 5; // "JSTL" and the version.
        private const byte _LIST_VERSION = 1;
        private const int _ACTION_NONE = 0;
        private const int _ACTION_SAVE = 1;
        private const int _ACTION_REPLACE = 2;
        private const int _ACTION_DELETE = 3;

        private VRCPlayerApi _localPlayer;
        private bool _restored; // The local player's player data has loaded, so it's safe to write.
        private int _browsedId = -1; // The player whose recordings are shown, by player ID, or -1 for the local player.
        private int _selected = -1; // In the shown list, newest first.
        private int _encodingAction; // What the table's recording is being encoded for.
        private int _modalAction;
        private byte[] _loadingData = new byte[0];
        private bool _loadingOwn;
        private int _loadingStore = -1;
        private int _loadingOrdinal = -1;
        private int _loadedStore = -1; // The local player's recording the preview was loaded from, by store and place in it.
        private int _loadedOrdinal = -1;
        private string _status = "";

        // One player's recordings, newest first, read from their two stores.
        private int _listOwnerId = -2;
        private int _entryCount;
        private byte[] _listPlayerData = new byte[0];
        private byte[] _listPlayerObject = new byte[0];
        private int[] _entryStores = new int[0]; // 0 for player data, 1 for the player object.
        private int[] _entryOrdinals = new int[0]; // Its place in its store.
        private int[] _entryOffsets = new int[0]; // Where its compact bytes start.
        private int[] _entryLengths = new int[0];
        private long[] _entryTicks = new long[0]; // Its start, as UTC ticks.
        private float[] _entrySeconds = new float[0];
        private string[] _entryRecordedBy = new string[0];

        private TV_SavedRecordingRow[] _rows = new TV_SavedRecordingRow[0];

        // Every player's TV_RecordingStore, as they register once their owner's data has loaded.
        private TV_RecordingStore[] _stores = new TV_RecordingStore[0];
        private int[] _storeOwners = new int[0];
        private int _storeCount;

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

#if UNITY_EDITOR
        private void OnValidate()
        {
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
            if (modalRoot) modalRoot.SetActive(false);
            RefreshList();
        }

        #endregion // UNITY

        #region VRC OVERRIDES

        public override void OnPlayerRestored(VRCPlayerApi player)
        {
            if (player.isLocal) _restored = true;
            _listOwnerId = -2;
            RefreshList();
        }

        public override void OnPlayerDataUpdated(VRCPlayerApi player, PlayerData.Info[] infos)
        {
            _listOwnerId = -2;
            RefreshList();
        }

        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            // Their recordings leave with them.
            if (Utilities.IsValid(player))
            {
                int id = player.playerId;
                if (id == _browsedId) _browsedId = -1;
                int kept = 0;
                for (int i = 0; i < _storeCount; i++)
                {
                    if (_storeOwners[i] == id) continue;
                    _stores[kept] = _stores[i];
                    _storeOwners[kept] = _storeOwners[i];
                    kept++;
                }
                for (int i = kept; i < _storeCount; i++) _stores[i] = null;
                _storeCount = kept;
            }
            _listOwnerId = -2;
            RefreshList();
        }

        #endregion // VRC OVERRIDES

        #region STORES

        private bool HasPlayerObjects() => hasPlayerObjectStore && maxPlayerObjectBytes > 0;

        private int BudgetBytes_Internal() => maxPlayerDataBytes + (HasPlayerObjects() ? maxPlayerObjectBytes : 0);

        private TV_RecordingStore FindStore(VRCPlayerApi player)
        {
            int id = player.playerId;
            for (int i = 0; i < _storeCount; i++)
                if (_storeOwners[i] == id) return _stores[i];
            return null;
        }

        /// <summary>A player's list in one store, or an empty array before it has loaded.</summary>
        private byte[] StoreData(VRCPlayerApi player, int store)
        {
            if (!Utilities.IsValid(player)) return new byte[0];
            if (store == 0)
            {
                if (PlayerData.TryGetBytes(player, _KEY, out byte[] data) && data != null) return data;
                return new byte[0];
            }
            if (!HasPlayerObjects()) return new byte[0];
            TV_RecordingStore playerStore = FindStore(player);
            if (!playerStore || !playerStore._IsRestored()) return new byte[0];
            return playerStore._GetData();
        }

        private int StoreBudget(int store) => store == 0 ? maxPlayerDataBytes : HasPlayerObjects() ? maxPlayerObjectBytes : 0;

        /// <summary>Writes the local player's list in one store. Player data sends the player's whole player data to everyone.</summary>
        private bool WriteStore(int store, byte[] data)
        {
            if (!_restored) return false;
            if (store == 0)
            {
                PlayerData.SetBytes(_KEY, data);
                return true;
            }
            TV_RecordingStore playerStore = FindStore(_localPlayer);
            return playerStore && playerStore._Write(data);
        }

        private int UsedBytes_Internal() => StoreData(_localPlayer, 0).Length + StoreData(_localPlayer, 1).Length;

        #endregion // STORES

        #region LIST FORMAT

        private static bool IsList(byte[] data) => data.Length >= _HEADER && data[0] == 74 && data[1] == 83 && data[2] == 84 && data[3] == 76; // "JSTL"

        private static int ReadLength(byte[] data, int at) => data[at] | data[at + 1] << 8 | data[at + 2] << 16 | data[at + 3] << 24;

        private static void WriteLength(byte[] data, int at, int length)
        {
            data[at] = (byte)(length & 0xFF);
            data[at + 1] = (byte)((length >> 8) & 0xFF);
            data[at + 2] = (byte)((length >> 16) & 0xFF);
            data[at + 3] = (byte)((length >> 24) & 0xFF);
        }

        /// <summary>Where a recording's length field is in a list, or -1.</summary>
        private static int FieldOf(byte[] data, int ordinal)
        {
            if (!IsList(data)) return -1;
            int at = _HEADER;
            for (int i = 0; at + 4 <= data.Length; i++)
            {
                if (i == ordinal) return at;
                at += 4 + ReadLength(data, at);
            }
            return -1;
        }

        /// <summary>How long a list is with a recording of this length added.</summary>
        private static int LengthWith(byte[] data, int recording) => (IsList(data) ? data.Length : _HEADER) + 4 + recording;

        private static byte[] Append(byte[] data, byte[] recording)
        {
            int start = IsList(data) ? data.Length : _HEADER;
            var list = new byte[start + 4 + recording.Length];
            if (IsList(data)) Array.Copy(data, list, data.Length);
            else
            {
                list[0] = 74;
                list[1] = 83;
                list[2] = 84;
                list[3] = 76;
                list[4] = _LIST_VERSION;
            }
            WriteLength(list, start, recording.Length);
            Array.Copy(recording, 0, list, start + 4, recording.Length);
            return list;
        }

        /// <summary>A list with one recording swapped for another, or taken out when the other is empty. An empty list is an empty array.</summary>
        private static byte[] Swap(byte[] data, int ordinal, byte[] recording)
        {
            int field = FieldOf(data, ordinal);
            if (field < 0) return data;
            int oldLength = ReadLength(data, field);
            int after = field + 4 + oldLength;
            bool removing = recording.Length == 0;
            int length = data.Length - (after - field) + (removing ? 0 : 4 + recording.Length);
            if (removing && length == _HEADER) return new byte[0];

            var list = new byte[length];
            Array.Copy(data, list, field);
            int at = field;
            if (!removing)
            {
                WriteLength(list, at, recording.Length);
                Array.Copy(recording, 0, list, at + 4, recording.Length);
                at += 4 + recording.Length;
            }
            Array.Copy(data, after, list, at, data.Length - after);
            return list;
        }

        /// <summary>Reads a player's two stores into the list, newest first, peeking at each recording's header.</summary>
        private void ReadList(VRCPlayerApi player)
        {
            _listOwnerId = Utilities.IsValid(player) ? player.playerId : -2;
            _listPlayerData = StoreData(player, 0);
            _listPlayerObject = StoreData(player, 1);
            _entryCount = 0;
            ReadStore(_listPlayerData, 0);
            ReadStore(_listPlayerObject, 1);

            // Newest first. Lists are short, so an insertion sort is plenty.
            for (int i = 1; i < _entryCount; i++)
                for (int j = i; j > 0 && _entryTicks[j] > _entryTicks[j - 1]; j--) SwapEntries(j, j - 1);
        }

        private void ReadStore(byte[] data, int store)
        {
            if (!IsList(data)) return;
            int at = _HEADER;
            for (int ordinal = 0; at + 4 <= data.Length; ordinal++)
            {
                int length = ReadLength(data, at);
                if (length < 0 || at + 4 + length > data.Length) return;
                GrowEntries(_entryCount + 1);
                int i = _entryCount++;
                _entryStores[i] = store;
                _entryOrdinals[i] = ordinal;
                _entryOffsets[i] = at + 4;
                _entryLengths[i] = length;
                bool peeked = reader.PeekAt(data, at + 4);
                _entryTicks[i] = peeked ? reader.PeekedStartUtc.Ticks : 0L;
                _entrySeconds[i] = peeked ? reader.PeekedLength : 0f;
                _entryRecordedBy[i] = peeked ? reader.PeekedRecordedBy : "";
                at += 4 + length;
            }
        }

        private void GrowEntries(int needed)
        {
            if (_entryStores.Length >= needed) return;
            int capacity = Mathf.Max(8, _entryStores.Length * 2);
            _entryStores = GrowInts(_entryStores, capacity);
            _entryOrdinals = GrowInts(_entryOrdinals, capacity);
            _entryOffsets = GrowInts(_entryOffsets, capacity);
            _entryLengths = GrowInts(_entryLengths, capacity);
            var ticks = new long[capacity];
            Array.Copy(_entryTicks, ticks, _entryTicks.Length);
            _entryTicks = ticks;
            var seconds = new float[capacity];
            Array.Copy(_entrySeconds, seconds, _entrySeconds.Length);
            _entrySeconds = seconds;
            var names = new string[capacity];
            Array.Copy(_entryRecordedBy, names, _entryRecordedBy.Length);
            _entryRecordedBy = names;
        }

        private static int[] GrowInts(int[] values, int capacity)
        {
            var grown = new int[capacity];
            Array.Copy(values, grown, values.Length);
            return grown;
        }

        private void SwapEntries(int a, int b)
        {
            int store = _entryStores[a];
            _entryStores[a] = _entryStores[b];
            _entryStores[b] = store;
            int ordinal = _entryOrdinals[a];
            _entryOrdinals[a] = _entryOrdinals[b];
            _entryOrdinals[b] = ordinal;
            int offset = _entryOffsets[a];
            _entryOffsets[a] = _entryOffsets[b];
            _entryOffsets[b] = offset;
            int length = _entryLengths[a];
            _entryLengths[a] = _entryLengths[b];
            _entryLengths[b] = length;
            long ticks = _entryTicks[a];
            _entryTicks[a] = _entryTicks[b];
            _entryTicks[b] = ticks;
            float seconds = _entrySeconds[a];
            _entrySeconds[a] = _entrySeconds[b];
            _entrySeconds[b] = seconds;
            string name = _entryRecordedBy[a];
            _entryRecordedBy[a] = _entryRecordedBy[b];
            _entryRecordedBy[b] = name;
        }

        /// <summary>Makes sure the list is this player's.</summary>
        private void ListFor(VRCPlayerApi player)
        {
            if (!Utilities.IsValid(player) || player.playerId != _listOwnerId) ReadList(player);
        }

        /// <summary>A recording's compact bytes, copied out of its list.</summary>
        private byte[] EntryData(int entry)
        {
            var data = new byte[_entryLengths[entry]];
            Array.Copy(_entryStores[entry] == 0 ? _listPlayerData : _listPlayerObject, _entryOffsets[entry], data, 0, data.Length);
            return data;
        }

        #endregion // LIST FORMAT

        #region ACTIONS

        /// <summary>Encodes what's on the table, then saves it as a new recording or over the one it was loaded from.</summary>
        private bool EncodeTable(int action)
        {
            if (!_restored || _encodingAction != _ACTION_NONE || !controls._CanEncodeTable()) return false;
            _encodingAction = action;
            SetStatus("Getting the recording ready to save…");
            if (controls._StartTableEncode(this, nameof(_OnTableEncoded))) return true;
            _encodingAction = _ACTION_NONE;
            SetStatus("");
            return false;
        }

        /// <remarks>Public due to TV_PlaybackControls' listener event. Don't call this.</remarks>
        public void _OnTableEncoded()
        {
            int action = _encodingAction;
            _encodingAction = _ACTION_NONE;
            byte[] data = controls._GetTableEncoded();
            if (action == _ACTION_REPLACE) ReplaceLoaded(data);
            else SaveRecording_Internal(data);
        }

        /// <summary>Adds a compact recording to the local player's list: to player data while it fits there, then to the player object.</summary>
        private bool SaveRecording_Internal(byte[] data)
        {
            if (data == null || data.Length == 0) return false;
            if (!_restored)
            {
                SetStatus("Your saved data hasn't loaded yet.");
                return false;
            }
            for (int store = 0; store < 2; store++)
            {
                byte[] list = StoreData(_localPlayer, store);
                if (LengthWith(list, data.Length) > StoreBudget(store)) continue;
                if (!WriteStore(store, Append(list, data))) continue;
                _listOwnerId = -2;
                SetStatus("Saved: " + Kilobytes(data.Length) + ".");
                RefreshList();
                return true;
            }
            SetStatus("Too big to save: " + Kilobytes(data.Length) + ", and the most room left is " + Kilobytes(LargestRoom()) + ". Trim it shorter, or delete a recording.");
            return false;
        }

        /// <summary>The biggest recording one of the local player's stores still has room for.</summary>
        private int LargestRoom()
        {
            int room = 0;
            for (int store = 0; store < 2; store++)
                room = Mathf.Max(room, StoreBudget(store) - LengthWith(StoreData(_localPlayer, store), 0));
            return Mathf.Max(0, room);
        }

        private void ReplaceLoaded(byte[] data)
        {
            if (_loadedStore < 0 || data == null || data.Length == 0) return;
            byte[] list = StoreData(_localPlayer, _loadedStore);
            if (FieldOf(list, _loadedOrdinal) < 0)
            {
                SetStatus("The recording it was loaded from is gone.");
                return;
            }
            byte[] replaced = Swap(list, _loadedOrdinal, data);
            if (replaced.Length > StoreBudget(_loadedStore))
            {
                SetStatus("Too big to replace it: " + Kilobytes(data.Length) + ". Trim it shorter.");
                return;
            }
            if (!WriteStore(_loadedStore, replaced)) return;
            _listOwnerId = -2;
            SetStatus("Replaced it: now " + Kilobytes(data.Length) + ".");
            RefreshList();
        }

        /// <summary>Deletes one of the local player's recordings, by its place in their list, newest first.</summary>
        private bool Delete_Internal(int index)
        {
            ListFor(_localPlayer);
            if (index < 0 || index >= _entryCount) return false;
            int store = _entryStores[index];
            int ordinal = _entryOrdinals[index];
            if (!WriteStore(store, Swap(StoreData(_localPlayer, store), ordinal, new byte[0]))) return false;

            // Later ones in that store moved up one.
            if (_loadedStore == store)
            {
                if (_loadedOrdinal == ordinal) _loadedStore = -1;
                else if (_loadedOrdinal > ordinal) _loadedOrdinal--;
            }
            _selected = -1;
            _listOwnerId = -2;
            SetStatus("Deleted it.");
            RefreshList();
            return true;
        }

        /// <summary>Copies a player's recording to the local player's list, byte for byte. It costs what the original does.</summary>
        private bool Copy_Internal(VRCPlayerApi from, int index)
        {
            ListFor(from);
            if (index < 0 || index >= _entryCount) return false;
            return SaveRecording_Internal(EntryData(index));
        }

        /// <summary>Decodes a player's recording, then opens it in the preview.</summary>
        private bool Load_Internal(VRCPlayerApi owner, int index)
        {
            ListFor(owner);
            if (index < 0 || index >= _entryCount || reader.IsDecoding) return false;
            _loadingData = EntryData(index);
            _loadingOwn = owner.isLocal;
            _loadingStore = _entryStores[index];
            _loadingOrdinal = _entryOrdinals[index];
            SetStatus("Loading the recording…");
            reader.StartDecode(_loadingData, this, nameof(_OnLoaded));
            return true;
        }

        /// <remarks>Public due to TV_CompactReader's listener event. Don't call this.</remarks>
        public void _OnLoaded()
        {
            _listOwnerId = -2; // Peeking waited while it decoded.
            if (!reader.HasRecording)
            {
                SetStatus("Couldn't read that recording.");
                RefreshList();
                return;
            }
            _loadedStore = _loadingOwn ? _loadingStore : -1;
            _loadedOrdinal = _loadingOrdinal;
            controls._OpenDecodedPreview(reader, _loadingData);
            SetStatus("");
            RefreshList();
        }

        /// <summary>Whether the preview shows one of the local player's own recordings, loaded from here, so it can be replaced.</summary>
        private bool CanReplace() => _restored && _loadedStore >= 0 && controls._IsPreviewingFrom(reader);

        #endregion // ACTIONS

        #region UI

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _PreviousOwner() => BrowseNext(-1);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _NextOwner() => BrowseNext(1);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SaveNew() => EncodeTable(_ACTION_SAVE);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Load()
        {
            if (_selected >= 0) Load_Internal(Browsed(), _selected);
        }
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Copy()
        {
            if (_selected >= 0 && !Browsed().isLocal) Copy_Internal(Browsed(), _selected);
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Delete()
        {
            if (_selected < 0 || !Browsed().isLocal) return;
            ListFor(_localPlayer);
            if (_selected >= _entryCount) return;
            Ask(_ACTION_DELETE, "Delete your recording from " + Describe(_selected) + "? It can't be brought back.", "Delete");
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Replace()
        {
            if (!CanReplace()) return;
            Ask(_ACTION_REPLACE, "Save the recording on the table over the one you loaded it from? The old one can't be brought back.", "Replace");
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _ModalConfirm()
        {
            int action = _modalAction;
            CloseModal();
            if (action == _ACTION_DELETE) Delete_Internal(_selected);
            else if (action == _ACTION_REPLACE) EncodeTable(_ACTION_REPLACE);
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _ModalCancel() => CloseModal();

        /// <summary>Asks before something that can't be undone. Without a modal, it goes ahead.</summary>
        private void Ask(int action, string question, string confirm)
        {
            _modalAction = action;
            if (!modalRoot)
            {
                _ModalConfirm();
                return;
            }
            if (modalText) modalText.text = question;
            if (modalConfirmText) modalConfirmText.text = confirm;
            modalRoot.SetActive(true);
        }

        private void CloseModal()
        {
            _modalAction = _ACTION_NONE;
            if (modalRoot) modalRoot.SetActive(false);
        }

        /// <remarks>Called by TV_SavedRecordingRow when its row is clicked.</remarks>
        internal void _SelectRow(int index)
        {
            _selected = index;
            ShowRows();
            UpdateButtons();
        }

        /// <summary>Steps through the players in the instance, starting from the local player.</summary>
        private void BrowseNext(int step)
        {
            var players = new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];
            VRCPlayerApi.GetPlayers(players);
            int count = players.Length;
            if (count == 0) return;
            int current = 0;
            for (int i = 0; i < count; i++)
                if (Utilities.IsValid(players[i]) && players[i].playerId == Browsed().playerId) current = i;
            VRCPlayerApi next = players[((current + step) % count + count) % count];
            _browsedId = !Utilities.IsValid(next) || next.isLocal ? -1 : next.playerId;
            _selected = -1;
            RefreshList();
        }

        private VRCPlayerApi Browsed()
        {
            if (_browsedId < 0) return _localPlayer;
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(_browsedId);
            return Utilities.IsValid(player) ? player : _localPlayer;
        }

        private void SetStatus(string status)
        {
            _status = status;
            if (statusText) statusText.text = status;
            UpdateButtons();
        }

        /// <summary>Reads the shown player's recordings again and redraws the list.</summary>
        private void RefreshList()
        {
            if (!Utilities.IsValid(_localPlayer)) return;
            if (reader.IsDecoding)
            {
                // Peeking waits for the reader; _OnLoaded refreshes.
                UpdateButtons();
                return;
            }
            VRCPlayerApi owner = Browsed();
            ReadList(owner);
            if (_selected >= _entryCount) _selected = -1;
            if (ownerText) ownerText.text = owner.isLocal ? "Your recordings" : owner.displayName + "'s recordings";
            if (storageText) storageText.text = "Saved: " + Kilobytes(UsedBytes_Internal()) + " of " + Kilobytes(BudgetBytes_Internal());
            ShowRows();
            UpdateButtons();
        }

        private void ShowRows()
        {
            if (!listContent || !rowTemplate) return;
            if (_rows.Length < _entryCount)
            {
                var rows = new TV_SavedRecordingRow[_entryCount];
                Array.Copy(_rows, rows, _rows.Length);
                for (int i = _rows.Length; i < _entryCount; i++)
                {
                    GameObject row = Instantiate(rowTemplate.gameObject, listContent, false);
                    rows[i] = row.GetComponent<TV_SavedRecordingRow>();
                }
                _rows = rows;
            }
            for (int i = 0; i < _rows.Length; i++)
            {
                bool shown = i < _entryCount;
                _rows[i].gameObject.SetActive(shown);
                if (shown) _rows[i]._Show(i, Describe(i) + (_entryRecordedBy[i] != "" ? "\nRecorded by " + _entryRecordedBy[i] : ""), i == _selected);
            }
        }

        private void UpdateButtons()
        {
            if (!Utilities.IsValid(_localPlayer)) return;
            bool mine = Browsed().isLocal;
            bool busy = _encodingAction != _ACTION_NONE || reader.IsDecoding;
            bool selected = _selected >= 0 && _selected < _entryCount;
            if (saveButton) saveButton.interactable = _restored && !busy && controls._CanEncodeTable();
            if (replaceButton) replaceButton.interactable = !busy && CanReplace();
            if (loadButton) loadButton.interactable = selected && !busy;
            if (deleteButton) deleteButton.interactable = mine && _restored && selected && !busy;
            if (copyButton) copyButton.interactable = !mine && _restored && selected && !busy;
        }

        /// <summary>When it started, how long it is, and its size.</summary>
        private string Describe(int entry)
        {
            string text = "";
            if (_entryTicks[entry] > 0L) text = new DateTime(_entryTicks[entry], DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) + ", ";
            float length = _entrySeconds[entry];
            if (length > 0f) text += Mathf.FloorToInt(length / 60f) + ":" + (Mathf.FloorToInt(length) % 60).ToString("00") + ", ";
            return text + Kilobytes(_entryLengths[entry]);
        }

        private static string Kilobytes(int bytes) => (bytes / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KB";

        #endregion // UI

        #region CALLBACKS

        /// <remarks>Called by TV_RecordingStore when a player's list changes.</remarks>
        internal void _OnStoreChanged()
        {
            _listOwnerId = -2;
            RefreshList();
        }

        /// <remarks>Called by TV_PlaybackControls when what's on the table changes.</remarks>
        internal void _OnTableChanged() => UpdateButtons();

        /// <summary>A player's TV_RecordingStore, once their data has loaded. A copy registering again replaces its entry.</summary>
        /// <remarks>Called by TV_RecordingStore.</remarks>
        internal void _RegisterStore(TV_RecordingStore recordingStore, int playerId)
        {
            int at = _storeCount;
            for (int i = 0; i < _storeCount; i++)
                if (_storeOwners[i] == playerId) at = i;
            if (at == _storeCount)
            {
                if (_storeCount == _stores.Length)
                {
                    int capacity = Mathf.Max(8, _stores.Length * 2);
                    var stores = new TV_RecordingStore[capacity];
                    var owners = new int[capacity];
                    Array.Copy(_stores, stores, _storeCount);
                    Array.Copy(_storeOwners, owners, _storeCount);
                    _stores = stores;
                    _storeOwners = owners;
                }
                _storeCount++;
            }
            _stores[at] = recordingStore;
            _storeOwners[at] = playerId;
            _OnStoreChanged();
        }

        #endregion // CALLBACKS
    }
}
