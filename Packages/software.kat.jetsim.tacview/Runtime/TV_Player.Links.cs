
using TMPro;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// A line from each aircraft to the nearest living one of another side, with how far it is halfway along, in nautical
    /// miles. Two that are each other's nearest share one. Who's nearest is worked out once per frame pair, one aircraft a
    /// frame, like the labels; the lines follow the models, and the shaders put the distance halfway between them.
    /// </remarks>
    public partial class TV_Player
    {
        #region LINKS

        private const int _LINK_WIDTH = 6; // Characters, at least.

        private Mesh _linkMesh;
        private Material _linkMaterial;
        private int[] _bandits = new int[0]; // Each vehicle's nearest, or -1.
        private int[] _banditPairs = new int[0]; // The frame pair that's for.
        private int _banditCursor;
        private Vector3[] _places = new Vector3[0]; // Where each visible vehicle is on the table.
        private Transform[] _linkLines = new Transform[0]; // By the vehicle they're from, made when they first show.
        private Transform[] _linkLabels = new Transform[0];
        private TextMeshPro[] _linkTexts = new TextMeshPro[0];
        private Renderer[] _linkPanels = new Renderer[0];
        private bool[] _linkShown = new bool[0];
        private int[] _linkOthers = new int[0]; // Which vehicle each one's label is halfway to, or -1.

        private bool ShowsLinks() => linesPrefab && labelPrefab && (_shown & TV_Preferences._BANDIT_DISTANCE) != 0;

        /// <summary>Forgets the last recording's.</summary>
        private void PrepareLinks()
        {
            HideLinks();
            if (_linkLines.Length < _vehicleCount)
            {
                var lines = new Transform[_vehicleCount];
                var labels = new Transform[_vehicleCount];
                var texts = new TextMeshPro[_vehicleCount];
                var panels = new Renderer[_vehicleCount];
                var shown = new bool[_vehicleCount];
                var others = new int[_vehicleCount];
                _linkLines.CopyTo(lines, 0);
                _linkLabels.CopyTo(labels, 0);
                _linkTexts.CopyTo(texts, 0);
                _linkPanels.CopyTo(panels, 0);
                _linkPanels = panels;
                _linkLines = lines;
                _linkLabels = labels;
                _linkTexts = texts;
                _linkShown = shown;
                _linkOthers = others;
                _bandits = new int[_vehicleCount];
                _banditPairs = new int[_vehicleCount];
                _places = new Vector3[_vehicleCount];
            }
            ForgetBandits();
            int count = _linkOthers.Length;
            for (int i = 0; i < count; i++) _linkOthers[i] = -1;
        }

        private void ForgetBandits()
        {
            int count = _banditPairs.Length;
            for (int i = 0; i < count; i++) _banditPairs[i] = _UNWRITTEN;
        }

        private void HideLinks()
        {
            int count = _linkShown.Length;
            for (int i = 0; i < count; i++) SetLinkShown(i, false);
        }

        private void SetLinkShown(int vehicle, bool shown)
        {
            if (_linkShown[vehicle] == shown) return;
            _linkShown[vehicle] = shown;
            if (!_linkLines[vehicle]) MakeLink(vehicle);
            _linkLines[vehicle].gameObject.SetActive(shown);
            _linkLabels[vehicle].gameObject.SetActive(shown);
        }

        private void MakeLink(int vehicle)
        {
            if (!_linkMesh)
            {
                _linkMesh = new Mesh();
                var vertices = new Vector3[4];
                var along = new Vector3[4];
                var sides = new Vector2[4];
                var which = new Vector2[4];
                var triangles = new int[6];
                AddLine(vertices, along, sides, which, triangles, 0, Vector3.zero, Vector3.forward);
                _linkMesh.vertices = vertices;
                _linkMesh.normals = along;
                _linkMesh.uv = sides;
                _linkMesh.uv2 = which;
                _linkMesh.triangles = triangles;
                _linkMesh.bounds = new Bounds(new Vector3(0f, 0f, 0.5f), new Vector3(0.02f, 0.02f, 1f));
            }
            GameObject line = Instantiate(linesPrefab);
            line.name = "Replay Link " + vehicle;
            line.GetComponent<MeshFilter>().sharedMesh = _linkMesh;
            MeshRenderer lineRenderer = line.GetComponent<MeshRenderer>();
            if (!_linkMaterial)
            {
                _linkMaterial = lineRenderer.material;
                _linkMaterial.SetVector("_Shown", new Vector4(1f, 0f, 0f, 0f));
                _linkMaterial.SetColor("_LiftColor", linkColor);
                AddCutMaterial(_linkMaterial);
                UpdateCut();
            }
            lineRenderer.sharedMaterial = _linkMaterial;
            _linkLines[vehicle] = line.transform;
            line.transform.SetParent(_mapRoot, false);

            GameObject label = Instantiate(labelPrefab);
            label.name = "Replay Distance " + vehicle;
            _linkLabels[vehicle] = label.transform;
            _linkTexts[vehicle] = label.GetComponentInChildren<TextMeshPro>(true);
            label.transform.SetParent(_mapRoot, false);
            ParkLabel(label.transform);
            ScaleLabel(label.transform);
            Transform panel = label.transform.Find("Panel");
            if (panel) _linkPanels[vehicle] = LabelRenderer(panel);
            ApplyLinkLook(vehicle);
            SizePanel(panel, label.transform.Find("Text"), _LINK_WIDTH, 1);
        }

        private void ApplyLinkLooks()
        {
            int count = _linkLabels.Length;
            for (int i = 0; i < count; i++)
                if (_linkLabels[i]) ApplyLinkLook(i);
        }

        private void ApplyLinkLook(int vehicle)
        {
            if (_linkTexts[vehicle])
            {
                Color color = _textMatches && _labelOpacity < _USUAL_OPACITY * 0.5f ? linkColor : _labelTextColor; // Its outline's white, which nobody can read on white.
                color.a = _textOpacity;
                _linkTexts[vehicle].color = color;
                PlaceLabelText(_linkTexts[vehicle], vehicle, _linkOthers[vehicle], LinkDrop());
            }
            if (!_linkPanels[vehicle]) return;
            Color outline = linkColor;
            outline.a = OutlineOpacity();
            _propertyBlock.Clear();
            _propertyBlock.SetColor("_Color", outline);
            _propertyBlock.SetFloat(_vehicleId, vehicle);
            _propertyBlock.SetFloat(_otherId, _linkOthers[vehicle]);
            _propertyBlock.SetFloat(_riseId, LinkDrop());
            _linkPanels[vehicle].SetPropertyBlock(_propertyBlock);
            _propertyBlock.Clear();
        }

        private void ScaleLinkLabels()
        {
            int count = _linkLabels.Length;
            for (int i = 0; i < count; i++)
            {
                if (!_linkLabels[i]) continue;
                ScaleLabel(_linkLabels[i]);
                ApplyLinkLook(i); // Its drop is the label's size.
            }
        }

        /// <summary>Finds the next vehicle's nearest that's out of date, if there is one. Returns whether there was.</summary>
        private bool UpdateNextBandit()
        {
            int n = _vehicleCount;
            for (int step = 0; step < n; step++)
            {
                _banditCursor = _banditCursor + 1 < n ? _banditCursor + 1 : 0;
                int i = _banditCursor;
                if (_banditPairs[i] == _pair) continue;
                _banditPairs[i] = _pair;
                FindBandit(i);
                return true;
            }
            return false;
        }

        private void FindBandit(int vehicle)
        {
            int n = _vehicleCount;
            int row = _pair * n;
            int nearest = -1;
            float least = float.PositiveInfinity;
            if (_present[vehicle] && _planeAlpha[vehicle] > 0f)
            {
                string side = _colorNames[vehicle];
                Vector3 here = _positions[row + vehicle];
                for (int i = 0; i < n; i++)
                {
                    if (_colorNames[i] == side || !_present[i] || _planeAlpha[i] <= 0f) continue;
                    float distance = (_positions[row + i] - here).sqrMagnitude;
                    if (distance >= least) continue;
                    least = distance;
                    nearest = i;
                }
            }
            _bandits[vehicle] = nearest;
            if (nearest < 0) return;
            if (!_linkLines[vehicle]) MakeLink(vehicle);
            string text = (Mathf.Sqrt(least) / _NAUTICAL_MILE).ToString("0.0") + " nm";
            if (_linkTexts[vehicle] && _linkTexts[vehicle].text != text) _linkTexts[vehicle].text = text;
        }

        /// <summary>How far below the line its label's bottom is, in map units, so its middle is on the line.</summary>
        private float LinkDrop() => (_LINE_HEIGHT + _PANEL_PADDING) * -0.5f * _labelScale * _preferredScale * labelPrefab.transform.localScale.y;

        private void PlaceLinks()
        {
            for (int i = 0; i < _vehicleCount; i++)
            {
                int bandit = _bandits[i];
                bool shown = bandit >= 0 && _visible[i] && _banditPairs[i] >= 0 && _visible[bandit] && (bandit > i || _bandits[bandit] != i);
                if (_linkShown[i] != shown) SetLinkShown(i, shown);
                if (!shown) continue;
                if (_linkOthers[i] != bandit)
                {
                    _linkOthers[i] = bandit;
                    ApplyLinkLook(i);
                }
                Vector3 from = _places[i];
                Vector3 way = _places[bandit] - from;
                float length = way.magnitude;
                if (length < 1e-6f) continue;
                Transform line = _linkLines[i];
                line.SetLocalPositionAndRotation(from, Quaternion.LookRotation(way));
                line.localScale = new Vector3(1f, 1f, length);
            }
        }

        #endregion // LINKS
    }
}
