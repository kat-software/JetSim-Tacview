
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// Lines out of each aircraft, as Tacview draws them: the lift vector solid red, and where the nose points, which is the
    /// waterline, dashed in the side's light colour. Tacview has no 3-9 line; it's solid in the light colour, as Tacview's
    /// course line. They're children of the models, scaled so they keep their length on the table until the aircraft is big
    /// enough for them to be as long as they'd really be. So nothing moves them, and the shader draws the ones turned on.
    /// </remarks>
    public partial class TV_Player
    {
        #region LINES

        private const float _LINE_LENGTH = 0.06f; // The lift line's on the table, at least.
        private const float _LINE_METRES = 60f; // And in the world.
        private const float _WATERLINE_LENGTH = 2f; // Times the lift line.
        private const float _WING_LINE_LENGTH = 0.75f; // To each side.

        private Mesh _linesMesh;
        private Material _linesMaterial;
        private float _lineWidth;
        private float _lineThickness = 1f; // The viewer's preference, of that.
        private Transform[] _lines = new Transform[0]; // One per vehicle slot, under its model.

        /// <summary>One mesh for all: a thin quad per line, which the shader turns towards the viewer.</summary>
        private void PrepareLineMesh()
        {
            if (!linesPrefab || _linesMesh) return;
            _linesMesh = new Mesh();
            var vertices = new Vector3[12];
            var along = new Vector3[12];
            var sides = new Vector2[12]; // How far along it, and which side.
            var which = new Vector2[12];
            var triangles = new int[18];
            AddLine(vertices, along, sides, which, triangles, 0, Vector3.zero, Vector3.up);
            AddLine(vertices, along, sides, which, triangles, 1, new Vector3(-_WING_LINE_LENGTH, 0f, 0f), new Vector3(_WING_LINE_LENGTH, 0f, 0f));
            AddLine(vertices, along, sides, which, triangles, 2, Vector3.zero, new Vector3(0f, 0f, _WATERLINE_LENGTH));
            _linesMesh.vertices = vertices;
            _linesMesh.normals = along;
            _linesMesh.uv = sides;
            _linesMesh.uv2 = which;
            _linesMesh.triangles = triangles;
            _linesMesh.bounds = new Bounds(Vector3.zero, Vector3.one * (2f * _WATERLINE_LENGTH));
        }

        private static void AddLine(Vector3[] vertices, Vector3[] along, Vector2[] sides, Vector2[] which, int[] triangles, int line, Vector3 from, Vector3 to)
        {
            int v = line * 4;
            float length = (to - from).magnitude;
            for (int i = 0; i < 4; i++)
            {
                bool end = i >= 2;
                vertices[v + i] = end ? to : from;
                along[v + i] = (to - from).normalized;
                sides[v + i] = new Vector2(end ? length : 0f, i % 2 == 0 ? -1f : 1f);
                which[v + i] = new Vector2(line, 0f);
            }
            int t = line * 6;
            triangles[t] = v;
            triangles[t + 1] = v + 2;
            triangles[t + 2] = v + 1;
            triangles[t + 3] = v + 1;
            triangles[t + 4] = v + 2;
            triangles[t + 5] = v + 3;
        }

        /// <summary>Makes sure a vehicle slot's model has its lines, in its side's colour. Only aircraft have them.</summary>
        private void PrepareLines(int vehicle)
        {
            if (!linesPrefab) return;
            if (!_labelled[vehicle])
            {
                if (_lines[vehicle]) _lines[vehicle].gameObject.SetActive(false);
                return;
            }
            PrepareLineMesh();
            if (!_lines[vehicle])
            {
                GameObject lines = Instantiate(linesPrefab);
                lines.name = "Replay Lines " + vehicle;
                lines.GetComponent<MeshFilter>().sharedMesh = _linesMesh;
                MeshRenderer linesRenderer = lines.GetComponent<MeshRenderer>();
                if (!_linesMaterial)
                {
                    _linesMaterial = linesRenderer.material;
                    _lineWidth = _linesMaterial.GetFloat("_Width");
                    AddCutMaterial(_linesMaterial);
                    ApplyLines();
                }
                linesRenderer.sharedMaterial = _linesMaterial;
                _lines[vehicle] = lines.transform;
                lines.transform.SetParent(_models[vehicle], false);
                lines.transform.localRotation = Quaternion.identity;
            }
            _lines[vehicle].gameObject.SetActive(true); // A ground unit's slot before may have turned them off.
            // From the recorded point.
            Vector3 prefabScale = _modelSources[vehicle].transform.localScale;
            Vector3 centre = _centres[vehicle];
            _lines[vehicle].localPosition = new Vector3(centre.x / prefabScale.x, centre.y / prefabScale.y, centre.z / prefabScale.z);
        }

        /// <summary>In its side's colour, and which vehicle the shader places them as.</summary>
        private void SetLinesBlock(int vehicle)
        {
            if (!_lines[vehicle]) return;
            _propertyBlock.Clear();
            _propertyBlock.SetColor("_Color", _topColors[vehicle]);
            _propertyBlock.SetFloat(_vehicleId, vehicle);
            _lines[vehicle].GetComponent<MeshRenderer>().SetPropertyBlock(_propertyBlock);
            _propertyBlock.Clear();
        }

        /// <summary>The models have the map's scale, so their lines take it back out.</summary>
        private void ScaleLines()
        {
            if (!_linesMaterial) return;
            float length = Mathf.Max(_LINE_LENGTH, _LINE_METRES * _inverseScale * _objectScale);
            _linesMaterial.SetFloat("_Size", length);
            int count = _lines.Length;
            for (int i = 0; i < count; i++)
            {
                if (!_lines[i]) continue;
                Vector3 model = _models[i].localScale;
                _lines[i].localScale = new Vector3(length / model.x, length / model.y, length / model.z);
            }
        }

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetLineThickness(float thickness)
        {
            if (thickness == _lineThickness) return;
            _lineThickness = thickness;
            ApplyLines();
        }

        /// <summary>Which ones the shader draws, and how thick.</summary>
        private void ApplyLines()
        {
            if (!_linesMaterial) return;
            _linesMaterial.SetFloat("_Width", _lineWidth * _lineThickness);
            _linesMaterial.SetVector("_Shown", new Vector4((_shown & TV_Preferences._LIFT_LINE) != 0 ? 1f : 0f, (_shown & TV_Preferences._WING_LINE) != 0 ? 1f : 0f,
                (_shown & TV_Preferences._WATERLINE) != 0 ? 1f : 0f, 0f));
        }

        #endregion // LINES
    }
}
