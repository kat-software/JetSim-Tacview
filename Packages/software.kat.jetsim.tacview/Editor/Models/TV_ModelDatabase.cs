
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using UnityEditor;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Object databases in Tacview's format: which names and object types each object goes with, and the shape it's drawn
    /// with. Each source is a folder with the XML files in Database/Default Properties and the OBJ files in Meshes. Each XML
    /// file is a group, such as FixedWing.Military, and an object takes the properties it doesn't set from its Base.
    /// </summary>
    /// <remarks>
    /// A shape is an OBJ file in its source's Meshes folder, or a model in the project by its path, such as
    /// Assets/Jets/F-15.prefab. Tacview's format lets a later database change an object, so of two objects with the same id the
    /// one with the higher Priority wins, then the one from the later source.
    /// </remarks>
    internal sealed class TV_ModelDatabase
    {
        internal const string _ANY = "*"; // The name of an object that's for every name, such as Tacview's Core.Air.

        internal sealed class Source
        {
            public string Name;
            public string Root;
            public int Rank; // Later sources win.
        }

        internal sealed class Entry
        {
            public string Id;
            public string Base;
            public Source Source;
            public string Group;
            public string[] Names;
            public string[][] Types; // Each a set of tags the object has all of, such as Air and Rotorcraft.
            public string Shape; // Its own, or null.
            public float Priority; // Its file's.
            public XElement Node; // As it is in its file.
        }

        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        private readonly List<(Source source, string group)> _groups = new List<(Source, string)>();

        public IReadOnlyList<(Source source, string group)> Groups => _groups;

        public IEnumerable<Entry> Entries => _entries.Values;

        public TV_ModelDatabase(IEnumerable<Source> sources)
        {
            foreach (Source source in sources.OrderBy(s => s.Rank))
            {
                string folder = Path.Combine(source.Root, "Database", "Default Properties");
                if (!Directory.Exists(folder)) continue;
                foreach (string file in Directory.GetFiles(folder, "*.xml").OrderBy(f => f, System.StringComparer.Ordinal))
                {
                    string group = Path.GetFileNameWithoutExtension(file);
                    if (group.StartsWith("Tacview.DefaultProperties.")) group = group.Substring("Tacview.DefaultProperties.".Length);
                    _groups.Add((source, group));
                    XElement root;
                    try { root = XDocument.Load(file).Root; }
                    catch (System.Xml.XmlException e)
                    {
                        Debug.LogError($"[Tacview] {file} isn't XML that can be read: {e.Message}");
                        continue;
                    }
                    float priority = float.TryParse((string)root.Attribute("Priority"), NumberStyles.Float, CultureInfo.InvariantCulture, out float p) ? p : 0f;
                    foreach (XElement node in root.Elements("DefaultProperties"))
                    {
                        XElement criteria = node.Element("Criteria");
                        var entry = new Entry
                        {
                            Id = (string)node.Attribute("Id"),
                            Base = (string)node.Attribute("Base"),
                            Source = source,
                            Group = group,
                            Names = criteria?.Elements("Name").Select(n => n.Value.Trim()).Where(n => n.Length > 0).ToArray() ?? new string[0],
                            Types = criteria?.Elements("Type").Select(t => Tags(t.Value)).Where(t => t.Length > 0).ToArray() ?? new string[0][],
                            Shape = node.Element("Properties")?.Element("Shape")?.Value.Trim(),
                            Priority = priority,
                            Node = node,
                        };
                        if (string.IsNullOrEmpty(entry.Id)) continue;
                        if (_entries.TryGetValue(entry.Id, out Entry other) && other.Priority > entry.Priority) continue;
                        _entries[entry.Id] = entry;
                    }
                }
            }
        }

        public static string GroupKey(Source source, string group) => source.Name + ": " + group;

        private static string[] Tags(string type) => type.Split('+').Select(t => t.Trim()).Where(t => t.Length > 0).ToArray();

        public Entry Find(string id) => id != null && _entries.TryGetValue(id, out Entry entry) ? entry : null;

        private Entry BaseOf(Entry entry) => entry.Base != null && _entries.TryGetValue(entry.Base, out Entry parent) ? parent : null;

        /// <summary>
        /// The shape an object is drawn with: its own, or its Base's, and so on, skipping shapes that aren't there, such as the
        /// ones Tacview's public repository leaves out. An OBJ file's full path, or a model's asset path. Null if none is there.
        /// </summary>
        public string ShapeOf(Entry entry)
        {
            var seen = new HashSet<string>();
            for (; entry != null && seen.Add(entry.Id); entry = BaseOf(entry))
            {
                string shape = entry.Shape;
                if (string.IsNullOrEmpty(shape)) continue;
                if (IsAssetPath(shape))
                {
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(shape)) return shape;
                    continue;
                }
                string file = Path.Combine(entry.Source.Root, "Meshes", shape);
                if (File.Exists(file)) return Path.GetFullPath(file);
            }
            return null;
        }

        public static bool IsAssetPath(string shape) => shape.StartsWith("Assets/") || shape.StartsWith("Packages/");

        /// <summary>How many Bases an object has above it. Tacview's Core.Rotorcraft, based on Core.Air, is the better match for a helicopter.</summary>
        public int DepthOf(Entry entry)
        {
            var seen = new HashSet<string> { entry.Id };
            int depth = 0;
            for (Entry parent = BaseOf(entry); parent != null && seen.Add(parent.Id); parent = BaseOf(parent)) depth++;
            return depth;
        }

        /// <summary>The objects in these groups, the winning ones first.</summary>
        public IEnumerable<Entry> In(ICollection<string> groups) => _entries.Values
            .Where(e => groups.Contains(GroupKey(e.Source, e.Group)))
            .OrderByDescending(e => e.Priority).ThenByDescending(e => e.Source.Rank).ThenBy(e => e.Id, System.StringComparer.Ordinal);

        /// <summary>The names in these groups, each with its shape. A name in two objects keeps the winning one's.</summary>
        public Dictionary<string, string> NamesIn(ICollection<string> groups)
        {
            var names = new Dictionary<string, string>();
            foreach (Entry entry in In(groups))
            {
                string shape = null;
                foreach (string name in entry.Names)
                {
                    if (name == _ANY || names.ContainsKey(name)) continue;
                    shape ??= ShapeOf(entry);
                    if (shape == null) break;
                    names.Add(name, shape);
                }
            }
            return names;
        }

        /// <summary>
        /// The object types in these groups that any name goes with, each as its tags joined with +, with its shape, the best
        /// match first: the most tags, then the deepest object. Of two with the same tags, the winning one's. An object's own
        /// types are its criteria: Tacview's Core.AntiAircraft is for Ground+AntiAircraft, though it's based on Core.Vehicle.
        /// </summary>
        public List<(string type, string shape)> TypesIn(ICollection<string> groups)
        {
            var types = new Dictionary<string, (string shape, int tags, int depth)>();
            foreach (Entry entry in In(groups))
            {
                if (!entry.Names.Contains(_ANY)) continue;
                string shape = null;
                foreach (string[] tags in entry.Types)
                {
                    string key = string.Join("+", tags.Distinct().OrderBy(t => t, System.StringComparer.Ordinal));
                    if (types.ContainsKey(key)) continue;
                    shape ??= ShapeOf(entry);
                    if (shape == null) break;
                    types.Add(key, (shape, tags.Distinct().Count(), DepthOf(entry)));
                }
            }
            return types.OrderByDescending(t => t.Value.tags).ThenByDescending(t => t.Value.depth).ThenBy(t => t.Key, System.StringComparer.Ordinal)
                .Select(t => (t.Key, t.Value.shape)).ToList();
        }
    }
}
