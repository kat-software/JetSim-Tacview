
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// The shaders place the aircraft, their outlines, lines and labels, so Udon doesn't move them; see TV_Placement.cginc.
    /// They stay parked under the map root, and each renderer's property block says which vehicle it is. Once per frame pair
    /// this writes every vehicle's curve and its newest rotation into a texture, and once per frame how far along the pair the
    /// clock is. The texture and the rest are shader globals, which are the world's, so only the table that's on view sets
    /// them: TV_Recorder lets one table show at a time.
    /// </remarks>
    public partial class TV_Player
    {
        #region PLACEMENT

        private const int _PLACED_ROW = 256; // 1 << TV_PLACED_ROW_BITS in TV_Placement.cginc: vehicles per row of the texture.
        private const int _PLACED_TEXELS = 5; // TV_PLACED_TEXELS: the curve's three rows, and two rotation slots.
        private const float _PARKED_BOUNDS = 1e5f; // Each placed renderer's, in its own units, so it isn't culled where it's parked.

        private bool _placementReady;
        private Texture2D _placements;
        private Color[] _placementTexels = new Color[0];
        private float[] _labelRises = new float[0]; // How far above its vehicle a label is, in map units.
        private int _turnsPair = -1; // The pair the rotations in the texture are for.
        private int _turnsFrom; // Which slot has the pair's first rotation.
        private int _vehicleId;
        private int _otherId;
        private int _riseId;
        private int _placementsId;
        private int _turnsId;
        private int _powersId;
        private int _mapToWorldId;
        private int _worldToMapId;
        private int _viewId;

        private void PreparePlacement()
        {
            if (_placementReady) return;
            _placementReady = true;
            _vehicleId = VRCShader.PropertyToID("_TVVehicle");
            _otherId = VRCShader.PropertyToID("_TVOther");
            _riseId = VRCShader.PropertyToID("_TVRise");
            _placementsId = VRCShader.PropertyToID("_Udon_TV_Placements");
            _turnsId = VRCShader.PropertyToID("_Udon_TV_Turns");
            _powersId = VRCShader.PropertyToID("_Udon_TV_Powers");
            _mapToWorldId = VRCShader.PropertyToID("_Udon_TV_MapToWorld");
            _worldToMapId = VRCShader.PropertyToID("_Udon_TV_WorldToMap");
            _viewId = VRCShader.PropertyToID("_Udon_TV_View");
        }

        /// <summary>A texture with room for the recording's vehicles, which the shaders read once it's on view.</summary>
        private void PrepareTexture()
        {
            MakeTexture();
            _turnsPair = -1;
            if (_awake) ShowPlacement();
        }

        /// <summary>The texture, with room for the recording's vehicles. Kept while it's big enough.</summary>
        private void MakeTexture()
        {
            int rows = Mathf.Max((_vehicleCount + _PLACED_ROW - 1) / _PLACED_ROW, 1);
            if (!_placements || _placements.height < rows)
            {
                if (_placements) Destroy(_placements);
                // Float, for places; linear, or the client would make it sRGB.
                _placements = new Texture2D(_PLACED_ROW * _PLACED_TEXELS, rows, TextureFormat.RGBAFloat, false, true);
                _placements.filterMode = FilterMode.Point;
                _placements.wrapMode = TextureWrapMode.Clamp;
                _placementTexels = new Color[_PLACED_ROW * _PLACED_TEXELS * rows];
            }
        }

        /// <summary>Makes this table's texture the one the shaders read. Called when it comes on view.</summary>
        private void ShowPlacement()
        {
            if (_placements) VRCShader.SetGlobalTexture(_placementsId, _placements);
        }

        /// <summary>
        /// Parks a vehicle's model where the shaders expect it: with its recorded point at the map root, unturned. Its
        /// renderers' bounds cover the table, wherever it's drawn. ParkLabel does the same for a label, at the map root.
        /// </summary>
        private void ParkModel(int vehicle)
        {
            _models[vehicle].SetLocalPositionAndRotation(-_centreOffsets[vehicle], Quaternion.identity);
            Bounds parked = new Bounds(Vector3.zero, Vector3.one * _PARKED_BOUNDS);
            foreach (Renderer modelRenderer in _models[vehicle].GetComponentsInChildren<Renderer>(true))
                modelRenderer.localBounds = parked;
        }

        private void ParkLabel(Transform label)
        {
            label.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            Bounds parked = new Bounds(Vector3.zero, Vector3.one * _PARKED_BOUNDS);
            foreach (Renderer labelRenderer in label.GetComponentsInChildren<Renderer>(true))
                labelRenderer.localBounds = parked;
        }

        /// <summary>A label's height over its vehicle, and which one it is, for the shaders.</summary>
        private void PlaceLabel(int vehicle)
        {
            float labelRise = _inverseScale * _objectScale * _LABEL_RISE;
            _labelRises[vehicle] = Mathf.Max(labelHeight, _halfSpans[vehicle] * labelRise);
            ApplyLabel(vehicle);
            PlaceLabelText(_labelTexts[vehicle], vehicle, -1, _labelRises[vehicle]);
        }

        /// <summary>Which vehicles a label's text goes over, or halfway between, for the shaders.</summary>
        private void PlaceLabelText(TMPro.TextMeshPro text, int vehicle, int other, float rise)
        {
            if (!text) return;
            _propertyBlock.Clear();
            _propertyBlock.SetFloat(_vehicleId, vehicle);
            _propertyBlock.SetFloat(_otherId, other);
            _propertyBlock.SetFloat(_riseId, rise);
            text.GetComponent<MeshRenderer>().SetPropertyBlock(_propertyBlock);
            _propertyBlock.Clear();
        }

        /// <summary>
        /// A pair's curves, and its rotations. Playing on to the next pair, its first rotations are the last pair's second,
        /// so only the new ones are written, into the other slot.
        /// </summary>
        private void UploadPair(int pair, int next)
        {
            int n = _vehicleCount;
            bool stepped = pair == _turnsPair + 1 && next == pair + 1;
            if (stepped) _turnsFrom = 1 - _turnsFrom;
            else _turnsFrom = 0;
            int to = 4 - _turnsFrom; // The slot after the from slot's, as texels 3 and 4.
            int from = 3 + _turnsFrom;
            int row0 = pair * n;
            int row1 = next * n;
            Color[] texels = _placementTexels;
            for (int i = 0; i < n; i++)
            {
                int at = i * _PLACED_TEXELS; // A row holds _PLACED_ROW vehicles, so the texels run on from row to row.
                Matrix4x4 curve = _curves[i];
                texels[at] = curve.GetRow(0);
                texels[at + 1] = curve.GetRow(1);
                texels[at + 2] = curve.GetRow(2);
                Vector4 q1 = _rotations[row1 + i];
                texels[at + to] = new Color(q1.x, q1.y, q1.z, q1.w);
                if (stepped) continue;
                Vector4 q0 = _rotations[row0 + i];
                texels[at + from] = new Color(q0.x, q0.y, q0.z, q0.w);
            }
            _turnsPair = next == pair + 1 ? pair : -1;
            _placements.SetPixels(texels);
            _placements.Apply(false);
            VRCShader.SetGlobalVector(_turnsId, new Vector4(_turnsFrom, 0f, 0f, 0f));
        }

        /// <summary>
        /// Where the map root is, and how far the view reaches on it. The curves were worked out at the scale the frame pair
        /// started at, so a zoom since only scales the map matrices, which spreads the vehicles out without making them bigger,
        /// and the view's radius in the curves' units. Models get as much bigger as they would laid out again, as a size.
        /// </summary>
        private void UploadMap(Matrix4x4 worldToMap)
        {
            if (!_awake || !_placementReady) return; // Nothing's loaded yet, which uploads it again.
            float spread = _inverseScale / _curveScale;
            float size = _inverseScale * _objectScale / _sizeScale;
            Matrix4x4 mapToWorld = _mapRoot.localToWorldMatrix;
            if (spread != 1f)
            {
                mapToWorld = mapToWorld * Matrix4x4.Scale(new Vector3(spread, spread, spread));
                float back = 1f / spread;
                worldToMap = Matrix4x4.Scale(new Vector3(back, back, back)) * worldToMap;
            }
            VRCShader.SetGlobalMatrix(_worldToMapId, worldToMap);
            VRCShader.SetGlobalMatrix(_mapToWorldId, mapToWorld);
            VRCShader.SetGlobalVector(_viewId, new Vector4(_viewRadius / spread, _viewFade / spread, size, 0f));
        }

        #endregion // PLACEMENT
    }
}
