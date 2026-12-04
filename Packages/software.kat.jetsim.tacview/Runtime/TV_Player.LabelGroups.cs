
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Labels that overlap on the viewer's screen fold into one: the one in focus, or else the nearest, which says how many
    /// more are behind it. Udon doesn't know where the shaders draw them, so it works out roughly the same from the viewer's
    /// head, a few labels a frame, and shows a pass's groups all at once when it's done.
    /// </summary>
    public partial class TV_Player
    {
        #region LABEL GROUPS

        private const int _GROUP_STEP = 12; // Labels a frame. A whole pass of 200 takes 17 frames, about a fifth of a second.
        private const int _NO_GROUP = -1; // Not in any: no label, or not grouped yet.
        private const float _LEAST_CELL = 0.01f;
        private const int _CELL_PRIME_X = 73856093; // A cell's key is its x and y times these, xored.
        private const int _CELL_PRIME_Y = 19349663; // Of the view's width over its distance, so the grid never gets too fine.

        private bool _mergeLabels = true;
        private int[] _groupOf = new int[0]; // The label each vehicle's shows as part of, as shown now: itself when it leads.
        private int[] _groupSizes = new int[0]; // How many labels each lead's group has, as shown now.
        private int[] _passOf = new int[0]; // Likewise, for the pass being worked out. A lead taken over points at the one that took it.
        private int[] _passSizes = new int[0];
        private float[] _passX = new float[0]; // Each lead's middle on the screen, over its distance.
        private float[] _passY = new float[0];
        private float[] _passHalfWidths = new float[0];
        private float[] _passHalfHeights = new float[0];
        private float[] _passDepths = new float[0];
        private int[] _passNextInCell = new int[0];
        private int[] _cellStamps = new int[0]; // A hash grid of the screen, its cells twice as big as the biggest label.
        private int[] _cellKeys = new int[0];
        private int[] _cellFirsts = new int[0]; // The first lead in each cell.
        private int _cellMask;
        private int _passStamp;
        private int _groupCursor;
        private float _cellWidth = 0.1f; // From the pass before, so a pass keeps one grid.
        private float _cellHeight = 0.1f;
        private float _widestHalf; // This pass's biggest label, for the next.
        private float _tallestHalf;
        private Vector3 _passEye;
        private Quaternion _passToView;
        private Vector3 _passUp;
        // Each step's, as the map can move and zoom during a pass.
        private Vector3 _stepPowers;
        private float _stepSpread;
        private Matrix4x4 _stepToWorld;
        private Vector3 _stepLabelScale;

        /// <remarks>Called while laying out a recording's vehicles.</remarks>
        private void AllocateLabelGroups(int count)
        {
            _groupOf = new int[count];
            _groupSizes = new int[count];
            _passOf = new int[count];
            _passSizes = new int[count];
            _passX = new float[count];
            _passY = new float[count];
            _passHalfWidths = new float[count];
            _passHalfHeights = new float[count];
            _passDepths = new float[count];
            _passNextInCell = new int[count];
            for (int i = 0; i < count; i++) _groupOf[i] = _NO_GROUP;
            int cells = 64;
            while (cells < count * 2) cells *= 2;
            _cellStamps = new int[cells];
            _cellKeys = new int[cells];
            _cellFirsts = new int[cells];
            _cellMask = cells - 1;
            _groupCursor = 0;
        }

        /// <summary>Hidden as part of another's group.</summary>
        private bool Merged(int vehicle)
        {
            int lead = _groupOf[vehicle];
            return lead != _NO_GROUP && lead != vehicle;
        }

        /// <summary>Its own label shows: it has one, and it isn't folded into another's.</summary>
        private bool ShowsOwnLabel(int vehicle) => HasLabel(vehicle) && !Merged(vehicle);

        /// <summary>Labels that overlap fold into one, or each shows.</summary>
        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetMergeLabels(bool merge)
        {
            if (merge == _mergeLabels) return;
            _mergeLabels = merge;
            _labelRevision++;
            _groupCursor = 0;
            if (!_isLoaded) return;
            // Every label as its own, until a pass groups them again.
            int n = _vehicleCount;
            for (int i = 0; i < n; i++)
            {
                bool was = Merged(i);
                bool led = _groupOf[i] == i && _groupSizes[i] > 1;
                _groupOf[i] = _NO_GROUP;
                _groupSizes[i] = 0;
                if (!_labels[i] || !_visible[i] || !HasLabel(i)) continue;
                if (was || led) SetLabelText(i);
                if (was) _labels[i].gameObject.SetActive(true);
            }
        }

        /// <summary>A few more labels into this pass's groups, and the groups shown when the pass is done.</summary>
        private void GroupLabelsStep()
        {
            if (!_mergeLabels) return;
            int n = _vehicleCount;
            if (_groupCursor == 0 && !StartGroupPass()) return;
            int end = Mathf.Min(_groupCursor + _GROUP_STEP, n);
            float s = _pairLength > 0f ? Mathf.Clamp01((_time - _pairStart) / _pairLength) : 0f;
            float s2 = s * s;
            _stepPowers = new Vector3(s, s2, s2 * s);
            _stepSpread = _inverseScale / _curveScale;
            _stepToWorld = _mapRoot.localToWorldMatrix;
            _stepLabelScale = labelPrefab.transform.localScale * (_labelScale * _preferredScale * _mapRoot.lossyScale.x);
            for (int i = _groupCursor; i < end; i++) GroupLabel(i);
            _groupCursor = end;
            if (end < n) return;
            ShowGroups();
            _groupCursor = 0;
        }

        private bool StartGroupPass()
        {
            VRCPlayerApi viewer = Networking.LocalPlayer;
            if (!Utilities.IsValid(viewer)) return false;
            VRCPlayerApi.TrackingData head = viewer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
            _passEye = head.position;
            _passToView = Quaternion.Inverse(head.rotation);
            _passUp = _passToView * Vector3.up; // Labels stand up in the world, not with the head.
            _passStamp++;
            // Cells twice as big as the biggest label last time, so a lead it overlaps is in its own cell or the next one
            // on the side of the cell it's nearer: four cells to look in, not nine.
            _cellWidth = Mathf.Max(_widestHalf * 4f, _LEAST_CELL);
            _cellHeight = Mathf.Max(_tallestHalf * 4f, _LEAST_CELL);
            _widestHalf = 0f;
            _tallestHalf = 0f;
            return true;
        }

        /// <summary>Puts a label in the group of a lead it overlaps, or starts one. One in focus, or nearer, takes the lead over.</summary>
        private void GroupLabel(int vehicle)
        {
            _passOf[vehicle] = _NO_GROUP;
            if (!_visible[vehicle] || !HasLabel(vehicle) || !_labels[vehicle]) return;

            // Where its panel is, as TV_Placement.cginc puts it: on its vehicle, raised, scaled with the map.
            Vector3 place = _curves[vehicle].MultiplyPoint3x4(_stepPowers);
            place.y += _labelRises[vehicle];
            Vector3 anchor = _passToView * (_stepToWorld.MultiplyPoint3x4(place * _stepSpread) - _passEye);
            if (anchor.z < 0.05f) return; // Behind the viewer, or in their head.
            Vector3 labelScale = _stepLabelScale;
            Vector2 size = _labelSizes[vehicle];
            float width = (size.x * _CHARACTER_WIDTH + _PANEL_PADDING) * labelScale.x;
            float height = (size.y * _LINE_HEIGHT + _PANEL_PADDING) * labelScale.y;
            Vector3 middle = anchor + _passUp * (height * 0.5f);
            if (_labelsRight) middle.x += _RIGHT_GAP * labelScale.x + width * 0.5f;
            float depth = middle.z;
            float x = middle.x / depth, y = middle.y / depth;
            float halfWidth = width * 0.5f / depth, halfHeight = height * 0.5f / depth;
            if (halfWidth > _widestHalf) _widestHalf = halfWidth;
            if (halfHeight > _tallestHalf) _tallestHalf = halfHeight;

            float cellsX = x / _cellWidth, cellsY = y / _cellHeight;
            int cellX = Mathf.FloorToInt(cellsX);
            int cellY = Mathf.FloorToInt(cellsY);
            int keyX = cellX * _CELL_PRIME_X, keyY = cellY * _CELL_PRIME_Y;
            int nextKeyX = cellsX - cellX < 0.5f ? keyX - _CELL_PRIME_X : keyX + _CELL_PRIME_X;
            int nextKeyY = cellsY - cellY < 0.5f ? keyY - _CELL_PRIME_Y : keyY + _CELL_PRIME_Y;
            int lead = LeadIn(keyX ^ keyY, x, y, halfWidth, halfHeight);
            if (lead == _NO_GROUP) lead = LeadIn(nextKeyX ^ keyY, x, y, halfWidth, halfHeight);
            if (lead == _NO_GROUP) lead = LeadIn(keyX ^ nextKeyY, x, y, halfWidth, halfHeight);
            if (lead == _NO_GROUP) lead = LeadIn(nextKeyX ^ nextKeyY, x, y, halfWidth, halfHeight);

            if (lead != _NO_GROUP && !LeadsOver(vehicle, depth, lead))
            {
                _passOf[vehicle] = lead;
                _passSizes[lead]++;
                return;
            }
            _passOf[vehicle] = vehicle;
            _passSizes[vehicle] = 1;
            _passX[vehicle] = x;
            _passY[vehicle] = y;
            _passHalfWidths[vehicle] = halfWidth;
            _passHalfHeights[vehicle] = halfHeight;
            _passDepths[vehicle] = depth;
            AddToCell(vehicle, keyX ^ keyY);
            if (lead == _NO_GROUP) return;
            // It takes the group over.
            _passOf[lead] = vehicle;
            _passSizes[vehicle] += _passSizes[lead];
        }

        /// <summary>Whether a label leads instead of the one it overlaps: what's in focus first, then the nearer.</summary>
        private bool LeadsOver(int vehicle, float depth, int lead)
        {
            bool focused = vehicle == _slot0 || vehicle == _slot1;
            bool leadFocused = lead == _slot0 || lead == _slot1;
            if (focused != leadFocused) return focused;
            return depth < _passDepths[lead];
        }

        /// <returns>The first lead in a cell that a label overlaps, or none.</returns>
        private int LeadIn(int key, float x, float y, float halfWidth, float halfHeight)
        {
            int slot = key & _cellMask;
            while (_cellStamps[slot] == _passStamp && _cellKeys[slot] != key) slot = (slot + 1) & _cellMask;
            if (_cellStamps[slot] != _passStamp) return _NO_GROUP;
            for (int other = _cellFirsts[slot]; other != _NO_GROUP; other = _passNextInCell[other])
            {
                if (_passOf[other] != other) continue; // Taken over since.
                if (Mathf.Abs(_passX[other] - x) >= _passHalfWidths[other] + halfWidth) continue;
                if (Mathf.Abs(_passY[other] - y) >= _passHalfHeights[other] + halfHeight) continue;
                return other;
            }
            return _NO_GROUP;
        }

        private void AddToCell(int vehicle, int key)
        {
            int slot = key & _cellMask;
            while (_cellStamps[slot] == _passStamp && _cellKeys[slot] != key) slot = (slot + 1) & _cellMask;
            if (_cellStamps[slot] != _passStamp)
            {
                _cellStamps[slot] = _passStamp;
                _cellKeys[slot] = key;
                _cellFirsts[slot] = _NO_GROUP;
            }
            _passNextInCell[vehicle] = _cellFirsts[slot];
            _cellFirsts[slot] = vehicle;
        }

        /// <summary>The pass's groups, shown: labels folded into another hide, and a lead whose group changed says so.</summary>
        private void ShowGroups()
        {
            int n = _vehicleCount;
            // A lead that was taken over points at the one that took it, which may have been taken over in turn.
            for (int i = 0; i < n; i++)
            {
                int lead = _passOf[i];
                if (lead == _NO_GROUP) continue;
                while (_passOf[lead] != lead) lead = _passOf[lead];
                _passOf[i] = lead;
            }
            bool changed = false;
            for (int i = 0; i < n; i++)
            {
                int lead = _passOf[i];
                int size = lead == i ? _passSizes[i] : 0;
                int wasLead = _groupOf[i];
                int wasSize = _groupSizes[i];
                if (lead == wasLead && size == wasSize) continue;
                bool wasMerged = Merged(i);
                _groupOf[i] = lead;
                _groupSizes[i] = size;
                changed = true;
                // One that isn't shown now is shown as its own by SetVisible when it's back.
                if (!_labels[i] || !_visible[i] || !HasLabel(i)) continue;
                bool merged = lead != _NO_GROUP && lead != i;
                if (!merged && (size > 1 || wasSize > 1 || wasMerged)) SetLabelText(i);
                if (merged != wasMerged) _labels[i].gameObject.SetActive(!merged);
            }
            if (changed) _labelRevision++;
        }

        #endregion // LABEL GROUPS
    }
}
