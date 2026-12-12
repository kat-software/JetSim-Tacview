
using System;
using System.Collections.Generic;
using System.Reflection;

using NUnit.Framework;
using UnityEngine;

using Object = UnityEngine.Object;

namespace KatSoftware.JetSim.Tacview.Editor.Tests
{
    /// <summary>
    /// Opening a saved or downloaded recording in the preview. The preview keeps reading from the reader that decoded it, to
    /// save or export a trimmed part, and the saved list and URL loader reuse that reader for their next load. These drive the
    /// real behaviours as plain C#, by reflection, as the runtime's internals aren't visible here.
    /// </summary>
    public class TV_PreviewLoadTests
    {
        private const string _RUNTIME = "KatSoftware.JetSim.Tacview.Runtime";
        private const BindingFlags _ANY = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly List<Object> _made = new List<Object>();
        private Component _controls;
        private Component _readerA;
        private Component _readerB;

        [SetUp]
        public void SetUp()
        {
            // A table out of reach, so closing the preview doesn't load the shared replay, which needs the whole table.
            Component zone = Make("TV_TableZone");
            Component player = Make("TV_Player");
            _controls = Make("TV_PlaybackControls");
            Set(_controls, "zone", zone);
            Set(_controls, "player", player);
            _readerA = Make("TV_CompactReader");
            _readerB = Make("TV_CompactReader");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Object made in _made) Object.DestroyImmediate(made);
            _made.Clear();
        }

        #region PREPARING A LOAD

        [Test]
        public void PrepareLoad_ClosesAPreviewFromTheSameReader()
        {
            PreviewFrom(_readerA);

            Assert.IsTrue(PrepareLoad(_readerA));
            // Left open, Save or Export would encode whatever the reader decodes next under this recording's name.
            Assert.IsFalse(Get<bool>(_controls, "_previewing"));
            Assert.IsFalse(Get<bool>(_controls, "_previewSaved"));
        }

        [Test]
        public void PrepareLoad_KeepsAPreviewFromAnotherReader()
        {
            PreviewFrom(_readerA);

            Assert.IsTrue(PrepareLoad(_readerB));
            Assert.IsTrue(Get<bool>(_controls, "_previewing"));
            Assert.AreSame(_readerA, Get<Component>(_controls, "_previewReader"));
        }

        [Test]
        public void PrepareLoad_RefusesWhileTheTableIsEncoding()
        {
            // The encode can be reading the preview's reader, so a decode into it now would change what's encoded.
            PreviewFrom(_readerA);
            Set(_controls, "_tableEncoding", true);

            Assert.IsFalse(PrepareLoad(_readerA));
            Assert.IsTrue(Get<bool>(_controls, "_previewing"));
            Assert.AreSame(_readerA, Get<Component>(_controls, "_previewReader"));
        }

        [Test]
        public void OpenDecodedPreview_SaysWhenItCouldntOpen()
        {
            Set(_readerA, "_hasRecording", true);
            Set(_controls, "_tableEncoding", true);

            Assert.IsFalse((bool)Call(_controls, "_OpenDecodedPreview", _readerA, new byte[0]));
            Assert.IsFalse(Get<bool>(_controls, "_previewing"));
        }

        #endregion // PREPARING A LOAD

        #region SAVED RECORDINGS

        [Test]
        public void SavedLoaded_WhileEncoding_KeepsWhichRecordingSaveOverwrites()
        {
            // The preview shows the local player's recording 3, and recording 7 finished decoding while the table encoded.
            Component saved = Make("TV_SavedRecordings");
            Set(saved, "reader", _readerA);
            Set(saved, "controls", _controls);
            Set(saved, "_loadedOrdinal", 3);
            Set(saved, "_loadedName", "Three");
            Set(saved, "_loadingOrdinal", 7);
            Set(saved, "_loadingName", "Seven");
            Set(saved, "_loadingOwn", true);
            Set(saved, "_loadingData", new byte[0]);
            Set(_readerA, "_hasRecording", true);
            Set(_controls, "_tableEncoding", true);

            Call(saved, "_OnLoaded");

            // The table still shows recording 3, so Save must still write over 3, not over 7.
            Assert.AreEqual(3, Get<int>(saved, "_loadedOrdinal"));
            Assert.AreEqual("Three", Get<string>(saved, "_loadedName"));
            Assert.IsFalse(Get<bool>(_controls, "_previewing"));
        }

        #endregion // SAVED RECORDINGS

        #region HELPERS

        private Component Make(string type)
        {
            Type found = Type.GetType(_RUNTIME + "." + type + ", " + _RUNTIME);
            Assert.IsNotNull(found, type + " wasn't found in " + _RUNTIME + ".");
            var holder = new GameObject(type);
            _made.Add(holder);
            return holder.AddComponent(found);
        }

        private void PreviewFrom(Component reader)
        {
            Set(_controls, "_previewing", true);
            Set(_controls, "_previewSaved", true);
            Set(_controls, "_previewReader", reader);
        }

        private bool PrepareLoad(Component reader) => (bool)Call(_controls, "_PrepareLoad", reader);

        private static FieldInfo Field(Component target, string name)
        {
            FieldInfo field = target.GetType().GetField(name, _ANY);
            Assert.IsNotNull(field, target.GetType().Name + "." + name + " wasn't found.");
            return field;
        }

        private static void Set(Component target, string name, object value) => Field(target, name).SetValue(target, value);

        private static T Get<T>(Component target, string name) => (T)Field(target, name).GetValue(target);

        private static object Call(Component target, string name, params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(name, _ANY);
            Assert.IsNotNull(method, target.GetType().Name + "." + name + " wasn't found.");
            return method.Invoke(target, arguments);
        }

        #endregion // HELPERS
    }
}
