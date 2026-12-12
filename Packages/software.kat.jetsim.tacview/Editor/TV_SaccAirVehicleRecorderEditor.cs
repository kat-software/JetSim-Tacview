
using System.Collections.Generic;

using UnityEditor;
using UnityEngine;

using UdonSharpEditor;

using KatSoftware.JetSim.Tacview.Plugins;
using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>The recorder's own inspector, then what each of the aircraft's missiles and bombs is called in recordings.</summary>
    [CustomEditor(typeof(SaccAirVehicleRecorder))]
    internal sealed class TV_SaccAirVehicleRecorderEditor : UnityEditor.Editor
    {
        private readonly List<SaccWeaponRecorder> _weapons = new List<SaccWeaponRecorder>();
        private readonly List<GameObject> _unnamed = new List<GameObject>();

        private void OnEnable() => FindWeapons();

        public override void OnInspectorGUI()
        {
            if (UdonSharpGUI.DrawDefaultUdonSharpBehaviourHeader(target)) return;
            DrawDefaultInspector();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Missiles and Bombs", EditorStyles.boldLabel);
            if (_weapons.Count == 0 && _unnamed.Count == 0)
            {
                EditorGUILayout.HelpBox("No missile or bomb launchers found on this aircraft.", MessageType.None);
                return;
            }
            EditorGUILayout.HelpBox("What each one is called in recordings. Tacview knows names like AIM-9X, AIM-120C, AGM-65D and Mk-82.", MessageType.None);
            foreach (SaccWeaponRecorder weapon in _weapons)
            {
                if (!weapon) continue;
                var serialized = new SerializedObject(weapon);
                SerializedProperty displayName = serialized.FindProperty("displayName");
                EditorGUI.BeginChangeCheck();
                string value = EditorGUILayout.DelayedTextField(new GUIContent(weapon.name, "Under " + weapon.transform.parent.name), displayName.stringValue);
                if (!EditorGUI.EndChangeCheck()) continue;
                displayName.stringValue = value.Trim();
                serialized.ApplyModifiedProperties();
                UdonSharpEditorUtility.CopyProxyToUdon(weapon);
            }

            if (_unnamed.Count == 0) return;
            // Weapon recorders record into the scene's TV_Recorder, so without one there's nothing to set up.
            bool recorder = Object.FindObjectOfType<TV_Recorder>(true);
            if (!recorder) EditorGUILayout.HelpBox(_unnamed.Count + " more can be set up once the scene has a TV_Recorder.", MessageType.Warning);
            using (new EditorGUI.DisabledScope(!recorder))
                if (!GUILayout.Button("Set Up " + _unnamed.Count + " More")) return;
            TV_SaccFlightSetup.AddWeaponRecorders();
            FindWeapons();
        }

        private void FindWeapons()
        {
            _weapons.Clear();
            _unnamed.Clear();
            var objects = new List<GameObject>();
            ((SaccAirVehicleRecorder)target).GetWeapons(objects, new List<UdonSharp.UdonSharpBehaviour>(), new List<TV_WeaponKind>());
            foreach (GameObject weapon in objects)
            {
                var recorder = weapon.GetComponent<SaccWeaponRecorder>();
                if (recorder) _weapons.Add(recorder);
                else if (!EditorUtility.IsPersistent(weapon)) _unnamed.Add(weapon);
            }
        }
    }
}
