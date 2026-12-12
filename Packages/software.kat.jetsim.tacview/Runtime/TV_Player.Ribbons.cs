
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// A trail behind each aircraft like Tacview's: as wide as its wings and banked with them, light on top and dark
    /// underneath, so it shows which way up the aircraft was all along it. One small mesh is a trail's steps along the frame
    /// gaps it reaches over, both its edges and nothing else, and it's drawn once for each aircraft with GPU instancing. The
    /// Ribbon shader works out each step's place along the same curve and rotations the models follow, from the recorded
    /// frames around it, which are rows of a texture: a ring of the frames the trails reach over, each copied in once as the
    /// trails reach it. So while playing, a new frame pair copies in one row and moves which gaps the trails reach over. After
    /// a seek, the rows are copied in about a millisecond a frame, the newest first, and the trails reach as far back as they
    /// have. Uploading the texture is what costs, so it's only as tall as the ring, and while playing, the next frame's row
    /// goes in on a frame of its own, ahead of the pair that needs it.
    /// </remarks>
    public partial class TV_Player
    {
        #region RIBBONS

#if UNITY_ANDROID
        private const int _RIBBON_STEPS = 4; // Steps a frame gap, as the shader's _Steps. Fewer on Quest, for fewer triangles.
#else
        private const int _RIBBON_STEPS = 8; // Steps a frame gap, as the shader's _Steps, so one that rolls hard is smooth.
#endif
        private const int _RIBBON_RING = 129; // Rows the texture has at most, as TV_Ribbon.shader's _Times.
        private const int _RIBBON_MOST_GAPS = _RIBBON_RING - 4; // Frame gaps a trail reaches over at most, with a frame before, two after and one ahead.
        private const float _RIBBON_MILLISECONDS = 1f; // Copying rows in, a frame.
        private const float _RIBBON_PAIR_MILLISECONDS = 0.25f; // The same on the frame a pair is chosen, which costs enough already.
        private const int _INSTANCES = 1023; // A DrawMeshInstanced call's most.

        private Transform _ribbonRoot; // Null without trails.
        private Material _ribbonMaterial;
        private MaterialPropertyBlock[] _ribbonBlocks = new MaterialPropertyBlock[0]; // One a draw call, by their first vehicle.
        private Matrix4x4[] _ribbonMatrices; // All the same, as the shader places them itself.
        private int _ribbonLayer;
        private int _ribbonToWorldId;
        private int _ribbonNowId;
        private int _ribbonFirstGapId;
        private int _ribbonGapsId;
        private int _ribbonFromId;
        private int _ribbonToId;
        private int _ribbonTimesId;
        private bool _ribbonShown; // Drawn each frame.
        private int _ribbonDrawnFrame = -1;
        private System.Diagnostics.Stopwatch _ribbonWatch;
        private float[] _halfSpans = new float[0];

        // The same for every frame of a recording.
        private Mesh _ribbonMesh; // One trail: both edges, a row a step along each gap, and its end.
        private int _ribbonMeshGaps; // The gaps it has.
        private int _ribbonGapSlots; // How many gaps a trail reaches over, for this recording's frame rate.
        private int _ribbonRing; // Rows the texture has: frame f is in row f % this.
        private int _ribbonVehicles = -1;
        private Texture2D _ribbonVehicleTexture; // Per vehicle: its half span and bottom colour, then its top colour.
        private Texture2D _ribbonFrameTexture; // A row a frame: each vehicle's place, then its rotation. As tall as the ring.
        private Color[] _ribbonRow; // One row, as it's copied in.
        private float[] _ribbonTimeRows = new float[_RIBBON_RING];

        // Which frames the ring has: from _ribbonFrom through _ribbonTo, or none when _ribbonTo < _ribbonFrom.
        private int _ribbonFrom;
        private int _ribbonTo = -1;
        private int _ribbonNeedFrom; // The frames the trails reach over now.
        private int _ribbonNeedTo;
        private bool _ribbonFilling; // Not all of them are in yet.
        private int _ribbonAhead = -1; // A frame next to those, in its row already, that the trails don't reach yet, or -1.

        private void PrepareRibbonObjects()
        {
            if (!ribbonPrefab) return;
            _ribbonWatch = new System.Diagnostics.Stopwatch();
            _ribbonToWorldId = VRCShader.PropertyToID("_TrailToWorld");
            _ribbonNowId = VRCShader.PropertyToID("_Now");
            _ribbonFirstGapId = VRCShader.PropertyToID("_FirstGap");
            _ribbonGapsId = VRCShader.PropertyToID("_Gaps");
            _ribbonFromId = VRCShader.PropertyToID("_FrameFrom");
            _ribbonToId = VRCShader.PropertyToID("_FrameTo");
            _ribbonTimesId = VRCShader.PropertyToID("_Times");
            // The prefab's object is only where the trails are, and what weapon trails hang from.
            GameObject ribbon = Instantiate(ribbonPrefab);
            ribbon.name = "Replay Trails";
            ribbon.transform.SetParent(_mapRoot, false);
            ribbon.transform.localRotation = Quaternion.identity;
            _ribbonRoot = ribbon.transform;
            _ribbonLayer = ribbon.layer;
            MeshRenderer ribbonRenderer = ribbon.GetComponent<MeshRenderer>();
            _ribbonMaterial = ribbonRenderer.material;
            ribbonRenderer.enabled = false;
            ribbon.SetActive(true);
            _ribbonMatrices = new Matrix4x4[_INSTANCES];
            for (int i = 0; i < _INSTANCES; i++) _ribbonMatrices[i] = Matrix4x4.identity;
            _ribbonMaterial.SetFloat("_Length", ribbonSeconds);
            _ribbonMaterial.SetFloat("_Alpha", _trailOpacity);
            _ribbonMaterial.SetFloat("_Steps", _RIBBON_STEPS);
            AddCutMaterial(_ribbonMaterial);
        }

        /// <summary>Forgets the last recording's trails.</summary>
        private void PrepareRibbons()
        {
            if (!_ribbonRoot) return;
            HideRibbons();
            _ribbonTo = -1;
            _ribbonAhead = -1;
            _ribbonFilling = false;

            int n = _vehicleCount;
            if (n == 0) return;

            // Enough gaps for the trail's seconds at this recording's frame rate.
            float gapSeconds = _frameCount > 1 ? (_frameTimes[_frameCount - 1] - _frameTimes[0]) / (_frameCount - 1) : 0.25f;
            if (gapSeconds <= 0f) gapSeconds = 0.25f;
            _ribbonGapSlots = Mathf.Clamp(Mathf.CeilToInt(ribbonSeconds / gapSeconds) + 1, 2, _RIBBON_MOST_GAPS);
            if (_ribbonMeshGaps != _ribbonGapSlots) MakeRibbonMesh(_ribbonGapSlots);
            _ribbonRing = _ribbonGapSlots + 4;
            _ribbonMaterial.SetFloat("_Ring", _ribbonRing);

            if (_ribbonVehicles != n || !_ribbonFrameTexture || _ribbonFrameTexture.height != _ribbonRing)
            {
                // Floats, linear, or the client would make them sRGB.
                if (_ribbonFrameTexture) Destroy(_ribbonFrameTexture);
                _ribbonFrameTexture = RibbonTexture(n * 2, _ribbonRing);
                _ribbonMaterial.SetTexture("_Frames", _ribbonFrameTexture);
            }
            if (_ribbonVehicles != n)
            {
                _ribbonVehicles = n;
                _ribbonRow = new Color[n * 2];
                if (_ribbonVehicleTexture) Destroy(_ribbonVehicleTexture);
                _ribbonVehicleTexture = RibbonTexture(n * 2, 1);
                _ribbonMaterial.SetTexture("_Vehicles", _ribbonVehicleTexture);
                int calls = (n + _INSTANCES - 1) / _INSTANCES;
                _ribbonBlocks = new MaterialPropertyBlock[calls];
                for (int c = 0; c < calls; c++)
                {
                    _ribbonBlocks[c] = new MaterialPropertyBlock();
                    _ribbonBlocks[c].SetFloat("_VehicleOffset", c * _INSTANCES);
                }
            }

            var vehicles = new Color[n * 2];
            for (int i = 0; i < n; i++)
            {
                vehicles[i * 2] = new Color(_halfSpans[i], _bottomCodes[i], 0f, 0f);
                vehicles[i * 2 + 1] = _topColors[i];
            }
            _ribbonVehicleTexture.SetPixels(vehicles);
            _ribbonVehicleTexture.Apply(false);
        }

        private static Texture2D RibbonTexture(int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }

        /// <summary>
        /// One trail, clockwise from above so the front is the top: an edge's rows, a step each along each gap and its end,
        /// then the other's. The shader works out where each is from its index.
        /// </summary>
        private void MakeRibbonMesh(int gaps)
        {
            if (_ribbonMesh) Destroy(_ribbonMesh);
            int rows = gaps * _RIBBON_STEPS;
            int half = rows + 1;
            var mesh = new Mesh();
            mesh.vertices = new Vector3[half * 2]; // Only for how many there are.
            var triangles = new int[rows * 6];
            int t = 0;
            for (int v = 0; v < rows; v++)
            {
                triangles[t] = v;
                triangles[t + 1] = v + 1;
                triangles[t + 2] = v + half;
                triangles[t + 3] = v + half;
                triangles[t + 4] = v + 1;
                triangles[t + 5] = v + 1 + half;
                t += 6;
            }
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(1e7f, 1e7f, 1e7f)); // The shader places it.
            mesh.UploadMeshData(true);
            _ribbonMesh = mesh;
            _ribbonMeshGaps = gaps;
            _ribbonMaterial.SetFloat("_GapSlots", gaps);
        }

        /// <summary>
        /// Points the trails at the gaps from the one they reach back to through the pair's, and starts copying in the frames
        /// around them that the ring doesn't have. Once per frame pair, and when frames come in live.
        /// </summary>
        private void ChooseRibbons()
        {
            if (!_ribbonRoot || _pair < 0 || _trailOpacity <= 0f || _vehicleCount == 0) return;
            int lastFrame = _frameCount - 1;
            int firstGap = Mathf.Max(0, _pair - _ribbonGapSlots + 1);
            _ribbonNeedFrom = Mathf.Max(firstGap - 1, 0);
            _ribbonNeedTo = Mathf.Min(_pair + 2, lastFrame);
            // Frames the ring has that are still there, as they were: the recording may be another one, or live, moved along.
            if (_ribbonTo >= _ribbonFrom
                && (_ribbonTo < _ribbonNeedFrom || _ribbonFrom > _ribbonNeedTo || _ribbonTo > lastFrame
                    || _ribbonTimeRows[_ribbonFrom % _ribbonRing] != _frameTimes[_ribbonFrom]
                    || _ribbonTimeRows[_ribbonTo % _ribbonRing] != _frameTimes[_ribbonTo]))
                _ribbonTo = -1;
            if (_ribbonTo < _ribbonFrom)
            {
                _ribbonFrom = _ribbonNeedTo + 1;
                _ribbonTo = _ribbonNeedTo;
            }
            else
            {
                _ribbonFrom = Mathf.Max(_ribbonFrom, _ribbonNeedFrom);
                _ribbonTo = Mathf.Min(_ribbonTo, _ribbonNeedTo);
            }
            _ribbonFilling = true;
            _ribbonWatch.Restart();
            FillRibbons(_RIBBON_PAIR_MILLISECONDS);
        }

        /// <summary>Copies in the missing frames, the newest first, until they're all in or the frame's time is up.</summary>
        private void FillRibbons(float milliseconds)
        {
            bool copied = false;
            while (_ribbonWatch.Elapsed.TotalMilliseconds < milliseconds || !copied)
            {
                int frame;
                if (_ribbonTo < _ribbonNeedTo) frame = ++_ribbonTo;
                else if (_ribbonFrom > _ribbonNeedFrom) frame = --_ribbonFrom;
                else
                {
                    _ribbonFilling = false;
                    break;
                }
                if (frame == _ribbonAhead && _ribbonTimeRows[frame % _ribbonRing] == _frameTimes[frame])
                {
                    _ribbonAhead = -1; // It's in already.
                    continue;
                }
                CopyRibbonRow(frame);
                copied = true;
            }
            if (copied)
            {
                _ribbonFrameTexture.Apply(false);
                _ribbonMaterial.SetFloatArray(_ribbonTimesId, _ribbonTimeRows);
            }
            ApplyRibbonGaps();
        }

        private void CopyRibbonRow(int frame)
        {
            int n = _vehicleCount;
            int at = frame * n;
            Vector3[] positions = _positions;
            Vector4[] rotations = _rotations;
            Color[] row = _ribbonRow;
            for (int i = 0; i < n; i++)
            {
                Vector3 p = positions[at + i];
                row[i * 2] = new Color(p.x, p.y, p.z, 0f);
                row[i * 2 + 1] = rotations[at + i];
            }
            int ringRow = frame % _ribbonRing;
            _ribbonFrameTexture.SetPixels(0, ringRow, n * 2, 1, row);
            _ribbonTimeRows[ringRow] = _frameTimes[frame];
            if (_ribbonAhead >= 0 && _ribbonAhead % _ribbonRing == ringRow && _ribbonAhead != frame) _ribbonAhead = -1;
        }

        /// <summary>
        /// While a replay plays with every frame in, the row the next pair will need, in the ring's spare row, so the frame the pair
        /// changes on doesn't upload the texture as well. Forwards it's the frame after the newest, backwards the one before the
        /// oldest, which both go in the same row.
        /// </summary>
        private void CopyRibbonAhead()
        {
            if (_ribbonTo < _ribbonFrom || _ribbonTo != _ribbonNeedTo || _ribbonFrom != _ribbonNeedFrom) return;
            int frame = _speed < 0f ? _ribbonFrom - 1 : _ribbonTo + 1;
            if (frame < 0 || frame >= _frameCount || frame == _ribbonAhead) return;
            CopyRibbonRow(frame);
            _ribbonAhead = frame;
            _ribbonFrameTexture.Apply(false);
            _ribbonMaterial.SetFloatArray(_ribbonTimesId, _ribbonTimeRows);
        }

        /// <summary>The gaps whose frames are in, from as far back as the trails reach through the pair's.</summary>
        private void ApplyRibbonGaps()
        {
            int lastFrame = _frameCount - 1;
            // The pair's gap needs its two frames; the one after them is only for the curve, and it's the last one until it's in.
            if (_ribbonTo < Mathf.Min(_pair + 1, lastFrame) || _ribbonTo < _ribbonFrom)
            {
                _ribbonShown = false;
                return;
            }
            int firstGap = Mathf.Max(Mathf.Max(0, _pair - _ribbonGapSlots + 1), _ribbonFrom == 0 ? 0 : _ribbonFrom + 1);
            _ribbonMaterial.SetFloat(_ribbonFirstGapId, firstGap);
            _ribbonMaterial.SetFloat(_ribbonGapsId, Mathf.Max(_pair - firstGap + 1, 1));
            _ribbonMaterial.SetFloat(_ribbonFromId, _ribbonFrom);
            _ribbonMaterial.SetFloat(_ribbonToId, _ribbonTo);
            _ribbonShown = _isLoaded && _awake;
        }

        /// <summary>New frames came in live.</summary>
        private void LengthenRibbon()
        {
            if (!_ribbonRoot || _pair < 0 || _trailOpacity <= 0f) return;
            ChooseRibbons();
        }

        /// <summary>Every frame: copies in frames that are missing, and draws, as instanced draws only last a frame.</summary>
        private void DrawRibbons()
        {
            if (_ribbonFilling)
            {
                _ribbonWatch.Restart();
                FillRibbons(_RIBBON_MILLISECONDS);
            }
            else if (_ribbonShown && _isPlaying && !_live) CopyRibbonAhead(); // Live's newest frames come in as it goes.
            if (!_ribbonShown) return;
            _ribbonMaterial.SetMatrix(_ribbonToWorldId, _ribbonRoot.localToWorldMatrix);
            int frame = Time.frameCount;
            if (frame == _ribbonDrawnFrame) return; // Once a frame, however often Update runs.
            _ribbonDrawnFrame = frame;
            int n = _vehicleCount;
            int calls = _ribbonBlocks.Length;
            for (int c = 0; c < calls; c++)
            {
                int count = Mathf.Min(_INSTANCES, n - c * _INSTANCES);
                VRCGraphics.DrawMeshInstanced(_ribbonMesh, 0, _ribbonMaterial, _ribbonMatrices, count, _ribbonBlocks[c],
                    UnityEngine.Rendering.ShadowCastingMode.Off, false, _ribbonLayer);
            }
        }

        /// <summary>The trails were turned on or off.</summary>
        private void ApplyTrailsShown()
        {
            if (!_ribbonRoot) return;
            if (_trailOpacity > 0f)
            {
                if (_isLoaded && _awake) ChooseRibbons();
                return;
            }
            HideRibbons();
            _ribbonFilling = false;
            _ribbonTo = -1; // Frames may come in live meanwhile.
            _ribbonAhead = -1;
        }

        private void HideRibbons()
        {
            _ribbonShown = false;
        }

        #endregion // RIBBONS
    }
}
