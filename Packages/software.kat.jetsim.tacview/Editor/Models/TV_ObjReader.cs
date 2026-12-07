
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>Reads OBJ models, such as Tacview's, into small Unity meshes.</summary>
    internal static class TV_ObjReader
    {
        private const float _WELD = 10000f; // Corners within 0.1 mm are one.
        private static readonly float _SMOOTH = Mathf.Cos(30f * Mathf.Deg2Rad); // Faces closer than this share their normals.
        private const string _SEE_THROUGH = "Transparent."; // Tacview draws these objects see-through: rotor and propeller discs.

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct Vertex
        {
            public ushort X, Y, Z, W; // Half floats.
            public sbyte NX, NY, NZ, NW;
        }

        /// <summary>A see-through disc in a model, such as a spinning rotor's, in Unity's axes.</summary>
        internal struct Disc
        {
            public Vector3 Centre;
            public Vector3 Size; // One side is about 0: the axis the disc turns around.
        }

        /// <summary>The model in an OBJ file as a mesh in Unity's axes, or null if it has no faces.</summary>
        /// <remarks>
        /// Tacview's models are in metres, Y up, nose along -Z and right along +X, centred on the centre of mass, which is where
        /// a recording's positions are. Unity's nose is along +Z, so Z is turned around, and the faces' winding with it.
        /// Objects Tacview draws see-through, the discs of spinning rotors and propellers, are left out of the mesh and go in
        /// <paramref name="discs"/> by their bounds, so they can all be drawn with one shared disc. A model whose faces enclose a negative volume is inside out in the file, so its faces are turned.
        /// Polygons become fans of triangles; texture coordinates, normals, groups and materials are left out. A corner's normal
        /// is the average of its faces' that are within 30° of its own face's, so curves are smooth and the edges between flat
        /// parts stay sharp, and corners with the same place and normal are one vertex. Every model goes into the world, so a
        /// vertex is 12 bytes: its place in half floats, which are within 8 mm at 16 m, and its normal in bytes.
        /// </remarks>
        /// <param name="discs">Gets the see-through discs.</param>
        public static Mesh Read(string path, List<Disc> discs)
        {
            discs.Clear();
            Vector3 discLeast = Vector3.zero, discMost = Vector3.zero;
            bool inDisc = false;
            void EndDisc()
            {
                if (inDisc) discs.Add(new Disc { Centre = (discLeast + discMost) * 0.5f, Size = discMost - discLeast });
                inDisc = false;
            }
            // Places, welded, and faces as three places each.
            var placeOf = new Dictionary<Vector3Int, int>();
            var places = new List<Vector3>();
            var objPlaces = new List<int>();
            var faces = new List<int>();
            var corners = new List<int>();
            bool see = true;
            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                if (line.StartsWith("o "))
                {
                    EndDisc();
                    see = !line.Substring(2).TrimStart().StartsWith(_SEE_THROUGH);
                }
                else if (line.StartsWith("v "))
                {
                    string[] parts = line.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
                    var place = new Vector3(Number(parts[1]), Number(parts[2]), -Number(parts[3]));
                    Vector3Int key = Vector3Int.RoundToInt(place * _WELD);
                    if (!placeOf.TryGetValue(key, out int index))
                    {
                        index = places.Count;
                        placeOf.Add(key, index);
                        places.Add(place);
                    }
                    objPlaces.Add(index);
                }
                else if (line.StartsWith("f "))
                {
                    string[] parts = line.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
                    corners.Clear();
                    for (int i = 1; i < parts.Length; i++)
                    {
                        int index = int.Parse(parts[i].Split('/')[0], CultureInfo.InvariantCulture);
                        corners.Add(objPlaces[index < 0 ? objPlaces.Count + index : index - 1]); // OBJ counts from 1, or back from the last.
                    }
                    if (!see)
                    {
                        foreach (int corner in corners)
                        {
                            Vector3 place = places[corner];
                            discLeast = inDisc ? Vector3.Min(discLeast, place) : place;
                            discMost = inDisc ? Vector3.Max(discMost, place) : place;
                            inDisc = true;
                        }
                        continue;
                    }
                    for (int i = 1; i + 1 < corners.Count; i++)
                    {
                        int a = corners[0], b = corners[i + 1], c = corners[i]; // Reversed, since Z is.
                        if (a == b || b == c || c == a) continue;
                        faces.Add(a);
                        faces.Add(b);
                        faces.Add(c);
                    }
                }
            }
            EndDisc();
            int faceCount = faces.Count / 3;
            if (faceCount == 0) return null;

            // A few models, such as the A-7, are inside out in Tacview's files: their faces enclose a negative volume.
            double volume = 0;
            for (int f = 0; f < faces.Count; f += 3)
                volume += Vector3.Dot(places[faces[f]], Vector3.Cross(places[faces[f + 1]], places[faces[f + 2]]));
            if (volume < 0)
            {
                for (int f = 0; f < faces.Count; f += 3)
                {
                    int b = faces[f + 1];
                    faces[f + 1] = faces[f + 2];
                    faces[f + 2] = b;
                }
            }

            // Each face's normal, as long as twice its area, and the faces at each place.
            var faceNormals = new Vector3[faceCount];
            var facesAt = new List<int>[places.Count];
            for (int f = 0; f < faceCount; f++)
            {
                Vector3 a = places[faces[f * 3]], b = places[faces[f * 3 + 1]], c = places[faces[f * 3 + 2]];
                faceNormals[f] = Vector3.Cross(b - a, c - a);
                for (int k = 0; k < 3; k++) (facesAt[faces[f * 3 + k]] ??= new List<int>()).Add(f);
            }

            var vertexOf = new Dictionary<(int, int, int, int), int>();
            var vertices = new List<Vertex>();
            var bounds = new Bounds(places[faces[0]], Vector3.zero);
            var triangles = new List<int>(faces.Count);
            for (int f = 0; f < faceCount; f++)
            {
                Vector3 own = faceNormals[f].normalized;
                if (own == Vector3.zero) continue; // No area.
                for (int k = 0; k < 3; k++)
                {
                    int place = faces[f * 3 + k];
                    Vector3 sum = Vector3.zero;
                    foreach (int g in facesAt[place])
                        if (Vector3.Dot(own, faceNormals[g].normalized) >= _SMOOTH) sum += faceNormals[g];
                    Vector3 normal = sum.normalized;
                    var key = (place, Byte(normal.x), Byte(normal.y), Byte(normal.z));
                    if (!vertexOf.TryGetValue(key, out int index))
                    {
                        index = vertices.Count;
                        vertexOf.Add(key, index);
                        Vector3 p = places[place];
                        bounds.Encapsulate(p);
                        vertices.Add(new Vertex
                        {
                            X = Mathf.FloatToHalf(p.x), Y = Mathf.FloatToHalf(p.y), Z = Mathf.FloatToHalf(p.z), W = Mathf.FloatToHalf(1f),
                            NX = key.Item2, NY = key.Item3, NZ = key.Item4,
                        });
                    }
                    triangles.Add(index);
                }
            }
            if (triangles.Count == 0) return null;

            var mesh = new Mesh { name = Path.GetFileNameWithoutExtension(path) };
            mesh.SetVertexBufferParams(vertices.Count,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float16, 4),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4));
            using (var data = new NativeArray<Vertex>(vertices.ToArray(), Allocator.Temp))
                mesh.SetVertexBufferData(data, 0, 0, vertices.Count);
            bool small = vertices.Count <= 65535;
            mesh.SetIndexBufferParams(triangles.Count, small ? IndexFormat.UInt16 : IndexFormat.UInt32);
            if (small)
            {
                var indices = new ushort[triangles.Count];
                for (int i = 0; i < indices.Length; i++) indices[i] = (ushort)triangles[i];
                mesh.SetIndexBufferData(indices, 0, 0, indices.Length);
            }
            else mesh.SetIndexBufferData(triangles.ToArray(), 0, 0, triangles.Count);
            mesh.subMeshCount = 1;
            // Unity can't work out bounds from half floats, and warns if it's asked to, so they're the ones worked out above.
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, triangles.Count) { bounds = bounds, vertexCount = vertices.Count }, MeshUpdateFlags.DontRecalculateBounds);
            mesh.bounds = bounds;
            return mesh;
        }

        /// <summary>A disc 1 m across around Y, with a face up and one down, as the model's material draws only front faces.</summary>
        public static Mesh UnitDisc()
        {
            const int sides = 32;
            var vertices = new Vector3[2 * (sides + 1)];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[2 * 3 * sides];
            for (int face = 0; face < 2; face++)
            {
                int first = face * (sides + 1);
                Vector3 normal = face == 0 ? Vector3.up : Vector3.down;
                vertices[first] = Vector3.zero;
                normals[first] = normal;
                for (int s = 0; s < sides; s++)
                {
                    float angle = s * 2f * Mathf.PI / sides;
                    vertices[first + 1 + s] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.5f;
                    normals[first + 1 + s] = normal;
                    int t = (face * sides + s) * 3;
                    int a = first + 1 + s, b = first + 1 + (s + 1) % sides;
                    triangles[t] = first;
                    triangles[t + 1] = face == 0 ? b : a;
                    triangles[t + 2] = face == 0 ? a : b;
                }
            }
            var mesh = new Mesh { name = "Rotor Disc", vertices = vertices, normals = normals, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static sbyte Byte(float value) => (sbyte)Mathf.RoundToInt(Mathf.Clamp(value, -1f, 1f) * 127f);

        private static float Number(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    }
}
