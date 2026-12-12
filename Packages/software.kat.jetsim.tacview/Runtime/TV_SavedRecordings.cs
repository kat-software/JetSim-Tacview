using System;
using System.Globalization;
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Saves recordings in the compact format to a named list in persistence, within a storage budget, and loads them
    /// back onto the table. The list lives in a player object, in a TV_RecordingStore.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Saving works like an image editor's. Save writes over the recording of yours that's loaded on the table. Save As
    /// names it, and asks before replacing one with the same name. Either takes what's on the table: the preview, trimmed,
    /// or the shared recording. Everyone can read everyone's saved recordings, so any player can load or copy another's
    /// while they're in the instance.
    /// </para>
    /// <para>
    /// A player's store holds one array: "JSTL", a version byte, then for each
    /// recording its name's UTF-8 byte count as 1 byte, the name, its length as 4 bytes, lowest first, and its compact
    /// bytes. An empty array is an empty list.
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
        [Tooltip("Decodes the selected recording to list its pilots, so the preview's own reader is left alone. A TV_CompactReader on another object. Optional.")]
        [SerializeField] private TV_CompactReader detailsReader;

        [Header("Storage")]
        [Tooltip("How many bytes of player object data recordings may use, of the 100,000 each player has in this world. The rest is left for whatever else the world saves there.")]
        [SerializeField] private int maxPlayerObjectBytes = 50000;

        [Header("List (optional)")]
        [Tooltip("The scroll view's content, which the rows go in, such as one with a Vertical Layout Group.")]
        [SerializeField] private RectTransform listContent;
        [Tooltip("Copied for each recording. An inactive object with a TV_SavedRecordingRow whose button calls its _Select.")]
        [SerializeField] private TV_SavedRecordingRow rowTemplate;
        [Tooltip("The sounds and haptics of the UI the list is in. Optional.")]
        [SerializeField] private TV_UIFeedback feedback;
        [Tooltip("About the selected recording: its name, who recorded it, when, how long, its size, and its pilots.")]
        [SerializeField] private TextMeshProUGUI detailsText;
        [Tooltip("From 0 to 1, shown while the details reader is decoding. Not interactable.")]
        [SerializeField] private Slider detailsProgress;

        [Header("Sorting (optional)")]
        [Tooltip("What the list is sorted by. Point its button's On Click at _SortMenu.")]
        [SerializeField] private TextMeshProUGUI sortText;
        [Tooltip("Which way. Point its button's On Click at _SortReverse.")]
        [SerializeField] private TextMeshProUGUI directionText;
        [Tooltip("What to sort by. Point its buttons at _SortByDate, _SortByName, _SortBySize, _SortByAuthor, _SortByDuration and _SortBySaved, and what's around it at _SortMenuClose.")]
        [SerializeField] private GameObject sortMenu;
        [Tooltip("The check mark of each, in that order.")]
        [SerializeField] private GameObject[] sortChecks = new GameObject[0];

        [Header("UI (all optional)")]
        [Tooltip("Whose recordings are shown: yours or another player's.")]
        [SerializeField] private TextMeshProUGUI ownerText;
        [Tooltip("How much of the storage budget your recordings use.")]
        [SerializeField] private TextMeshProUGUI storageText;
        [Tooltip("The storage text's colour with plenty of room.")]
        [SerializeField] private Color roomColor = Color.white;
        [Tooltip("From 60% full.")]
        [SerializeField] private Color gettingThereColor = new Color(1f, 0.85f, 0.35f, 1f);
        [Tooltip("From 80% full.")]
        [SerializeField] private Color fillingColor = new Color(1f, 0.6f, 0.24f, 1f);
        [Tooltip("From 95% full.")]
        [SerializeField] private Color nearlyFullColor = new Color(1f, 0.37f, 0.33f, 1f);
        [Tooltip("What the last save, load, copy or delete did, or why it didn't.")]
        [SerializeField] private TextMeshProUGUI statusText;
        [Tooltip("Saves over your recording that's loaded, or else asks for a name. Point its On Click at _Save.")]
        [SerializeField] private Selectable saveButton;
        [Tooltip("Asks for a name, then saves what's on the table. Point its On Click at _SaveAs.")]
        [SerializeField] private Selectable saveAsButton;
        [Tooltip("Opens the selected recording in the preview. Point its On Click at _Load.")]
        [SerializeField] private Selectable loadButton;
        [Tooltip("Deletes your selected recording, after asking. Point its On Click at _Delete.")]
        [SerializeField] private Selectable deleteButton;
        [Tooltip("Copies another player's selected recording to your list. Point its On Click at _Copy.")]
        [SerializeField] private Selectable copyButton;

        [Header("Save As (optional)")]
        [Tooltip("The window that asks for a name. Point its save button's On Click at _SaveAsConfirm, and its cancel button's at _SaveAsCancel. Without it, Save As uses a name made from the date.")]
        [SerializeField] private GameObject saveAsRoot;
        [Tooltip("Where the name is typed. Its character limit is set to the most a name can have.")]
        [SerializeField] private TMP_InputField nameField;
        [Tooltip("Says what's going to be saved.")]
        [SerializeField] private TextMeshProUGUI saveAsText;
        [Tooltip("Shown while there's both a new recording and a shared one, to save the other. Point its On Click at _SaveAsOther.")]
        [SerializeField] private GameObject saveAsOther;
        [SerializeField] private TextMeshProUGUI saveAsOtherText;

        [Header("Confirmation (optional)")]
        [Tooltip("Shown to ask before deleting or replacing a recording. Without it, those happen straight away.")]
        [SerializeField] private GameObject modalRoot;
        [Tooltip("The question.")]
        [SerializeField] private TextMeshProUGUI modalText;
        [Tooltip("The confirm button's label, such as Delete or Replace. Point the confirm button's On Click at _ModalConfirm, and the cancel button's at _ModalCancel.")]
        [SerializeField] private TextMeshProUGUI modalConfirmText;

        /// <summary>How much player object data each player has, from HappyRobot's VRChat Data Sizes Calculator.</summary>
        public const int _STORE_LIMIT = 100000;
        /// <summary>The most characters a recording's name can have.</summary>
        public const int _MAX_NAME = 32;
        private const string _BUSY_SAVING = "Wait until the table's recording is saved, then load it again.";
        private const int _HEADER = 5; // "JSTL" and the version.
        private const byte _LIST_VERSION = 1;
        private const int _MAX_LISTED = 200; // The newest. Damage could look like thousands of empty ones.
        private const int _ACTION_NONE = 0;
        private const int _ACTION_SAVE = 1; // As a new recording, named _pendingName.
        private const int _ACTION_OVERWRITE = 2; // Over _targetOrdinal, named _pendingName.
        private const int _ACTION_DELETE = 3;
        private const int _EVENT_PILOT = 0; // Event kinds, as TV_Recorder stores them.
        private const int _EVENT_DESTROYED = 1;

        private VRCPlayerApi _localPlayer;
        private bool _stale; // Something changed while the local player was away from the table.
        private bool _restored; // The local player's data has loaded, so it's safe to write.
        private bool _sortUnsaved; // Picked before the local player's data loaded, so it's saved then, not read over.
        private int _browsedId = -1; // The player whose recordings are shown, by player ID, or -1 for the local player.
        private int _selected = -1; // An entry, however the rows are sorted.
        private int _encodingAction; // What the table's recording is being encoded for.
        private int _modalAction;
        private string _pendingName = "";
        private int _targetOrdinal = -1;
        private byte[] _loadingData = new byte[0];
        private bool _loadingOwn;
        private int _loadingOrdinal = -1;
        private string _loadingName = "";
        private int _loadedOrdinal = -1; // The local player's recording the preview was loaded from, by its place in their list.
        private string _loadedName = "";
        private string _status = "";
        private bool _savingOwn; // What's being saved is the local player's own new recording.
        private string _detailsHead = ""; // What the list already knows about the selected recording.
        private const float _DETAILS_INTERVAL = 0.05f;
        private VRCTweenHandle _detailsTick;
        private bool _detailsWanted; // The selection changed while the details reader was busy.

        // One player's recordings, newest first, read from their store.
        private int _listOwnerId = -2;
        private int _entryCount;
        private byte[] _listData = new byte[0];
        private int[] _entryOrdinals = new int[0]; // Its place in the list as it's saved.
        // How full the storage is, from which its text has each colour.
        private const float _GETTING_THERE = 0.6f;
        private const float _FILLING = 0.8f;
        private const float _NEARLY_FULL = 0.95f;

        private int[] _entryOffsets = new int[0]; // Where its compact bytes start.
        private int[] _entryLengths = new int[0];
        private string[] _entryNames = new string[0];
        private long[] _entryTicks = new long[0]; // Its start, as UTC ticks.
        private float[] _entrySeconds = new float[0];
        private string[] _entryRecordedBy = new string[0];

        private TV_SavedRecordingRow[] _rows = new TV_SavedRecordingRow[0];

        // The rows' order. The entries themselves stay newest first.
        private const string _SORT_KEY = "JetSimTacview-Sort";
        private const int _SORT_SAVED = 16; // Always set in what's saved, so it's never 0.
        private const int _SORT_ASCENDING = 8;
        private const int _SORT_MASK = 7;
        private const int _SORT_DATE = 0;
        private const int _SORT_NAME = 1;
        private const int _SORT_SIZE = 2;
        private const int _SORT_AUTHOR = 3;
        private const int _SORT_DURATION = 4;
        private const int _SORT_LAST_SAVED = 5;
        private int _sort = _SORT_DATE;
        private bool _ascending;
        private int[] _order = new int[0]; // The entry each row shows.

        // Every player's TV_RecordingStore, as they register once their owner's data has loaded.
        private TV_RecordingStore[] _stores = new TV_RecordingStore[0];
        private int[] _storeOwners = new int[0];
        private int _storeCount;

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

