
using System.Collections.Generic;

using UnityEditor;
using UnityEngine;

using UdonSharpEditor;
using VRRefAssist;

using KatSoftware.JetSim.Tacview.Runtime;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>Tells each bullet source which relays report its hits, so it can turn them on only while recording.</summary>
    internal static class TV_BulletSetup
    {
        [RunOnBuild(1004)] // After a flight system has added its relays.
        public static void ConnectHitRelays()
        {
            var relays = new Dictionary<Object, List<TV_BulletHitRelay>>();
            foreach (TV_BulletHitRelay relay in Object.FindObjectsOfType<TV_BulletHitRelay>(true))
            {
                Object source = new SerializedObject(relay).FindProperty("source").objectReferenceValue;
                if (!source) continue;
                if (!relays.TryGetValue(source, out List<TV_BulletHitRelay> list)) relays[source] = list = new List<TV_BulletHitRelay>();
                list.Add(relay);
            }

            foreach (TV_BulletSource source in Object.FindObjectsOfType<TV_BulletSource>(true))
            {
                relays.TryGetValue(source, out List<TV_BulletHitRelay> list);
                int count = list == null ? 0 : list.Count;
                var serialized = new SerializedObject(source);
                SerializedProperty property = serialized.FindProperty("hitRelays");
                bool same = property.arraySize == count;
                for (int i = 0; i < count && same; i++) same = property.GetArrayElementAtIndex(i).objectReferenceValue == list[i];
                if (same) continue;

                property.arraySize = count;
                for (int i = 0; i < count; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = list[i];
                serialized.ApplyModifiedProperties();
                UdonSharpEditorUtility.CopyProxyToUdon(source);
            }
        }
    }
}
