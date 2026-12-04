
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// The focus slots' buttons and their picker. Each button says what's in its slot and opens a list of what can go in
    /// it: nothing, each aircraft, and the weapons in the air at the time. With both empty, the table follows all the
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
        [Tooltip("The picker's rows, the first for no target. Row i's On Click is _Pick followed by i.")]
        [SerializeField] private GameObject[] pickerRows = System.Array.Empty<GameObject>();
        [SerializeField] private TextMeshProUGUI[] pickerTexts = System.Array.Empty<TextMeshProUGUI>();
        [Tooltip("A strip in each row in its side's colour.")]
        [SerializeField] private Graphic[] pickerSwatches = System.Array.Empty<Graphic>();

        private const string _NO_SLOT = "None";

        private int _ownSlot0 = TV_Player._NO_TARGET; // The local player's, kept while the table's view shows.
        private int _ownSlot1 = TV_Player._NO_TARGET;
        private int _shownSlot0 = -2; // The table's, as last applied.
        private int _shownSlot1 = -2;
        private int _pickingSlot;
        private int[] _pickerTargets = new int[0];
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
            if (!pickerRoot) return;
            _pickingSlot = slot;
            int rows = pickerRows.Length;
            if (_pickerTargets.Length < rows) _pickerTargets = new int[rows];
            int count = rows > 0 ? player._GetTargets(_pickerTargets) : 0;
            if (_live && TableView()) count = AircraftOnly(count);
            if (count > rows - 1) count = rows - 1;
            int current = player.GetSlot(slot);
            if (pickerTitle) pickerTitle.text = "Slot " + (slot + 1);
            for (int r = 0; r < rows; r++)
            {
                bool shown = r <= count;
                pickerRows[r].SetActive(shown);
                if (!shown) continue;
                int target = r == 0 ? TV_Player._NO_TARGET : _pickerTargets[r - 1];
                string name = r == 0 ? _NO_SLOT : player._TargetName(target);
                // What's in the slot now is bold. The rows' own colours are the highlight's, so they stay.
                if (r < pickerTexts.Length && pickerTexts[r])
                    pickerTexts[r].text = target == current ? "<b><noparse>" + name + "</noparse></b>  <color=#FFFFFF99>(now)</color>" : "<noparse>" + name + "</noparse>";
                if (r < pickerSwatches.Length && pickerSwatches[r])
                {
                    pickerSwatches[r].enabled = r > 0;
                    pickerSwatches[r].color = player._TargetColor(target);
                }
            }
            pickerRoot.SetActive(true);
        }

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

        /// <summary>The zoom slider and text, when the zoom changed by itself, as it does fitting both slots.</summary>
        private void ShowZoom()
        {
            float shown = player.Zoom;
            if (shown == _zoomShown) return;
            _zoomShown = shown;
            if (zoomSlider) zoomSlider.SetValueWithoutNotify(SliderAt(shown));
            if (zoomText) zoomText.text = (shown * 100f).ToString("0") + "%";
        }

        private float _zoomShown = -1f;

        // One per row of the picker, as a button can only send an event's name.
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick0() => Pick(0);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick1() => Pick(1);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick2() => Pick(2);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick3() => Pick(3);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick4() => Pick(4);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick5() => Pick(5);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick6() => Pick(6);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick7() => Pick(7);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick8() => Pick(8);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick9() => Pick(9);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick10() => Pick(10);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick11() => Pick(11);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick12() => Pick(12);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick13() => Pick(13);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick14() => Pick(14);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick15() => Pick(15);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick16() => Pick(16);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick17() => Pick(17);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick18() => Pick(18);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick19() => Pick(19);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick20() => Pick(20);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick21() => Pick(21);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick22() => Pick(22);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick23() => Pick(23);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick24() => Pick(24);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick25() => Pick(25);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick26() => Pick(26);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick27() => Pick(27);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick28() => Pick(28);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick29() => Pick(29);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick30() => Pick(30);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick31() => Pick(31);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick32() => Pick(32);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick33() => Pick(33);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick34() => Pick(34);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick35() => Pick(35);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick36() => Pick(36);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick37() => Pick(37);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick38() => Pick(38);
        /// <remarks>Public for a UI button. Don't call this.</remarks>
        public void _Pick39() => Pick(39);

        #endregion // FOCUS SLOTS
    }
}
