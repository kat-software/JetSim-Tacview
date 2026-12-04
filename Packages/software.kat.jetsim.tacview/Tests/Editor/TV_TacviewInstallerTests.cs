
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

using NUnit.Framework;
using UnityEngine;

using KatSoftware.JetSim.Tacview.Editor;

namespace KatSoftware.JetSim.Tacview.Editor.Tests
{
    /// <summary>
    /// The installer that puts a world's models into the real Tacview. Tacview only draws an object that inherits Visible from
    /// its Core.Default, and puts a model's origin where the recorder recorded the vehicle, so each object needs a Base and each
    /// vehicle's mesh needs moving by its centre.
    /// </summary>
    public class TV_TacviewInstallerTests
    {
        private const string _WORLD = "World";
        private const string _GROUP = "World: Jets";
        private static readonly Vector3 _SF1_CENTRE = new Vector3(0f, 1.5f, -0.88f); // Kat's SF-1, from SF-1Mesh.

        private string _folder;
        private readonly List<Object> _made = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "TV_TacviewInstallerTests_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Object made in _made) Object.DestroyImmediate(made);
            _made.Clear();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        #region BASE

        [Test]
        public void CoreFor_PicksTheTypesCoreObject()
        {
            Assert.AreEqual("Core.FixedWing", TV_TacviewInstaller.CoreFor(new[] { new[] { "Air", "FixedWing" } }));
            Assert.AreEqual("Core.Rotorcraft", TV_TacviewInstaller.CoreFor(new[] { new[] { "Air", "Rotorcraft" } }));
            Assert.AreEqual("Core.Missile", TV_TacviewInstaller.CoreFor(new[] { new[] { "Weapon", "Missile" } }));
            Assert.AreEqual("Core.Bomb", TV_TacviewInstaller.CoreFor(new[] { new[] { "Weapon", "Bomb" } }));
            Assert.AreEqual("Core.AntiAircraft", TV_TacviewInstaller.CoreFor(new[] { new[] { "Ground", "AntiAircraft" } }));
            Assert.AreEqual("Core.Air", TV_TacviewInstaller.CoreFor(new[] { new[] { "Air" } }));
        }

        [Test]
        public void CoreFor_IgnoresCase()
        {
            Assert.AreEqual("Core.FixedWing", TV_TacviewInstaller.CoreFor(new[] { new[] { "air", "fixedwing" } }));
        }

        [Test]
        public void CoreFor_LooksAtEveryTypeSet()
        {
            Assert.AreEqual("Core.Missile", TV_TacviewInstaller.CoreFor(new[] { new[] { "Unknown" }, new[] { "Weapon", "Missile" } }));
        }

        [Test]
        public void CoreFor_WithoutAKnownTypeIsDefault()
        {
            Assert.AreEqual("Core.Default", TV_TacviewInstaller.CoreFor(null));
            Assert.AreEqual("Core.Default", TV_TacviewInstaller.CoreFor(new string[0][]));
            Assert.AreEqual("Core.Default", TV_TacviewInstaller.CoreFor(new[] { new[] { "Unknown" } }));
            Assert.AreEqual("Core.Default", TV_TacviewInstaller.CoreFor(new string[][] { null }));
        }

        [Test]
        public void Make_GivesEveryObjectABase()
        {
            Dictionary<string, XElement> objects = ObjectsIn(MakeWorld(centres: null));

            Assert.AreEqual("Core.FixedWing", Base(objects, "Jet"), "No Base: the Core object of its type.");
            Assert.AreEqual("Core.Missile", Base(objects, "Missile"));
            Assert.AreEqual("JetSim.World.Jet", Base(objects, "JetVariant"), "An installed Base: its new id.");
            Assert.AreEqual("Core.Rotorcraft", Base(objects, "Heli"), "A Base named * isn't installed: its type, from the Base.");
            Assert.AreEqual("Core.Air", Base(objects, "Tanker"), "A Base Tacview has: kept.");
            Assert.AreEqual("Core.Default", Base(objects, "Thing"), "No type: Core.Default, which has Visible.");
            Assert.IsFalse(objects.ContainsKey("Template"), "Objects named * aren't installed.");
        }

