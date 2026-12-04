using System;
using System.Collections.Generic;
using System.Linq;
using Object = UnityEngine.Object;

using TMPro;
using UnityEditor;
using UnityEngine;

using VRRefAssist;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Checks what the shaders place: the aircraft, and their outlines, lines and labels, need materials whose shaders do it,
    /// and only one table shows at a time, which tables do by their zones.
    /// </summary>
    internal static class TV_PlacementSetup
    {
        private const string _VEHICLE = "_TVVehicle";

        [RunOnBuild(1002)] // After the players work out their models.
        public static void CheckPlacement()
        {
            TV_PlaybackControls[] tables = Object.FindObjectsOfType<TV_PlaybackControls>(true);
            if (tables.Length > 1)
            {
                foreach (TV_PlaybackControls table in tables)
                {
                    if (!new SerializedObject(table).FindProperty("zone").objectReferenceValue)
                        Fail($"{table.name} has no table zone. With more than one table, each needs one: only the table the local player is at shows its replay.", table);
                }
            }

            foreach (TV_Player player in Object.FindObjectsOfType<TV_Player>(true))
            {
                var serialized = new SerializedObject(player);
                var wrong = new List<string>();
                var models = new HashSet<GameObject>();
                SerializedProperty prefabs = serialized.FindProperty("modelPrefabs");
                for (int i = 0; i < prefabs.arraySize; i++) models.Add((GameObject)prefabs.GetArrayElementAtIndex(i).objectReferenceValue);
                models.Add((GameObject)serialized.FindProperty("fallbackModel").objectReferenceValue);
                foreach (GameObject model in models) CheckRenderers(model, wrong);
                CheckRenderers((GameObject)serialized.FindProperty("linesPrefab").objectReferenceValue, wrong);
                CheckRenderers((GameObject)serialized.FindProperty("outlinePrefab").objectReferenceValue, wrong);
                var label = (GameObject)serialized.FindProperty("labelPrefab").objectReferenceValue;
                if (label)
                {
                    Transform panel = label.transform.Find("Panel");
                    if (panel) CheckRenderers(panel.gameObject, wrong, false);
                    TextMeshPro text = label.GetComponentInChildren<TextMeshPro>(true);
                    if (text && (!text.fontSharedMaterial || !text.fontSharedMaterial.HasProperty(_VEHICLE)))
                        wrong.Add($"{label.name}'s text ({(text.fontSharedMaterial ? text.fontSharedMaterial.shader.name : "no material")})");
                }
                if (wrong.Count == 0) continue;
                Fail($"{player.name} shows models or labels with materials whose shaders don't place them, so they'd stay where they're parked. "
                    + "Give them Tacview's shaders, or shaders that include TV_Placement.cginc: " + string.Join(", ", wrong.Take(20)) + (wrong.Count > 20 ? $", and {wrong.Count - 20} more" : ""), player);
            }
        }

        private static void CheckRenderers(GameObject prefab, List<string> wrong, bool children = true)
        {
            if (!prefab) return;
            Renderer[] renderers = children ? prefab.GetComponentsInChildren<Renderer>(true) : prefab.GetComponents<Renderer>();
            foreach (Renderer renderer in renderers)
            {
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material && material.HasProperty(_VEHICLE)) continue;
                    wrong.Add($"{prefab.name}/{renderer.name} ({(material ? material.shader.name : "no material")})");
                    break;
                }
            }
        }

        private static void Fail(string message, Object context)
        {
            Debug.LogError("[Tacview] " + message, context);
            throw new Exception(message);
        }
    }
}
