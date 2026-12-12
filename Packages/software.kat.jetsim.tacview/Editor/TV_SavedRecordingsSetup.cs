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
    /// storage budget and the store's setup. Gives recording panels what they save to.
    /// </summary>
    internal static class TV_SavedRecordingsSetup
    {
        private const string _PLAYER_OBJECT = "Packages/software.kat.jetsim.tacview/Prefabs/Tacview Player Object.prefab";

        /// <summary>Recordings are saved in a player object, so a scene that saves them gets one if it has none.</summary>
        [RunOnBuild(int.MinValue + 1000)] // Before field automation, which gives it its reference.
        public static void AddPlayerObject()
        {
            TV_SavedRecordings[] savers = Object.FindObjectsOfType<TV_SavedRecordings>(true);
            if (savers.Length == 0 || Object.FindObjectsOfType<TV_RecordingStore>(true).Length > 0) return;
            if (savers.All(saver => new SerializedObject(saver).FindProperty("maxPlayerObjectBytes").intValue == 0)) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_PLAYER_OBJECT);
            if (!prefab) return;
            var added = (GameObject)PrefabUtility.InstantiatePrefab(prefab, savers[0].gameObject.scene);
            Undo.RegisterCreatedObjectUndo(added, "Add Tacview Player Object");
            Debug.Log("[Tacview] Added a Tacview Player Object, which recordings are saved in.", added);
        }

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
                int playerObjectBytes = serialized.FindProperty("maxPlayerObjectBytes").intValue;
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

        /// <summary>Recording panels save to their table's TV_SavedRecordings. Without one, they have no Save button.</summary>
        [RunOnBuild(1005)]
        public static void SetUpRecordingPanels()
        {
            TV_SavedRecordings[] savers = Object.FindObjectsOfType<TV_SavedRecordings>(true);
            foreach (TV_RecordingPanel panel in Object.FindObjectsOfType<TV_RecordingPanel>(true))
            {
                TV_SavedRecordings saver = Closest(panel, savers);
                var serialized = new SerializedObject(panel);
                SerializedProperty saved = serialized.FindProperty("savedRecordings");
                if (saved.objectReferenceValue == saver) continue;
                saved.objectReferenceValue = saver;
                serialized.ApplyModifiedProperties();
                UdonSharpEditorUtility.CopyProxyToUdon(panel);
            }
        }

        /// <summary>UIs without preferences of their own, such as the runway panel's, start as the table's.</summary>
        [RunOnBuild(1006)]
        public static void SetUpInterfaceDefaults()
        {
            TV_Preferences[] all = Object.FindObjectsOfType<TV_Preferences>(true);
            if (all.Length == 0) return;
            float Strength(SerializedObject from, string name) => Mathf.Clamp(Mathf.Round(from.FindProperty(name).floatValue / 25f) * 0.25f, 0f, 2f);
            foreach (TV_UIFeedback feedback in Object.FindObjectsOfType<TV_UIFeedback>(true))
            {
                var from = new SerializedObject(Closest(feedback, all));
                var serialized = new SerializedObject(feedback);
                serialized.FindProperty("defaultSounds").floatValue = Strength(from, "defaultSounds");
                serialized.FindProperty("defaultHaptics").floatValue = Strength(from, "defaultHaptics");
                if (serialized.ApplyModifiedProperties()) UdonSharpEditorUtility.CopyProxyToUdon(feedback);
            }
            foreach (TV_UIIcons icons in Object.FindObjectsOfType<TV_UIIcons>(true))
            {
                var from = new SerializedObject(Closest(icons, all));
                var serialized = new SerializedObject(icons);
                serialized.FindProperty("defaultPack").intValue = from.FindProperty("defaultIcons").enumValueIndex;
                if (serialized.ApplyModifiedProperties()) UdonSharpEditorUtility.CopyProxyToUdon(icons);
            }
        }

        /// <summary>
        /// The one of these a UI goes with: the one in the same table, or else the nearest, as a runway panel goes with the
        /// table beside it. Null if there are none.
        /// </summary>
        internal static T Closest<T>(Component ui, T[] all) where T : Component =>
            all.OrderByDescending(one => SharedDepth(one.transform, ui.transform))
                .ThenBy(one => (one.transform.position - ui.transform.position).sqrMagnitude).FirstOrDefault();

        /// <summary>How deep in the hierarchy two objects' lowest shared parent is, from 1 at the top, or 0 if they share none.</summary>
        private static int SharedDepth(Transform a, Transform b)
        {
            Transform shared = a;
            while (shared && !b.IsChildOf(shared)) shared = shared.parent;
            int depth = 0;
            for (; shared; shared = shared.parent) depth++;
            return depth;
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