        #endregion // BASE

        #region CENTRE

        [Test]
        public void MovedObj_MovesPlacesByTheCentreInUnitysAxes()
        {
            string moved = TV_TacviewInstaller.MovedObj("v 1 2 3\nvn 0 1 0\nf 1 1 1\n", new Vector3(0.5f, 1f, 2f));
            Assert.AreEqual("v 0.5 1 5\nvn 0 1 0\nf 1 1 1\n", moved, "X and Y less the centre, Z plus it, since Tacview's Z is Unity's turned around.");
        }

        [Test]
        public void MovedObj_KeepsLineEndingsAndExtraComponents()
        {
            string moved = TV_TacviewInstaller.MovedObj("v 1 2 3 0.5\r\nf 1 2 3\r\n", new Vector3(1f, 0f, 0f));
            Assert.AreEqual("v 0 2 3 0.5\r\nf 1 2 3\r\n", moved);
        }

        [Test]
        public void ObjOf_MovesTheModelByTheCentreAndTurnsZ()
        {
            GameObject model = Model(childPosition: new Vector3(0f, 0f, 2f));

            string obj = TV_TacviewInstaller.ObjOf(model, new Vector3(0f, 0f, 1f), out int faces);

            Assert.AreEqual(1, faces);
            CollectionAssert.AreEqual(new[] { "v 0 0 -1", "v 1 0 -1", "v 0 1 -1" }, Lines(obj, "v "));
            CollectionAssert.AreEqual(new[] { "f 1 3 2" }, Lines(obj, "f "), "Winding turned with Z.");
        }

        [Test]
        public void ObjOf_WithoutAModelIsEmpty()
        {
            Assert.AreEqual("", TV_TacviewInstaller.ObjOf(null, Vector3.zero, out int faces));
            Assert.AreEqual(0, faces);
        }

        [Test]
        public void Make_MovesAVehiclesMeshToItsRecordedCentre()
        {
            var centres = new Dictionary<string, Vector3> { { "SF-1", _SF1_CENTRE } };
            string zip = MakeWorld(centres);

            CollectionAssert.AreEqual(new[] { "v 1 0.5 2.12", "v 0 -1.5 -0.88", "v 0 -0.5 -0.88" }, Lines(Read(zip, "Data/Meshes/JetSim.World.jet.obj"), "v "));
            Assert.AreEqual(File.ReadAllText(Path.Combine(_folder, "World", "Meshes", "missile.obj")), Read(zip, "Data/Meshes/JetSim.World.missile.obj"), "Weapons have no centre, so they're copied as they are.");
        }

        [Test]
        public void Make_WithoutCentresKeepsMeshesAsTheyAre()
        {
            string zip = MakeWorld(centres: null);
            Assert.AreEqual(File.ReadAllText(Path.Combine(_folder, "World", "Meshes", "jet.obj")), Read(zip, "Data/Meshes/JetSim.World.jet.obj"));
        }

        [Test]
        public void Make_WarnsWhenNamesSharingAShapeHaveDifferentCentres()
        {
            var centres = new Dictionary<string, Vector3> { { "SF-1", _SF1_CENTRE }, { "SF-1B", Vector3.zero } };
            TV_TacviewInstaller.Result result = TV_TacviewInstaller.Make(Database(), new[] { _GROUP }, _WORLD, Path.Combine(_folder, "out.zip"), centres);
            Assert.IsTrue(result.Warnings.Any(w => w.Contains("different centres")), string.Join("\n", result.Warnings));
        }

        #endregion // CENTRE

        #region SETUP

