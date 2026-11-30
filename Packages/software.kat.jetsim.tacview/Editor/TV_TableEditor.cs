
using UnityEditor;
using UnityEngine;

using UdonSharpEditor;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>The table's own inspector, and a button that makes its terrain again.</summary>
    [CustomEditor(typeof(TV_Table))]
    internal sealed class TV_TableEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (UdonSharpGUI.DrawDefaultUdonSharpBehaviourHeader(target)) return;
            DrawDefaultInspector();
            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(Application.isPlaying))
                if (GUILayout.Button("Bake Terrain")) TV_MapBaker.Bake((TV_Table)target);
        }
    }
}
