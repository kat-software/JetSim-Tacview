
using System.Collections.Generic;
using System.IO;
using System.Linq;

using UnityEditor;
using UnityEngine;

using UdonSharpEditor;
using VRRefAssist;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Makes the mesh each model's outline is drawn with: the model's shape as one mesh, with smooth normals.
    /// </summary>
    /// <remarks>
    /// A model's own normals split at its hard edges, and an outline pushed out along them has a gap at each. The meshes go
    /// in the Outlines folder under Assets/KatSoftware/JetSim/Tacview, and are only written when a model has changed.
    /// </remarks>
    internal static class TV_OutlineBaker
    {
        private const string _FOLDER = "Assets/KatSoftware/JetSim/Tacview/Outlines";
        private const float _WELD = 10000f; // Vertices within 0.1 mm are one.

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

        /// <summary>Every model a player may show an aircraft with.</summary>
        private static GameObject[] Models(SerializedObject player)
        {
            var fallback = (GameObject)player.FindProperty("fallbackModel").objectReferenceValue;
            return Object.FindObjectsOfType<TV_VehicleRecorder>(true).Select(vehicle => vehicle.TableModel).Append(fallback).Where(model => model).Distinct().ToArray();
        }

        /// <remarks>
        /// In the model root's space, so it fits under the root as it is. Normals are for the size the root is shown at, and
        /// the UV has half the model's longest side, over the root's x scale, which caps how wide its outline gets.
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
                if (!filter.sharedMesh || !renderer || !renderer.enabled || !IsShown(filter.transform, model.transform)) continue;
                Matrix4x4 matrix = toRoot * filter.transform.localToWorldMatrix;
                bool mirrored = matrix.determinant < 0f;
                Vector3[] source = filter.sharedMesh.vertices;
                int[] corners = filter.sharedMesh.triangles;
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

            var mesh = new Mesh();
            if (vertices.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            for (int i = 0; i < normals.Count; i++)
                normals[i] = normals[i].sqrMagnitude > 1e-6f ? normals[i].normalized : firsts[i];
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            Vector3 half = Vector3.Scale(mesh.bounds.extents, scale);
            float longest = Mathf.Max(Mathf.Abs(half.x), Mathf.Abs(half.y), Mathf.Abs(half.z)) / Mathf.Abs(scale.x);
            mesh.SetUVs(0, Enumerable.Repeat(new Vector2(longest, 0f), vertices.Count).ToList());
            return mesh;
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
                && existing.uv.SequenceEqual(mesh.uv) && existing.triangles.SequenceEqual(mesh.triangles))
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
