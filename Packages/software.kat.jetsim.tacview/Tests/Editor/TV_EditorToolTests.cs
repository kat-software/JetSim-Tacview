
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;
using UnityEngine;

using KatSoftware.JetSim.Tacview.Editor;

namespace KatSoftware.JetSim.Tacview.Editor.Tests
{
    /// <summary>The build steps' choices: what made model assets are called, and which table a UI goes with.</summary>
    public class TV_EditorToolTests
    {
        private string _folder;
        private readonly List<Object> _made = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "TV_EditorToolTests_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Object made in _made) Object.DestroyImmediate(made);
            _made.Clear();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        #region MODEL NAMES

        [Test]
        public void AssetNames_KeepsSameNamedShapesApart()
        {
            TV_ModelDatabase.Source tacview = Source("Tacview Models", 1), project = Source("This project", 2);
            var database = new TV_ModelDatabase(new[] { tacview, project });
            string theirs = Mesh(tacview, "F-16C.obj"), ours = Mesh(project, "F-16C.obj"), lower = Mesh(project, "Fixed/f-16c.obj"), alone = Mesh(tacview, "A-10C.obj");

            Dictionary<string, string> names = TV_ModelImporter.AssetNames(new[] { alone, lower, ours, theirs }, database);

            Assert.AreEqual("A-10C", names[alone], "A name no other shape has stays as it is.");
            Assert.AreEqual("F-16C (Tacview Models)", names[theirs]);
            Assert.AreEqual("F-16C (This project)", names[ours]);
            Assert.AreEqual("Fixed f-16c (This project)", names[lower], "Names differing only in case are the same file on Windows.");
        }

        private TV_ModelDatabase.Source Source(string name, int rank)
        {
            string root = Path.Combine(_folder, name);
            string properties = Path.Combine(root, "Database", "Default Properties");
            Directory.CreateDirectory(properties);
            File.WriteAllText(Path.Combine(properties, "Group.xml"), "<DefaultPropertiesCollection Priority=\"10.0\" />");
            return new TV_ModelDatabase.Source { Name = name, Root = root, Rank = rank };
        }

        private static string Mesh(TV_ModelDatabase.Source source, string file) => Path.GetFullPath(Path.Combine(source.Root, "Meshes", file));

        #endregion // MODEL NAMES

        #region TABLES

        [Test]
        public void Closest_PicksTheOneInTheSameTable()
        {
            Transform first = Make("Table 1", Vector3.zero), second = Make("Table 2", new Vector3(100f, 0f, 0f));
            Transform firstOwn = Make("Preferences", Vector3.zero, first), secondOwn = Make("Preferences", new Vector3(100f, 0f, 0f), second);
            // Its tablet has wandered over to the first table, but it's still the second table's.
            Transform tablet = Make("Tablet", new Vector3(1f, 0f, 0f), second);

            Assert.AreSame(secondOwn, TV_SavedRecordingsSetup.Closest(tablet, new[] { firstOwn, secondOwn }));
        }

        [Test]
        public void Closest_PicksTheNearestForAPanelOutsideTheTables()
        {
            Transform first = Make("Table 1", Vector3.zero), second = Make("Table 2", new Vector3(100f, 0f, 0f));
            Transform firstOwn = Make("Saved Recordings", Vector3.zero, first), secondOwn = Make("Saved Recordings", new Vector3(100f, 0f, 0f), second);
            Transform panel = Make("Runway Panel", new Vector3(90f, 0f, 0f));

            Assert.AreSame(secondOwn, TV_SavedRecordingsSetup.Closest(panel, new[] { firstOwn, secondOwn }));
        }

        private Transform Make(string name, Vector3 position, Transform parent = null)
        {
            var made = new GameObject(name);
            if (!parent) _made.Add(made);
            made.transform.SetParent(parent, false);
            made.transform.position = position;
            return made.transform;
        }

        #endregion // TABLES
    }
}
