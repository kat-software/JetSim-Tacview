
using System.Collections.Generic;
using System.IO;
using System.Linq;

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

using VRRefAssist;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Makes a table's terrain from the world: heights from its colliders, and a picture of it from above.
    /// </summary>
    /// <remarks>The mesh, picture and material go in the Maps folder under Assets/KatSoftware/JetSim/Tacview.</remarks>
    internal static class TV_MapBaker
    {
        private const string _FOLDER = "Assets/KatSoftware/JetSim/Tacview/Maps";
        private const string _NAME = "Baked Terrain";
        private const float _HIGHEST = 20000f;
        private const float _FLAT = 0.25f; // Metres between the lowest and highest that count as flat.
        private const float _BIGGEST = 500000f; // Metres. Anything bigger isn't part of the ground, such as a sky.

        /// <summary>Makes the terrain of tables that don't have any, or that share theirs with another table.</summary>
        [RunOnBuild(int.MinValue + 1000)] // First: importing assets makes U# read its behaviours again, which undoes what other steps set.
        public static void BakeMissing()
        {
            TV_Table[] tables = Object.FindObjectsOfType<TV_Table>(true);
            // Found before any are baked: a shared terrain shows whichever table baked last, so every table sharing it is baked again.
            var shared = new HashSet<TV_Table>(tables.Where(table => TerrainPath(Content(table)) is string path && UsedByOther(path, table)));
            foreach (TV_Table table in tables)
            {
                var serialized = new SerializedObject(table);
                var content = (Transform)serialized.FindProperty("mapContent").objectReferenceValue;
                if (!content) continue;
                content.localScale = Vector3.one / table.Scale;
                content.localPosition = -table.WorldCentre / table.Scale;
                if (serialized.FindProperty("bakeTerrain").boolValue && (!content.Find(_NAME) || shared.Contains(table))) Bake(table);
            }
            WarnAboutStrays();
        }

        /// <summary>
        /// A baked terrain outside a table's Map Content is drawn at world scale, where it z-fights with the ground and makes it
        /// flicker dark in the distance. It's only ever there by mistake, such as a duplicate dragged out of the table.
        /// </summary>
        private static void WarnAboutStrays()
        {
            var contents = new List<Transform>();
            foreach (TV_Table table in Object.FindObjectsOfType<TV_Table>(true))
            {
                var content = (Transform)new SerializedObject(table).FindProperty("mapContent").objectReferenceValue;
                if (content) contents.Add(content);
            }
            foreach (MeshFilter filter in Object.FindObjectsOfType<MeshFilter>(true))
            {
                bool baked = filter.name == _NAME || (filter.sharedMesh && AssetDatabase.GetAssetPath(filter.sharedMesh).StartsWith(_FOLDER + "/"));
                if (!baked || contents.Exists(content => filter.transform.IsChildOf(content))) continue;
                Debug.LogWarning("[Tacview] " + filter.name + " is a table's baked terrain outside its Map Content, so it's drawn at world scale and makes the ground flicker. Delete it: "
                    + AnimationUtility.CalculateTransformPath(filter.transform, null), filter);
            }
        }

        public static void Bake(TV_Table table)
        {
            var serialized = new SerializedObject(table);
            var content = (Transform)serialized.FindProperty("mapContent").objectReferenceValue;
            if (!content)
            {
                Debug.LogError("[Tacview] The table needs a Map Content to put the terrain in.", table);
                return;
            }
            int layers = serialized.FindProperty("terrainLayers").intValue;
            int resolution = serialized.FindProperty("terrainResolution").intValue;
            int pixels = serialized.FindProperty("terrainTextureSize").intValue;

            Physics.SyncTransforms();
            Rect map = Map(table);
            Rect? found = GroundWithin(map, layers);
            if (found == null)
            {
                Debug.LogWarning("[Tacview] No ground to make the table's terrain from. It needs colliders on the table's terrain layers, inside its map.", table);
                return;
            }
            Rect area = found.Value;
            Mesh mesh = MakeMesh(area, layers, resolution);
            Texture2D picture = TakePicture(area, layers, pixels);

            string path = PathOf(table, content);
            Directory.CreateDirectory(_FOLDER);
            File.WriteAllBytes(path + ".png", picture.EncodeToPNG());
            Object.DestroyImmediate(picture);
            AssetDatabase.ImportAsset(path + ".png");
            var importer = (TextureImporter)AssetImporter.GetAtPath(path + ".png");
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.maxTextureSize = Mathf.Clamp(Mathf.NextPowerOfTwo(pixels), 32, 8192); // Up, so a size between two keeps every pixel.
            importer.anisoLevel = 4;
            importer.SaveAndReimport();

            mesh = Replace(mesh, path + ".asset");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path + ".mat");
            if (!material)
            {
                material = new Material(Shader.Find("KatSoftware/JetSim/Tacview/Map"));
                AssetDatabase.CreateAsset(material, path + ".mat");
            }
            material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(path + ".png");
            EditorUtility.SetDirty(material);

            Transform terrain = content.Find(_NAME);
            if (!terrain)
            {
                var go = new GameObject(_NAME, typeof(MeshFilter), typeof(MeshRenderer));
                Undo.RegisterCreatedObjectUndo(go, "Bake Tacview terrain");
                terrain = go.transform;
                terrain.SetParent(content, false);
            }
            terrain.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = terrain.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (!Application.isPlaying) EditorSceneManager.MarkSceneDirty(table.gameObject.scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[Tacview] Made the table's terrain: " + path + ".asset, " + mesh.vertexCount + " vertices.", table);
        }

        /// <summary>
        /// Where a table's terrain files go, without the extension. A table keeps the ones it has, unless another table shows them
        /// too. New ones are named after the scene and the table's root, with a number if another table has that name, as two
        /// copies of the table prefab in one scene do.
        /// </summary>
        private static string PathOf(TV_Table table, Transform content)
        {
            string own = TerrainPath(content);
            if (own != null && !UsedByOther(own, table)) return own;
            string named = _FOLDER + "/" + Clean(table.gameObject.scene.name + " " + table.transform.root.name);
            string path = named;
            for (int i = 2; UsedByOther(path, table); i++) path = named + " " + i;
            return path;
        }

        /// <summary>The baked terrain files a Map Content shows, without the extension, or null.</summary>
        private static string TerrainPath(Transform content)
        {
            Transform terrain = content ? content.Find(_NAME) : null;
            MeshFilter filter = terrain ? terrain.GetComponent<MeshFilter>() : null;
            string asset = filter && filter.sharedMesh ? AssetDatabase.GetAssetPath(filter.sharedMesh) : "";
            return asset.StartsWith(_FOLDER + "/") ? asset.Substring(0, asset.Length - Path.GetExtension(asset).Length) : null;
        }

        private static bool UsedByOther(string path, TV_Table table) =>
            Object.FindObjectsOfType<TV_Table>(true).Any(other => other != table && TerrainPath(Content(other)) == path);

        private static Transform Content(TV_Table table) => (Transform)new SerializedObject(table).FindProperty("mapContent").objectReferenceValue;

        private static Rect Map(TV_Table table) => new Rect(table.WorldCentre.x - table.MapHalfSize.x, table.WorldCentre.z - table.MapHalfSize.y, table.MapHalfSize.x * 2f, table.MapHalfSize.y * 2f);

        /// <summary>The part of the map that has ground colliders, or null.</summary>
        private static Rect? GroundWithin(Rect map, int layers)
        {
            float left = float.PositiveInfinity, right = float.NegativeInfinity, near = float.PositiveInfinity, far = float.NegativeInfinity;
            foreach (Collider collider in Object.FindObjectsOfType<Collider>())
            {
                if (!IsGround(collider, layers)) continue;
                Bounds bounds = collider.bounds;
                if (bounds.size.x > _BIGGEST || bounds.size.z > _BIGGEST) continue;
                left = Mathf.Min(left, bounds.min.x);
                right = Mathf.Max(right, bounds.max.x);
                near = Mathf.Min(near, bounds.min.z);
                far = Mathf.Max(far, bounds.max.z);
            }
            left = Mathf.Max(left, map.xMin);
            right = Mathf.Min(right, map.xMax);
            near = Mathf.Max(near, map.yMin);
            far = Mathf.Min(far, map.yMax);
            if (right - left < 1f || far - near < 1f) return null;
            return Rect.MinMaxRect(left, near, right, far);
        }

        private static bool IsGround(Collider collider, int layers) =>
            collider.enabled && !collider.isTrigger && (layers & 1 << collider.gameObject.layer) != 0 && !collider.attachedRigidbody
            && !collider.GetComponentInParent<TV_Table>() && !collider.GetComponentInParent<TV_VehicleRecorder>();

        private static Mesh MakeMesh(Rect area, int layers, int resolution)
        {
            var heights = new float[resolution, resolution];
            var hits = new RaycastHit[64];
            float lowest = float.PositiveInfinity, highest = float.NegativeInfinity;
            bool whole = true;
            // Just inside the edges, so the rays there don't miss.
            const float inset = 0.0005f;
            for (int j = 0; j < resolution; j++)
            {
                for (int i = 0; i < resolution; i++)
                {
                    float x = Mathf.Lerp(area.xMin, area.xMax, Mathf.Lerp(inset, 1f - inset, i / (resolution - 1f)));
                    float z = Mathf.Lerp(area.yMin, area.yMax, Mathf.Lerp(inset, 1f - inset, j / (resolution - 1f)));
                    int count = Physics.RaycastNonAlloc(new Vector3(x, _HIGHEST, z), Vector3.down, hits, _HIGHEST * 2f, layers, QueryTriggerInteraction.Ignore);
                    float height = float.NaN;
                    for (int h = 0; h < count; h++)
                        if (IsGround(hits[h].collider, layers) && !(hits[h].point.y <= height)) height = hits[h].point.y;
                    heights[i, j] = height;
                    if (float.IsNaN(height)) whole = false;
                    else
                    {
                        lowest = Mathf.Min(lowest, height);
                        highest = Mathf.Max(highest, height);
                    }
                }
            }
            if (whole && highest - lowest < _FLAT)
            {
                resolution = 2;
                heights = new float[2, 2] { { lowest, lowest }, { lowest, lowest } };
            }

            var vertices = new Vector3[resolution * resolution];
            var uvs = new Vector2[vertices.Length];
            for (int j = 0; j < resolution; j++)
            {
                for (int i = 0; i < resolution; i++)
                {
                    float u = i / (resolution - 1f), v = j / (resolution - 1f);
                    float height = heights[i, j];
                    vertices[j * resolution + i] = new Vector3(Mathf.Lerp(area.xMin, area.xMax, u), float.IsNaN(height) ? lowest : height, Mathf.Lerp(area.yMin, area.yMax, v));
                    uvs[j * resolution + i] = new Vector2(u, v);
                }
            }
            var triangles = new List<int>();
            for (int j = 0; j < resolution - 1; j++)
            {
                for (int i = 0; i < resolution - 1; i++)
                {
                    int a = j * resolution + i, b = a + 1, c = a + resolution, d = c + 1;
                    if (float.IsNaN(heights[i, j]) || float.IsNaN(heights[i + 1, j]) || float.IsNaN(heights[i, j + 1]) || float.IsNaN(heights[i + 1, j + 1])) continue;
                    triangles.AddRange(new[] { a, c, b, b, c, d });
                }
            }
            var mesh = new Mesh { vertices = vertices, uv = uvs, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>The ground from straight above, without aircraft, tables, effects or the sky.</summary>
        private static Texture2D TakePicture(Rect area, int layers, int pixels)
        {
            var hidden = new List<Renderer>();
            foreach (Renderer renderer in Object.FindObjectsOfType<Renderer>())
            {
                if (renderer.forceRenderingOff) continue;
                Vector3 size = renderer.bounds.size;
                bool solid = renderer is MeshRenderer && size.x < _BIGGEST && size.z < _BIGGEST && renderer.sharedMaterial && renderer.sharedMaterial.renderQueue < (int)RenderQueue.Overlay
                    && !renderer.GetComponentInParent<Rigidbody>() && !renderer.GetComponentInParent<TV_VehicleRecorder>() && !renderer.GetComponentInParent<TV_Table>()
                    && !renderer.GetComponentInParent<TV_Player>() && !renderer.GetComponentInParent<Canvas>();
                if (solid) continue;
                renderer.forceRenderingOff = true;
                hidden.Add(renderer);
            }
            var go = new GameObject("Tacview Map Camera") { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture target = RenderTexture.GetTemporary(pixels, pixels, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            RenderTexture active = RenderTexture.active;
            bool fog = RenderSettings.fog;
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = area.height / 2f;
                camera.aspect = area.width / area.height;
                camera.transform.SetPositionAndRotation(new Vector3(area.center.x, _HIGHEST, area.center.y), Quaternion.Euler(90f, 0f, 0f));
                camera.nearClipPlane = 1f;
                camera.farClipPlane = _HIGHEST * 2f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.2f, 0.25f, 0.3f, 1f);
                camera.cullingMask = layers;
                camera.useOcclusionCulling = false;
                camera.targetTexture = target;
                RenderSettings.fog = false;
                camera.Render();
                RenderTexture.active = target;
                var picture = new Texture2D(pixels, pixels, TextureFormat.RGB24, false);
                picture.ReadPixels(new Rect(0f, 0f, pixels, pixels), 0, 0);
                picture.Apply();
                return picture;
            }
            finally
            {
                RenderSettings.fog = fog;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(go);
                foreach (Renderer renderer in hidden) renderer.forceRenderingOff = false;
            }
        }

        private static Mesh Replace(Mesh mesh, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (!existing)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            existing.Clear();
            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static string Clean(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }
    }
}
