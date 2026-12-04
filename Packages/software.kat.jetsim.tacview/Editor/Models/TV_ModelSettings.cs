
using UnityEditor;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Which groups of the model databases a project's table shows, kept in the project so every build has the same, and where
    /// its Tacview installer goes.
    /// </summary>
    internal sealed class TV_ModelSettings : ScriptableObject
    {
        internal const string _PATH = "Assets/KatSoftware/JetSim/Tacview/Table Models.asset";

        [Tooltip("The groups picked, each as its database's name, a colon and the group's name.")]
        [SerializeField] private string[] groups = System.Array.Empty<string>();

        [Tooltip("The world's name in its Tacview installer, which names the files it installs. Keep it the same, so a new install replaces the last.")]
        [SerializeField] private string tacviewName = "";

        [Tooltip("Where the Tacview installer was made last, relative to the project's folder if it's in there.")]
        [SerializeField] private string installerPath = "";

        public string[] Groups => groups;
        public string TacviewName => tacviewName;
        public string InstallerPath => installerPath;

        /// <summary>The project's settings, or null if the groups were never picked.</summary>
        public static TV_ModelSettings Find() => AssetDatabase.LoadAssetAtPath<TV_ModelSettings>(_PATH);

        public static void Save(string[] picked)
        {
            TV_ModelSettings settings = GetOrCreate();
            settings.groups = picked;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
        }

        public static void SaveInstaller(string[] picked, string name, string path)
        {
            TV_ModelSettings settings = GetOrCreate();
            settings.groups = picked;
            settings.tacviewName = name;
            settings.installerPath = path;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
        }

        private static TV_ModelSettings GetOrCreate()
        {
            TV_ModelSettings settings = Find();
            if (settings) return settings;
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_PATH));
            settings = CreateInstance<TV_ModelSettings>();
            AssetDatabase.CreateAsset(settings, _PATH);
            return settings;
        }
    }
}