        /// <summary>
        /// A world source with a jet, a variant of it, a missile, a helicopter based on a template named *, a tanker based on
        /// Tacview's Core.Air and an object with no type, and a Tacview source with Core.Air.
        /// </summary>
        private TV_ModelDatabase Database()
        {
            Write("Tacview/Database/Default Properties/Tacview.DefaultProperties.Core.xml", Collection(
                "<DefaultProperties Id=\"Core.Air\"><Criteria><Name>*</Name><Type>Air</Type></Criteria></DefaultProperties>"));
            Write("World/Database/Default Properties/Jets.xml", Collection(
                Entry("Jet", null, "SF-1", "Air+FixedWing", "jet.obj"),
                Entry("JetVariant", "Jet", "SF-1B", null, null),
                Entry("Missile", null, "AAM", "Weapon+Missile", "missile.obj"),
                Entry("Template", null, "*", "Air+Rotorcraft", "heli.obj"),
                Entry("Heli", "Template", "H-1", null, null),
                Entry("Tanker", "Core.Air", "KC", null, "jet.obj"),
                Entry("Thing", null, "Crate", null, "missile.obj")));
            Write("World/Meshes/jet.obj", "v 1 2 3\r\nv 0 0 0\r\nv 0 1 0\r\nf 1 2 3\r\n");
            Write("World/Meshes/missile.obj", "v 0 0 1\r\nv 0 0 -1\r\nv 0 0.1 0\r\nf 1 2 3\r\n");
            Write("World/Meshes/heli.obj", "v 0 0 0\r\nv 1 0 0\r\nv 0 1 0\r\nf 1 2 3\r\n");
            return new TV_ModelDatabase(new[]
            {
                new TV_ModelDatabase.Source { Name = "Tacview", Root = Path.Combine(_folder, "Tacview"), Rank = 1 },
                new TV_ModelDatabase.Source { Name = _WORLD, Root = Path.Combine(_folder, "World"), Rank = 0 },
            });
        }

        private string MakeWorld(IReadOnlyDictionary<string, Vector3> centres)
        {
            string zip = Path.Combine(_folder, "out.zip");
            TV_TacviewInstaller.Make(Database(), new[] { _GROUP }, _WORLD, zip, centres);
            return zip;
        }

        private static string Collection(params string[] objects) => "<?xml version=\"1.0\" encoding=\"utf-8\"?><DefaultPropertiesCollection>" + string.Concat(objects) + "</DefaultPropertiesCollection>";

        private static string Entry(string id, string baseId, string name, string type, string shape) =>
            $"<DefaultProperties Id=\"{id}\"{(baseId == null ? "" : $" Base=\"{baseId}\"")}><Criteria><Name>{name}</Name>{(type == null ? "" : $"<Type>{type}</Type>")}</Criteria>" +
            (shape == null ? "" : $"<Properties><Shape>{shape}</Shape></Properties>") + "</DefaultProperties>";

        private void Write(string path, string text)
        {
            string full = Path.Combine(_folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, text);
        }

        /// <summary>A model whose child has one triangle, at a place from the root. Kept out of the open scene's hierarchy and saving.</summary>
        private GameObject Model(Vector3 childPosition)
        {
            var root = new GameObject("Model") { hideFlags = HideFlags.HideAndDontSave };
            var child = new GameObject("Part") { hideFlags = HideFlags.HideAndDontSave };
            child.transform.SetParent(root.transform, false);
            child.transform.localPosition = childPosition;
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>();
            _made.Add(root);
            _made.Add(mesh);
            return root;
        }

        private static string Read(string zip, string entry)
        {
            using (ZipArchive archive = new ZipArchive(File.OpenRead(zip), ZipArchiveMode.Read))
            {
                ZipArchiveEntry found = archive.GetEntry(entry);
                Assert.IsNotNull(found, $"{entry} isn't in the zip: {string.Join(", ", archive.Entries.Select(e => e.FullName))}");
                using (var reader = new StreamReader(found.Open())) return reader.ReadToEnd();
            }
        }

        /// <summary>The installed objects by their own ids, without the JetSim.World. prefix.</summary>
        private static Dictionary<string, XElement> ObjectsIn(string zip) => XDocument.Parse(Read(zip, "Data/Database/Default Properties/JetSim.World.xml")).Root
            .Elements("DefaultProperties").ToDictionary(e => ((string)e.Attribute("Id")).Substring("JetSim.World.".Length));

        private static string Base(Dictionary<string, XElement> objects, string id)
        {
            Assert.IsTrue(objects.ContainsKey(id), $"{id} isn't installed: {string.Join(", ", objects.Keys)}");
            return (string)objects[id].Attribute("Base");
        }

        private static string[] Lines(string obj, string start) => obj.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith(start)).ToArray();

        #endregion // SETUP
    }
}
