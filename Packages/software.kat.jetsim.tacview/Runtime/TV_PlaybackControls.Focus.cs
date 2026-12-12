
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// The focus slots' buttons and their picker. Each button says what's in its slot and opens a list of what can go in
    /// it: nothing, each aircraft, each ground unit and ship, and the weapons in the air at the time. The list copies a
    /// row for each, so however many there are, they're all in it. With both empty, the table follows all the
    /// aircraft, as it did when the first one said All Aircraft. Like the zoom, the slots are the table's view, the same
    /// for everyone, unless someone turned that off. Live's are aircraft only.
    /// </remarks>
    public partial class TV_PlaybackControls
    {
        #region FOCUS SLOTS

        [Header("Focus Slots (optional)")]
        [Tooltip("Opens the picker for the first slot. Point its On Click at _OpenSlot0.")]
        [SerializeField] private Selectable slot0Button;
        [SerializeField] private TextMeshProUGUI slot0Text;
        [Tooltip("Opens the picker for the second slot. Point its On Click at _OpenSlot1.")]
        [SerializeField] private Selectable slot1Button;
        [SerializeField] private TextMeshProUGUI slot1Text;
        [Tooltip("The picker, turned off until a slot's button opens it. Point its close buttons at _ClosePicker.")]
        [SerializeField] private GameObject pickerRoot;
        [SerializeField] private TextMeshProUGUI pickerTitle;
        [Tooltip("Copied for each row of the picker, the first for no target. An inactive object in the list's content with a TV_ListRow, whose button calls its _Click.")]
        [SerializeField] private TV_ListRow pickerRowTemplate;

        private const string _NO_SLOT = "None";

        private int _ownSlot0 = TV_Player._NO_TARGET; // The local player's, kept while the table's view shows.
        private int _ownSlot1 = TV_Player._NO_TARGET;
        private int _shownSlot0 = -2; // The table's, as last applied.
        private int _shownSlot1 = -2;
        private int _pickingSlot;
        private int[] _pickerTargets = new int[0];
        private string[] _pickerNames = new string[0]; // The targets', as the player names them.
        private Color[] _pickerColors = new Color[0];
        private TV_ListRow[] _pickerRows = new TV_ListRow[0];
        private string _slotsShown = ""; // What the buttons say.

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _OpenSlot0() => OpenPicker(0);

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _OpenSlot1() => OpenPicker(1);

        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _ClosePicker()
        {
            if (pickerRoot) pickerRoot.SetActive(false);
        }

        private void OpenPicker(int slot)
        {
            if (!pickerRoot || !pickerRowTemplate) return;
            _pickingSlot = slot;
            int room = player._GetTargetRoom();
            if (_pickerTargets.Length < room)
            {
                _pickerTargets = new int[room];
                _pickerNames = new string[room];
                _pickerColors = new Color[room];
            }
            int count = player._GetTargets(_pickerTargets);
            if (_live && TableView()) count = AircraftOnly(count);
            player._GetTargetLooks(_pickerTargets, count, _pickerNames, _pickerColors); // In one call, not two a row.
            Color noColor = player._TargetColor(TV_Player._NO_TARGET);
            GrowPickerRows(count + 1);
            int current = player.GetSlot(slot);
            if (pickerTitle) pickerTitle.text = "Slot " + (slot + 1);
            int rows = _pickerRows.Length;
            for (int r = 0; r < rows; r++)
            {
                TV_ListRow row = _pickerRows[r];
                bool shown = r <= count;
                if (row.gameObject.activeSelf != shown) row.gameObject.SetActive(shown);
                if (!shown) continue;
                int target = r == 0 ? TV_Player._NO_TARGET : _pickerTargets[r - 1];
                string name = r == 0 ? _NO_SLOT : _pickerNames[r - 1];
                // What's in the slot now is bold. The rows' own colours are the highlight's, so they stay.
                string text = target == current ? "<b><noparse>" + name + "</noparse></b>  <color=#FFFFFF99>(now)</color>" : "<noparse>" + name + "</noparse>";
                row._Show(r, text, r == 0 ? noColor : _pickerColors[r - 1], r > 0, false, true);
            }
            pickerRoot.SetActive(true);
        }

        /// <summary>Copies the template until there are as many rows as that. They're kept for the next time.</summary>
        private void GrowPickerRows(int count)
        {
            int had = _pickerRows.Length;
            if (had >= count) return;
            var rows = new TV_ListRow[count];
            _pickerRows.CopyTo(rows, 0);
            Transform content = pickerRowTemplate.transform.parent;
            for (int r = had; r < count; r++)
            {
                GameObject row = Instantiate(pickerRowTemplate.gameObject, content, false);
                row.name = "Target " + r;
                rows[r] = row.GetComponent<TV_ListRow>();
            }
            _pickerRows = rows;
        }

        /// <remarks>Called by TV_ListRow when its row is clicked.</remarks>
        internal void _PickRow(int row) => Pick(row);

        /// <summary>
        /// Leaves the weapons out of the picker's targets. Each client numbers the weapons in its own live capture, from
        /// whenever it started, so a weapon in the table's slots would be a different one for someone else.
        /// </summary>
        private int AircraftOnly(int count)
        {
            int kept = 0;
            for (int i = 0; i < count; i++)
                if (_pickerTargets[i] < TV_Player._WEAPON_TARGET) _pickerTargets[kept++] = _pickerTargets[i];
            return kept;
        }

        private void Pick(int row)
        {
            _ClosePicker();
            int target = row > 0 && row - 1 < _pickerTargets.Length ? _pickerTargets[row - 1] : TV_Player._NO_TARGET;
            int first = _pickingSlot == 0 ? target : player.GetSlot(0);
            int second = _pickingSlot == 1 ? target : player.GetSlot(1);
            SetSlots(first, second);
        }

        /// <summary>The local player's own slots, or the table's for someone who can change it.</summary>
        private void SetSlots(int first, int second)
        {
            if (!TableView()) player.SetSlots(first, second);
            else if (CanControl())
            {
                StartView();
                _syncedSlot0 = first;
                _syncedSlot1 = second;
                CommitView();
                return;
            }
            ApplyView(); // Or puts them back, for someone who can't change the table's.
        }

        /// <summary>Sets the player's slots from the table's view, when they change. Called by ApplyView.</summary>
        private void ApplySlots(bool table, bool entering, bool leaving)
        {
            if (entering)
            {
                _ownSlot0 = player.GetSlot(0);
                _ownSlot1 = player.GetSlot(1);
                _shownSlot0 = -2; // So they're set.
            }
            else if (leaving) player.SetSlots(_ownSlot0, _ownSlot1);
            if (table)
            {
                int first = _syncedViewSet ? _syncedSlot0 : TV_Player._NO_TARGET;
                int second = _syncedViewSet ? _syncedSlot1 : TV_Player._NO_TARGET;
                // A weapon picked in the replay isn't one of live's. See AircraftOnly.
                if (_live && first >= TV_Player._WEAPON_TARGET) first = TV_Player._NO_TARGET;
                if (_live && second >= TV_Player._WEAPON_TARGET) second = TV_Player._NO_TARGET;
                if (first != _shownSlot0 || second != _shownSlot1)
                {
                    _shownSlot0 = first;
                    _shownSlot1 = second;
                    player.SetSlots(first, second);
                }
            }
            UpdateSlotUI();
        }

        /// <summary>What the slots' buttons say, and whether they can be used.</summary>
        private void UpdateSlotUI()
        {
            int first = player.GetSlot(0);
            int second = player.GetSlot(1);
            string a = player._TargetShortName(first);
            string b = player._TargetShortName(second);
            string shown = a + "|" + b;
            if (shown != _slotsShown)
            {
                _slotsShown = shown;
                if (slot0Text) slot0Text.text = "Slot 1\n<noparse>" + (a != "" ? a : _NO_SLOT) + "</noparse>";
                if (slot1Text) slot1Text.text = "Slot 2\n<noparse>" + (b != "" ? b : _NO_SLOT) + "</noparse>";
            }
            bool can = _CanPickSlots();
            if (slot0Button) TV_Utils.SetInteractable(slot0Button, can);
            if (slot1Button) TV_Utils.SetInteractable(slot1Button, can);
            if (!can && pickerRoot && pickerRoot.activeSelf) pickerRoot.SetActive(false);
        }

        /// <summary>Whether the local player can change what's in the slots now.</summary>
        /// <remarks>Called by TV_Graph, for its own slot buttons.</remarks>
        internal bool _CanPickSlots() => (!TableView() || CanControl()) && player.IsLoaded;

        /// <summary>The zoom slider and text, for the zoom relative to the fit, which fitting doesn't change.</summary>
        private void ShowZoom()
        {
            float shown = player.Zoom;
            if (shown == _zoomShown) return;
            _zoomShown = shown;
            if (zoomSlider) zoomSlider.SetValueWithoutNotify(SliderAt(shown));
            if (zoomText) zoomText.text = (shown * 100f).ToString("0") + "%";
        }

        private float _zoomShown = -1f;

        #endregion // FOCUS SLOTS
    }
}
