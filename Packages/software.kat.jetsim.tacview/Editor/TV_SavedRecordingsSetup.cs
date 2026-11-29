using System;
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
    /// Build steps for saved recordings: tells TV_SavedRecordings whether the player object has a store, and checks the
    /// storage budget and the store's setup.
    /// </summary>
    internal static class TV_SavedRecordingsSetup
    {
        [RunOnBuild(1004)]
        public static void SetUpSavedRecordings()
        {
            TV_RecordingStore[] stores = Object.FindObjectsOfType<TV_RecordingStore>(true).Where(store => !EditorUtility.IsPersistent(store)).ToArray();
            if (stores.Length > 1)
                Fail($"There are {stores.Length} TV_RecordingStores. A player object needs only one; it holds every recording that goes in player object storage.", stores[1]);
            foreach (TV_RecordingStore store in stores) CheckStore(store);

            TV_SavedRecordings[] savers = Object.FindObjectsOfType<TV_SavedRecordings>(true);
            if (savers.Length == 0)
            {
                if (stores.Length > 0) Debug.LogWarning("[Tacview] The scene has a TV_RecordingStore but no TV_SavedRecordings, so nothing saves to it.", stores[0]);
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
                if (playerObjectBytes > 0 && stores.Length == 0)
                    Fail($"{saver.name} has a player object budget, but there's no TV_RecordingStore in a player object to save to.", saver);
                if (!serialized.FindProperty("controls").objectReferenceValue)
                    Fail($"{saver.name} needs the table's TV_PlaybackControls.", saver);

                SerializedProperty hasStore = serialized.FindProperty("hasPlayerObjectStore");
                if (hasStore.boolValue == stores.Length > 0) continue;
                hasStore.boolValue = stores.Length > 0;
                serialized.ApplyModifiedProperties();
                UdonSharpEditorUtility.CopyProxyToUdon(saver);
            }
        }

        /// <summary>A store persists only in a player object, with persistence turned on for its own object.</summary>
        private static void CheckStore(TV_RecordingStore store)
        {
            if (!store.GetComponentInParent<VRCPlayerObject>(true))
                Fail($"{store.name}'s TV_RecordingStore isn't in a player object. Put it in the prefab with the VRCPlayerObject.", store);
            if (!store.GetComponent<VRCEnablePersistence>())
                Fail($"{store.name}'s TV_RecordingStore needs a VRCEnablePersistence on the same object, or it isn't saved.", store);
        }

        private static void Fail(string message, Object context)
        {
            Debug.LogError("[Tacview] " + message, context);
            throw new Exception(message);
        }
    }
}
