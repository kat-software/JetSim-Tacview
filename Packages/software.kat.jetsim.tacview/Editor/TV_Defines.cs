
using UnityEditor;
using UnityEditor.Build;
using UnityEditorInternal;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Turns on a flight system's integration only when that flight system is in the project, so the package
    /// compiles in any world. The integration's asmdef has the define as a constraint.
    /// </summary>
    [InitializeOnLoad]
    internal static class TV_Defines
    {
        private const string _SACCFLIGHT_DEFINE = "JETSIM_TACVIEW_SACCFLIGHT";

        /// <summary>SaccFlightAndVehicles.Runtime.asmdef, which the SaccFlight integration references.</summary>
        private const string _SACCFLIGHT_ASMDEF_GUID = "823e7b1dbeb8b2a4c9d5014bf2a39093";

        private static readonly NamedBuildTarget[] _targets = { NamedBuildTarget.Standalone, NamedBuildTarget.Android, NamedBuildTarget.iOS };

        static TV_Defines() => EditorApplication.delayCall += Refresh;

        [MenuItem("KatSoftware/JetSim/Tacview/Refresh Flight System Integrations", priority = 100)]
        private static void Refresh() => SetDefine(_SACCFLIGHT_DEFINE, AssemblyExists(_SACCFLIGHT_ASMDEF_GUID));

        private static bool AssemblyExists(string guid)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return !string.IsNullOrEmpty(path) && AssetDatabase.LoadAssetAtPath<AssemblyDefinitionAsset>(path);
        }

        private static void SetDefine(string define, bool enabled)
        {
            foreach (NamedBuildTarget target in _targets)
            {
                string symbols = PlayerSettings.GetScriptingDefineSymbols(target);
                bool present = (";" + symbols + ";").Contains(";" + define + ";");
                if (present == enabled) continue;

                symbols = enabled
                    ? (symbols.Length == 0 ? define : symbols + ";" + define)
                    : string.Join(";", System.Array.FindAll(symbols.Split(';'), s => s != define));
                PlayerSettings.SetScriptingDefineSymbols(target, symbols);
            }
        }
    }
}
