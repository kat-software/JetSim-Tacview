
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// A trail behind each aircraft like Tacview's: as wide as its wings and banked with them, light on top and dark
    /// underneath, so it shows which way up the aircraft was all along it. The flight is cut into pieces of 32 frames, and
    /// only the pieces the trails reach into have a mesh, for every aircraft together. A mesh is made about a millisecond a
    /// frame, in world metres, along the same curve and rotations the models follow, and then left alone: the shader shows
    /// the part of it that's recent, so a playing replay only sets the time. Two rows of vertices sit on the flight path,
    /// with normals out to the wing tips.
    /// </remarks>
    public partial class TV_Player
    {
        #region RIBBONS

        private const int _RIBBON_SEGMENTS = 32; // Frame gaps a piece.
        private const int _RIBBON_STEPS = 8; // Steps a frame gap, so one that rolls hard is smooth.
        private const int _RIBBON_ROWS = _RIBBON_SEGMENTS * _RIBBON_STEPS + 1;
        private const int _RIBBON_CHUNK = 2; // Frame gaps of an aircraft between clock checks.
        private const int _RIBBON_TRIANGLE_CHUNK = 32;
        private const float _RIBBON_MILLISECONDS = 1f;
        private const float _LONG_SEEK = 1f; // Seconds. Dragging the timeline further than this a frame, pieces would never get done,
        private const float _RIBBON_WAIT = 0.15f; // so they wait until this long after it.

        private Transform _ribbonRoot; // Null without trails.
        private Material _ribbonMaterial;
        private int _ribbonNowId;
        private int _ribbonPieceCount;
        private MeshRenderer[] _ribbonRenderers = new MeshRenderer[0];
        private Mesh[] _ribbonMeshes;
        private int[] _ribbonPieces; // Which piece of the flight each mesh is of, or -1.
        private float[] _halfSpans = new float[0];

        // The same for every piece of a recording.
        private int _ribbonVehicles = -1;
        private Color[] _ribbonColors; // The top colours. Alpha is which edge it is.
        private int[] _ribbonTriangles;
        private int _ribbonTrianglesMade; // In quads.

        // The mesh being made.
        private System.Diagnostics.Stopwatch _ribbonWatch;
        private int _ribbonSlot = -1; // Or -1 when there's none.
        private int _ribbonCursor;
        private float _ribbonWait;
        private Vector3[] _ribbonVertices;
        private Vector3[] _ribbonNormals;
        private Vector4[] _ribbonTangents; // The way it was flown, for the shader to know how wide it is on the screen, and how far turning moved a wing tip.
        private Vector2[] _ribbonTimes; // With the bottom colour, negative where the aircraft flies backwards.
        private int[] _ribbonJumps = new int[16];
        private int _ribbonJumpCount;
        private int _ribbonMade = -1; // The piece the arrays are of, and how many of its gaps they have, while watching live.
        private int _ribbonMadeGaps;
        private Matrix4x4 _ribbonBasis; // For the frame gap being done.

        private void PrepareRibbonObjects()
        {
            if (!ribbonPrefab) return;
            _ribbonWatch = new System.Diagnostics.Stopwatch();
            _ribbonNowId = VRCShader.PropertyToID("_Now");
            _ribbonPieceCount = Mathf.CeilToInt(ribbonSeconds * 4f / _RIBBON_SEGMENTS) + 1;
            _ribbonRenderers = new MeshRenderer[_ribbonPieceCount];
            _ribbonMeshes = new Mesh[_ribbonPieceCount];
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
            int half = _RIBBON_ROWS * n;
            if (_ribbonVehicles != n)
            {
                _ribbonVehicles = n;
                _ribbonVertices = new Vector3[half * 2];
                _ribbonNormals = new Vector3[half * 2];
                _ribbonTangents = new Vector4[half * 2];
                _ribbonTimes = new Vector2[half * 2];
                _ribbonColors = new Color[half * 2];
                _ribbonTriangles = new int[(_RIBBON_ROWS - 1) * n * 6];
                _ribbonTrianglesMade = 0;
                foreach (Mesh mesh in _ribbonMeshes) mesh.Clear();
            }

            // A row of colours for each edge, doubled until it fills that half.
            for (int edge = 0; edge < 2; edge++)
            {
                int start = edge * half;
                for (int i = 0; i < n; i++)
                {
                    Color color = _topColors[i];
                    color.a = edge;
                    _ribbonColors[start + i] = color;
                }
                for (int filled = n; filled < half; filled *= 2)
                    System.Array.Copy(_ribbonColors, start, _ribbonColors, start + filled, Mathf.Min(filled, half - filled));
            }
        }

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
                _ribbonSlot = slot;
                _ribbonCursor = 0;
                _ribbonJumpCount = 0;
                _ribbonMade = -1;
                enabled = true;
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
            _ribbonSlot = slot;
            if (_ribbonMade == piece) _ribbonCursor = Mathf.Max(_ribbonMadeGaps - 1, 0) * _vehicleCount; // The last one didn't know the frame after it.
            else
            {
                // The arrays have another piece in them.
                _ribbonCursor = 0;
                _ribbonJumpCount = 0;
            }
            enabled = true;
        }

        private void MakeRibbon()
        {
            _ribbonWatch.Restart();
            do
            {
                if (_ribbonTrianglesMade < (_RIBBON_ROWS - 1) * _ribbonVehicles) MakeRibbonTriangles();
                else MakeRibbonChunk();
                if (_ribbonSlot < 0) return;
            } while (_ribbonWatch.Elapsed.TotalMilliseconds < _RIBBON_MILLISECONDS);
        }

        private void MakeRibbonTriangles()
        {
            int n = _ribbonVehicles;
            int half = _RIBBON_ROWS * n;
            int quads = (_RIBBON_ROWS - 1) * n;
            int end = Mathf.Min(_ribbonTrianglesMade + _RIBBON_TRIANGLE_CHUNK, quads);
            int[] triangles = _ribbonTriangles;
            // Clockwise from above, so the front is the top.
            int t = _ribbonTrianglesMade * 6;
            for (int v = _ribbonTrianglesMade; v < end; v++)
            {
                triangles[t] = v;
                triangles[t + 1] = v + n;
                triangles[t + 2] = v + half;
                triangles[t + 3] = v + half;
                triangles[t + 4] = v + n;
                triangles[t + 5] = v + n + half;
                t += 6;
            }
            _ribbonTrianglesMade = end;
        }

        /// <summary>A few frame gaps of aircraft: where each step of them is, and where its wing tips are.</summary>
        private void MakeRibbonChunk()
        {
            int n = _vehicleCount;
            int firstFrame = _ribbonPieces[_ribbonSlot] * _RIBBON_SEGMENTS;
            int gaps = Mathf.Min(_RIBBON_SEGMENTS, _frameCount - 1 - firstFrame);
            int count = gaps * n;
            int half = _RIBBON_ROWS * n;
            int end = Mathf.Min(_ribbonCursor + _RIBBON_CHUNK, count);
            for (int c = _ribbonCursor; c < end; c++)
            {
                int vehicle = c % n;
                int gap = c / n;
                int frame = firstFrame + gap;
                int next = frame + 1;
                int before = frame > 0 ? frame - 1 : 0;
                int after = next + 1 < _frameCount ? next + 1 : next;
                float t0 = _frameTimes[frame];
                float length = _frameTimes[next] - t0;
                if (vehicle == 0) _ribbonBasis = CurveBasis(_frameTimes[before], t0, _frameTimes[next], _frameTimes[after]);

                Vector3 p0 = _positions[frame * n + vehicle];
                Vector3 p1 = _positions[next * n + vehicle];
                Vector3 pBefore = _positions[before * n + vehicle];
                Vector3 pAfter = _positions[after * n + vehicle];
                Quaternion q0 = _rotations[frame * n + vehicle];
                Quaternion q1 = _rotations[next * n + vehicle];
                int slot = gap * _RIBBON_STEPS * n + vehicle;
                if (p0.Equals(p1) && p0.Equals(pBefore) && p0.Equals(pAfter) && q0.Equals(q1))
                {
                    // Parked, or a ground unit. Every step is the same place, so it has no size and needs no curve.
                    Vector3 stillRight = q0 * new Vector3(_halfSpans[vehicle], 0f, 0f);
                    Vector3 stillLeft = -stillRight;
                    float stillBottom = _bottomCodes[vehicle];
                    int rows = gap + 1 < gaps ? _RIBBON_STEPS : _RIBBON_STEPS + 1;
                    for (int step = 0; step < rows; step++)
                    {
                        _ribbonVertices[slot] = p0;
                        _ribbonTangents[slot] = Vector4.zero;
                        _ribbonNormals[slot] = stillLeft;
                        _ribbonNormals[half + slot] = stillRight;
                        _ribbonTimes[slot] = new Vector2(t0 + length * (step * (1f / _RIBBON_STEPS)), stillBottom);
                        slot += n;
                    }
                    continue;
                }
                Vector3 move = p1 - p0;
                float reach = _TELEPORT_SPEED * length;
                // Not across a respawn or a teleport, and not bent towards one.
                if (move.sqrMagnitude > reach * reach) AddRibbonJump(c);
                float reachBefore = _TELEPORT_SPEED * (t0 - _frameTimes[before]);
                if ((p0 - pBefore).sqrMagnitude > reachBefore * reachBefore) pBefore = p0 - move;
                float reachAfter = _TELEPORT_SPEED * (_frameTimes[after] - _frameTimes[next]);
                if ((pAfter - p1).sqrMagnitude > reachAfter * reachAfter) pAfter = p1 + move;

                Matrix4x4 curve = new Matrix4x4(pBefore, p0, p1, pAfter) * _ribbonBasis;
                Vector3 tip = new Vector3(_halfSpans[vehicle], 0f, 0f);
                Vector3 lastRight = q1 * tip;
                curve.m30 = Vector3.Distance(lastRight, q0 * tip); // For the tangents' w.
                // Flying backwards, the front of the mesh is the bottom.
                float bottom = Vector3.Dot(q0 * Vector3.forward, move) < -0.5f ? -_bottomCodes[vehicle] : _bottomCodes[vehicle];
                for (int step = 0; step < _RIBBON_STEPS; step++)
                {
                    float s = step * (1f / _RIBBON_STEPS);
                    float s2 = s * s;
                    Vector3 right = Quaternion.Slerp(q0, q1, s) * tip;
                    _ribbonVertices[slot] = curve.MultiplyPoint3x4(new Vector3(s, s2, s2 * s));
                    _ribbonTangents[slot] = curve * new Vector4(1f, 2f * s, 3f * s2, 0f);
                    _ribbonNormals[slot] = -right;
                    _ribbonNormals[half + slot] = right;
                    _ribbonTimes[slot] = new Vector2(t0 + length * s, bottom);
                    slot += n;
                }
                if (gap + 1 < gaps) continue;

                // The last frame ends it.
                _ribbonVertices[slot] = p1;
                _ribbonTangents[slot] = curve * new Vector4(1f, 2f, 3f, 0f);
                _ribbonNormals[slot] = -lastRight;
                _ribbonNormals[half + slot] = lastRight;
                _ribbonTimes[slot] = new Vector2(t0 + length, bottom);
            }
            _ribbonCursor = end;
            if (end < count) return;

            // After it every row is that one again, so it has no size: doubled until it fills them.
            int lastRow = gaps * _RIBBON_STEPS * n;
            int room = half - lastRow;
            for (int filled = n; filled < room; filled *= 2)
            {
                int more = Mathf.Min(filled, room - filled);
                System.Array.Copy(_ribbonVertices, lastRow, _ribbonVertices, lastRow + filled, more);
                System.Array.Copy(_ribbonTangents, lastRow, _ribbonTangents, lastRow + filled, more);
                System.Array.Copy(_ribbonTimes, lastRow, _ribbonTimes, lastRow + filled, more);
                System.Array.Copy(_ribbonNormals, lastRow, _ribbonNormals, lastRow + filled, more);
                System.Array.Copy(_ribbonNormals, half + lastRow, _ribbonNormals, half + lastRow + filled, more);
            }
            _ribbonMade = _ribbonPieces[_ribbonSlot];
            _ribbonMadeGaps = gaps;

            System.Array.Copy(_ribbonVertices, 0, _ribbonVertices, half, half);
            System.Array.Copy(_ribbonTimes, 0, _ribbonTimes, half, half);
            System.Array.Copy(_ribbonTangents, 0, _ribbonTangents, half, half);

            int[] triangles = _ribbonTriangles;
            if (_ribbonJumpCount > 0)
            {
                triangles = (int[])_ribbonTriangles.Clone();
                for (int j = 0; j < _ribbonJumpCount; j++)
                {
                    int jump = _ribbonJumps[j];
                    int quad = jump / n * _RIBBON_STEPS * n + jump % n;
                    for (int step = 0; step < _RIBBON_STEPS; step++) System.Array.Clear(triangles, (quad + step * n) * 6, 6);
                }
            }

            Mesh mesh = _ribbonMeshes[_ribbonSlot];
            mesh.vertices = _ribbonVertices;
            mesh.normals = _ribbonNormals;
            mesh.tangents = _ribbonTangents;
            mesh.uv = _ribbonTimes;
            mesh.colors = _ribbonColors;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(_worldCentre, new Vector3(2e5f, 2e5f, 2e5f)); // The shader moves it, and cuts it off.
            _ribbonRenderers[_ribbonSlot].enabled = _isLoaded && _awake;
            _ribbonSlot = -1;
            ChooseRibbons(); // In case another one is missing.
        }

        private void AddRibbonJump(int gap)
        {
            if (_ribbonJumpCount == _ribbonJumps.Length)
            {
                var grown = new int[_ribbonJumpCount * 2];
                _ribbonJumps.CopyTo(grown, 0);
                _ribbonJumps = grown;
            }
            _ribbonJumps[_ribbonJumpCount++] = gap;
        }

        /// <summary>
        /// What SetPair's curve is made with, in metres: the four frames around a gap times it, by the powers of the share of
        /// the gap, is where the aircraft is.
        /// </summary>
        private static Matrix4x4 CurveBasis(float before, float t0, float t1, float after)
        {
            float length = t1 - t0;
            float spanIn = t1 - before;
            float spanOut = after - t0;
            float a = spanIn > 0f ? length / spanIn : 0f;
            float b = spanOut > 0f ? length / spanOut : 0f;
            return new Matrix4x4(
                new Vector4(-a, 0f, a, 0f),
                new Vector4(2f * a, b - 3f, 3f - 2f * a, -b),
                new Vector4(-a, 2f - b, a - 2f, b),
                new Vector4(0f, 1f, 0f, 0f));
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
