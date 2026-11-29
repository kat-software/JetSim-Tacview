using System;
using System.Collections.Generic;
using System.Linq;
using Object = UnityEngine.Object;

using UnityEditor;
using UnityEngine;

using UdonSharpEditor;
using VRC.SDK3.Components;
using VRRefAssist;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Build steps for saved recordings: numbers the player object slots, tells TV_SavedRecordings how many there are,
    /// and checks the storage budget and the slots' setup.
    /// </summary>
    internal static class TV_SavedRecordingsSetup
    {
        [RunOnBuild(1004)]
        public static void SetUpSavedRecordings()
        {
            TV_RecordingSlot[] slots = Object.FindObjectsOfType<TV_RecordingSlot>(true)
                .Where(slot => !EditorUtility.IsPersistent(slot))
                .OrderBy(slot => HierarchyOrder(slot.transform), new OrderComparer())
                .ToArray();
            for (int i = 0; i < slots.Length; i++)
            {
                CheckSlot(slots[i]);
                var slotSerialized = new SerializedObject(slots[i]);
                SerializedProperty index = slotSerialized.FindProperty("slotIndex");
                if (index.intValue == i) continue;
                index.intValue = i;
                slotSerialized.ApplyModifiedProperties();
                UdonSharpEditorUtility.CopyProxyToUdon(slots[i]);
            }

            TV_SavedRecordings[] savers = Object.FindObjectsOfType<TV_SavedRecordings>(true);
            if (savers.Length == 0)
            {
                if (slots.Length > 0) Debug.LogWarning("[Tacview] The scene has TV_RecordingSlots but no TV_SavedRecordings, so nothing saves to them.", slots[0]);
                return;
            }

            foreach (TV_SavedRecordings saver in savers)
            {
                var serialized = new SerializedObject(saver);
                int playerDataBytes = serialized.FindProperty("maxPlayerDataBytes").intValue;
                int playerObjectBytes = serialized.FindProperty("maxPlayerObjectBytes").intValue;
                if (playerDataBytes < 0 || playerDataBytes > TV_SavedRecordings._STORE_LIMIT)
                    Fail($"{saver.name}'s player data budget is {playerDataBytes} bytes. It has to be from 0 to {TV_SavedRecordings._STORE_LIMIT}.", saver);
                if (playerObjectBytes < 0 || playerObjectBytes > TV_SavedRecordings._STORE_LIMIT)
                    Fail($"{saver.name}'s player object budget is {playerObjectBytes} bytes. It has to be from 0 to {TV_SavedRecordings._STORE_LIMIT}.", saver);
                if (playerObjectBytes > 0 && slots.Length == 0)
                    Fail($"{saver.name} has a player object budget, but there are no TV_RecordingSlots in a player object to save to.", saver);
                if (!serialized.FindProperty("controls").objectReferenceValue)
                    Fail($"{saver.name} needs the table's TV_PlaybackControls.", saver);

                SerializedProperty count = serialized.FindProperty("playerObjectSlots");
                if (count.intValue == slots.Length) continue;
                count.intValue = slots.Length;
                serialized.ApplyModifiedProperties();
                UdonSharpEditorUtility.CopyProxyToUdon(saver);
            }
        }

        /// <summary>A slot persists only in a player object, with persistence turned on for its own object.</summary>
        private static void CheckSlot(TV_RecordingSlot slot)
        {
            if (!slot.GetComponentInParent<VRCPlayerObject>(true))
                Fail($"{slot.name}'s TV_RecordingSlot isn't in a player object. Put it in the prefab with the VRCPlayerObject.", slot);
            if (!slot.GetComponent<VRCEnablePersistence>())
                Fail($"{slot.name}'s TV_RecordingSlot needs a VRCEnablePersistence on the same object, or it isn't saved.", slot);
        }

        private static void Fail(string message, Object context)
        {
            Debug.LogError("[Tacview] " + message, context);
            throw new Exception(message);
        }

        /// <summary>The sibling indices from the scene root down, so slots sort in the order the hierarchy shows them.</summary>
        private static int[] HierarchyOrder(Transform transform)
        {
            var order = new List<int>();
            for (Transform t = transform; t; t = t.parent) order.Insert(0, t.GetSiblingIndex());
            return order.ToArray();
        }

        private sealed class OrderComparer : IComparer<int[]>
        {
            public int Compare(int[] a, int[] b)
            {
                for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
                    if (a[i] != b[i]) return a[i].CompareTo(b[i]);
                return a.Length.CompareTo(b.Length);
            }
        }
    }
}
