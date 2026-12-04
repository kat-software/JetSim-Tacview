
using TMPro;
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// The shaders place the aircraft, their outlines, lines and labels, so Udon doesn't move them every frame; see
    /// TV_Placement.cginc. They stay parked under the map root, and each renderer's property block says which vehicle it is.
    /// Once per frame pair this uploads every vehicle's curve and its rotations at the pair's two frames as shader globals,
    /// and once per frame how far along the pair the clock is. Globals are the world's, so only one table's aircraft can be
    /// placed this way: the first to ask. Other tables, vehicles past the arrays' end, and models with a material whose shader
    /// doesn't place them are moved in Udon as before.
    /// </remarks>
    public partial class TV_Player
    {
        #region PLACEMENT

        private const int _PLACED_MAX = 1023; // TV_PLACED_MAX in TV_Placement.cginc: the most a shader array holds.
        private const float _PARKED_BOUNDS = 1e5f; // Each placed renderer's, in its own units, so it isn't culled where it's parked.

        private bool _placementReady;
        private bool _placing; // This table's aircraft are placed by the shaders.
        private bool _labelsPlaceable; // The label prefab's materials can be, or there are no labels.
        private bool[] _placed = new bool[0]; // Per vehicle slot: placed by the shaders, with its label.
        private float[] _labelRises = new float[0]; // How far above its vehicle a placed label is, in map units.
        private Vector4[] _turnsFrom = new Vector4[0]; // The rotations at the pair's first frame,
        private Vector4[] _turnsTo = new Vector4[0]; // and at its second.
        private int _turnsPair = -1; // The pair those are for.
        private int _vehicleId;
        private int _riseId;
        private int _curvesId;
        private int _turnsFromId;
        private int _turnsToId;
        private int _powersId;
        private int _mapToWorldId;
        private int _worldToMapId;
        private int _viewId;

        /// <summary>Asks for the shaders once, and gives their arrays their whole length, which their first upload fixes.</summary>
        private void PreparePlacement()
        {
            if (_placementReady) return;
            _placementReady = true;
            _vehicleId = VRCShader.PropertyToID("_TVVehicle");
            _riseId = VRCShader.PropertyToID("_TVRise");
            _curvesId = VRCShader.PropertyToID("_Udon_TV_Curves");
            _turnsFromId = VRCShader.PropertyToID("_Udon_TV_TurnsFrom");
            _turnsToId = VRCShader.PropertyToID("_Udon_TV_TurnsTo");
            _powersId = VRCShader.PropertyToID("_Udon_TV_Powers");
            _mapToWorldId = VRCShader.PropertyToID("_Udon_TV_MapToWorld");
            _worldToMapId = VRCShader.PropertyToID("_Udon_TV_WorldToMap");
            _viewId = VRCShader.PropertyToID("_Udon_TV_View");
            _placing = recorder_Singleton._ClaimPlacement(this);
            if (!_placing) return;
            CheckLabels();
            VRCShader.SetGlobalMatrixArray(_curvesId, new Matrix4x4[_PLACED_MAX]);
            VRCShader.SetGlobalVectorArray(_turnsFromId, new Vector4[_PLACED_MAX]);
            VRCShader.SetGlobalVectorArray(_turnsToId, new Vector4[_PLACED_MAX]);
        }

        /// <summary>Sized for the recording.</summary>
        private void PrepareTurns()
        {
            int count = Mathf.Min(_vehicleCount, _PLACED_MAX);
            _turnsFrom = new Vector4[count];
            _turnsTo = new Vector4[count];
            _turnsPair = -1;
        }

        /// <summary>Whether every material on these renderers has a shader that places it.</summary>
        private bool CanPlace(Renderer[] renderers)
        {
            foreach (Renderer placedRenderer in renderers)
            {
                foreach (Material material in placedRenderer.sharedMaterials)
                    if (!material || !material.HasProperty(_vehicleId)) return false;
            }
            return true;
        }

        /// <summary>Whether the labels made from the prefab can be placed: their panel's and text's shaders do it.</summary>
        private void CheckLabels()
        {
            _labelsPlaceable = true;
            if (!labelPrefab) return;
            Transform panel = labelPrefab.transform.Find("Panel");
            Renderer panelRenderer = panel ? panel.GetComponent<Renderer>() : null;
            TextMeshPro text = labelPrefab.GetComponentInChildren<TextMeshPro>(true);
            _labelsPlaceable = (!panelRenderer || CanPlace(new[] { panelRenderer })) && (!text || CanPlace(new Renderer[] { text.GetComponent<MeshRenderer>() }));
        }

        /// <summary>
        /// Parks a placed vehicle's model and label where the shaders expect them: the model with its recorded point at the map
        /// root, unturned, and the label at the map root. Their renderers' bounds cover the table, wherever it's drawn.
        /// </summary>
        private void Park(int vehicle)
        {
            if (!_placed[vehicle]) return;
            _models[vehicle].SetLocalPositionAndRotation(-_centreOffsets[vehicle], Quaternion.identity);
            Bounds parked = new Bounds(Vector3.zero, Vector3.one * _PARKED_BOUNDS);
            foreach (Renderer modelRenderer in _models[vehicle].GetComponentsInChildren<Renderer>(true))
                modelRenderer.localBounds = parked;
            if (!_labels[vehicle]) return;
            _labels[vehicle].SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (Renderer labelRenderer in _labels[vehicle].GetComponentsInChildren<Renderer>(true))
                labelRenderer.localBounds = parked;
        }

        /// <summary>A label's height over its vehicle, and which one it is, for the shaders.</summary>
        private void PlaceLabel(int vehicle)
        {
            float labelRise = _inverseScale * _objectScale * _LABEL_RISE;
            _labelRises[vehicle] = Mathf.Max(labelHeight, _halfSpans[vehicle] * labelRise);
            ApplyLabel(vehicle);
            TextMeshPro text = _labelTexts[vehicle];
            if (!text) return;
            _propertyBlock.Clear();
            _propertyBlock.SetFloat(_vehicleId, _placed[vehicle] ? vehicle : -1f);
            _propertyBlock.SetFloat(_riseId, _labelRises[vehicle]);
            text.GetComponent<MeshRenderer>().SetPropertyBlock(_propertyBlock);
            _propertyBlock.Clear();
        }

        /// <summary>A pair's curves, and its rotations. Playing on to the next pair, its first rotations are the last pair's second.</summary>
        private void UploadPair(int pair, int next)
        {
            if (!_placing) return;
            int count = _turnsTo.Length;
            int n = _vehicleCount;
            bool stepped = pair == _turnsPair + 1 && next == pair + 1;
            if (stepped)
            {
                Vector4[] turns = _turnsFrom;
                _turnsFrom = _turnsTo;
                _turnsTo = turns;
            }
            int row0 = pair * n;
            int row1 = next * n;
            for (int i = 0; i < count; i++)
            {
                Quaternion q1 = _rotations[row1 + i];
                _turnsTo[i] = new Vector4(q1.x, q1.y, q1.z, q1.w);
                if (stepped) continue;
                Quaternion q0 = _rotations[row0 + i];
                _turnsFrom[i] = new Vector4(q0.x, q0.y, q0.z, q0.w);
            }
            _turnsPair = next == pair + 1 ? pair : -1;
            VRCShader.SetGlobalMatrixArray(_curvesId, _curves);
            VRCShader.SetGlobalVectorArray(_turnsFromId, _turnsFrom);
            VRCShader.SetGlobalVectorArray(_turnsToId, _turnsTo);
        }

        /// <summary>Where the map root is, and how far the view reaches on it.</summary>
        private void UploadMap(Matrix4x4 worldToMap)
        {
            if (!_placing) return;
            VRCShader.SetGlobalMatrix(_worldToMapId, worldToMap);
            VRCShader.SetGlobalMatrix(_mapToWorldId, _mapRoot.localToWorldMatrix);
            VRCShader.SetGlobalVector(_viewId, new Vector4(_viewRadius, _viewFade, 0f, 0f));
        }

        #endregion // PLACEMENT
    }
}
