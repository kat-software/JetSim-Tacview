
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

using UdonSharpEditor;
using VRRefAssist;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Makes the mesh each model's outline is drawn with: first a quad for each of the model's edges, then the model's shape
    /// with smooth normals.
    /// </summary>
    /// <remarks>
    /// A line is drawn along the edges where the model turns away, and the shape is for the depth. The shape's normals are
    /// smooth because a model's own split at its hard edges, and pushed out along them it has a gap at each. The meshes go in
    /// the Outlines folder under Assets/KatSoftware/JetSim/Tacview, and are only written when a model has changed.
    /// </remarks>
    internal static class TV_OutlineBaker
    {
        private const string _FOLDER = "Assets/KatSoftware/JetSim/Tacview/Outlines";
        private const float _WELD = 10000f; // Vertices within 0.1 mm are one.
        private const float _FLAT = 0.99999f; // Cosine of the angle between two faces whose edge never shows.

        [RunOnBuild(int.MinValue + 1000)] // First: importing assets makes U# read its behaviours again, which undoes what other steps set.
        public static void BakeOutlines()
        {
            TV_Player[] players = Object.FindObjectsOfType<TV_Player>(true);
            var baked = new Dictionary<GameObject, Mesh>();
            var paths = new HashSet<string>();
            bool wrote = false;
            foreach (TV_Player player in players)
            {
                var serialized = new SerializedObject(player);
                if (!serialized.FindProperty("outlinePrefab").objectReferenceValue) continue;
                foreach (GameObject model in Models(serialized))
                {
                    if (baked.ContainsKey(model)) continue;
                    Mesh mesh = Make(model);
                    if (!mesh) continue;
                    baked.Add(model, Save(mesh, PathOf(model, paths), ref wrote));
                }
            }
            if (wrote) AssetDatabase.SaveAssets();

            foreach (TV_Player player in players)
            {
                var serialized = new SerializedObject(player);
                GameObject[] models = serialized.FindProperty("outlinePrefab").objectReferenceValue
                    ? Models(serialized).Where(baked.ContainsKey).ToArray()
                    : new GameObject[0];
                SetArray(serialized.FindProperty("outlineModels"), models);
                SetArray(serialized.FindProperty("outlineMeshes"), models.Select(model => (Object)baked[model]).ToArray());
                if (serialized.ApplyModifiedProperties()) UdonSharpEditorUtility.CopyProxyToUdon(player);
            }
        }

        /// <summary>Every model a player may show an aircraft or a weapon with.</summary>
        private static GameObject[] Models(SerializedObject player)
        {
            var own = new[] { "fallbackModel", "missileModel", "groundMissileModel", "bombModel" }.Select(field => (GameObject)player.FindProperty(field).objectReferenceValue);
            var listed = new[] { "namedModels", "typeModels" }.Select(player.FindProperty)
                .SelectMany(list => Enumerable.Range(0, list.arraySize).Select(i => (GameObject)list.GetArrayElementAtIndex(i).objectReferenceValue));
            return own.Concat(listed).Where(model => model).Distinct().ToArray();
        }

        /// <remarks>
        /// In the model root's space, so it fits under the root as it is. The shape's normals are for the size the root is
        /// shown at. The UV has half the model's longest side, over the root's x scale, which caps how wide its outline gets.
        /// An edge's normal and tangent are its faces' normals, its second UV is its other end, and its first one's y is which
        /// side a vertex is on, times 2 at the end.
        /// </remarks>
        private static Mesh Make(GameObject model)
        {
            Matrix4x4 toRoot = model.transform.worldToLocalMatrix;
            Vector3 scale = model.transform.localScale;
            var places = new Dictionary<Vector3Int, int>();
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var firsts = new List<Vector3>(); // A face's normal, for a vertex whose faces point in every direction.
            var triangles = new List<int>();
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                var renderer = filter.GetComponent<MeshRenderer>();
                if (!filter.sharedMesh || !renderer || !renderer.enabled || !IsShown(filter.transform, model.transform) || IsSeeThrough(renderer)) continue;
                Matrix4x4 matrix = toRoot * filter.transform.localToWorldMatrix;
                bool mirrored = matrix.determinant < 0f;
                Read(filter.sharedMesh, out Vector3[] source, out int[] corners);
                var welded = new int[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    Vector3 vertex = matrix.MultiplyPoint3x4(source[i]);
                    Vector3Int place = Vector3Int.RoundToInt(Vector3.Scale(vertex, scale) * _WELD);
                    if (!places.TryGetValue(place, out welded[i]))
                    {
                        welded[i] = vertices.Count;
                        places.Add(place, welded[i]);
                        vertices.Add(vertex);
                        normals.Add(Vector3.zero);
                        firsts.Add(Vector3.zero);
                    }
                }
                for (int t = 0; t < corners.Length; t += 3)
                {
                    int a = welded[corners[t]];
                    int b = welded[corners[t + (mirrored ? 2 : 1)]];
                    int c = welded[corners[t + (mirrored ? 1 : 2)]];
                    if (a == b || b == c || c == a) continue;
                    triangles.AddRange(new[] { a, b, c });
                    Add(vertices, normals, firsts, scale, a, b, c);
                    Add(vertices, normals, firsts, scale, b, c, a);
                    Add(vertices, normals, firsts, scale, c, a, b);
                }
            }
            if (triangles.Count == 0) return null;

            for (int i = 0; i < normals.Count; i++)
                normals[i] = normals[i].sqrMagnitude > 1e-6f ? normals[i].normalized : firsts[i];
            var bounds = new Bounds(vertices[0], Vector3.zero);
            foreach (Vector3 vertex in vertices) bounds.Encapsulate(vertex);
            Vector3 half = Vector3.Scale(bounds.extents, scale);
            float longest = Mathf.Max(Mathf.Abs(half.x), Mathf.Abs(half.y), Mathf.Abs(half.z)) / Mathf.Abs(scale.x);
            List<Vector2> uvs = Enumerable.Repeat(new Vector2(longest, 0f), vertices.Count).ToList();
            List<Vector4> tangents = Enumerable.Repeat(Vector4.zero, vertices.Count).ToList();
            List<Vector3> others = Enumerable.Repeat(Vector3.zero, vertices.Count).ToList();
            var quads = new List<int>();
            foreach (KeyValuePair<(int, int), List<Vector3>> edge in Edges(vertices, triangles))
            {
                List<Vector3> faces = edge.Value;
                bool two = faces.Count == 2;
                if (two && Vector3.Dot(faces[0], faces[1]) > _FLAT) continue;
                int first = vertices.Count;
                for (int i = 0; i < 4; i++)
                {
                    bool atEnd = i >= 2;
                    vertices.Add(vertices[atEnd ? edge.Key.Item2 : edge.Key.Item1]);
                    others.Add(vertices[atEnd ? edge.Key.Item1 : edge.Key.Item2]);
                    normals.Add(faces[0]);
                    tangents.Add(two ? new Vector4(faces[1].x, faces[1].y, faces[1].z, 1f) : Vector4.zero);
                    uvs.Add(new Vector2(longest, (i % 2 == 0 ? -1f : 1f) * (atEnd ? 2f : 1f)));
                }
                quads.AddRange(new[] { first, first + 1, first + 2, first + 1, first + 3, first + 2 });
            }

            var mesh = new Mesh();
            if (vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTangents(tangents);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, others);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(quads, 0);
            mesh.SetTriangles(triangles, 1);
            mesh.bounds = bounds;
            return mesh;
        }

        /// <summary>A mesh's vertices and the corners of its triangles, also without Read/Write in its import settings.</summary>
        /// <remarks>Mesh.vertices doesn't work on such a mesh in Unity's player loop, which is where Build &amp; Publish runs build steps.</remarks>
        private static void Read(Mesh mesh, out Vector3[] vertices, out int[] corners)
        {
            using (Mesh.MeshDataArray array = MeshUtility.AcquireReadOnlyMeshData(mesh))
            {
                Mesh.MeshData data = array[0];
                using (var positions = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp))
                {
                    data.GetVertices(positions);
                    vertices = positions.ToArray();
                }
                var all = new List<int>();
                for (int i = 0; i < data.subMeshCount; i++)
                {
                    SubMeshDescriptor part = data.GetSubMesh(i);
                    if (part.topology != MeshTopology.Triangles) continue;
                    using (var indices = new NativeArray<int>(part.indexCount, Allocator.Temp))
                    {
                        data.GetIndices(indices, i);
                        all.AddRange(indices);
                    }
                }
                corners = all.ToArray();
            }
        }

        /// <summary>Each edge, by its vertices, with the normals of the faces on it.</summary>
        private static Dictionary<(int, int), List<Vector3>> Edges(List<Vector3> vertices, List<int> triangles)
        {
            var edges = new Dictionary<(int, int), List<Vector3>>();
            for (int t = 0; t < triangles.Count; t += 3)
            {
                Vector3 a = vertices[triangles[t]];
                Vector3 normal = Vector3.Cross(vertices[triangles[t + 1]] - a, vertices[triangles[t + 2]] - a).normalized;
                if (normal == Vector3.zero) continue; // As thin as a line.
                for (int i = 0; i < 3; i++)
                {
                    int from = triangles[t + i];
                    int to = triangles[t + (i + 1) % 3];
                    (int, int) key = from < to ? (from, to) : (to, from);
                    if (!edges.TryGetValue(key, out List<Vector3> faces)) edges.Add(key, faces = new List<Vector3>());
                    faces.Add(normal);
                }
            }
            return edges;
        }

        /// <summary>Adds a triangle's normal to its corner a, by its angle there, so how a face is cut into triangles doesn't matter.</summary>
        private static void Add(List<Vector3> vertices, List<Vector3> normals, List<Vector3> firsts, Vector3 scale, int a, int b, int c)
        {
            Vector3 ab = Vector3.Scale(vertices[b] - vertices[a], scale);
            Vector3 ac = Vector3.Scale(vertices[c] - vertices[a], scale);
            Vector3 normal = Vector3.Cross(ab, ac).normalized;
            normals[a] += normal * (Vector3.Angle(ab, ac) * Mathf.Deg2Rad);
            if (firsts[a] == Vector3.zero) firsts[a] = normal;
        }

        /// <summary>A part that doesn't write depth, such as a see-through rotor disc, has no outline: it's no part of the shape.</summary>
        private static bool IsSeeThrough(Renderer renderer)
        {
            Material material = renderer.sharedMaterial;
            return material && material.HasProperty("_ZWrite") && material.GetFloat("_ZWrite") < 0.5f;
        }

        /// <summary>Whether a part of a model shows once the model's root is turned on.</summary>
        private static bool IsShown(Transform part, Transform root)
        {
            for (Transform t = part; t != root; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }

        private static string PathOf(GameObject model, HashSet<string> taken)
        {
            string name = string.Concat(model.name.Split(Path.GetInvalidFileNameChars()));
            if (name == "") name = "Model";
            // Two models may have the same name, so a prefab's says which asset it is.
            string asset = AssetDatabase.GetAssetPath(model);
            if (asset != "") name += " " + AssetDatabase.AssetPathToGUID(asset).Substring(0, 8);
            string path = _FOLDER + "/" + name + ".asset";
            for (int i = 2; !taken.Add(path); i++) path = _FOLDER + "/" + name + " " + i + ".asset";
            return path;
        }

        private static Mesh Save(Mesh mesh, string path, ref bool wrote)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing && existing.vertices.SequenceEqual(mesh.vertices) && existing.normals.SequenceEqual(mesh.normals)
                && existing.tangents.SequenceEqual(mesh.tangents) && existing.uv.SequenceEqual(mesh.uv) && existing.uv2.SequenceEqual(mesh.uv2)
                && existing.subMeshCount == mesh.subMeshCount && existing.triangles.SequenceEqual(mesh.triangles))
            {
                Object.DestroyImmediate(mesh);
                return existing;
            }
            wrote = true;
            if (!existing)
            {
                Directory.CreateDirectory(_FOLDER);
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            mesh.name = existing.name;
            existing.Clear();
            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        private static void SetArray(SerializedProperty property, Object[] values)
        {
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
    }
}
