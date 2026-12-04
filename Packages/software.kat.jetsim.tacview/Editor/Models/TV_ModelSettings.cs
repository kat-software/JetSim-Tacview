
using UnityEditor;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>Which groups of the model databases a project's table shows, kept in the project so every build has the same.</summary>
    internal sealed class TV_ModelSettings : ScriptableObject
    {
        internal const string _PATH = "Assets/KatSoftware/JetSim/Tacview/Table Models.asset";

        [Tooltip("The groups picked, each as its database's name, a colon and the group's name.")]
        [SerializeField] private string[] groups = System.Array.Empty<string>();

        public string[] Groups => groups;

        /// <summary>The project's settings, or null if the groups were never picked.</summary>
        public static TV_ModelSettings Find() => AssetDatabase.LoadAssetAtPath<TV_ModelSettings>(_PATH);

        public static void Save(string[] picked)
        {
            TV_ModelSettings settings = Find();
            if (!settings)
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_PATH));
                settings = CreateInstance<TV_ModelSettings>();
                AssetDatabase.CreateAsset(settings, _PATH);
            }
            settings.groups = picked;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
        }
    }
}
