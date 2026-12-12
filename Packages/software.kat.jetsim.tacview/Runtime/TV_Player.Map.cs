
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// The map content, such as the baked terrain, is a child of the map root in world metres. It's scaled and moved with
    /// the zoom, so everything on the table is at one scale. Its materials, and the trails', fade out at the edge of the view,
    /// which they know from the map root's place. It's only looked at again when the table moves. What's drawn early can't
    /// blend with the sky, so the part of the map that fades is drawn again, after it.
    /// </remarks>
    public partial class TV_Player
    {
        #region MAP

        private Transform _mapContent; // Null without one.
        private Material[] _cutMaterials; // The ones that cut themselves off.
        private bool _cutStale;
        private int _worldToTableId;
        private int _tableViewId;
        private MeshRenderer[] _mapRenderers = new MeshRenderer[0]; // The ones that can fade.
        private Material[][] _mapWhole = new Material[0][]; // What each is drawn with while all of it is in view,
        private Material[][] _mapRimmed = new Material[0][]; // and while it isn't.
        private bool _mapReachesRim;

        /// <summary>Reads the table, and shows its map at the current zoom.</summary>
        private void PrepareMap()
        {
            _mapRoot = table.MapRoot;
            _worldCentre = table.WorldCentre;
            _tableScale = table.Scale / _mapScale;
            _mapHalfSize = table.MapHalfSize;
            _mapContent = table.MapContent;
            _viewMetres = table.ViewRadius;
            bool first = _cutMaterials == null;
            if (first)
            {
                _worldToTableId = VRCShader.PropertyToID("_WorldToTable");
                _tableViewId = VRCShader.PropertyToID("_TableView");
                FindCutMaterials();
                PrepareRibbonObjects();
            }
            ApplyZoom();
            if (!first) return;
            // Made now rather than by the first recording, which would wait on them. The IDs first, since waking shows the
            // texture once there is one.
            PreparePlacement();
            MakeTexture();
            PrepareDecoySystems();
        }

        private const int _FIT_FRAMES = 32; // Frames looked at.
        private const int _FIT_STEPS = 64; // How far out, in steps,
        private const int _FIT_DOUBLING = 4; // this many to twice as far.
        private const float _FIT_SHARE = 0.95f; // Of the aircraft there that have to fit.
        private const float _FIT_FROM = 6f; // How many times the map's size a recording has to reach to count as bigger than it, more than a world's own flying reaches past its map.

        /// <summary>A recording from a much bigger world, such as another game's, makes the map smaller, so it fits where the map does.</summary>
        private void FitRecording()
        {
            int frames = _frameCount < _FIT_FRAMES ? _frameCount : _FIT_FRAMES;
            int n = _vehicleCount;
            var counts = new int[_FIT_STEPS]; // How many are this far out.
            float perX = 1f / Mathf.Max(_mapHalfSize.x, 1f);
            float perZ = 1f / Mathf.Max(_mapHalfSize.y, 1f);
            for (int f = 0; f < frames; f++)
            {
                int row = (frames > 1 ? f * (_frameCount - 1) / (frames - 1) : 0) * n;
                for (int i = 0; i < n; i++)
                {
                    Vector3 place = _positions[row + i] - _worldCentre;
                    float far = Mathf.Max(Mathf.Abs(place.x) * perX, Mathf.Abs(place.z) * perZ);
                    counts[Mathf.Clamp(Mathf.CeilToInt(Mathf.Log(Mathf.Max(far, 1f), 2f) * _FIT_DOUBLING), 0, _FIT_STEPS - 1)]++;
                }
            }
            int step = -1;
            for (int fits = 0; fits < frames * n * _FIT_SHARE; fits += counts[step]) step++;
            float reach = Mathf.Pow(2f, (float)step / _FIT_DOUBLING);
            if (reach < _FIT_FROM) return;
            _tableScale *= reach;
            _mapHalfSize *= reach;
            ApplyZoom();
        }

        private void FindCutMaterials()
        {
            _cutMaterials = new Material[0];
            if (!_mapContent) return;
            foreach (MeshRenderer mapRenderer in _mapContent.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] own = mapRenderer.materials;
                foreach (Material material in own) AddCutMaterial(material);
                if (own.Length == 1 && mapRimMaterial && own[0] && own[0].HasProperty("_TableView")) AddRim(mapRenderer, own[0]);
            }
        }

        private void AddRim(MeshRenderer mapRenderer, Material map)
        {
            mapRenderer.sharedMaterials = new[] { map, mapRimMaterial };
            Material[] both = mapRenderer.materials; // With a copy of the rim's of its own.
            both[1].SetTexture("_MainTex", both[0].GetTexture("_MainTex"));
            both[1].SetTextureOffset("_MainTex", both[0].GetTextureOffset("_MainTex"));
            both[1].SetTextureScale("_MainTex", both[0].GetTextureScale("_MainTex"));
            both[1].SetColor("_Color", both[0].GetColor("_Color"));
            AddCutMaterial(both[0]);
            AddCutMaterial(both[1]);

            int count = _mapRenderers.Length;
            var renderers = new MeshRenderer[count + 1];
            var whole = new Material[count + 1][];
            var rimmed = new Material[count + 1][];
            _mapRenderers.CopyTo(renderers, 0);
            _mapWhole.CopyTo(whole, 0);
            _mapRimmed.CopyTo(rimmed, 0);
            renderers[count] = mapRenderer;
            whole[count] = new[] { both[0] };
            rimmed[count] = both;
            _mapRenderers = renderers;
            _mapWhole = whole;
            _mapRimmed = rimmed;
            mapRenderer.sharedMaterials = whole[count];
            _mapReachesRim = false;
        }

        /// <summary>The whole map is drawn once more only while some of it fades.</summary>
        private void ApplyRim()
        {
            bool reaches = (_zoomed ? 2f : 1f) * _mapHalfSize.magnitude * _inverseScale > _viewRadius - _viewFade; // Zoomed in, it can be off to a side.
            if (reaches == _mapReachesRim) return;
            _mapReachesRim = reaches;
            int count = _mapRenderers.Length;
            for (int i = 0; i < count; i++) _mapRenderers[i].sharedMaterials = reaches ? _mapRimmed[i] : _mapWhole[i];
        }

        private void AddCutMaterial(Material material)
        {
            if (!material || !material.HasProperty("_TableView") || System.Array.IndexOf(_cutMaterials, material) >= 0) return;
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
            Vector3 position = -Stretched(_worldCentre) * _inverseScale - _shift;
            if (_mapContent) _mapContent.localPosition = position;
            if (_ribbonRoot) _ribbonRoot.localPosition = position;
        }

        private void ScaleContent()
        {
            Vector3 scale = new Vector3(_inverseScale, _inverseScale * _heightScale, _inverseScale);
            if (_mapContent) _mapContent.localScale = scale;
            if (_ribbonRoot)
            {
                _ribbonRoot.localScale = scale;
                _ribbonMaterial.SetFloat("_MapScale", _inverseScale);
                _ribbonMaterial.SetFloat("_WidthScale", _objectScale);
                _ribbonMaterial.SetFloat("_HeightScale", _heightScale);
            }
            ApplyRim();
        }

        private void UpdateCut()
        {
            if (!_cutStale && !_mapRoot.hasChanged)
            {
                if (!_viewScaled) return;
                _viewScaled = false;
                UploadMap(_mapRoot.worldToLocalMatrix); // Only the zoom changed, which the cut materials don't need.
                return;
            }
            _cutStale = false;
            _viewScaled = false;
            _mapRoot.hasChanged = false;
            Matrix4x4 worldToTable = _mapRoot.worldToLocalMatrix;
            Vector4 view = new Vector4(_viewRadius, _viewFade, 1f, 0f);
            foreach (Material material in _cutMaterials)
            {
                material.SetMatrix(_worldToTableId, worldToTable);
                material.SetVector(_tableViewId, view);
            }
            UploadMap(worldToTable);
        }

        #endregion // MAP

        #region SIDES

        // Tacview's own colours, from its Data-ObjectsColors.xml: the icon, the top and bottom of a trail, and the model.
        private readonly string[] _sideNames = { "Red", "Orange", "Yellow", "Green", "Cyan", "Blue", "Violet" };
        private readonly int[] _iconHex = { 0xFF0000, 0xFF7F00, 0xFFC30B, 0x006000, 0x00ACC1, 0x00209F, 0xFE00FD };
        private readonly int[] _topHex = { 0xFCB4B4, 0xF9CFB3, 0xFFFF00, 0xB4FCB4, 0x00FFFF, 0xB4B4FC, 0xFBB4FC };
        private readonly int[] _bottomHex = { 0x900048, 0x974806, 0xFCE205, 0x189C00, 0x00838F, 0x004890, 0x8E0090 };
        private readonly int[] _modelHex = { 0xB80058, 0xE36C09, 0xFFD300, 0x54B400, 0x00ACC1, 0x0054B4, 0xB200B4 };
        private const int _UNKNOWN_ICON = 0x606060;
        private const int _UNKNOWN_TOP = 0xD9D9D9;
        private const int _UNKNOWN_BOTTOM = 0x8E8E8E;
        private const int _UNKNOWN_MODEL = 0xADADAD;

        private string[] _colorNames;
        private Color[] _sideColors = new Color[0]; // The models'.
        private Color[] _iconColors = new Color[0]; // The labels' borders.
        private Color[] _topColors = new Color[0]; // The trails'.
        private float[] _bottomCodes = new float[0]; // The trails' bottoms, as red, green and blue in one number.

        private void PrepareSides()
        {
            if (_sideColors.Length < _vehicleCount)
            {
                _sideColors = new Color[_vehicleCount];
                _iconColors = new Color[_vehicleCount];
                _topColors = new Color[_vehicleCount];
                _bottomCodes = new float[_vehicleCount];
            }
            for (int i = 0; i < _vehicleCount; i++)
            {
                int side = System.Array.IndexOf(_sideNames, _colorNames[i]);
                _sideColors[i] = HexColor(side >= 0 ? _modelHex[side] : _UNKNOWN_MODEL);
                _iconColors[i] = HexColor(side >= 0 ? _iconHex[side] : _UNKNOWN_ICON);
                _labelRevision++;
                _topColors[i] = HexColor(side >= 0 ? _topHex[side] : _UNKNOWN_TOP);
                _bottomCodes[i] = side >= 0 ? _bottomHex[side] : _UNKNOWN_BOTTOM;
            }
        }

        private static Color HexColor(int hex) => new Color(((hex >> 16) & 255) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f, 1f);

        #endregion // SIDES
    }
}
