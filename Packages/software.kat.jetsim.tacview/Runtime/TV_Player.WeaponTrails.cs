
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// A line behind each missile and bomb, in its launcher's light colour, for as long as the aircraft's trails. Its whole
    /// flight is one mesh, made one a frame when they're first shown and then left alone: like the aircraft's trails, the shader shows the
    /// part of it that's recent.
    /// </remarks>
    public partial class TV_Player
    {
        #region WEAPON TRAILS

        private const int _WEAPON_TRAIL_ROWS = 96;
        private const int _BOMB_TRAIL_ROWS = 32; // Its fall is smoother.

        private int[] _trackLaunchers = new int[0];
        private int[] _trackTrails = new int[0]; // Each track's trail in the pool, or -1.
        private MeshRenderer[] _weaponTrails = new MeshRenderer[0];
        private Mesh[] _weaponTrailMeshes = new Mesh[0];
        private int[] _weaponTrailTracks = new int[0]; // The track each one shows, or -1.
        private int _weaponTrailWanted = -1; // The track whose trail is made next, or -1.
        private Material _weaponTrailMaterial;
        private int[] _weaponTrailTriangles = new int[0]; // For the most rows.

        private bool ShowsWeaponTrails() => weaponTrailPrefab && _ribbonRoot && _trailOpacity > 0f;

        /// <summary>Forgets the last recording's.</summary>
        private void PrepareWeaponTrails()
        {
            HideWeaponTrails();
            if (_trackTrails.Length < _trackCount) _trackTrails = new int[_trackCount];
            for (int t = 0; t < _trackCount; t++) _trackTrails[t] = -1;
        }

        private void HideWeaponTrails()
        {
            _weaponTrailWanted = -1;
            int trails = _weaponTrails.Length;
            for (int i = 0; i < trails; i++)
            {
                int track = _weaponTrailTracks[i];
                if (track >= 0) HideWeaponTrail(track);
            }
        }

        /// <summary>Those of weapons that aren't launched yet, after going back. The others stay as they are.</summary>
        private void HideLaterWeaponTrails(float time)
        {
            int trails = _weaponTrails.Length;
            for (int i = 0; i < trails; i++)
            {
                int track = _weaponTrailTracks[i];
                if (track >= 0 && _trackStarts[track] > time) HideWeaponTrail(track);
            }
        }

        private void HideWeaponTrail(int track)
        {
            int trail = _trackTrails[track];
            if (trail < 0) return;
            _trackTrails[track] = -1;
            _weaponTrailTracks[trail] = -1;
            _weaponTrails[trail].enabled = false;
        }

        /// <summary>Makes the one that's wanted, and finds the next.</summary>
        private void MakeNextWeaponTrail()
        {
            ShowWeaponTrail(_weaponTrailWanted);
            _weaponTrailWanted = -1;
            for (int i = _activeCount - 1; i >= 0; i--)
            {
                int track = _activeTracks[i];
                if (_trackTrails[track] >= 0) continue;
                _weaponTrailWanted = track;
                return;
            }
        }

        private void ShowWeaponTrail(int track)
        {
            if (_trackTrails[track] >= 0) return;
            int trail = System.Array.IndexOf(_weaponTrailTracks, -1);
            if (trail < 0) trail = AddWeaponTrail();
            _weaponTrailTracks[trail] = track;
            _trackTrails[track] = trail;
            _weaponTrails[trail].enabled = MakeWeaponTrail(track, _weaponTrailMeshes[trail]);
        }

        private int AddWeaponTrail()
        {
            int count = _weaponTrails.Length;
            var renderers = new MeshRenderer[count + 1];
            var meshes = new Mesh[count + 1];
            var tracks = new int[count + 1];
            _weaponTrails.CopyTo(renderers, 0);
            _weaponTrailMeshes.CopyTo(meshes, 0);
            _weaponTrailTracks.CopyTo(tracks, 0);

            GameObject trail = Instantiate(weaponTrailPrefab);
            trail.name = "Replay Weapon Trail " + count;
            trail.transform.SetParent(_ribbonRoot, false);
            MeshRenderer trailRenderer = trail.GetComponent<MeshRenderer>();
            if (!_weaponTrailMaterial)
            {
                _weaponTrailMaterial = trailRenderer.material;
                _weaponTrailMaterial.SetFloat("_Length", ribbonSeconds);
                _weaponTrailMaterial.SetFloat(_ribbonNowId, _time);
                AddCutMaterial(_weaponTrailMaterial);
                UpdateCut();
            }
            trailRenderer.sharedMaterial = _weaponTrailMaterial;
            var mesh = new Mesh();
            trail.GetComponent<MeshFilter>().sharedMesh = mesh;
            trail.SetActive(true);
            renderers[count] = trailRenderer;
            meshes[count] = mesh;
            _weaponTrails = renderers;
            _weaponTrailMeshes = meshes;
            _weaponTrailTracks = tracks;
            return count;
        }

        /// <summary>The whole flight of a weapon. Returns false if there's nothing to show.</summary>
        private bool MakeWeaponTrail(int track, Mesh mesh)
        {
            bool bomb = _trackKinds[track] == _WEAPON_BOMB;
            int first = bomb ? 0 : _trackSampleStarts[track];
            int samples = bomb ? _BOMB_TRAIL_ROWS : _trackSampleCounts[track];
            if (samples < 2) return false;
            int rows = samples < _WEAPON_TRAIL_ROWS ? samples : _WEAPON_TRAIL_ROWS;
            bool toEnd = !bomb && _trackExploded[track] && rows < _WEAPON_TRAIL_ROWS && _trackEnds[track] > _weaponTimes[first + samples - 1];
            if (toEnd) rows++;

            var places = new Vector3[rows];
            var times = new float[rows];
            float start = bomb ? _trackReleaseTimes[track] : 0f;
            float end = _live ? Mathf.Min(_trackEnds[track], Mathf.Max(_frameTimes[_frameCount - 1], start) + _LIVE_AHEAD) : _trackEnds[track]; // One still in the air falls on.
            float step = bomb ? (end - start) / (rows - 1) : 0f;
            int sampled = toEnd ? rows - 1 : rows;
            for (int i = 0; i < sampled; i++)
            {
                if (bomb)
                {
                    places[i] = BombPosition(track, step * i);
                    times[i] = start + step * i;
                    continue;
                }
                int sample = first + i * (samples - 1) / (sampled - 1);
                places[i] = _weaponPositions[sample];
                times[i] = _weaponTimes[sample];
            }
            if (toEnd)
            {
                places[sampled] = _trackEndPositions[track];
                times[sampled] = _trackEnds[track];
            }

            int launcher = _trackLaunchers[track];
            Color color = launcher >= 0 && launcher < _vehicleCount ? _topColors[launcher] : Color.white;
            int count = rows * 2;
            var vertices = new Vector3[count];
            var normals = new Vector3[count];
            var uvs = new Vector2[count];
            var colors = new Color[count];
            int last = rows - 1;
            for (int i = 0; i < rows; i++)
            {
                Vector3 place = places[i];
                Vector3 way = (places[i < last ? i + 1 : last] - places[i > 0 ? i - 1 : 0]).normalized;
                float time = times[i];
                int v = i * 2;
                vertices[v] = place;
                vertices[v + 1] = place;
                normals[v] = way;
                normals[v + 1] = way;
                uvs[v] = new Vector2(time, -1f);
                uvs[v + 1] = new Vector2(time, 1f);
                colors[v] = color;
                colors[v + 1] = color;
            }
            if (_weaponTrailTriangles.Length == 0) MakeWeaponTrailTriangles();
            var triangles = new int[last * 6];
            System.Array.Copy(_weaponTrailTriangles, triangles, triangles.Length);

            mesh.Clear();
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(_worldCentre, new Vector3(2e5f, 2e5f, 2e5f)); // The shader shows a part of it, and cuts it off.
            return true;
        }

        private void MakeWeaponTrailTriangles()
        {
            int quads = _WEAPON_TRAIL_ROWS - 1;
            _weaponTrailTriangles = new int[quads * 6];
            for (int q = 0; q < quads; q++)
            {
                int t = q * 6;
                int v = q * 2;
                _weaponTrailTriangles[t] = v;
                _weaponTrailTriangles[t + 1] = v + 2;
                _weaponTrailTriangles[t + 2] = v + 1;
                _weaponTrailTriangles[t + 3] = v + 1;
                _weaponTrailTriangles[t + 4] = v + 2;
                _weaponTrailTriangles[t + 5] = v + 3;
            }
        }

        #endregion // WEAPON TRAILS
    }
}
