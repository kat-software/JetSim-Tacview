
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// The map content, such as the baked terrain, is a child of the map root in world metres. It's scaled and moved with
    /// the zoom, so everything on the table is at one scale. Its materials, and the trails', cut themselves off at the
    /// table's edges, which they know from the map root's place. It's only looked at again when the table moves.
    /// </remarks>
    public partial class TV_Player
    {
        #region MAP

        private const float _NO_FLOOR = -1e6f;

        private Transform _mapContent; // Null without one.
        private Material[] _cutMaterials; // The ones that cut themselves off.
        private bool _cutStale;
        private int _worldToTableId;
        private int _tableHalfId;

        /// <summary>Reads the table, and shows its map at the current zoom.</summary>
        private void PrepareMap()
        {
            _mapRoot = table.MapRoot;
            _worldCentre = table.WorldCentre;
            _tableScale = table.Scale;
            _mapHalfSize = table.MapHalfSize;
            _mapContent = table.MapContent;
            if (_cutMaterials == null)
            {
                _worldToTableId = VRCShader.PropertyToID("_WorldToTable");
                _tableHalfId = VRCShader.PropertyToID("_TableHalf");
                FindCutMaterials();
                PrepareRibbonObjects();
            }
            ApplyZoom();
        }

        private void FindCutMaterials()
        {
            _cutMaterials = new Material[0];
            if (!_mapContent) return;
            foreach (Renderer mapRenderer in _mapContent.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in mapRenderer.materials) AddCutMaterial(material);
        }

        private void AddCutMaterial(Material material)
        {
            if (!material || !material.HasProperty("_TableHalf")) return;
            int count = _cutMaterials.Length;
            var grown = new Material[count + 1];
            _cutMaterials.CopyTo(grown, 0);
            grown[count] = material;
            _cutMaterials = grown;
            _cutStale = true;
        }

        /// <summary>Moves what's in world metres to where the view is.</summary>
        private void PlaceContent()
        {
            Vector3 position = -_worldCentre * _inverseScale - _shift;
            if (_mapContent) _mapContent.localPosition = position;
            if (_ribbonRoot) _ribbonRoot.localPosition = position;
        }

        private void ScaleContent()
        {
            Vector3 scale = Vector3.one * _inverseScale;
            if (_mapContent) _mapContent.localScale = scale;
            if (_ribbonRoot)
            {
                _ribbonRoot.localScale = scale;
                _ribbonMaterial.SetFloat("_MapScale", _inverseScale);
            }
            _cutStale = true;
        }

        private void UpdateCut()
        {
            if (!_cutStale && !_mapRoot.hasChanged) return;
            _cutStale = false;
            _mapRoot.hasChanged = false;
            Matrix4x4 worldToTable = _mapRoot.worldToLocalMatrix;
            Vector4 half = new Vector4(_viewX, _viewZ, 1f, _zoomed && followHeight ? -_SUNK : _NO_FLOOR);
            foreach (Material material in _cutMaterials)
            {
                material.SetMatrix(_worldToTableId, worldToTable);
                material.SetVector(_tableHalfId, half);
            }
        }

        #endregion // MAP

        #region SIDES

        private string[] _colorNames;
        private Color[] _sideColors = new Color[0];

        /// <summary>The recording's colour for an aircraft, as Tacview draws it.</summary>
        private static Color SideColor(string colorName)
        {
            switch (colorName)
            {
                case "Red": return new Color(0.92f, 0.2f, 0.18f, 1f);
                case "Orange": return new Color(1f, 0.55f, 0.1f, 1f);
                case "Yellow": return new Color(0.95f, 0.85f, 0.2f, 1f);
                case "Green": return new Color(0.2f, 0.75f, 0.3f, 1f);
                case "Cyan": return new Color(0.1f, 0.75f, 0.9f, 1f);
                case "Blue": return new Color(0.2f, 0.4f, 1f, 1f);
                case "Violet": return new Color(0.65f, 0.35f, 0.95f, 1f);
                default: return new Color(0.75f, 0.75f, 0.75f, 1f);
            }
        }

        #endregion // SIDES
    }
}
