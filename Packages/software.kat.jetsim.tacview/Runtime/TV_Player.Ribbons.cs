
using UnityEngine;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// A trail behind each aircraft, as wide as its wings and banked with them. The flight is cut into pieces of 128 frames,
    /// and only the pieces the trails reach into have a mesh, for every aircraft together. A mesh is made about a
    /// millisecond a frame, in world metres, and then left alone: the shader shows the part of it that's recent, so a
    /// playing replay only sets the time. Two rows of vertices sit on the flight path, with normals out to the wing tips.
    /// </remarks>
    public partial class TV_Player
    {
        #region RIBBONS

        private const int _RIBBON_SEGMENTS = 128; // Frame gaps a piece.
        private const int _RIBBON_PIECES = 3;
        private const int _RIBBON_CHUNK = 16; // Vertices between clock checks.
        private const float _RIBBON_MILLISECONDS = 1f;

        private Transform _ribbonRoot; // Null without trails.
        private Material _ribbonMaterial;
        private int _ribbonNowId;
        private MeshRenderer[] _ribbonRenderers = new MeshRenderer[0];
        private Mesh[] _ribbonMeshes;
        private int[] _ribbonPieces; // Which piece of the flight each mesh is of, or -1.
        private float[] _halfSpans = new float[0];

        // The same for every piece of a recording.
        private int _ribbonVehicles = -1;
        private Color[] _ribbonColors;
        private int[] _ribbonTriangles;

        // The mesh being made.
        private System.Diagnostics.Stopwatch _ribbonWatch;
        private int _ribbonSlot = -1; // Or -1 when there's none.
        private int _ribbonCursor;
        private Vector3[] _ribbonVertices;
        private Vector3[] _ribbonNormals;
        private Vector2[] _ribbonTimes;
        private int[] _ribbonJumps = new int[16];
        private int _ribbonJumpCount;

        private void PrepareRibbonObjects()
        {
            if (!ribbonPrefab) return;
            _ribbonWatch = new System.Diagnostics.Stopwatch();
            _ribbonNowId = VRCShader.PropertyToID("_Now");
            _ribbonRenderers = new MeshRenderer[_RIBBON_PIECES];
            _ribbonMeshes = new Mesh[_RIBBON_PIECES];
            _ribbonPieces = new int[_RIBBON_PIECES];
            for (int i = 0; i < _RIBBON_PIECES; i++)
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
            AddCutMaterial(_ribbonMaterial);
        }

        /// <summary>Forgets the last recording's trails.</summary>
        private void PrepareRibbons()
        {
            if (!_ribbonRoot) return;
            HideRibbons();
            _ribbonSlot = -1;
            for (int i = 0; i < _RIBBON_PIECES; i++) _ribbonPieces[i] = -1;

            int n = _vehicleCount;
            if (n == 0) return;
            int half = (_RIBBON_SEGMENTS + 1) * n;
            if (_ribbonVehicles != n)
            {
                _ribbonVehicles = n;
                _ribbonVertices = new Vector3[half * 2];
                _ribbonNormals = new Vector3[half * 2];
                _ribbonTimes = new Vector2[half * 2];
                _ribbonColors = new Color[half * 2];
                _ribbonTriangles = new int[_RIBBON_SEGMENTS * n * 6];

                // One segment's triangles, then each segment's are the last one's moved on.
                int t = 0;
                int segmentCount = _RIBBON_SEGMENTS * n;
                for (int v = 0; v < segmentCount; v++)
                {
                    _ribbonTriangles[t] = v;
                    _ribbonTriangles[t + 1] = v + n;
                    _ribbonTriangles[t + 2] = v + half;
                    _ribbonTriangles[t + 3] = v + half;
                    _ribbonTriangles[t + 4] = v + n;
                    _ribbonTriangles[t + 5] = v + n + half;
                    t += 6;
                }
                foreach (Mesh mesh in _ribbonMeshes) mesh.Clear();
            }

            // A row of colours, doubled until it fills.
            for (int i = 0; i < n; i++) _ribbonColors[i] = _sideColors[i];
            int filled = n;
            int total = half * 2;
            while (filled < total)
            {
                int copy = Mathf.Min(filled, total - filled);
                System.Array.Copy(_ribbonColors, 0, _ribbonColors, filled, copy);
                filled += copy;
            }
        }

        /// <summary>Shows the pieces the trails reach into, and starts making the next one that's missing. Once per frame pair.</summary>
        private void ChooseRibbons()
        {
            if (!_ribbonRoot || _pair < 0) return;
            int last = _pair / _RIBBON_SEGMENTS;
            int first = last;
            float from = _time - ribbonSeconds;
            while (first > 0 && last - first < _RIBBON_PIECES - 1 && _frameTimes[first * _RIBBON_SEGMENTS] > from) first--;

            for (int i = 0; i < _RIBBON_PIECES; i++)
            {
                int piece = _ribbonPieces[i];
                bool wanted = piece >= first && piece <= last;
                _ribbonRenderers[i].enabled = wanted && i != _ribbonSlot;
                if (!wanted && i == _ribbonSlot) _ribbonSlot = -1; // Seeked away.
                if (!wanted && i != _ribbonSlot) _ribbonPieces[i] = -1;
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
                enabled = true;
                return;
            }
        }

        private void MakeRibbon()
        {
            _ribbonWatch.Restart();
            do
            {
                MakeRibbonChunk();
                if (_ribbonSlot < 0) return;
            } while (_ribbonWatch.Elapsed.TotalMilliseconds < _RIBBON_MILLISECONDS);
        }

        private void MakeRibbonChunk()
        {
            int n = _vehicleCount;
            int firstFrame = _ribbonPieces[_ribbonSlot] * _RIBBON_SEGMENTS;
            int rows = Mathf.Min(_RIBBON_SEGMENTS + 1, _frameCount - firstFrame);
            int count = rows * n;
            int half = (_RIBBON_SEGMENTS + 1) * n;
            int source = firstFrame * n;
            if (_ribbonCursor == 0) System.Array.Copy(_positions, source, _ribbonVertices, 0, count);

            int end = Mathf.Min(_ribbonCursor + _RIBBON_CHUNK, count);
            for (int i = _ribbonCursor; i < end; i++)
            {
                int vehicle = i % n;
                Vector3 tip = _rotations[source + i] * new Vector3(_halfSpans[vehicle], 0f, 0f);
                _ribbonNormals[i] = -tip;
                _ribbonNormals[half + i] = tip;
                int frame = firstFrame + i / n;
                float time = _frameTimes[frame];
                _ribbonTimes[i] = new Vector2(time, 0f);

                // Not across a respawn or a teleport.
                if (i + n >= count) continue;
                float reach = _TELEPORT_SPEED * (_frameTimes[frame + 1] - time);
                if ((_positions[source + i + n] - _positions[source + i]).sqrMagnitude <= reach * reach) continue;
                if (_ribbonJumpCount == _ribbonJumps.Length)
                {
                    var grown = new int[_ribbonJumpCount * 2];
                    _ribbonJumps.CopyTo(grown, 0);
                    _ribbonJumps = grown;
                }
                _ribbonJumps[_ribbonJumpCount++] = i;
            }
            _ribbonCursor = end;
            if (end < count) return;

            // After the last frame, every row is the last one again, so it has no size.
            while (count < half)
            {
                System.Array.Copy(_ribbonVertices, count - n, _ribbonVertices, count, n);
                System.Array.Copy(_ribbonNormals, count - n, _ribbonNormals, count, n);
                System.Array.Copy(_ribbonNormals, half + count - n, _ribbonNormals, half + count, n);
                System.Array.Copy(_ribbonTimes, count - n, _ribbonTimes, count, n);
                count += n;
            }
            System.Array.Copy(_ribbonVertices, 0, _ribbonVertices, half, half);
            System.Array.Copy(_ribbonTimes, 0, _ribbonTimes, half, half);

            int[] triangles = _ribbonTriangles;
            if (_ribbonJumpCount > 0)
            {
                triangles = (int[])_ribbonTriangles.Clone();
                for (int j = 0; j < _ribbonJumpCount; j++) System.Array.Clear(triangles, _ribbonJumps[j] * 6, 6);
            }

            Mesh mesh = _ribbonMeshes[_ribbonSlot];
            mesh.vertices = _ribbonVertices;
            mesh.normals = _ribbonNormals;
            mesh.uv = _ribbonTimes;
            mesh.colors = _ribbonColors;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(_worldCentre, new Vector3(2e5f, 2e5f, 2e5f)); // The shader moves it, and cuts it off.
            _ribbonRenderers[_ribbonSlot].enabled = _isLoaded && _awake;
            _ribbonSlot = -1;
            ChooseRibbons(); // In case another one is missing.
        }

        private void HideRibbons()
        {
            foreach (MeshRenderer ribbonRenderer in _ribbonRenderers) ribbonRenderer.enabled = false;
        }

        #endregion // RIBBONS
    }
}
