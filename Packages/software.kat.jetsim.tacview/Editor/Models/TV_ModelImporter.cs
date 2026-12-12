
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using UnityEditor;
using UnityEngine;

using UdonSharpEditor;
using VRRefAssist;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Gives each player the models from the model databases: this package's, the project's own and any other package's,
    /// such as JetSim - Tacview Models with Tacview's. A vehicle or a weapon gets the model of its name, or else of its object
    /// type, as in Tacview. Runs on every build, for the groups picked in its window.
    /// </summary>
    /// <remarks>
    /// OBJ shapes become a mesh and a prefab in <see cref="_FOLDER"/>, once; the ones no picked group uses are deleted. A shape
    /// that's a model in the project is used as it is.
    /// </remarks>
    internal sealed class TV_ModelImporter : EditorWindow
    {
        internal const string _FOLDER = "Assets/KatSoftware/JetSim/Tacview/Tacview Models"; // What OBJ shapes become.
        internal const string _PROJECT_SOURCE = "Assets/KatSoftware/JetSim/Tacview/Models"; // The project's own database.
        private const string _PROJECT_FILE = "World.xml"; // Where the recorders' old table models go.
        private const string _MATERIAL_GUID = "c05c0830ed4eaa74bae2ea67ee197000"; // TV_Model.
        private const string _DISC_MATERIAL_GUID = "989049e7819542549221ccf48db88139"; // TV_RotorDisc.
        private const string _DISC = "Rotor Disc"; // The shared mesh every see-through disc is drawn with, and each disc's name.
        private const string _COPY = " (Table Material)"; // After the name of a copy of a project's model, given the model material.
        private const string _MADE_LABEL = "TV_Model_2"; // On made prefabs. A prefab without it is from before rotor discs, and made again.
        private static readonly string[] _USUAL_GROUPS = { "Core", "FixedWing.Military", "Rotorcraft.Military" }; // Of other packages' databases.
        private const string _PACKAGE_NAME = "JetSim - Tacview";
        private const string _PROJECT_NAME = "This project";

        private TV_ModelDatabase _database;
        private HashSet<string> _picked;
        private Vector2 _scroll;
        private string _tacviewName;

        [MenuItem("KatSoftware/JetSim/Tacview/Table Models", priority = 300)]
        private static void Open() => GetWindow<TV_ModelImporter>(utility: false, title: "Table Models");

        [MenuItem("KatSoftware/JetSim/Tacview/Move Recorders' Table Models to the Database", priority = 301)]
        private static void MoveFromMenu() => MoveTableModels();

        [MenuItem("KatSoftware/JetSim/Tacview/Make Tacview Installer", priority = 302)]
        private static void MakeInstallerFromMenu()
        {
            TV_ModelDatabase database = LoadDatabase();
            TV_ModelSettings settings = TV_ModelSettings.Find();
            MakeInstaller(database, PickedGroups(database), settings ? settings.TacviewName : "", ask: false);
        }

        /// <summary>Moves old table models into the database, then gives the players their models.</summary>
        [RunOnBuild(int.MinValue + 900)] // Before the outlines are baked for the models, and before the players work out their lists.
        public static void RunOnBuild()
        {
            MoveTableModels();
            Import(LoadDatabase(), PickedGroups(), force: false);
        }

        #region SOURCES

        /// <summary>Every folder with a database: this package's, any other package's, and the project's, which wins.</summary>
        internal static List<TV_ModelDatabase.Source> Sources()
        {
            var sources = new List<TV_ModelDatabase.Source>();
            var own = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(TV_ModelImporter).Assembly);
            if (own != null) sources.Add(new TV_ModelDatabase.Source { Name = _PACKAGE_NAME, Root = Path.Combine(own.resolvedPath, "Models"), Rank = 0 });
            foreach (var package in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
            {
                if (own != null && package.name == own.name) continue;
                foreach (string folder in new[] { "Models", "Source~" })
                {
                    string root = Path.Combine(package.resolvedPath, folder);
                    if (!Directory.Exists(Path.Combine(root, "Database", "Default Properties"))) continue;
                    sources.Add(new TV_ModelDatabase.Source { Name = package.displayName, Root = root, Rank = 1 });
                    break;
                }
            }
            sources.Add(new TV_ModelDatabase.Source { Name = _PROJECT_NAME, Root = _PROJECT_SOURCE, Rank = 2 });
            return sources;
        }

        internal static TV_ModelDatabase LoadDatabase() => new TV_ModelDatabase(Sources());

        /// <summary>The groups picked in the window, or at first all of this package's and the project's, and the usual ones of the others.</summary>
        internal static HashSet<string> PickedGroups(TV_ModelDatabase database = null)
        {
            TV_ModelSettings settings = TV_ModelSettings.Find();
            if (settings) return new HashSet<string>(settings.Groups);
            database ??= LoadDatabase();
            return new HashSet<string>(database.Groups
                .Where(g => g.source.Rank != 1 || _USUAL_GROUPS.Contains(g.group))
                .Select(g => TV_ModelDatabase.GroupKey(g.source, g.group)));
        }

        #endregion // SOURCES

        #region WINDOW

        private void OnEnable()
        {
            _database = LoadDatabase();
            _picked = PickedGroups(_database);
            TV_ModelSettings settings = TV_ModelSettings.Find();
            _tacviewName = settings ? settings.TacviewName : "";
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("A vehicle or a weapon on the table gets the model of its name, or else of its object type, from these databases. " +
                $"Add your own in {_PROJECT_SOURCE}, in Tacview's format: XML files in Database/Default Properties, shapes in Meshes or by their path in the project. " +
                "The models are made again on every build.", MessageType.Info);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            TV_ModelDatabase.Source shown = null;
            foreach ((TV_ModelDatabase.Source source, string group) in _database.Groups)
            {
                if (source != shown)
                {
                    EditorGUILayout.LabelField(source.Name, EditorStyles.boldLabel);
                    shown = source;
                }
                string key = TV_ModelDatabase.GroupKey(source, group);
                bool on = EditorGUILayout.ToggleLeft(group, _picked.Contains(key));
                if (on) _picked.Add(key);
                else _picked.Remove(key);
            }
            EditorGUILayout.EndScrollView();

            Dictionary<string, string> names = _database.NamesIn(_picked);
            List<(string type, string shape)> types = _database.TypesIn(_picked);
            string[] objs = names.Values.Concat(types.Select(t => t.shape)).Distinct().Where(s => !TV_ModelDatabase.IsAssetPath(s)).ToArray();
            long bytes = objs.Sum(file => new FileInfo(file).Length);
            EditorGUILayout.LabelField($"{names.Count} names, {types.Count} object types, {objs.Length} OBJ models ({bytes / 1e6f:F1} MB).");

            if (GUILayout.Button("Give the Players Their Models"))
            {
                TV_ModelSettings.Save(_picked.OrderBy(g => g, System.StringComparer.Ordinal).ToArray());
                Import(_database, _picked, force: false);
            }
            if (GUILayout.Button("Make the OBJ Models Again"))
            {
                TV_ModelSettings.Save(_picked.OrderBy(g => g, System.StringComparer.Ordinal).ToArray());
                Import(_database, _picked, force: true);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Tacview Installer", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("A zip for players that installs this world's own models, from this package's database and the project's, " +
                "into the real Tacview, so replays show them there too. Make it again when the database changes, and share the new one.", MessageType.Info);
            _tacviewName = EditorGUILayout.TextField(new GUIContent("World Name", "Names the files it installs. Keep it the same, so a new install replaces the last."), _tacviewName);
            if (GUILayout.Button("Make Tacview Installer"))
                MakeInstaller(_database, _picked, _tacviewName, ask: true);
        }

        #endregion // WINDOW

        #region TACVIEW INSTALLER

        /// <summary>Makes the Tacview installer zip where it was made last, or asks where.</summary>
        /// <param name="ask">Asks where even if it was made before.</param>
        private static void MakeInstaller(TV_ModelDatabase database, ICollection<string> groups, string world, bool ask)
        {
            if (string.IsNullOrEmpty(world)) world = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (TV_TacviewInstaller.FileName(world).Length == 0)
            {
                EditorUtility.DisplayDialog(title: "Tacview Installer", message: "The world needs a name with letters or digits in it.", ok: "OK");
                return;
            }
            TV_ModelSettings settings = TV_ModelSettings.Find();
            string path = settings ? settings.InstallerPath : "";
            if (ask || string.IsNullOrEmpty(path))
            {
                string folder = string.IsNullOrEmpty(path) ? Directory.GetCurrentDirectory() : Path.GetDirectoryName(Path.GetFullPath(path));
                path = EditorUtility.SaveFilePanel("Tacview Installer", folder, $"{world} Tacview Models.zip", "zip");
                if (string.IsNullOrEmpty(path)) return;
                string project = Directory.GetCurrentDirectory().Replace('\\', '/') + "/";
                if (path.StartsWith(project)) path = path.Substring(project.Length);
            }

            TV_TacviewInstaller.Result result = TV_TacviewInstaller.Make(database, groups, world, path, VehicleCentres());
            TV_ModelSettings.SaveInstaller(groups.OrderBy(g => g, System.StringComparer.Ordinal).ToArray(), world, path);
            foreach (string warning in result.Warnings) Debug.LogWarning("[Tacview] Tacview installer: " + warning);
            Debug.Log($"[Tacview] Made the Tacview installer {path}: {result.Models.Count} names, {result.Models.Select(m => m.file).Distinct().Count()} models.");
            EditorUtility.RevealInFinder(path);
        }

        /// <summary>
        /// Each vehicle type's centre in the open scenes, the point its recorder records, from the tracked transform along its
        /// axes, as <see cref="TV_Recorder"/> works it out. The first vehicle of a type gives it.
        /// </summary>
        private static Dictionary<string, Vector3> VehicleCentres()
        {
            var centres = new Dictionary<string, Vector3>();
            foreach (var vehicle in Object.FindObjectsByType<TV_VehicleRecorder>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (string.IsNullOrEmpty(vehicle.VehicleType) || centres.ContainsKey(vehicle.VehicleType)) continue;
                Transform tracked = vehicle.TrackedTransform, centre = vehicle.Centre;
                centres.Add(vehicle.VehicleType, Quaternion.Inverse(tracked.rotation) * (centre.position - tracked.position));
            }
            if (centres.Count == 0) Debug.LogWarning("[Tacview] Tacview installer: no vehicle recorders in the open scenes, so the models keep their pivots instead of the vehicles' centres. Open the world's scene and make it again.");
            return centres;
        }

        #endregion // TACVIEW INSTALLER

        #region IMPORT

        /// <summary>Makes the models these groups use, deletes the made ones they don't, and gives the players their lists.</summary>
        /// <param name="force">Makes the OBJ models again even if they were made before, such as after the files changed.</param>
        /// <returns>How many names the players were given.</returns>
        internal static int Import(TV_ModelDatabase database, ICollection<string> groups, bool force)
        {
            Dictionary<string, string> names = database.NamesIn(groups);
            List<(string type, string shape)> types = database.TypesIn(groups);
            var material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(_MATERIAL_GUID));
            var discMaterial = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(_DISC_MATERIAL_GUID));
            string[] shapes = names.Values.Concat(types.Select(t => t.shape)).Distinct().OrderBy(s => s, System.StringComparer.Ordinal).ToArray();
            Dictionary<string, string> assetNames = AssetNames(shapes, database);

            var models = new Dictionary<string, GameObject>();
            var made = new HashSet<string> { _DISC };
            string meshFolder = _FOLDER + "/Meshes";
            string prefabFolder = _FOLDER + "/Prefabs";
            bool any = shapes.Any(s => !TV_ModelDatabase.IsAssetPath(s));
            if (any)
            {
                Directory.CreateDirectory(meshFolder); // Relative to the project.
                Directory.CreateDirectory(prefabFolder);
                AssetDatabase.Refresh();
            }
            Mesh disc = any ? DiscMesh(meshFolder) : null;
            bool cancelled = false;
            try
            {
                for (int i = 0; i < shapes.Length; i++)
                {
                    string shape = shapes[i];
                    if (TV_ModelDatabase.IsAssetPath(shape))
                    {
                        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(shape);
                        if (asset && HasDefaultMaterial(asset))
                        {
                            if (!AssetDatabase.IsValidFolder(prefabFolder))
                            {
                                Directory.CreateDirectory(prefabFolder); // Relative to the project.
                                AssetDatabase.Refresh();
                            }
                            string copy = assetNames[shape];
                            made.Add(copy);
                            asset = CopyWithMaterial(asset, copy, prefabFolder, material, force);
                        }
                        models.Add(shape, asset);
                        continue;
                    }
                    cancelled = EditorUtility.DisplayCancelableProgressBar("Table Models", Path.GetFileName(shape), (float)i / shapes.Length);
                    if (cancelled) break;
                    string name = assetNames[shape];
                    made.Add(name);
                    GameObject model = MakeModel(shape, name, meshFolder, prefabFolder, material, disc, discMaterial, force);
                    if (model) models.Add(shape, model);
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
            // The shapes it didn't get to would look unused, so nothing is deleted, and the players keep the lists they had.
            if (cancelled)
            {
                AssetDatabase.SaveAssets();
                Debug.LogWarning("[Tacview] Table models: cancelled, so the players keep the models they had. The next build makes the rest.");
                return 0;
            }

            if (Directory.Exists(_FOLDER))
            {
                // The ones no group uses any more.
                var unused = AssetDatabase.FindAssets("t:GameObject", new[] { prefabFolder }).Select(AssetDatabase.GUIDToAssetPath)
                    .Concat(AssetDatabase.FindAssets("t:Mesh", new[] { meshFolder }).Select(AssetDatabase.GUIDToAssetPath))
                    .Where(path => !made.Contains(Path.GetFileNameWithoutExtension(path))).ToList();
                foreach (string path in unused) AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.SaveAssets();

            var named = names.Where(pair => models.ContainsKey(pair.Value)).OrderBy(pair => pair.Key, System.StringComparer.Ordinal).ToArray();
            var typed = types.Where(t => models.ContainsKey(t.shape)).ToArray();
            foreach (TV_Player player in Object.FindObjectsOfType<TV_Player>(true))
            {
                var serialized = new SerializedObject(player);
                SetArray(serialized.FindProperty("modelNames"), named.Select(p => p.Key).ToArray());
                SetArray(serialized.FindProperty("namedModels"), named.Select(p => models[p.Value]).ToArray());
                SetArray(serialized.FindProperty("modelObjectTypes"), typed.Select(t => t.type).ToArray());
                SetArray(serialized.FindProperty("typeModels"), typed.Select(t => models[t.shape]).ToArray());
                if (serialized.ApplyModifiedProperties()) UdonSharpEditorUtility.CopyProxyToUdon(player);
            }
            Debug.Log($"[Tacview] Table models: {models.Count} models for {named.Length} names and {typed.Length} object types.");
            return named.Length;
        }

        /// <summary>
        /// The name each shape's made assets go by: its file's name, or if another shape has that name too, as Tacview's
        /// database and the project's may, an OBJ file's path in its Meshes folder and its source, or a project model's GUID.
        /// </summary>
        /// <remarks>Files on Windows don't tell case apart, so neither do the names.</remarks>
        internal static Dictionary<string, string> AssetNames(string[] shapes, TV_ModelDatabase database)
        {
            string Plain(string shape) => Path.GetFileNameWithoutExtension(shape) + (TV_ModelDatabase.IsAssetPath(shape) ? _COPY : "");
            string Clean(string name) => string.Concat(name.Split(Path.GetInvalidFileNameChars()));
            var comparer = System.StringComparer.OrdinalIgnoreCase;
            Dictionary<string, int> counts = shapes.GroupBy(Plain, comparer).ToDictionary(g => g.Key, g => g.Count(), comparer);
            var meshes = database.Groups.Select(g => g.source).Distinct()
                .Select(source => (source, root: Path.GetFullPath(Path.Combine(source.Root, "Meshes")) + Path.DirectorySeparatorChar)).ToArray();
            var names = new Dictionary<string, string>();
            var taken = new HashSet<string>(comparer);
            foreach (string shape in shapes)
            {
                string name = Plain(shape);
                if (counts[name] > 1)
                {
                    if (TV_ModelDatabase.IsAssetPath(shape)) name = Path.GetFileNameWithoutExtension(shape) + " " + AssetDatabase.AssetPathToGUID(shape).Substring(0, 8) + _COPY;
                    else
                    {
                        (TV_ModelDatabase.Source source, string root) = meshes.FirstOrDefault(m => shape.StartsWith(m.root, System.StringComparison.OrdinalIgnoreCase));
                        string inside = source != null ? Path.ChangeExtension(shape.Substring(root.Length), null) : Path.GetFileNameWithoutExtension(shape);
                        name = Clean(inside.Replace('\\', ' ').Replace('/', ' ')) + " (" + Clean(source != null ? source.Name : "Elsewhere") + ")";
                    }
                }
                string unique = name;
                for (int i = 2; !taken.Add(unique); i++) unique = name + " " + i;
                names.Add(shape, unique);
            }
            return names;
        }

        /// <summary>Whether a model has a renderer with Unity's default material, or none, as an FBX imported without materials has.</summary>
        private static bool HasDefaultMaterial(GameObject model) => model.GetComponentsInChildren<Renderer>(true)
            .SelectMany(r => r.sharedMaterials).Any(m => !m || AssetDatabase.GetAssetPath(m) == "Resources/unity_builtin_extra");

        /// <summary>
        /// A copy of a model in the project that has Tacview's model material instead of Unity's default, which the table can't
        /// place. Made if it isn't there yet.
        /// </summary>
        private static GameObject CopyWithMaterial(GameObject model, string name, string prefabFolder, Material material, bool force)
        {
            string prefabPath = $"{prefabFolder}/{name}.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (!force && existing && AssetDatabase.GetLabels(existing).Contains(_MADE_LABEL)) return existing;

            GameObject copy = Object.Instantiate(model);
            copy.name = name;
            foreach (Renderer renderer in copy.GetComponentsInChildren<Renderer>(true))
                renderer.sharedMaterials = Enumerable.Repeat(material, Mathf.Max(1, renderer.sharedMaterials.Length)).ToArray();
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(copy, prefabPath);
            Object.DestroyImmediate(copy);
            AssetDatabase.SetLabels(prefab, new[] { _MADE_LABEL });
            return prefab;
        }

        /// <summary>The disc every see-through rotor and propeller disc is drawn with, so they're all drawn together, instanced.</summary>
        private static Mesh DiscMesh(string meshFolder)
        {
            string path = $"{meshFolder}/{_DISC}.asset";
            var disc = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (disc) return disc;
            disc = TV_ObjReader.UnitDisc();
            AssetDatabase.CreateAsset(disc, path);
            return disc;
        }

        /// <summary>The prefab of an OBJ shape, made if it isn't there yet.</summary>
        /// <remarks>
        /// Each see-through disc in it, such as a spinning rotor's, is a child with the shared disc mesh, turned and sized to fit,
        /// and the see-through material, so every disc on the table is drawn with one instanced draw call however many there are.
        /// </remarks>
        private static GameObject MakeModel(string file, string name, string meshFolder, string prefabFolder, Material material, Mesh disc, Material discMaterial, bool force)
        {
            string prefabPath = $"{prefabFolder}/{name}.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (!force && existing && existing.TryGetComponent(out MeshRenderer existingRenderer) && existingRenderer.sharedMaterial == material
                && AssetDatabase.GetLabels(existing).Contains(_MADE_LABEL)) return existing;

            var discs = new List<TV_ObjReader.Disc>();
            Mesh mesh = TV_ObjReader.Read(file, discs);
            if (!mesh) return null;
            string meshPath = $"{meshFolder}/{name}.asset";
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);
            var settings = new SerializedObject(mesh); // Only on the GPU in the world: Udon never reads it.
            settings.FindProperty("m_IsReadable").boolValue = false;
            settings.ApplyModifiedPropertiesWithoutUndo();

            var model = new GameObject(name);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            model.AddComponent<MeshRenderer>().sharedMaterial = material;
            foreach (TV_ObjReader.Disc found in discs)
            {
                var part = new GameObject(_DISC);
                part.transform.SetParent(model.transform, false);
                part.transform.localPosition = found.Centre;
                Vector3 size = found.Size;
                // The shared disc is flat along its Y: turn that to the disc's thinnest side.
                if (size.x <= size.y && size.x <= size.z)
                {
                    part.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    part.transform.localScale = new Vector3(size.y, 1f, size.z);
                }
                else if (size.z <= size.y)
                {
                    part.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    part.transform.localScale = new Vector3(size.x, 1f, size.y);
                }
                else part.transform.localScale = new Vector3(size.x, 1f, size.z);
                part.AddComponent<MeshFilter>().sharedMesh = disc;
                var discRenderer = part.AddComponent<MeshRenderer>();
                discRenderer.sharedMaterial = discMaterial;
                discRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                discRenderer.receiveShadows = false;
            }
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(model, prefabPath);
            Object.DestroyImmediate(model);
            AssetDatabase.SetLabels(prefab, new[] { _MADE_LABEL });
            return prefab;
        }

        private static void SetArray(SerializedProperty array, string[] values)
        {
            array.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).stringValue = values[i];
        }

        private static void SetArray(SerializedProperty array, GameObject[] values)
        {
            array.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        #endregion // IMPORT

        #region TABLE MODELS

        /// <summary>
        /// Moves the table models set on vehicle recorders, before they matched by name, into the project's database, as
        /// objects of the recorder's vehicle type and object type, and clears them.
        /// </summary>
        internal static void MoveTableModels()
        {
            var moved = new List<(string type, string objectType, string shape)>();
            foreach (TV_VehicleRecorder recorder in Object.FindObjectsOfType<TV_VehicleRecorder>(true))
            {
                var serialized = new SerializedObject(recorder);
                SerializedProperty model = serialized.FindProperty("tableModel");
                if (model == null || !model.objectReferenceValue) continue;
                string path = AssetDatabase.GetAssetPath(model.objectReferenceValue);
                if (string.IsNullOrEmpty(path))
                {
                    Debug.LogWarning($"[Tacview] {recorder.name}'s table model is in the scene, not a prefab, so it can't go in the database. Make it a prefab and name it in {_PROJECT_SOURCE}.", recorder);
                    continue;
                }
                if (!moved.Any(m => m.type == recorder.VehicleType)) moved.Add((recorder.VehicleType, recorder.ObjectType, path));
                Undo.RecordObject(recorder, "Move Table Model");
                model.objectReferenceValue = null;
                if (serialized.ApplyModifiedProperties()) UdonSharpEditorUtility.CopyProxyToUdon(recorder);
            }
            if (moved.Count == 0) return;

            string folder = Path.Combine(_PROJECT_SOURCE, "Database", "Default Properties");
            string file = Path.Combine(folder, _PROJECT_FILE);
            Directory.CreateDirectory(folder);
            XDocument document = File.Exists(file) ? XDocument.Load(file) : new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement("DefaultPropertiesCollection", new XAttribute("Priority", "10.0"), new XAttribute("version", "1.0")));
            XElement root = document.Root;
            foreach ((string type, string objectType, string shape) in moved)
            {
                string id = "World." + type;
                root.Elements("DefaultProperties").Where(e => (string)e.Attribute("Id") == id).Remove();
                var criteria = new XElement("Criteria", new XElement("Name", type));
                if (!string.IsNullOrEmpty(objectType)) criteria.Add(new XElement("Type", objectType));
                root.Add(new XElement("DefaultProperties", new XAttribute("Id", id), criteria, new XElement("Properties", new XElement("Shape", shape))));
            }
            document.Save(file);
            AssetDatabase.ImportAsset(file);
            Debug.Log($"[Tacview] Moved the table models of {string.Join(", ", moved.Select(m => m.type))} into {file}.");
        }

        #endregion // TABLE MODELS
    }
}
