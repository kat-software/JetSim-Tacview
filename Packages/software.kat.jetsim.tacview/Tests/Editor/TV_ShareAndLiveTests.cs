
using System.Collections.Generic;

using NUnit.Framework;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Editor.Tests
{
    /// <summary>
    /// Sharing a recording with everyone, and the live capture's lead-in to a recording.
    /// </summary>
    public class TV_ShareAndLiveTests
    {
        private const int _TELEMETRY_COUNT = 10; // TV_VehicleRecorder._TELEMETRY_COUNT
        private const int _GEAR = 4;
        private const int _FLAPS = 5;

        private readonly List<Object> _made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object made in _made) Object.DestroyImmediate(made);
            _made.Clear();
        }

        #region SHARING

        [Test]
        public void Share_StopsSendingWhenAChunkIsTakenOver()
        {
            Component controls = Make("TV_PlaybackControls");
            Component share = SharingThreeChunks(controls);

            TV_Reflected.Call(share, "_OnChunkTakenOver");

            // Its owner refused it, so the rest never send. Left as it was, the progress bar stayed partway for good.
            Assert.IsFalse(TV_Reflected.Property<bool>(share, "IsSending"));
            StringAssert.StartsWith("Couldn't send", TV_Reflected.Get<string>(controls, "_status"));
        }

        [Test]
        public void Share_TakenOverAfterSending_SaysNothing()
        {
            Component controls = Make("TV_PlaybackControls");
            Component share = SharingThreeChunks(controls);
            TV_Reflected.Set(share, "_sent", new[] { true, true, true });

            TV_Reflected.Call(share, "_OnChunkTakenOver");

            Assert.AreEqual("", TV_Reflected.Get<string>(controls, "_status"));
        }

        private Component SharingThreeChunks(Component controls)
        {
            Component share = Make("TV_SharedRecording");
            TV_Reflected.Set(share, "controls", controls);
            TV_Reflected.Set(share, "_sendingShareId", 42);
            TV_Reflected.Set(share, "_sendingTotal", 3);
            TV_Reflected.Set(share, "_sent", new[] { true, false, false });
            Assert.IsTrue(TV_Reflected.Property<bool>(share, "IsSending"));
            return share;
        }

        #endregion // SHARING

        #region LIVE LEAD-IN

        [Test]
        public void KeepChanges_CarriesValuesFromBeforeTheCut()
        {
            Component recorder = RecorderWithVehicles(2);
            // Gear down at frame 2, flaps at 3 and again at 4, all before the cut at 10; vehicle 1's gear goes up after it.
            int[] frames = { 2, 3, 4, 12 };
            int[] vehicles = { 0, 0, 0, 1 };
            int[] indices = { _GEAR, _FLAPS, _FLAPS, _GEAR };
            float[] values = { 1f, 0.5f, 1f, 0f };

            TV_Reflected.Call(recorder, "KeepChanges", 4, frames, vehicles, indices, values, 10);

            AssertChanges(recorder,
                new[] { 0, 0, 2 },
                new[] { 0, 0, 1 },
                new[] { _GEAR, _FLAPS, _GEAR },
                new[] { 1f, 1f, 0f });
        }

        [Test]
        public void KeepChanges_InPlace_ReadsBeforeWritingOver()
        {
            // As the live buffer drops its oldest part, from its own change arrays.
            Component recorder = RecorderWithVehicles(1);
            int[] frames = TV_Reflected.Get<int[]>(recorder, "_changeFrames");
            int[] vehicles = TV_Reflected.Get<int[]>(recorder, "_changeVehicles");
            int[] indices = TV_Reflected.Get<int[]>(recorder, "_changeIndices");
            float[] values = TV_Reflected.Get<float[]>(recorder, "_changeValues");
            SetChange(frames, vehicles, indices, values, 0, 1, _FLAPS, 0.25f);
            SetChange(frames, vehicles, indices, values, 1, 2, _GEAR, 1f);
            SetChange(frames, vehicles, indices, values, 2, 7, _FLAPS, 0.75f);

            TV_Reflected.Call(recorder, "KeepChanges", 3, frames, vehicles, indices, values, 5);

            AssertChanges(recorder,
                new[] { 0, 0, 2 },
                new[] { 0, 0, 0 },
                new[] { _GEAR, _FLAPS, _FLAPS },
                new[] { 1f, 0.25f, 0.75f });
        }

        [Test]
        public void KeepChanges_WithNothingBeforeTheCut_OnlyMovesTheRest()
        {
            Component recorder = RecorderWithVehicles(1);

            TV_Reflected.Call(recorder, "KeepChanges", 1, new[] { 8 }, new[] { 0 }, new[] { _GEAR }, new[] { 1f }, 5);

            AssertChanges(recorder, new[] { 3 }, new[] { 0 }, new[] { _GEAR }, new[] { 1f });
        }

        private Component RecorderWithVehicles(int count)
        {
            Component recorder = Make("TV_Recorder");
            TV_Reflected.Set(recorder, "_vehicleCount", count);
            return recorder;
        }

        private static void SetChange(int[] frames, int[] vehicles, int[] indices, float[] values, int i, int frame, int index, float value)
        {
            frames[i] = frame;
            vehicles[i] = 0;
            indices[i] = index;
            values[i] = value;
        }

        private static void AssertChanges(Component recorder, int[] frames, int[] vehicles, int[] indices, float[] values)
        {
            int count = TV_Reflected.Get<int>(recorder, "_changeCount");
            Assert.AreEqual(frames.Length, count, "changes");
            int[] gotFrames = TV_Reflected.Get<int[]>(recorder, "_changeFrames");
            int[] gotVehicles = TV_Reflected.Get<int[]>(recorder, "_changeVehicles");
            int[] gotIndices = TV_Reflected.Get<int[]>(recorder, "_changeIndices");
            float[] gotValues = TV_Reflected.Get<float[]>(recorder, "_changeValues");
            for (int i = 0; i < count; i++)
            {
                Assert.AreEqual(frames[i], gotFrames[i], "frame of change " + i);
                Assert.AreEqual(vehicles[i], gotVehicles[i], "vehicle of change " + i);
                Assert.AreEqual(indices[i], gotIndices[i], "index of change " + i);
                Assert.AreEqual(values[i], gotValues[i], "value of change " + i);
            }
        }

        #endregion // LIVE LEAD-IN

        private Component Make(string type) => TV_Reflected.Make(type, _made);
    }
}
