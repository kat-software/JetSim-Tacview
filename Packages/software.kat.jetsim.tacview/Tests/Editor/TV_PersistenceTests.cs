
using System.Collections.Generic;

using NUnit.Framework;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Editor.Tests
{
    /// <summary>
    /// Persistence before the local player's data has loaded. A write then would replace what they saved with defaults, so
    /// every path that writes waits, and a change made meanwhile is kept to save once it's loaded, rather than read over.
    /// </summary>
    public class TV_PersistenceTests
    {
        private readonly List<Object> _made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object made in _made) Object.DestroyImmediate(made);
            _made.Clear();
        }

        [Test]
        public void RecordingStore_DoesntWriteBeforeRestore()
        {
            Component store = TV_Reflected.Make("TV_RecordingStore", _made);

            Assert.IsFalse((bool)TV_Reflected.Call(store, "_Write", new byte[] { 1, 2, 3 }));
            Assert.AreEqual(0, TV_Reflected.Get<byte[]>(store, "_syncedData").Length);
        }

        [Test]
        public void Keybinds_KeepsAChangeFromBeforeRestore()
        {
            Component keybinds = TV_Reflected.Make("TV_Keybinds", _made);

            TV_Reflected.Call(keybinds, "Save");

            // Saved on restore, instead of the saved keys being read over it.
            Assert.IsTrue(TV_Reflected.Get<bool>(keybinds, "_unsaved"));
        }

        [Test]
        public void Preferences_KeepsAChangeFromBeforeRestore()
        {
            Component preferences = TV_Reflected.Make("TV_Preferences", _made);

            TV_Reflected.Call(preferences, "SaveSoon");

            Assert.IsTrue(TV_Reflected.Get<bool>(preferences, "_unsaved"));
        }

        [Test]
        public void SavedRecordings_KeepsASortFromBeforeRestore()
        {
            Component saved = TV_Reflected.Make("TV_SavedRecordings", _made);

            TV_Reflected.Call(saved, "SaveSort");

            Assert.IsTrue(TV_Reflected.Get<bool>(saved, "_sortUnsaved"));
        }
    }
}