#if UNITY_EDITOR
        private void OnValidate()
        {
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
            if (saveAsRoot) saveAsRoot.SetActive(false);
            if (sortMenu) sortMenu.SetActive(false);
            ShowSort();
            OnListChanged();
        }

        #endregion // UNITY

        #region VRC OVERRIDES

        public override void OnPlayerRestored(VRCPlayerApi player)
        {
            if (player.isLocal)
            {
                _restored = true;
                if (_sortUnsaved) SaveSort();
                else LoadSort();
            }
            OnListChanged();
        }

        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            // Their recordings leave with them.
            if (Utilities.IsValid(player))
            {
                int id = player.playerId;
                if (id == _browsedId)
                {
                    _browsedId = -1;
                    _selected = -1;
                }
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
            OnListChanged();
        }

        /// <summary>The list may have changed. While the local player is away from the table, it's read again when they're back.</summary>
        private void OnListChanged()
        {
            _listOwnerId = -2;
            _stale = !controls._IsNear();
            if (!_stale) RefreshList();
        }

        #endregion // VRC OVERRIDES

        #region STORES

        private int BudgetBytes_Internal() => hasPlayerObjectStore ? maxPlayerObjectBytes : 0;

        private TV_RecordingStore FindStore(VRCPlayerApi player)
        {
            int id = player.playerId;
            for (int i = 0; i < _storeCount; i++)
                if (_storeOwners[i] == id) return _stores[i];
            return null;
        }

        /// <summary>A player's list, or an empty array before it has loaded.</summary>
        private byte[] StoreData(VRCPlayerApi player)
        {
            if (!Utilities.IsValid(player)) return new byte[0];
            TV_RecordingStore playerStore = FindStore(player);
            if (!playerStore || !playerStore._IsRestored()) return new byte[0];
            return playerStore._GetData();
        }

        /// <summary>Writes the local player's list, which sends it to everyone.</summary>
        private bool WriteStore(byte[] data)
        {
            if (!_restored) return false;
            TV_RecordingStore playerStore = FindStore(_localPlayer);
            return playerStore && playerStore._Write(data);
        }

        private int UsedBytes_Internal() => StoreData(_localPlayer).Length;

        #endregion // STORES

        #region LIST FORMAT

        private static bool HasMagic(byte[] data) => data.Length >= _HEADER && data[0] == 74 && data[1] == 83 && data[2] == 84 && data[3] == 76; // "JSTL"

        private static bool IsList(byte[] data) => HasMagic(data) && data[4] <= _LIST_VERSION;

        /// <summary>A list from a newer version of the package. It isn't read, and nothing's written over it.</summary>
        private static bool IsNewer(byte[] data) => HasMagic(data) && data[4] > _LIST_VERSION;

        private static int ReadLength(byte[] data, int at) => data[at] | data[at + 1] << 8 | data[at + 2] << 16 | data[at + 3] << 24;

        private static void WriteLength(byte[] data, int at, int length)
        {
            data[at] = (byte)(length & 0xFF);
            data[at + 1] = (byte)((length >> 8) & 0xFF);
            data[at + 2] = (byte)((length >> 16) & 0xFF);
            data[at + 3] = (byte)((length >> 24) & 0xFF);
        }

        /// <summary>
        /// How many bytes an entry starting here takes: its name and recording with their lengths. -1 if it doesn't fit in
        /// the list, so it's damaged, and everything after it is too.
        /// </summary>
        private static int EntrySize(byte[] data, int at)
        {
            int overhead = 1 + data[at] + 4;
            int left = data.Length - at - overhead;
            if (left < 0) return -1;
            int recording = ReadLength(data, at + overhead - 4);
            return recording >= 0 && recording <= left ? overhead + recording : -1;
        }

        /// <summary>Where the last whole entry ends. Only damage comes after it.</summary>
        private static int ListEnd(byte[] data)
        {
            int at = _HEADER;
            int length = data.Length;
            while (at < length)
            {
                int size = EntrySize(data, at);
                if (size < 0) return at;
                at += size;
            }
            return at;
        }

        private static int CountEntries(byte[] data)
        {
            int count = 0;
            int at = _HEADER;
            int length = data.Length;
            while (at < length)
            {
                int size = EntrySize(data, at);
                if (size < 0) return count;
                at += size;
                count++;
            }
            return count;
        }

        /// <summary>Where a recording's entry starts in a list, or -1.</summary>
        private static int EntryAt(byte[] data, int ordinal)
        {
            if (!IsList(data)) return -1;
            int at = _HEADER;
            int length = data.Length;
            for (int i = 0; at < length; i++)
            {
                int size = EntrySize(data, at);
                if (size < 0) return -1;
                if (i == ordinal) return at;
                at += size;
            }
            return -1;
        }

        /// <summary>A name as it's stored: trimmed, on one line, and at most _MAX_NAME characters.</summary>
        private static string CleanName(string name)
        {
            if (name == null) return "";
            name = name.Replace('\n', ' ').Replace('\r', ' ').Trim();
            return name.Length > _MAX_NAME ? name.Substring(0, _MAX_NAME).Trim() : name;
        }

        /// <summary>One entry: the name's byte count, the name, the recording's length and the recording.</summary>
        private static byte[] Entry(string name, byte[] recording)
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(CleanName(name));
            int nameLength = Mathf.Min(utf8.Length, 255);
            var entry = new byte[1 + nameLength + 4 + recording.Length];
            entry[0] = (byte)nameLength;
            Array.Copy(utf8, 0, entry, 1, nameLength);
            WriteLength(entry, 1 + nameLength, recording.Length);
            Array.Copy(recording, 0, entry, 1 + nameLength + 4, recording.Length);
            return entry;
        }

        /// <summary>How long a list is with this entry added.</summary>
        private static int LengthWith(byte[] data, int entry) => (IsList(data) ? ListEnd(data) : _HEADER) + entry;

        private static byte[] Append(byte[] data, byte[] entry)
        {
            // Over any damage at the end, which would keep everything after it from being read.
            bool isList = IsList(data);
            int start = isList ? ListEnd(data) : _HEADER;
            var list = new byte[start + entry.Length];
            if (isList) Array.Copy(data, list, start);
            else
            {
                list[0] = 74;
                list[1] = 83;
                list[2] = 84;
                list[3] = 76;
                list[4] = _LIST_VERSION;
            }
            Array.Copy(entry, 0, list, start, entry.Length);
            return list;
        }

        /// <summary>A list with one entry taken out. An empty list is an empty array.</summary>
        private static byte[] Without(byte[] data, int ordinal)
        {
            int at = EntryAt(data, ordinal);
            if (at < 0) return data;
            int after = at + EntrySize(data, at);
            int end = ListEnd(data);
            int length = end - (after - at);
            if (length == _HEADER) return new byte[0];

            var list = new byte[length];
            Array.Copy(data, list, at);
            Array.Copy(data, after, list, at, end - after);
            return list;
        }

        /// <summary>Reads a player's store into the list, newest first, peeking at each recording's header.</summary>
        private void ReadList(VRCPlayerApi player)
        {
            _listOwnerId = Utilities.IsValid(player) ? player.playerId : -2;
            _listData = StoreData(player);
            _entryCount = 0;
            ReadStore(_listData);

            // Newest first. They're saved oldest first, so turned around, an insertion sort has little left to do.
            for (int a = 0, b = _entryCount - 1; a < b; a++, b--) SwapEntries(a, b);
            for (int i = 1; i < _entryCount; i++)
                for (int j = i; j > 0 && _entryTicks[j] > _entryTicks[j - 1]; j--) SwapEntries(j, j - 1);
        }

        private void ReadStore(byte[] data)
        {
            if (!IsList(data)) return;
            int at = _HEADER;
            int length = data.Length;
            int unlisted = CountEntries(data) - _MAX_LISTED; // The oldest, which come first.
            for (int ordinal = 0; at < length; ordinal++)
            {
                int size = EntrySize(data, at);
                if (size < 0) return;
                if (ordinal < unlisted)
                {
                    at += size;
                    continue;
                }
                int nameLength = data[at];
                var utf8 = new byte[nameLength];
                Array.Copy(data, at + 1, utf8, 0, nameLength);
                int offset = at + 1 + nameLength + 4;

                GrowEntries(_entryCount + 1);
                int i = _entryCount++;
                _entryOrdinals[i] = ordinal;
                _entryOffsets[i] = offset;
                _entryLengths[i] = size - 1 - nameLength - 4;
                _entryNames[i] = System.Text.Encoding.UTF8.GetString(utf8);
                bool peeked = reader.PeekAt(data, offset);
                _entryTicks[i] = peeked ? reader.PeekedStartUtc.Ticks : 0L;
                _entrySeconds[i] = peeked ? reader.PeekedLength : 0f;
                _entryRecordedBy[i] = peeked ? reader.PeekedRecordedBy : "";
                at += size;
            }
        }

        private void GrowEntries(int needed)
        {
            if (_entryOrdinals.Length >= needed) return;
            int capacity = Mathf.Max(8, _entryOrdinals.Length * 2);
            _entryOrdinals = GrowInts(_entryOrdinals, capacity);
            _entryOffsets = GrowInts(_entryOffsets, capacity);
            _entryLengths = GrowInts(_entryLengths, capacity);
            _entryNames = GrowStrings(_entryNames, capacity);
            _entryRecordedBy = GrowStrings(_entryRecordedBy, capacity);
            var ticks = new long[capacity];
            Array.Copy(_entryTicks, ticks, _entryTicks.Length);
            _entryTicks = ticks;
            var seconds = new float[capacity];
            Array.Copy(_entrySeconds, seconds, _entrySeconds.Length);
            _entrySeconds = seconds;
        }

        private static int[] GrowInts(int[] values, int capacity)
        {
            var grown = new int[capacity];
            Array.Copy(values, grown, values.Length);
            return grown;
        }

        private static string[] GrowStrings(string[] values, int capacity)
        {
            var grown = new string[capacity];
            Array.Copy(values, grown, values.Length);
            return grown;
        }

        private void SwapEntries(int a, int b)
        {
            int ordinal = _entryOrdinals[a];
            _entryOrdinals[a] = _entryOrdinals[b];
            _entryOrdinals[b] = ordinal;
            int offset = _entryOffsets[a];
            _entryOffsets[a] = _entryOffsets[b];
            _entryOffsets[b] = offset;
            int length = _entryLengths[a];
            _entryLengths[a] = _entryLengths[b];
            _entryLengths[b] = length;
            string name = _entryNames[a];
            _entryNames[a] = _entryNames[b];
            _entryNames[b] = name;
            long ticks = _entryTicks[a];
            _entryTicks[a] = _entryTicks[b];
            _entryTicks[b] = ticks;
            float seconds = _entrySeconds[a];
            _entrySeconds[a] = _entrySeconds[b];
            _entrySeconds[b] = seconds;
            string recordedBy = _entryRecordedBy[a];
            _entryRecordedBy[a] = _entryRecordedBy[b];
            _entryRecordedBy[b] = recordedBy;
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
            Array.Copy(_listData, _entryOffsets[entry], data, 0, data.Length);
            return data;
        }

        /// <summary>The local player's recording with this name, ignoring case, as its place in the shown order, or -1.</summary>
        private int FindName(string name)
        {
            ListFor(_localPlayer);
            for (int i = 0; i < _entryCount; i++)
                if (string.Equals(_entryNames[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>The name, or the name with a number after it, so the local player has no other recording called that.</summary>
        private string UniqueName(string name)
        {
            name = CleanName(name);
            if (FindName(name) < 0) return name;
            for (int n = 2; ; n++)
            {
                string suffix = " (" + n + ")";
                string numbered = (name.Length + suffix.Length > _MAX_NAME ? name.Substring(0, _MAX_NAME - suffix.Length) : name) + suffix;
                if (FindName(numbered) < 0) return numbered;
            }
        }

        #endregion // LIST FORMAT

        #region ACTIONS

        /// <summary>Encodes what's on the table, then saves it as _pendingName, new or over the target.</summary>
        private bool EncodeTable(int action)
        {
            if (!_restored || _encodingAction != _ACTION_NONE || !controls._CanSave()) return false;
            _encodingAction = action;
            _savingOwn = controls._SavesOwn();
            SetStatus("Getting the recording ready to save…");
            bool started = controls._StartTableEncode(this, nameof(_OnTableEncoded));
            controls._EndNewWhole();
            if (started) return true;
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
            bool saved = action == _ACTION_OVERWRITE ? Overwrite(_targetOrdinal, _pendingName, data) : SaveRecording_Internal(_pendingName, data);
            // A slot only has room for the compact version, so the full one goes to the log.
            if (saved && _savingOwn) controls._OnOwnSaved();
            UpdateButtons(); // With a new recording saved, there may be nothing left to save.
        }

        /// <summary>Adds a named recording to the local player's list, if it fits.</summary>
        private bool SaveRecording_Internal(string name, byte[] data)
        {
            if (data == null || data.Length == 0) return false;
            if (!_restored)
            {
                SetStatus("Your saved data hasn't loaded yet.");
                return false;
            }
            byte[] entry = Entry(name, data);
            byte[] list = StoreData(_localPlayer);
            if (IsNewer(list))
            {
                SetStatus("Your recordings were saved by a newer version of this table, so nothing's written over them.");
                return false;
            }
            if (LengthWith(list, entry.Length) <= BudgetBytes_Internal() && WriteStore(Append(list, entry)))
            {
                _listOwnerId = -2;
                RefreshList();
                SetStatus("Saved \"" + CleanName(name) + "\": " + Kilobytes(data.Length) + ".");
                return true;
            }
            SetStatus("Too big to save: " + Kilobytes(data.Length) + ", and the most room left is " + Kilobytes(LargestRoom()) + ". Trim it shorter, or delete a recording.");
            return false;
        }

        /// <summary>The biggest recording the local player's store still has room for.</summary>
        private int LargestRoom()
        {
            byte[] list = StoreData(_localPlayer);
            return IsNewer(list) ? 0 : Mathf.Max(0, BudgetBytes_Internal() - LengthWith(list, 1 + _MAX_NAME + 4));
        }

        /// <summary>Writes a recording over one of the local player's, which is then the last one saved.</summary>
        private bool Overwrite(int ordinal, string name, byte[] data)
        {
            if (data == null || data.Length == 0) return false;
            byte[] list = StoreData(_localPlayer);
            if (ordinal < 0 || EntryAt(list, ordinal) < 0)
            {
                SetStatus("The recording to save over is gone.");
                return false;
            }
            byte[] replaced = Append(Without(list, ordinal), Entry(name, data));
            if (replaced.Length > BudgetBytes_Internal())
            {
                SetStatus("Too big to save over it: " + Kilobytes(data.Length) + ". Trim it shorter.");
                return false;
            }
            if (!WriteStore(replaced)) return false;
            TakenOut(ordinal);
            _loadedOrdinal = CountEntries(replaced) - 1;
            _loadedName = CleanName(name);
            _listOwnerId = -2;
            RefreshList();
            SetStatus("Saved \"" + CleanName(name) + "\": " + Kilobytes(data.Length) + ".");
            return true;
        }

        /// <summary>Deletes one of the local player's recordings, by its place in their list, newest first.</summary>
        private bool Delete_Internal(int index)
        {
            ListFor(_localPlayer);
            if (index < 0 || index >= _entryCount) return false;
            int ordinal = _entryOrdinals[index];
            string name = _entryNames[index];
            if (!WriteStore(Without(StoreData(_localPlayer), ordinal))) return false;

            TakenOut(ordinal);
            _selected = -1;
            _listOwnerId = -2;
            RefreshList();
            SetStatus("Deleted \"" + name + "\".");
            return true;
        }

        /// <summary>Keeps the places of the recordings being loaded and saved over right once one's gone, as later ones move up.</summary>
        private void TakenOut(int ordinal)
        {
            _loadedOrdinal = PlaceWithout(_loadedOrdinal, ordinal);
            if (_loadingOwn) _loadingOrdinal = PlaceWithout(_loadingOrdinal, ordinal);
            _targetOrdinal = PlaceWithout(_targetOrdinal, ordinal);
        }

        private static int PlaceWithout(int place, int ordinal) => place == ordinal ? -1 : place > ordinal ? place - 1 : place;

        /// <summary>Copies a player's recording to the local player's list, byte for byte, with its name made unique.</summary>
        private bool Copy_Internal(VRCPlayerApi from, int index)
        {
            ListFor(from);
            if (index < 0 || index >= _entryCount) return false;
            byte[] data = EntryData(index);
            string name = _entryNames[index];
            return SaveRecording_Internal(UniqueName(name), data);
        }

        /// <summary>Decodes a player's recording, then opens it in the preview.</summary>
        private bool Load_Internal(VRCPlayerApi owner, int index)
        {
            ListFor(owner);
            if (index < 0 || index >= _entryCount || reader.IsDecoding) return false;
            if (!controls._PrepareLoad(reader))
            {
                SetStatus(_BUSY_SAVING);
                return false;
            }
            _loadingData = EntryData(index);
            _loadingOwn = owner.isLocal;
            _loadingOrdinal = _entryOrdinals[index];
            _loadingName = _entryNames[index];
            SetStatus("Loading \"" + _loadingName + "\"…");
            reader.StartDecode(_loadingData, this, nameof(_OnLoaded));
            controls._OnLoadStarted(reader);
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
            // Only once it's in the preview, or Save would write the preview's recording over this one.
            if (!controls._OpenDecodedPreview(reader, _loadingData))
            {
                SetStatus(_BUSY_SAVING);
                RefreshList();
                return;
            }
            _loadedOrdinal = _loadingOwn ? _loadingOrdinal : -1;
            _loadedName = _loadingName;
            SetStatus("");
            RefreshList();
        }

        /// <summary>Whether the preview shows one of the local player's own recordings, loaded from here, so Save can write over it.</summary>
        private bool CanOverwrite() => _restored && _loadedOrdinal >= 0 && controls._IsPreviewingFrom(reader);

        /// <summary>A name for a new recording: the loaded one's, or one made from the date.</summary>
        private string SuggestedName()
        {
            if (CanOverwrite() && _loadedName != "") return _loadedName;
            return NewName();
        }

        private static string NewName() => "Flight " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        /// <summary>
        /// Saves the local player's new recording, whole, named after the date. If it asks for a name, it opens the Save As
        /// window with it instead, trimmed if it's in the preview. Returns false if it can't be saved right now.
        /// </summary>
        /// <remarks>Called by TV_RecordingPanel.</remarks>
        internal bool _SaveNew(bool asksForName)
        {
            if (!_restored || _encodingAction != _ACTION_NONE || !controls._HasNew()) return false;
            CloseSaveAs();
            CloseModal();
            controls._ChooseShared(false);
            if (!asksForName || !controls._SavesOwn()) controls._ChooseNewWhole();
            if (asksForName && saveAsRoot)
            {
                OpenSaveAs(NewName());
                return true;
            }
            _pendingName = UniqueName(NewName());
            return EncodeTable(_ACTION_SAVE);
        }

        /// <remarks>Called by TV_Keybinds.</remarks>
        internal bool _IsTyping() => nameField && nameField.isFocused;

        /// <summary>Whether a recording is being got ready to save.</summary>
        /// <remarks>Called by TV_RecordingPanel.</remarks>
        internal bool _IsSaving() => _encodingAction != _ACTION_NONE;

        #endregion // ACTIONS

        #region UI

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _PreviousOwner() => BrowseNext(-1);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _NextOwner() => BrowseNext(1);

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SortMenu()
        {
            if (sortMenu) sortMenu.SetActive(!sortMenu.activeSelf);
        }
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SortMenuClose()
        {
            if (sortMenu) sortMenu.SetActive(false);
        }
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SortByDate() => SortBy(_SORT_DATE);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SortByName() => SortBy(_SORT_NAME);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SortBySize() => SortBy(_SORT_SIZE);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SortByAuthor() => SortBy(_SORT_AUTHOR);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SortByDuration() => SortBy(_SORT_DURATION);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SortBySaved() => SortBy(_SORT_LAST_SAVED);
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SortReverse() => SetSort(_sort, !_ascending);

        /// <summary>Saves over the loaded recording of yours, like an editor's Save, or else asks for a name.</summary>
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Save()
        {
            controls._ChooseShared(false);
            if (!CanOverwrite())
            {
                _SaveAs();
                return;
            }
            _pendingName = _loadedName;
            _targetOrdinal = _loadedOrdinal;
            EncodeTable(_ACTION_OVERWRITE);
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SaveAs()
        {
            if (!_restored || !controls._CanSave()) return;
            controls._ChooseShared(false);
            if (!saveAsRoot)
            {
                _pendingName = UniqueName(SuggestedName());
                EncodeTable(_ACTION_SAVE);
                return;
            }
            CloseModal();
            OpenSaveAs(SuggestedName());
        }

        private void OpenSaveAs(string name)
        {
            if (nameField) nameField.text = name;
            ShowSaveSource();
            saveAsRoot.SetActive(true);
        }

        private void CloseSaveAs()
        {
            if (saveAsRoot) saveAsRoot.SetActive(false);
        }

        /// <summary>The shared recording rather than the new one, or the other way around.</summary>
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SaveAsOther()
        {
            controls._ChooseShared(!controls._SavesShared());
            ShowSaveSource();
        }

        private void ShowSaveSource()
        {
            if (saveAsText) saveAsText.text = controls._DescribeSave();
            if (saveAsOther) saveAsOther.SetActive(controls._CanChooseShared());
            if (saveAsOtherText) saveAsOtherText.text = controls._SavesShared() ? "Save your new one" : "Save the shared one";
        }

        /// <summary>Saves under the typed name, asking first if one of yours has it already.</summary>
        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SaveAsConfirm()
        {
            string name = CleanName(nameField ? nameField.text : SuggestedName());
            if (name == "")
            {
                SetStatus("Give it a name first.");
                return;
            }
            CloseSaveAs();
            _pendingName = name;
            int existing = FindName(name);
            if (existing < 0)
            {
                EncodeTable(_ACTION_SAVE);
                return;
            }
            _targetOrdinal = _entryOrdinals[existing];
            Ask(_ACTION_OVERWRITE, "You already have a recording called \"" + _entryNames[existing] + "\" (" + Describe(existing) + "). Replace it? The old one can't be brought back.", "Replace");
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _SaveAsCancel()
        {
            CloseSaveAs();
            controls._EndNewWhole();
        }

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
            Ask(_ACTION_DELETE, "Delete \"" + _entryNames[_selected] + "\" (" + Describe(_selected) + ")? It can't be brought back.", "Delete");
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _ModalConfirm()
        {
            int action = _modalAction;
            CloseModal();
            if (action == _ACTION_DELETE) Delete_Internal(_selected);
            else if (action == _ACTION_OVERWRITE) EncodeTable(_ACTION_OVERWRITE);
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _ModalCancel()
        {
            CloseModal();
            controls._EndNewWhole();
        }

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
            ShowDetails();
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
            ShowStorage();
            ShowRows();
            ShowDetails();
            UpdateButtons();
        }

        private void ShowStorage()
        {
            if (!storageText) return;
            int used = UsedBytes_Internal();
            int budget = BudgetBytes_Internal();
            storageText.text = "Saved: " + Kilobytes(used) + " of " + Kilobytes(budget);
            storageText.color = StorageColor(budget > 0 ? (float)used / budget : 0f);
        }

        private Color StorageColor(float full)
        {
            if (full >= _NEARLY_FULL) return nearlyFullColor;
            if (full >= _FILLING) return fillingColor;
            return full >= _GETTING_THERE ? gettingThereColor : roomColor;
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
                if (feedback) feedback._Changed();
            }
            SortRows();
            int rowCount = _rows.Length;
            for (int i = 0; i < rowCount; i++)
            {
                bool shown = i < _entryCount;
                _rows[i].gameObject.SetActive(shown);
                if (!shown) continue;
                int entry = _order[i];
                _rows[i]._Show(entry, RowText(entry), Kilobytes(_entryLengths[entry]), entry == _selected);
            }
        }

        /// <summary>Puts the rows in order. Ones that are the same stay newest first, and ones whose header can't be read go last.</summary>
        private void SortRows()
        {
            if (_order.Length < _entryCount) _order = new int[_entryCount];
            for (int i = 0; i < _entryCount; i++)
            {
                // Where it goes among the ones so far, after its equals.
                int low = 0;
                int high = i;
                while (low < high)
                {
                    int middle = (low + high) / 2;
                    if (Comparison(i, _order[middle]) < 0) high = middle;
                    else low = middle + 1;
                }
                Array.Copy(_order, low, _order, low + 1, i - low);
                _order[low] = i;
            }
        }

        private int Comparison(int a, int b)
        {
            if (_sort == _SORT_DATE || _sort == _SORT_AUTHOR || _sort == _SORT_DURATION)
            {
                bool knownA = _entryTicks[a] > 0L;
                bool knownB = _entryTicks[b] > 0L;
                if (knownA != knownB) return knownA ? -1 : 1;
            }
            int comparison;
            if (_sort == _SORT_NAME) comparison = string.Compare(_entryNames[a], _entryNames[b], StringComparison.CurrentCultureIgnoreCase);
            else if (_sort == _SORT_AUTHOR) comparison = string.Compare(_entryRecordedBy[a], _entryRecordedBy[b], StringComparison.CurrentCultureIgnoreCase);
            else if (_sort == _SORT_SIZE) comparison = _entryLengths[a] - _entryLengths[b];
            else if (_sort == _SORT_DURATION) comparison = _entrySeconds[a] < _entrySeconds[b] ? -1 : _entrySeconds[a] > _entrySeconds[b] ? 1 : 0;
            else if (_sort == _SORT_LAST_SAVED) comparison = _entryOrdinals[a] - _entryOrdinals[b];
            else comparison = _entryTicks[a] < _entryTicks[b] ? -1 : _entryTicks[a] > _entryTicks[b] ? 1 : 0;
            return _ascending ? comparison : -comparison;
        }

        private void SortBy(int sort)
        {
            if (sortMenu) sortMenu.SetActive(false);
            if (sort == _sort) return;
            SetSort(sort, sort == _SORT_NAME || sort == _SORT_AUTHOR); // Newest, largest, longest and latest first, but A to Z.
        }

        private void SetSort(int sort, bool ascending)
        {
            _sort = sort;
            _ascending = ascending;
            SaveSort();
            ShowSort();
            ShowRows();
        }

        /// <summary>Only once the local player's data has loaded: writing before that would replace what they saved.</summary>
        private void SaveSort()
        {
            _sortUnsaved = !_restored;
            if (_restored) PlayerData.SetInt(_SORT_KEY, _SORT_SAVED | (_ascending ? _SORT_ASCENDING : 0) | _sort);
        }

        private void LoadSort()
        {
            if (!PlayerData.TryGetInt(_localPlayer, _SORT_KEY, out int saved)) return;
            if ((saved & _SORT_SAVED) == 0 || (saved & _SORT_MASK) > _SORT_LAST_SAVED) return;
            _sort = saved & _SORT_MASK;
            _ascending = (saved & _SORT_ASCENDING) != 0;
            ShowSort();
        }

        private void ShowSort()
        {
            if (sortText)
            {
                sortText.text = _sort == _SORT_NAME ? "Name" : _sort == _SORT_SIZE ? "Size" : _sort == _SORT_AUTHOR ? "Author"
                    : _sort == _SORT_DURATION ? "Duration" : _sort == _SORT_LAST_SAVED ? "Saved" : "Date";
            }
            if (directionText)
            {
                directionText.text = _sort == _SORT_DATE ? (_ascending ? "Oldest" : "Newest")
                    : _sort == _SORT_SIZE ? (_ascending ? "Smallest" : "Largest")
                    : _sort == _SORT_DURATION ? (_ascending ? "Shortest" : "Longest")
                    : _sort == _SORT_LAST_SAVED ? (_ascending ? "Earliest" : "Latest")
                    : _ascending ? "A to Z" : "Z to A";
            }
            int count = sortChecks.Length;
            for (int i = 0; i < count; i++) sortChecks[i].SetActive(i == _sort);
        }

        /// <summary>The name, then when and how long, and who recorded it if it was someone else.</summary>
        private string RowText(int entry)
        {
            string name = _entryNames[entry] != "" ? _entryNames[entry] : "Unnamed";
            string line = When(entry);
            float length = _entrySeconds[entry];
            if (length > 0f) line += (line != "" ? ", " : "") + Duration(length);
            string recordedBy = _entryRecordedBy[entry];
            if (recordedBy != "" && recordedBy != Browsed().displayName) line += (line != "" ? ", " : "") + "by " + recordedBy;
            return "<b>" + name + "</b>\n<size=80%>" + line + "</size>";
        }

        /// <summary>
        /// What the list knows about the selected recording straight away, then its pilots, aircraft and kills once the
        /// details reader has decoded it, a few frames later.
        /// </summary>
        private void ShowDetails()
        {
            if (detailsProgress) detailsProgress.gameObject.SetActive(_selected >= 0 && detailsReader && detailsReader.IsDecoding);
            if (!detailsText) return;
            if (_selected < 0 || _selected >= _entryCount)
            {
                _detailsHead = "";
                detailsText.text = _entryCount > 0 ? "Select a recording to see more about it." : "";
                return;
            }
            int i = _selected;
            _detailsHead = "<b>" + (_entryNames[i] != "" ? _entryNames[i] : "Unnamed") + "</b>\n";
            if (_entryRecordedBy[i] != "") _detailsHead += "Recorded by " + _entryRecordedBy[i] + "\n";
            if (_entryTicks[i] > 0L) _detailsHead += When(i) + "\n";
            _detailsHead += (_entrySeconds[i] > 0f ? Duration(_entrySeconds[i]) + " long, " : "") + Kilobytes(_entryLengths[i]);
            if (!detailsReader)
            {
                detailsText.text = _detailsHead;
                return;
            }
            detailsText.text = _detailsHead + (detailsProgress ? "" : "\nPilots: …");
            if (detailsReader.IsDecoding)
            {
                _detailsWanted = true;
                return;
            }
            detailsReader.StartDecode(EntryData(i), this, nameof(_OnDetailsDecoded));
            _DetailsTick();
        }

        /// <summary>Moves the details' progress bar while they're being read.</summary>
        /// <remarks>Public due to VRCTween.DelayedCall. Don't call this.</remarks>
        public void _DetailsTick()
        {
            if (_detailsTick.IsValid) _detailsTick.Kill();
            if (!detailsProgress) return;
            bool reading = _selected >= 0 && detailsReader.IsDecoding;
            detailsProgress.gameObject.SetActive(reading);
            if (!reading) return;
            detailsProgress.SetValueWithoutNotify(_detailsWanted ? 0f : detailsReader.Progress);
            _detailsTick = VRCTween.DelayedCall(this, nameof(_DetailsTick), _DETAILS_INTERVAL);
        }

        /// <remarks>Public due to TV_CompactReader's listener event. Don't call this.</remarks>
        public void _OnDetailsDecoded()
        {
            if (_detailsWanted)
            {
                _detailsWanted = false;
                ShowDetails();
                return;
            }
            if (detailsProgress) detailsProgress.gameObject.SetActive(false);
            if (!detailsText || _selected < 0) return;
            if (!detailsReader.HasRecording)
            {
                detailsText.text = _detailsHead + "\nCouldn't read it.";
                return;
            }

            // Everyone who flew in it: each vehicle's pilot at the start, and each pilot who got in later.
            int vehicles = detailsReader.VehicleCount;
            int events = detailsReader.EventCount;
            var pilots = new string[vehicles + events];
            int pilotCount = 0;
            string[] startPilots = detailsReader.VehiclePilots;
            for (int v = 0; v < vehicles; v++)
                if (startPilots[v] != "" && Array.IndexOf(pilots, startPilots[v]) < 0) pilots[pilotCount++] = startPilots[v];
            int[] kinds = detailsReader.EventKinds;
            string[] texts = detailsReader.EventTexts;
            int kills = 0;
            for (int e = 0; e < events; e++)
            {
                if (kinds[e] == _EVENT_PILOT && texts[e] != "" && Array.IndexOf(pilots, texts[e]) < 0) pilots[pilotCount++] = texts[e];
                else if (kinds[e] == _EVENT_DESTROYED) kills++;
            }
            string list = "";
            for (int p = 0; p < pilotCount; p++) list += (p > 0 ? ", " : "") + pilots[p];
            detailsText.text = _detailsHead + "\n" + vehicles + " aircraft, " + kills + (kills == 1 ? " kill" : " kills")
                + "\nPilots: " + (pilotCount > 0 ? list : "none");
        }

        private void UpdateButtons()
        {
            if (!Utilities.IsValid(_localPlayer)) return;
            bool mine = Browsed().isLocal;
            bool busy = _encodingAction != _ACTION_NONE || reader.IsDecoding;
            bool selected = _selected >= 0 && _selected < _entryCount;
            bool canSave = _restored && !busy && controls._CanSave();
            if (saveButton) TV_Utils.SetInteractable(saveButton, canSave);
            if (saveAsButton) TV_Utils.SetInteractable(saveAsButton, canSave);
            if (loadButton) TV_Utils.SetInteractable(loadButton, selected && !busy);
            if (deleteButton) TV_Utils.SetInteractable(deleteButton, mine && _restored && selected && !busy);
            if (copyButton) TV_Utils.SetInteractable(copyButton, !mine && _restored && selected && !busy);
        }

        private string When(int entry) =>
            _entryTicks[entry] > 0L ? new DateTime(_entryTicks[entry], DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) : "";

        private static string Duration(float seconds) => Mathf.FloorToInt(seconds / 60f) + ":" + (Mathf.FloorToInt(seconds) % 60).ToString("00");

        /// <summary>When it started, how long it is, and its size, for the confirmation questions.</summary>
        private string Describe(int entry)
        {
            string text = When(entry);
            if (_entrySeconds[entry] > 0f) text += (text != "" ? ", " : "") + Duration(_entrySeconds[entry]);
            return text + (text != "" ? ", " : "") + Kilobytes(_entryLengths[entry]);
        }

        private static string Kilobytes(int bytes) => (bytes / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KB";

        #endregion // UI

        #region CALLBACKS

        /// <remarks>Called by TV_RecordingStore when a player's list changes.</remarks>
        internal void _OnStoreChanged() => OnListChanged();

        /// <remarks>Called by TV_PlaybackControls when the local player comes to the table.</remarks>
        internal void _OnNear()
        {
            if (!_stale) return;
            _stale = false;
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
