
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

using UnityEditor;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Makes a zip that installs a world's own models into the real Tacview, so its replays show the same models there as on
    /// the table. The world's creator makes it again whenever the database changes and shares it with the players.
    /// </summary>
    /// <remarks>
    /// Only the objects of the picked groups from this package's database and the project's go in: other packages' are
    /// Tacview's own, which players already have. Objects named * are left out, since what's installed is for every replay
    /// Tacview opens, not just this world's: it would change the model of every object of that type from every game.
    /// <para/>
    /// Every file is named after the world, JetSim.World.*, so two worlds' models never overwrite each other's. Meshes go
    /// straight in Data/Meshes, since Tacview looks for a shape there by its file name. Install.cmd first deletes what the
    /// last install put there, listed in JetSim.World.files.txt, so a model taken out of the database goes from Tacview too.
    /// <para/>
    /// An OBJ shape is copied as it is: it's in Tacview's axes already. A model in the project becomes an OBJ in Tacview's
    /// axes, the way <see cref="TV_ObjReader"/> reads them back: metres, Y up, nose along -Z, so Z is turned around and the
    /// faces' winding with it.
    /// </remarks>
    internal static class TV_TacviewInstaller
    {
        private const string _PREFIX = "JetSim."; // Of every file and object id the installer makes.
        private const string _LOADING_ORDER = "1.0"; // After Tacview's own files, which are 0 to 0.1.
        private const int _TACVIEW_FACES = 4000; // Tacview's docs ask for fewer triangles than this, though it draws more fine.
        private const string _NEW_LINE = "\r\n"; // Notepad and cmd both want these.

        internal sealed class Result
        {
            public string Name; // The world's, as in the files.
            public readonly List<(string name, string file, int faces)> Models = new List<(string, string, int)>(); // Each name with its mesh.
            public readonly List<string> Warnings = new List<string>();
        }

        /// <summary>The world's name as files and ids have it: letters, digits, - and _.</summary>
        public static string FileName(string world) => Regex.Replace(world ?? "", @"[^A-Za-z0-9_\-]", "");

        /// <summary>Makes the installer zip for the objects of these groups.</summary>
        /// <param name="world">The world's name, which names every file. Keep it the same each time, or the last install's files stay.</param>
        /// <param name="centres">
        /// Each vehicle type's centre, the point the recorder records, from the vehicle's pivot along its axes in metres. A model
        /// is moved so it's there in Tacview, as the table moves it. Types not in it, such as weapons, keep their pivot.
        /// </param>
        public static Result Make(TV_ModelDatabase database, ICollection<string> groups, string world, string zipPath, IReadOnlyDictionary<string, Vector3> centres = null)
        {
            var result = new Result { Name = FileName(world) };
            if (result.Name.Length == 0) throw new System.ArgumentException("The world needs a name with letters or digits in it.", nameof(world));
            string prefix = _PREFIX + result.Name + ".";

            // The names Tacview already has, from packages with a copy of its database.
            var tacviewNames = new HashSet<string>(database.Entries.Where(e => e.Source.Rank == 1).SelectMany(e => e.Names));

            // Each object keeps the names no winning object took, as on the table.
            var claimed = new HashSet<string>();
            var objects = new List<(TV_ModelDatabase.Entry entry, string[] names, string shape)>();
            foreach (TV_ModelDatabase.Entry entry in database.In(groups))
            {
                if (entry.Source.Rank == 1) continue;
                string[] names = entry.Names.Where(n => n != TV_ModelDatabase._ANY && claimed.Add(n)).ToArray();
                if (names.Length == 0) continue;
                string shape = database.ShapeOf(entry);
                if (shape == null)
                {
                    result.Warnings.Add($"{entry.Id} ({string.Join(", ", names)}) has no shape that's there, so it's left out.");
                    continue;
                }
                objects.Add((entry, names, shape));
                foreach (string name in names.Where(tacviewNames.Contains))
                    result.Warnings.Add($"{name} is a name Tacview has a model for already, so replays from other games with it may get this world's model.");
            }

            // Each shape once, under a file name of its own.
            var meshes = new Dictionary<string, (string file, byte[] bytes, int faces)>();
            var licenses = new Dictionary<string, string>(); // Zip path to file.
            foreach (string shape in objects.Select(o => o.shape).Distinct())
            {
                string stem = Regex.Replace(Path.GetFileNameWithoutExtension(shape), @"[^A-Za-z0-9_\-.]", "_");
                string file = prefix + stem + ".obj";
                for (int n = 2; meshes.Values.Any(m => m.file == file); n++) file = $"{prefix}{stem}-{n}.obj";
                byte[] bytes;
                int faces;
                Vector3 centre = CentreOf(objects.Where(o => o.shape == shape).SelectMany(o => o.names), centres, shape, result);
                if (TV_ModelDatabase.IsAssetPath(shape))
                {
                    string obj = ObjOf(AssetDatabase.LoadAssetAtPath<GameObject>(shape), centre, out faces);
                    if (faces == 0)
                    {
                        result.Warnings.Add($"{shape} has no meshes, so it's left out.");
                        continue;
                    }
                    bytes = Encoding.ASCII.GetBytes(obj);
                }
                else
                {
                    bytes = centre == Vector3.zero ? File.ReadAllBytes(shape) : Encoding.UTF8.GetBytes(MovedObj(File.ReadAllText(shape), centre));
                    faces = File.ReadLines(shape).Count(l => l.StartsWith("f "));
                }
                meshes.Add(shape, (file, bytes, faces));
                if (faces > _TACVIEW_FACES)
                    result.Warnings.Add($"{Path.GetFileName(shape)} has {faces} faces, more than the {_TACVIEW_FACES} Tacview's docs ask for. Tacview draws it, but slower.");

                // Its license, such as the MIT one of SaccFlight's models, goes with it.
                string folder = Path.GetDirectoryName(Path.GetFullPath(shape)); // Unity finds where a Packages/ path really is.
                foreach (string path in Directory.GetFiles(folder))
                {
                    string own = Path.GetFileName(path);
                    if (own.EndsWith(".meta")) continue;
                    if (own.IndexOf("license", System.StringComparison.OrdinalIgnoreCase) < 0 && !own.StartsWith("Attribution", System.StringComparison.OrdinalIgnoreCase)) continue;
                    licenses[$"Licenses/{Path.GetFileName(folder)}/{own}"] = path;
                }
            }

            // The database file: each object as it is in its own, renamed, with its names and the shape it ends up with.
            var exported = new HashSet<string>(objects.Where(o => meshes.ContainsKey(o.shape)).Select(o => o.entry.Id));
            var root = new XElement("DefaultPropertiesCollection", new XAttribute("LoadingOrder", _LOADING_ORDER), new XAttribute("version", "1.0"),
                new XComment($" {Echo(world)}'s models, from its model database, by JetSim - Tacview. Made again by its creator, so changes here go. "));
            foreach ((TV_ModelDatabase.Entry entry, string[] names, string shape) in objects)
            {
                if (!meshes.TryGetValue(shape, out var mesh)) continue;
                var node = new XElement(entry.Node);
                node.SetAttributeValue("Id", prefix + entry.Id);
                node.SetAttributeValue("Base", BaseFor(database, entry, exported, prefix));
                XElement criteria = node.Element("Criteria");
                if (criteria == null) node.AddFirst(criteria = new XElement("Criteria"));
                criteria.Elements("Name").Remove();
                criteria.AddFirst(names.Select(n => new XElement("Name", n)));
                XElement properties = node.Element("Properties");
                if (properties == null) node.Add(properties = new XElement("Properties"));
                properties.SetElementValue("Shape", mesh.file);
                root.Add(node);
                foreach (string name in names) result.Models.Add((name, mesh.file, mesh.faces));
            }

            string xmlFile = prefix.TrimEnd('.') + ".xml";
            string listFile = prefix + "files.txt";
            var installed = meshes.Values.Select(m => @"Meshes\" + m.file).Append(@"Database\Default Properties\" + xmlFile).ToList();

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath)));
            using (var zip = new ZipArchive(File.Create(zipPath), ZipArchiveMode.Create))
            {
                using (var xml = new MemoryStream())
                {
                    var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, IndentChars = "	", NewLineChars = _NEW_LINE };
                    using (XmlWriter writer = XmlWriter.Create(xml, settings)) new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root).Save(writer);
                    Add(zip, "Data/Database/Default Properties/" + xmlFile, xml.ToArray());
                }
                foreach ((string file, byte[] bytes, int _) in meshes.Values.OrderBy(m => m.file, System.StringComparer.Ordinal)) Add(zip, "Data/Meshes/" + file, bytes);
                Add(zip, "Data/" + listFile, Text(string.Join(_NEW_LINE, installed) + _NEW_LINE));
                Add(zip, "Install.cmd", Text(InstallScript(world, listFile)));
                Add(zip, "Uninstall.cmd", Text(UninstallScript(world, listFile)));
                Add(zip, "README.txt", Text(Readme(world, result)));
                foreach (var license in licenses.OrderBy(l => l.Key, System.StringComparer.Ordinal)) Add(zip, license.Key, File.ReadAllBytes(license.Value));
            }
            return result;
        }

        /// <summary>
        /// The Base an installed object gets: an installed object's new id, or one Tacview has, such as Core.Air. A Base from
        /// this world that isn't installed, such as an object named *, is skipped for its own Base. One with none gets Tacview's
        /// Core object of its type, since Tacview only draws objects that inherit Visible from its Core.Default.
        /// </summary>
        private static string BaseFor(TV_ModelDatabase database, TV_ModelDatabase.Entry entry, HashSet<string> exported, string prefix)
        {
            var seen = new HashSet<string> { entry.Id };
            string[][] types = entry.Types;
            for (string id = entry.Base; id != null && seen.Add(id);)
            {
                if (exported.Contains(id)) return prefix + id;
                TV_ModelDatabase.Entry parent = database.Find(id);
                if (parent == null || parent.Source.Rank == 1) return id; // Tacview's.
                if (types == null || types.Length == 0) types = parent.Types;
                id = parent.Base;
            }
            return CoreFor(types);
        }

        /// <summary>
        /// Tacview's Core objects for whole types, as in its Tacview.DefaultProperties.Core.xml, the most tags first. Each goes
        /// back to Core.Default, which has Visible 1: an object without it has its model loaded, but never drawn.
        /// </summary>
        private static readonly (string id, string[] tags)[] _coreTypes =
        {
            ("Core.AntiAircraft", new[] { "Ground", "AntiAircraft" }),
            ("Core.Spacecraft", new[] { "Spacecraft" }),
            ("Core.FixedWing", new[] { "FixedWing" }),
            ("Core.Rotorcraft", new[] { "Rotorcraft" }),
            ("Core.Armor", new[] { "Armor" }),
            ("Core.Submarine", new[] { "Submarine" }),
            ("Core.Missile", new[] { "Missile" }),
            ("Core.Rocket", new[] { "Rocket" }),
            ("Core.Bomb", new[] { "Bomb" }),
            ("Core.Torpedo", new[] { "Torpedo" }),
            ("Core.Shell", new[] { "Shell" }),
            ("Core.Bullet", new[] { "Bullet" }),
            ("Core.Space", new[] { "Space" }),
            ("Core.Air", new[] { "Air" }),
            ("Core.Sea", new[] { "Sea" }),
            ("Core.Weapon", new[] { "Weapon" }),
            ("Core.Vehicle", new[] { "Vehicle" }),
            ("Core.Watercraft", new[] { "Watercraft" }),
            ("Core.Human", new[] { "Human" }),
            ("Core.Biologic", new[] { "Biologic" }),
            ("Core.Infantry", new[] { "Infantry" }),
            ("Core.Building", new[] { "Building" }),
            ("Core.Container", new[] { "Container" }),
            ("Core.Waypoint", new[] { "Waypoint" }),
            ("Core.Bullseye", new[] { "Bullseye" }),
            ("Core.Shrapnel", new[] { "Shrapnel" }),
        };

        /// <summary>The Core object of the first type whose tags an object has all of, or Core.Default.</summary>
        internal static string CoreFor(string[][] types)
        {
            if (types != null)
                foreach ((string id, string[] tags) in _coreTypes)
                    if (types.Any(set => set != null && tags.All(t => set.Contains(t, System.StringComparer.OrdinalIgnoreCase)))) return id;
            return "Core.Default";
        }

        /// <summary>The centre of a shape's vehicle type, the same for every name it has, or zero for none.</summary>
        private static Vector3 CentreOf(IEnumerable<string> names, IReadOnlyDictionary<string, Vector3> centres, string shape, Result result)
        {
            if (centres == null) return Vector3.zero;
            var found = names.Where(centres.ContainsKey).Select(n => (name: n, centre: centres[n])).ToList();
            if (found.Count == 0) return Vector3.zero;
            foreach (var other in found.Skip(1).Where(f => (f.centre - found[0].centre).sqrMagnitude > 1e-4f))
                result.Warnings.Add($"{found[0].name} and {other.name} share {Path.GetFileName(shape)} but have different centres, so it's moved by {found[0].name}'s.");
            return found[0].centre;
        }

        #region OBJ

        /// <summary>
        /// A model's meshes as one OBJ in Tacview's axes, as the table shows it: relative to the model's root, at its scale,
        /// less the vehicle's centre, since Tacview puts a model's origin where the recorder recorded it. Places within 0.1 mm
        /// are one; Tacview works out its own normals and ignores materials, so they're left out.
        /// </summary>
        internal static string ObjOf(GameObject model, Vector3 centre, out int faces)
        {
            faces = 0;
            if (!model) return "";
            var obj = new StringBuilder("# Made by JetSim - Tacview from " + model.name + _NEW_LINE);
            Matrix4x4 toModel = Matrix4x4.Scale(model.transform.localScale) * model.transform.worldToLocalMatrix;
            var placeOf = new Dictionary<Vector3Int, int>();
            var faceLines = new StringBuilder();
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.enabled || !Shown(renderer.transform, model.transform)) continue;
                Mesh mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh
                    : renderer is MeshRenderer && renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
                if (!mesh) continue;
                Matrix4x4 matrix = toModel * renderer.transform.localToWorldMatrix;
                bool mirrored = matrix.determinant < 0f; // Turned inside out by its scale, so its winding is turned back.
                Vector3[] vertices = mesh.vertices;
                var index = new int[vertices.Length];
                for (int i = 0; i < vertices.Length; i++)
                {
                    Vector3 place = matrix.MultiplyPoint3x4(vertices[i]) - centre;
                    place.z = -place.z;
                    Vector3Int key = Vector3Int.RoundToInt(place * 10000f);
                    if (!placeOf.TryGetValue(key, out int at))
                    {
                        at = placeOf.Count + 1; // OBJ counts from 1.
                        placeOf.Add(key, at);
                        obj.Append("v ").Append(Number(place.x)).Append(' ').Append(Number(place.y)).Append(' ').Append(Number(place.z)).Append(_NEW_LINE);
                    }
                    index[i] = at;
                }
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    MeshTopology topology = mesh.GetTopology(s);
                    if (topology != MeshTopology.Triangles && topology != MeshTopology.Quads) continue;
                    int[] corners = mesh.GetIndices(s);
                    int size = topology == MeshTopology.Quads ? 4 : 3;
                    for (int c = 0; c + size <= corners.Length; c += size)
                    {
                        faces += Face(faceLines, index[corners[c]], index[corners[c + 1]], index[corners[c + 2]], mirrored);
                        if (size == 4) faces += Face(faceLines, index[corners[c]], index[corners[c + 2]], index[corners[c + 3]], mirrored);
                    }
                }
            }
            return obj.Append(faceLines).ToString();
        }

        /// <summary>An OBJ in Tacview's axes with its places less a centre in Unity's, so Z the other way.</summary>
        internal static string MovedObj(string obj, Vector3 centre)
        {
            string[] lines = obj.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("v ")) continue;
                string[] parts = lines[i].TrimEnd('\r').Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 4) continue;
                float x = float.Parse(parts[1], CultureInfo.InvariantCulture) - centre.x;
                float y = float.Parse(parts[2], CultureInfo.InvariantCulture) - centre.y;
                float z = float.Parse(parts[3], CultureInfo.InvariantCulture) + centre.z;
                lines[i] = "v " + Number(x) + " " + Number(y) + " " + Number(z) + string.Concat(parts.Skip(4).Select(p => " " + p)) + (lines[i].EndsWith("\r") ? "\r" : "");
            }
            return string.Join("\n", lines);
        }

        /// <summary>Adds a face reversed, since Z is, unless it's mirrored too. Faces welded down to a line are left out.</summary>
        private static int Face(StringBuilder lines, int a, int b, int c, bool mirrored)
        {
            if (a == b || b == c || c == a) return 0;
            if (mirrored) (b, c) = (c, b);
            lines.Append("f ").Append(a).Append(' ').Append(c).Append(' ').Append(b).Append(_NEW_LINE);
            return 1;
        }

        private static bool Shown(Transform part, Transform root)
        {
            for (; part && part != root; part = part.parent)
                if (!part.gameObject.activeSelf) return false;
            return root.gameObject.activeSelf;
        }

        private static string Number(float value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

        #endregion // OBJ

        #region FILES

        private static void Add(ZipArchive zip, string path, byte[] bytes)
        {
            using Stream stream = zip.CreateEntry(path).Open();
            stream.Write(bytes, 0, bytes.Length);
        }

        private static byte[] Text(string text) => new UTF8Encoding(false).GetBytes(text.Replace("\r\n", "\n").Replace("\n", _NEW_LINE));

        /// <summary>For cmd's echo: no characters it reads as its own, and plain ASCII.</summary>
        private static string Echo(string text) => Regex.Replace(text, @"[^A-Za-z0-9 _\-.,']", "");

        private static string InstallScript(string world, string listFile) => $@"@echo off
rem Installs {Echo(world)}'s models for Tacview, made by JetSim - Tacview.
rem It copies the files in Data into %APPDATA%\Tacview\Data, after deleting the ones its last install put there.
setlocal
set ""DATA=%APPDATA%\Tacview\Data""
set ""LIST=%DATA%\{listFile}""
if not exist ""%~dp0Data\{listFile}"" (
    echo Extract the whole zip into a folder first, then run Install.cmd from there.
    pause
    exit /b 1
)
if exist ""%LIST%"" for /f ""usebackq delims="" %%F in (""%LIST%"") do del /q ""%DATA%\%%F"" 2>nul
xcopy ""%~dp0Data"" ""%DATA%\"" /s /i /y /q >nul
if errorlevel 1 (
    echo The models couldn't be copied into %DATA%.
    pause
    exit /b 1
)
echo {Echo(world)}'s models are installed for Tacview. Restart Tacview if it's open.
pause
";

        private static string UninstallScript(string world, string listFile) => $@"@echo off
rem Takes {Echo(world)}'s models out of Tacview: the files its install listed in %APPDATA%\Tacview\Data\{listFile}.
setlocal
set ""DATA=%APPDATA%\Tacview\Data""
set ""LIST=%DATA%\{listFile}""
if not exist ""%LIST%"" (
    echo {Echo(world)}'s models aren't installed.
    pause
    exit /b 0
)
for /f ""usebackq delims="" %%F in (""%LIST%"") do del /q ""%DATA%\%%F"" 2>nul
del /q ""%LIST%""
echo {Echo(world)}'s models are uninstalled. Restart Tacview if it's open.
pause
";

        private static string Readme(string world, Result result)
        {
            var text = new StringBuilder();
            text.Append($@"{world}'s models for Tacview
Made by JetSim - Tacview on {System.DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.

Replays from {world} opened in Tacview show its own aircraft and weapons with these models, the same as on its table,
instead of Tacview's stand-ins.

To install: extract this zip, run Install.cmd, and restart Tacview if it's open. Windows may ask first whether to run it,
as it came from the internet. Installing a newer version replaces the old one, models taken out of the world included.

Or by hand: copy the Data folder into %APPDATA%\Tacview, so its files end up in %APPDATA%\Tacview\Data\Meshes and
%APPDATA%\Tacview\Data\Database\Default Properties.

To uninstall: run Uninstall.cmd, or delete the files named {_PREFIX}{result.Name}.* from those two folders and
%APPDATA%\Tacview\Data.

Models, by the name Tacview matches in a replay:
");
            foreach ((string name, string file, int faces) in result.Models.OrderBy(m => m.name, System.StringComparer.Ordinal))
                text.Append($"  {name}: {file}, {faces} triangles\n");
            text.Append("\nThe models' licenses are in the Licenses folder, where they have one.\n");
            return text.ToString();
        }

        #endregion // FILES
    }
}
