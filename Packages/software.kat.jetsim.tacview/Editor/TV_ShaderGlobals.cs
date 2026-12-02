
using UnityEditor;
using UnityEngine;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>Puts the shader globals TV_Player sets back when play mode ends, so the scene view doesn't keep them.</summary>
    [InitializeOnLoad]
    internal static class TV_ShaderGlobals
    {
        static TV_ShaderGlobals() => EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredEditMode) Reset();
        };

        private static void Reset() => Shader.SetGlobalFloat(TV_Player._SEE_THROUGH, 0f);
    }
}
