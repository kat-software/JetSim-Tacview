
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// A trail behind each aircraft like Tacview's: as wide as its wings and banked with them, light on top and dark
    /// underneath, so it shows which way up the aircraft was all along it. The flight is cut into pieces of 32 frame gaps,
    /// and only the pieces the trails reach into have a mesh, for every aircraft together. The Ribbon shader works out the
    /// steps along each gap, 8 of them so one that rolls hard is smooth, along the same curve and rotations the models follow.
    /// So a step's vertices only carry the recorded places and rotations around its gap, which are slices of the recording:
    /// a gap's every step, and both edges of the trail, have the same. Udon copies them in, and only turns the rotations into
    /// something a mesh takes one by one, about a millisecond a frame. A playing replay only sets the time.
    /// </remarks>
    public partial class TV_Player
    {
        #region RIBBONS

        private const int _RIBBON_SEGMENTS = 32; // Frame gaps a piece.
        private const int _RIBBON_STEPS = 8; // Steps a frame gap, as in TV_Ribbon.shader.
        private const int _RIBBON_SLOTS = _RIBBON_SEGMENTS + 1; // A gap's places in a step's block, with its end after the last.
        private const int _RIBBON_FRAMES = _RIBBON_SEGMENTS + 3; // Staged frames: the one before, the piece's and its end, and one after.
        private const int _RIBBON_TURN_CHUNK = 64; // Rotations between clock checks.
        private const int _RIBBON_TRIANGLE_CHUNK = 32;
        private const float _RIBBON_MILLISECONDS = 1f;
        private const float _LONG_SEEK = 1f; // Seconds. Dragging the timeline further than this a frame, pieces would never get done,
        private const float _RIBBON_WAIT = 0.15f; // so they wait until this long after it.

        private Transform _ribbonRoot; // Null without trails.
        private Material _ribbonMaterial;
        private MaterialPropertyBlock _ribbonBlock;
        private int _ribbonNowId;
        private int _ribbonVehiclesId;
        private int _ribbonTimesId;
        private int _ribbonGapsId;
        private int _ribbonCountId;
        private int _ribbonPieceCount;
        private MeshRenderer[] _ribbonRenderers = new MeshRenderer[0];
        private Mesh[] _ribbonMeshes;
        private bool[] _ribbonShaped; // Has the mesh its vertex count and triangles for this many vehicles.
        private int[] _ribbonPieces; // Which piece of the flight each mesh is of, or -1.
        private float[] _halfSpans = new float[0];

        // The same for every piece of a recording.
        private int _ribbonVehicles = -1;
        private Texture2D _ribbonVehicleTexture; // Per vehicle: its half span and bottom colour, then its top colour.
        private int[] _ribbonTriangles;
        private int _ribbonTrianglesMade; // In quads.

        // The mesh being made.
        private System.Diagnostics.Stopwatch _ribbonWatch;
        private int _ribbonSlot = -1; // Or -1 when there's none.
        private int _ribbonCursor; // Rotations turned so far.
        private int _ribbonStage; // Then which part of the mesh is next, from 1, as in BuildRibbon.
        private float _ribbonWait;
        private Vector3[] _ribbonPlaceRows; // A row per staged frame, each every vehicle.
        private Vector4[] _ribbonTurnRows;
        private float[] _ribbonTimeRows = new float[_RIBBON_FRAMES];
        private Vector3[] _ribbonPlaces0; // A gap's frame, the one after, the one before, and the one after that.
        private Vector3[] _ribbonPlaces1;
        private Vector3[] _ribbonPlacesBefore;
        private Vector3[] _ribbonPlacesAfter;
        private Vector4[] _ribbonTurns0; // Rotations at the gap's frame and the one after.
        private Vector4[] _ribbonTurns1;
        private int _ribbonMade = -1; // The piece the arrays are of, and how many of its gaps they have, while watching live.
        private int _ribbonMadeGaps;

        private void PrepareRibbonObjects()
        {
            if (!ribbonPrefab) return;
            _ribbonWatch = new System.Diagnostics.Stopwatch();
            _ribbonBlock = new MaterialPropertyBlock();
            _ribbonNowId = VRCShader.PropertyToID("_Now");
            _ribbonVehiclesId = VRCShader.PropertyToID("_Vehicles");
            _ribbonTimesId = VRCShader.PropertyToID("_Times");
            _ribbonGapsId = VRCShader.PropertyToID("_Gaps");
            _ribbonCountId = VRCShader.PropertyToID("_VehicleCount");
            _ribbonPieceCount = Mathf.CeilToInt(ribbonSeconds * 4f / _RIBBON_SEGMENTS) + 1;
            _ribbonRenderers = new MeshRenderer[_ribbonPieceCount];
            _ribbonMeshes = new Mesh[_ribbonPieceCount];
            _ribbonShaped = new bool[_ribbonPieceCount];
            _ribbonPieces = new int[_ribbonPieceCount];
            for (int i = 0; i < _ribbonPieceCount; i++)
            {
                GameObject ribbon = Instantiate(ribbonPrefab);
                ribbon.name = "Replay Trails " + i;
                ribbon.transform.SetParent(i == 0 ? _mapRoot : _ribbonRoot, false);
                ribbon.transform.localRotation = Quaternion.identity;
                if (i == 0) _ribbonRoot = ribbon.transform;
                MeshRenderer ribbonRenderer = ribbon.GetComponent<MeshRenderer>();
                if (i == 0) _ribbonMaterial = ribbonRenderer.material;
                else ribbonRenderer.sharedMaterial = _ribbonMaterial;
                ribbonRenderer.enabled = false;
                ribbon.SetActive(true);
                var mesh = new Mesh();
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                ribbon.GetComponent<MeshFilter>().sharedMesh = mesh;
                _ribbonRenderers[i] = ribbonRenderer;
                _ribbonMeshes[i] = mesh;
                _ribbonPieces[i] = -1;
            }
            _ribbonMaterial.SetFloat("_Length", ribbonSeconds);
            _ribbonMaterial.SetFloat("_Alpha", _trailOpacity);
            AddCutMaterial(_ribbonMaterial);
        }

        /// <summary>Forgets the last recording's trails.</summary>
        private void PrepareRibbons()
        {
            if (!_ribbonRoot) return;
            HideRibbons();
            _ribbonSlot = -1;
            _ribbonMade = -1;
            for (int i = 0; i < _ribbonPieceCount; i++) _ribbonPieces[i] = -1;

            int n = _vehicleCount;
            if (n == 0) return;
            if (_ribbonVehicles != n)
            {
                _ribbonVehicles = n;
                int count = RibbonHalf(n) * 2;
                _ribbonPlaces0 = new Vector3[count];
                _ribbonPlaces1 = new Vector3[count];
                _ribbonPlacesBefore = new Vector3[count];
                _ribbonPlacesAfter = new Vector3[count];
                _ribbonTurns0 = new Vector4[count];
                _ribbonTurns1 = new Vector4[count];
                _ribbonPlaceRows = new Vector3[_RIBBON_FRAMES * n];
                _ribbonTurnRows = new Vector4[_RIBBON_FRAMES * n];
                _ribbonTriangles = new int[_RIBBON_SEGMENTS * _RIBBON_STEPS * n * 6];
                _ribbonTrianglesMade = 0;
                for (int i = 0; i < _ribbonPieceCount; i++)
                {
                    _ribbonMeshes[i].Clear();
                    _ribbonShaped[i] = false;
                }
                if (_ribbonVehicleTexture) Destroy(_ribbonVehicleTexture);
                // Float, for half spans and colour codes; linear, or the client would make it sRGB.
                _ribbonVehicleTexture = new Texture2D(n * 2, 1, TextureFormat.RGBAFloat, false, true);
                _ribbonVehicleTexture.filterMode = FilterMode.Point;
                _ribbonVehicleTexture.wrapMode = TextureWrapMode.Clamp;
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

        /// <summary>Vertices of one edge: a block a step, each with a slot a gap and its end, each every vehicle.</summary>
        private static int RibbonHalf(int n) => _RIBBON_STEPS * _RIBBON_SLOTS * n;

        /// <summary>Shows the pieces the trails reach into, and starts making the next one that's missing. Once per frame pair.</summary>
        private void ChooseRibbons()
        {
            if (!_ribbonRoot || _pair < 0 || _trailOpacity <= 0f) return;
            int last = _pair / _RIBBON_SEGMENTS;
            int first = last;
            float from = _time - ribbonSeconds;
            while (first > 0 && last - first < _ribbonPieceCount - 1 && _frameTimes[first * _RIBBON_SEGMENTS] > from) first--;

            for (int i = 0; i < _ribbonPieceCount; i++)
            {
                int piece = _ribbonPieces[i];
                bool wanted = piece >= first && piece <= last;
                _ribbonRenderers[i].enabled = wanted && (i != _ribbonSlot || piece == _ribbonMade); // One that only gets longer still shows.
                if (!wanted && i == _ribbonSlot) _ribbonSlot = -1; // Seeked away.
                if (!wanted) _ribbonPieces[i] = -1;
            }
            if (_ribbonSlot >= 0) return;

            // The newest one first.
            for (int piece = last; piece >= first; piece--)
            {
                if (System.Array.IndexOf(_ribbonPieces, piece) >= 0) continue;
                int slot = System.Array.IndexOf(_ribbonPieces, -1);
                if (slot < 0) return;
                _ribbonPieces[slot] = piece;
                StartRibbon(slot);
                _ribbonMade = -1;
                return;
            }
        }

        /// <summary>Makes the newest piece longer, as far as there are frames, while watching live.</summary>
        private void LengthenRibbon()
        {
            if (!_ribbonRoot || _pair < 0 || _trailOpacity <= 0f || _ribbonSlot >= 0) return;
            int piece = _pair / _RIBBON_SEGMENTS;
            int slot = System.Array.IndexOf(_ribbonPieces, piece);
            if (slot < 0) return;
            int gaps = Mathf.Min(_RIBBON_SEGMENTS, _frameCount - 1 - piece * _RIBBON_SEGMENTS);
            if (_ribbonMade == piece && _ribbonMadeGaps >= gaps) return;
            StartRibbon(slot);
        }

        /// <summary>
        /// Stages a piece's frames: the one before it, or its first again at the start, then its own and two after, the last
        /// frame again past the end. Their rotations are turned into vectors a few at a time, in MakeRibbon.
        /// </summary>
        private void StartRibbon(int slot)
        {
            _ribbonSlot = slot;
            _ribbonCursor = 0;
            _ribbonStage = 0;
            int n = _vehicleCount;
            int first = _ribbonPieces[slot] * _RIBBON_SEGMENTS;
            int lastFrame = _frameCount - 1;
            for (int row = 0; row < _RIBBON_FRAMES; row++)
            {
                int frame = Mathf.Clamp(first + row - 1, 0, lastFrame);
                System.Array.Copy(_positions, frame * n, _ribbonPlaceRows, row * n, n);
                _ribbonTimeRows[row] = _frameTimes[frame];
            }
            enabled = true;
        }

        private void MakeRibbon()
        {
            _ribbonWatch.Restart();
            do
            {
                if (_ribbonTrianglesMade < _RIBBON_SEGMENTS * _RIBBON_STEPS * _ribbonVehicles) MakeRibbonTriangles();
                else if (_ribbonStage == 0) MakeRibbonTurns();
                else BuildRibbon();
                if (_ribbonSlot < 0) return;
            } while (_ribbonWatch.Elapsed.TotalMilliseconds < _RIBBON_MILLISECONDS);
        }

        /// <summary>
        /// Clockwise from above, so the front is the top. Row r of a vehicle is gap r / 8's slot in step r % 8's block, and
        /// the row after the last step of a gap is the next gap's first.
        /// </summary>
        private void MakeRibbonTriangles()
        {
            int n = _ribbonVehicles;
            int half = RibbonHalf(n);
            int block = _RIBBON_SLOTS * n;
            int quads = _RIBBON_SEGMENTS * _RIBBON_STEPS * n;
            int end = Mathf.Min(_ribbonTrianglesMade + _RIBBON_TRIANGLE_CHUNK, quads);
            int[] triangles = _ribbonTriangles;
            int t = _ribbonTrianglesMade * 6;
            for (int q = _ribbonTrianglesMade; q < end; q++)
            {
                int row = q / n;
                int vehicle = q - row * n;
                int gap = row / _RIBBON_STEPS;
                int step = row - gap * _RIBBON_STEPS;
                int v = step * block + gap * n + vehicle;
                int next = step + 1 < _RIBBON_STEPS ? v + block : gap * n + n + vehicle;
                triangles[t] = v;
                triangles[t + 1] = next;
                triangles[t + 2] = v + half;
                triangles[t + 3] = v + half;
                triangles[t + 4] = next;
                triangles[t + 5] = next + half;
                t += 6;
            }
            _ribbonTrianglesMade = end;
        }

        /// <summary>A few of the staged rotations into vectors, and the mesh once they're all done.</summary>
        private void MakeRibbonTurns()
        {
            int n = _vehicleCount;
            int first = _ribbonPieces[_ribbonSlot] * _RIBBON_SEGMENTS;
            int lastFrame = _frameCount - 1;
            int count = (_RIBBON_FRAMES - 2) * n; // Only the gaps' own frames and the end: rows 1 to 33.
            int end = Mathf.Min(_ribbonCursor + _RIBBON_TURN_CHUNK, count);
            Quaternion[] rotations = _rotations;
            Vector4[] rows = _ribbonTurnRows;
            for (int c = _ribbonCursor; c < end; c++)
            {
                int row = c / n + 1;
                int vehicle = c - (row - 1) * n;
                int frame = Mathf.Min(first + row - 1, lastFrame);
                Quaternion q = rotations[frame * n + vehicle];
                rows[row * n + vehicle] = new Vector4(q.x, q.y, q.z, q.w);
            }
            _ribbonCursor = end;
            if (end < count) return;
            _ribbonStage = 1;
        }

        /// <summary>
        /// Each vertex gets its gap's frames: a step's block is the staged rows from its slot on, and every step's block and
        /// both edges are the same, doubled until they're filled. From the piece's end on, slots are the last gap again.
        /// One part at a time, as a whole piece of a busy recording takes a few milliseconds.
        /// </summary>
        private void BuildRibbon()
        {
            int n = _vehicleCount;
            int slot = _ribbonSlot;
            Mesh mesh = _ribbonMeshes[slot];
            int gaps = Mathf.Max(Mathf.Min(_RIBBON_SEGMENTS, _frameCount - 1 - _ribbonPieces[slot] * _RIBBON_SEGMENTS), 1);
            switch (_ribbonStage++)
            {
                case 1: RibbonBlocks(_ribbonPlaceRows, 1, _ribbonPlaces0, n, gaps); return;
                case 2: RibbonBlocks(_ribbonPlaceRows, 2, _ribbonPlaces1, n, gaps); return;
                case 3: RibbonBlocks(_ribbonPlaceRows, 0, _ribbonPlacesBefore, n, gaps); return;
                case 4: RibbonBlocks(_ribbonPlaceRows, 3, _ribbonPlacesAfter, n, gaps); return;
                case 5: RibbonTurnBlocks(_ribbonTurnRows, 1, _ribbonTurns0, n, gaps); return;
                case 6: RibbonTurnBlocks(_ribbonTurnRows, 2, _ribbonTurns1, n, gaps); return;
                case 7: mesh.vertices = _ribbonPlaces0; return;
                case 8: mesh.normals = _ribbonPlaces1; return;
                case 9: mesh.tangents = _ribbonTurns0; return;
                case 10: mesh.SetUVs(1, _ribbonPlacesBefore); return;
                case 11: mesh.SetUVs(2, _ribbonPlacesAfter); return;
                case 12: mesh.SetUVs(3, _ribbonTurns1); return;
                case 13:
                    if (_ribbonShaped[slot]) break;
                    mesh.triangles = _ribbonTriangles;
                    _ribbonShaped[slot] = true;
                    return;
            }
            mesh.bounds = new Bounds(_worldCentre, new Vector3(2e5f, 2e5f, 2e5f)); // The shader moves it, and cuts it off.

            _ribbonBlock.Clear();
            _ribbonBlock.SetTexture(_ribbonVehiclesId, _ribbonVehicleTexture);
            _ribbonBlock.SetFloatArray(_ribbonTimesId, _ribbonTimeRows);
            _ribbonBlock.SetFloat(_ribbonGapsId, gaps);
            _ribbonBlock.SetFloat(_ribbonCountId, n);
            _ribbonRenderers[slot].SetPropertyBlock(_ribbonBlock);
            _ribbonRenderers[slot].enabled = _isLoaded && _awake;
            _ribbonMade = _ribbonPieces[slot];
            _ribbonMadeGaps = gaps;
            _ribbonSlot = -1;
            ChooseRibbons(); // In case another one is missing.
        }

        private static void RibbonBlocks(Vector3[] rows, int fromRow, Vector3[] into, int n, int gaps)
        {
            System.Array.Copy(rows, fromRow * n, into, 0, gaps * n);
            int last = (gaps - 1) * n;
            for (int gap = gaps; gap < _RIBBON_SLOTS; gap++) System.Array.Copy(into, last, into, gap * n, n);
            int block = _RIBBON_SLOTS * n;
            int half = RibbonHalf(n);
            for (int filled = block; filled < half; filled *= 2) System.Array.Copy(into, 0, into, filled, Mathf.Min(filled, half - filled));
            System.Array.Copy(into, 0, into, half, half);
        }

        private static void RibbonTurnBlocks(Vector4[] rows, int fromRow, Vector4[] into, int n, int gaps)
        {
            System.Array.Copy(rows, fromRow * n, into, 0, gaps * n);
            int last = (gaps - 1) * n;
            for (int gap = gaps; gap < _RIBBON_SLOTS; gap++) System.Array.Copy(into, last, into, gap * n, n);
            int block = _RIBBON_SLOTS * n;
            int half = RibbonHalf(n);
            for (int filled = block; filled < half; filled *= 2) System.Array.Copy(into, 0, into, filled, Mathf.Min(filled, half - filled));
            System.Array.Copy(into, 0, into, half, half);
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
            if (_ribbonSlot >= 0) _ribbonPieces[_ribbonSlot] = -1; // It isn't done.
            _ribbonSlot = -1;
        }

        private void HideRibbons()
        {
            foreach (MeshRenderer ribbonRenderer in _ribbonRenderers) ribbonRenderer.enabled = false;
        }

        #endregion // RIBBONS
    }
}
