
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// The regression tests, run in the Udon VM against a real table. TV_UdonTests copies this into the runtime's folder
    /// of a test project, so it can call the runtime's internals, and sends one _Test event at a time.
    /// </summary>
    /// <remarks>Not part of the package: the folder ends in ~, so Unity leaves it out of every project.</remarks>
    [AddComponentMenu("/")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_UdonTestDriver : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector] private TV_PlaybackControls controls;
        [SerializeField, HideInInspector] private TV_SavedRecordings saved;
        [SerializeField, HideInInspector] private TV_CompactReader savedReader; // The saved recordings' own.
        [SerializeField, HideInInspector] private TV_CompactReader urlReader; // Another reader: the URL loader's.
        [SerializeField, HideInInspector] private TV_UrlLoader urlLoader;
        [SerializeField, HideInInspector] private TV_SharedRecording share;
        [SerializeField, HideInInspector] private TV_Recorder recorder;
        [SerializeField, HideInInspector] private TV_Keybinds keybinds;
        [SerializeField, HideInInspector] private TV_Preferences preferences;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        private TV_RecordingStore store; // The local player's, set by TV_UdonTests once it's spawned.
        private string _log = "";
        private int _failures;
        private string _test = "";

        // As the runtime's.
        private const int _GEAR = 4;
        private const int _FLAPS = 5;
        private const string _KEYS_KEY = "JetSimTacview-Keys";
        private const string _PREFERENCES_KEY = "JetSimTacview-Preferences";
        private const string _SORT_KEY = "JetSimTacview-Sort";
        private const int _SENTINEL = -123456;
        private const string _BUSY_SAVING = "Wait until the table's recording is saved, then load it again.";
        private const string _TEST_RECORDING = "Udon test";

        #endregion // PRIVATE FIELDS

        ////////////////

        #region PREPARING A LOAD

        public void _TestPrepareLoadClosesSameReader()
        {
            Begin("PrepareLoad closes a preview from the same reader");
            PreviewFrom(savedReader);
            Check("returns true", controls._PrepareLoad(savedReader));
            // Left open, Save or Export would encode whatever the reader decodes next under this recording's name.
            Check("closes the preview", !GetBool(controls, "_previewing"));
            Check("forgets it was saved", !GetBool(controls, "_previewSaved"));
            ClearPreview();
        }

        public void _TestPrepareLoadKeepsOtherReader()
        {
            Begin("PrepareLoad keeps a preview from another reader");
            PreviewFrom(savedReader);
            Check("returns true", controls._PrepareLoad(urlReader));
            Check("keeps the preview", GetBool(controls, "_previewing"));
            Check("keeps its reader", Same(controls.GetProgramVariable("_previewReader"), savedReader));
            ClearPreview();
        }

        public void _TestPrepareLoadRefusesWhileEncoding()
        {
            Begin("PrepareLoad refuses while the table is encoding");
            PreviewFrom(savedReader);
            controls.SetProgramVariable("_tableEncoding", true);
            Check("returns false", !controls._PrepareLoad(savedReader));
            Check("keeps the preview", GetBool(controls, "_previewing"));
            Check("keeps its reader", Same(controls.GetProgramVariable("_previewReader"), savedReader));
            ClearPreview();
        }

        public void _TestOpenPreviewSaysWhenItCouldnt()
        {
            Begin("OpenDecodedPreview says when it couldn't open");
            ClearPreview();
            savedReader.SetProgramVariable("_hasRecording", true);
            controls.SetProgramVariable("_tableEncoding", true);
            Check("returns false", !controls._OpenDecodedPreview(savedReader, new byte[0]));
            Check("doesn't preview", !GetBool(controls, "_previewing"));
            savedReader.SetProgramVariable("_hasRecording", false);
            ClearPreview();
        }

        public void _TestSavedLoadedWhileEncoding()
        {
            Begin("A saved recording loaded while encoding keeps which recording Save overwrites");
            // The preview shows the local player's recording 3, and recording 7 finished decoding while the table encoded.
            ClearPreview();
            saved.SetProgramVariable("_loadedOrdinal", 3);
            saved.SetProgramVariable("_loadedName", "Three");
            saved.SetProgramVariable("_loadingOrdinal", 7);
            saved.SetProgramVariable("_loadingName", "Seven");
            saved.SetProgramVariable("_loadingOwn", true);
            saved.SetProgramVariable("_loadingData", new byte[0]);
            savedReader.SetProgramVariable("_hasRecording", true);
            controls.SetProgramVariable("_tableEncoding", true);
            saved._OnLoaded();
            Check("Save still writes over 3", (int)saved.GetProgramVariable("_loadedOrdinal") == 3);
            Check("under its name", (string)saved.GetProgramVariable("_loadedName") == "Three");
            Check("doesn't preview", !GetBool(controls, "_previewing"));
            saved.SetProgramVariable("_loadedOrdinal", -1);
            saved.SetProgramVariable("_loadedName", "");
            savedReader.SetProgramVariable("_hasRecording", false);
            ClearPreview();
        }

        #endregion // PREPARING A LOAD

        #region LOADERS

        // Through the loaders, to show each asks _PrepareLoad first. The recording is junk: it only has to reach the reader,
        // which says it isn't one.

        public void _TestSavedLoadRefusesWhileEncoding()
        {
            Begin("Loading a saved recording waits while the table is encoding");
            int index = SavedTestRecording();
            if (index < 0) return;
            PreviewFrom(savedReader);
            controls.SetProgramVariable("_tableEncoding", true);
            Check("refuses", !saved.Load(Networking.LocalPlayer, index));
            Check("says why", (string)saved.GetProgramVariable("_status") == _BUSY_SAVING, (string)saved.GetProgramVariable("_status"));
            Check("doesn't decode", !savedReader.IsDecoding);
            Check("keeps the preview", GetBool(controls, "_previewing"));
            ClearPreview();
        }

        public void _TestSavedLoadClosesSameReader()
        {
            Begin("Loading a saved recording closes the preview from its reader");
            int index = SavedTestRecording();
            if (index < 0) return;
            PreviewFrom(savedReader);
            Check("loads", saved.Load(Networking.LocalPlayer, index));
            Check("closes the preview", !GetBool(controls, "_previewing"));
            string status = (string)saved.GetProgramVariable("_status");
            // The junk fails the reader's header check at once, so it says it couldn't read it, not that it's busy.
            Check("goes on to load", status != _BUSY_SAVING, status);
            ClearPreview();
        }

        /// <summary>Where the test recording is in the local player's list, saving it first if it isn't there.</summary>
        private int SavedTestRecording()
        {
            int index = TestRecordingIndex();
            if (index < 0) saved.SaveRecording(_TEST_RECORDING, new byte[] { 1, 2, 3, 4 });
            index = TestRecordingIndex();
            Check("has a saved recording to load", index >= 0, (string)saved.GetProgramVariable("_status"));
            return index;
        }

        private int TestRecordingIndex()
        {
            string[] names = (string[])saved.GetProgramVariable("_entryNames");
            int count = (int)saved.GetProgramVariable("_entryCount");
            for (int i = 0; i < count; i++)
                if (names[i] == _TEST_RECORDING) return i;
            return -1;
        }

        // TV_UdonTests delivers a download to the URL loader between each pair.

        public void _TestUrlLoadRefusesWhileEncoding()
        {
            Begin("Loading from a URL waits while the table is encoding");
            urlLoader.SetProgramVariable("_status", "");
            PreviewFrom(urlReader);
            controls.SetProgramVariable("_tableEncoding", true);
        }

        public void _CheckUrlLoadRefusesWhileEncoding()
        {
            Check("says why", (string)urlLoader.GetProgramVariable("_status") == _BUSY_SAVING, (string)urlLoader.GetProgramVariable("_status"));
            Check("doesn't decode", !urlReader.IsDecoding);
            Check("keeps the preview", GetBool(controls, "_previewing"));
            ClearPreview();
        }

        public void _TestUrlLoadClosesSameReader()
        {
            Begin("Loading from a URL closes the preview from its reader");
            PreviewFrom(urlReader);
        }

        public void _CheckUrlLoadClosesSameReader()
        {
            Check("closes the preview", !GetBool(controls, "_previewing"));
            string status = (string)urlLoader.GetProgramVariable("_status");
            // The junk fails the reader's header check at once, so it says it couldn't read it, not that it's busy.
            Check("goes on to load", status != _BUSY_SAVING, status);
            ClearPreview();
        }

        #endregion // LOADERS

        #region SHARING

        public void _TestShareStopsWhenTakenOver()
        {
            Begin("A share stops sending when a chunk is taken over");
            SharingThreeChunks(new bool[] { true, false, false });
            share._OnChunkTakenOver();
            // Its owner refused it, so the rest never send. Left as it was, the progress bar stayed partway for good.
            Check("stops sending", !share.IsSending);
            string status = (string)controls.GetProgramVariable("_status");
            Check("says it couldn't send", status != null && status.StartsWith("Couldn't send"), status);
            StopSharing();
        }

        public void _TestShareTakenOverAfterSending()
        {
            Begin("A chunk taken over after sending says nothing");
            SharingThreeChunks(new bool[] { true, true, true });
            share._OnChunkTakenOver();
            string status = (string)controls.GetProgramVariable("_status");
            Check("says nothing", status == "", status);
            StopSharing();
        }

        private void SharingThreeChunks(bool[] sent)
        {
            controls.SetProgramVariable("_status", "");
            share.SetProgramVariable("_sendingShareId", 42);
            share.SetProgramVariable("_sendingTotal", 3);
            share.SetProgramVariable("_sent", sent);
        }

        private void StopSharing()
        {
            share.SetProgramVariable("_sendingTotal", 0);
            share.SetProgramVariable("_sent", new bool[0]);
            controls.SetProgramVariable("_status", "");
        }

        #endregion // SHARING

        #region LIVE LEAD-IN

        public void _TestKeepChangesCarries()
        {
            Begin("KeepChanges carries values from before the cut");
            recorder.SetProgramVariable("_vehicleCount", 2);
            // Gear down at frame 2, flaps at 3 and again at 4, all before the cut at 10; vehicle 1's gear goes up after it.
            recorder.KeepChanges(4, new int[] { 2, 3, 4, 12 }, new int[] { 0, 0, 0, 1 }, new int[] { _GEAR, _FLAPS, _FLAPS, _GEAR }, new float[] { 1f, 0.5f, 1f, 0f }, 10);
            CheckChanges(new int[] { 0, 0, 2 }, new int[] { 0, 0, 1 }, new int[] { _GEAR, _FLAPS, _GEAR }, new float[] { 1f, 1f, 0f });
            ClearChanges();
        }

        public void _TestKeepChangesInPlace()
        {
            Begin("KeepChanges in place reads before writing over");
            // As the live buffer drops its oldest part, from its own change arrays.
            recorder.SetProgramVariable("_vehicleCount", 1);
            int[] frames = (int[])recorder.GetProgramVariable("_changeFrames");
            int[] vehicles = (int[])recorder.GetProgramVariable("_changeVehicles");
            int[] indices = (int[])recorder.GetProgramVariable("_changeIndices");
            float[] values = (float[])recorder.GetProgramVariable("_changeValues");
            SetChange(frames, vehicles, indices, values, 0, 1, _FLAPS, 0.25f);
            SetChange(frames, vehicles, indices, values, 1, 2, _GEAR, 1f);
            SetChange(frames, vehicles, indices, values, 2, 7, _FLAPS, 0.75f);
            recorder.KeepChanges(3, frames, vehicles, indices, values, 5);
            CheckChanges(new int[] { 0, 0, 2 }, new int[] { 0, 0, 0 }, new int[] { _GEAR, _FLAPS, _FLAPS }, new float[] { 1f, 0.25f, 0.75f });
            ClearChanges();
        }

        public void _TestKeepChangesNothingBefore()
        {
            Begin("KeepChanges with nothing before the cut only moves the rest");
            recorder.SetProgramVariable("_vehicleCount", 1);
            recorder.KeepChanges(1, new int[] { 8 }, new int[] { 0 }, new int[] { _GEAR }, new float[] { 1f }, 5);
            CheckChanges(new int[] { 3 }, new int[] { 0 }, new int[] { _GEAR }, new float[] { 1f });
            ClearChanges();
        }

        private void SetChange(int[] frames, int[] vehicles, int[] indices, float[] values, int i, int frame, int index, float value)
        {
            frames[i] = frame;
            vehicles[i] = 0;
            indices[i] = index;
            values[i] = value;
        }

        private void CheckChanges(int[] frames, int[] vehicles, int[] indices, float[] values)
        {
            int count = (int)recorder.GetProgramVariable("_changeCount");
            Check("change count", count == frames.Length, count + " instead of " + frames.Length);
            if (count != frames.Length) return;
            int[] gotFrames = (int[])recorder.GetProgramVariable("_changeFrames");
            int[] gotVehicles = (int[])recorder.GetProgramVariable("_changeVehicles");
            int[] gotIndices = (int[])recorder.GetProgramVariable("_changeIndices");
            float[] gotValues = (float[])recorder.GetProgramVariable("_changeValues");
            for (int i = 0; i < count; i++)
            {
                bool same = gotFrames[i] == frames[i] && gotVehicles[i] == vehicles[i] && gotIndices[i] == indices[i] && gotValues[i] == values[i];
                Check("change " + i, same, "frame " + gotFrames[i] + ", vehicle " + gotVehicles[i] + ", index " + gotIndices[i] + ", value " + gotValues[i]);
            }
        }

        /// <remarks>The recorder has no vehicles here, so nothing else reads what's left.</remarks>
        private void ClearChanges()
        {
            recorder.SetProgramVariable("_changeCount", 0);
            recorder.SetProgramVariable("_vehicleCount", 0);
        }

        #endregion // LIVE LEAD-IN

        #region PERSISTENCE

        // Each pretends the local player's data hasn't loaded yet: it has, so a sentinel written now shows whether
        // anything wrote before restore, and the restore it then sends shows that the change is saved after all.

        public void _TestStoreWaitsForRestore()
        {
            Begin("The recording store doesn't write before restore");
            if (!store)
            {
                Check("found the local player's store", false);
                return;
            }
            byte[] before = (byte[])store.GetProgramVariable("_syncedData");
            store.SetProgramVariable("_restored", false);
            Check("refuses to write", !store._Write(new byte[] { 1, 2, 3 }));
            Check("keeps what it had", Same(store.GetProgramVariable("_syncedData"), before));
            store.SetProgramVariable("_restored", true);
        }

        public void _TestKeybindsWaitForRestore()
        {
            Begin("Keybinds keep a change from before restore");
            PlayerData.SetBytes(_KEYS_KEY, new byte[] { 0x5A, 0x5A });
            keybinds.SetProgramVariable("_restored", false);
            keybinds._ResetKeys(); // Once to ask, once to reset.
            keybinds._ResetKeys();
            Check("marks it unsaved", GetBool(keybinds, "_unsaved"));
            Check("doesn't write before restore", KeysAreSentinel());
            keybinds.OnPlayerRestored(Networking.LocalPlayer);
            Check("saves it on restore", !GetBool(keybinds, "_unsaved") && !KeysAreSentinel());
        }

        public void _TestPreferencesWaitForRestore()
        {
            Begin("Preferences keep a change from before restore");
            PlayerData.SetInt(_PREFERENCES_KEY, _SENTINEL);
            preferences.SetProgramVariable("_restored", false);
            // The icon pack is the player's own: most settings go to the table's shared view instead.
            int icons = (int)preferences.GetProgramVariable("_icons");
            preferences.SendCustomEvent("_Icons" + (icons + 1) % 5);
            Check("marks it unsaved", GetBool(preferences, "_unsaved"));
            Check("doesn't write before restore", ReadInt(_PREFERENCES_KEY) == _SENTINEL);
            preferences.OnPlayerRestored(Networking.LocalPlayer);
            preferences._SaveNow(); // Instead of waiting for its delay.
            Check("saves it on restore", !GetBool(preferences, "_unsaved") && ReadInt(_PREFERENCES_KEY) != _SENTINEL);
            preferences.SendCustomEvent("_Icons" + icons);
            preferences._SaveNow();
        }

        public void _TestSortWaitsForRestore()
        {
            Begin("Saved recordings keep a sort from before restore");
            PlayerData.SetInt(_SORT_KEY, _SENTINEL);
            saved.SetProgramVariable("_restored", false);
            saved._SortReverse();
            Check("marks it unsaved", GetBool(saved, "_sortUnsaved"));
            Check("doesn't write before restore", ReadInt(_SORT_KEY) == _SENTINEL);
            saved.OnPlayerRestored(Networking.LocalPlayer);
            Check("saves it on restore", !GetBool(saved, "_sortUnsaved") && ReadInt(_SORT_KEY) != _SENTINEL);
            saved._SortReverse();
        }

        private bool KeysAreSentinel() =>
            PlayerData.TryGetBytes(Networking.LocalPlayer, _KEYS_KEY, out byte[] keys) && keys != null && keys.Length == 2 && keys[0] == 0x5A && keys[1] == 0x5A;

        private int ReadInt(string key) => PlayerData.TryGetInt(Networking.LocalPlayer, key, out int value) ? value : 0;

        #endregion // PERSISTENCE

        #region MAP SCALE

        public void _TestMapScaleIsTheTables()
        {
            Begin("Map Scale and Height Scale go to the table in the shared replay and live, and are the player's otherwise");
            ClearPreview();
            bool ownView = !preferences._WantsTableView();
            if (ownView) preferences._ToggleTableView();
            bool live = GetBool(controls, "_live");
            int own = (int)preferences.GetProgramVariable("_map");
            int table = (int)controls.GetProgramVariable("_syncedMap");
            UdonSharpBehaviour player = (UdonSharpBehaviour)preferences.GetProgramVariable("player");

            controls.SetProgramVariable("_live", false);
            preferences._MapBigger();
            int shared = (int)controls.GetProgramVariable("_syncedMap");
            Check("the shared replay's goes to the table", shared != table, shared + " from " + table); // It may not have had one yet.
            Check("and isn't the player's own", (int)preferences.GetProgramVariable("_map") == own);
            Check("the player draws it", Mathf.Approximately((float)player.GetProgramVariable("_mapScale"), 1.5f), player.GetProgramVariable("_mapScale").ToString());

            controls.SetProgramVariable("_live", true);
            preferences._HeightHigher();
            int lived = (int)controls.GetProgramVariable("_syncedMap");
            Check("live's goes to the table too", (lived >> 4 & 15) == (shared >> 4 & 15) + 1, lived + " from " + shared);
            Check("and isn't the player's own either", (int)preferences.GetProgramVariable("_map") == own);
            Check("the player stretches heights", Mathf.Approximately((float)player.GetProgramVariable("_heightScale"), 1.5f), player.GetProgramVariable("_heightScale").ToString());

            preferences._ToggleTableView(); // Their own view.
            preferences._MapSmaller();
            Check("their own view's is theirs", ((int)preferences.GetProgramVariable("_map") & 15) == (own & 15) - 1);
            Check("and leaves the table's", (int)controls.GetProgramVariable("_syncedMap") == lived);
            Check("the player draws theirs", Mathf.Approximately((float)player.GetProgramVariable("_mapScale"), 0.75f), player.GetProgramVariable("_mapScale").ToString());

            // Back as it was.
            preferences.SetProgramVariable("_map", own);
            preferences._SaveNow();
            controls.SetProgramVariable("_syncedMap", table);
            controls.SetProgramVariable("_live", live);
            if (!ownView) preferences._ToggleTableView();
            preferences._OnTableView();
        }

        public void _TestMapScaleArrives()
        {
            Begin("A synced Map Scale and Height Scale show in the shared replay and live, and not in the player's own view");
            ClearPreview();
            bool ownView = !preferences._WantsTableView();
            if (ownView) preferences._ToggleTableView();
            bool live = GetBool(controls, "_live");
            bool set = GetBool(controls, "_syncedViewSet");
            int table = (int)controls.GetProgramVariable("_syncedMap");
            UdonSharpBehaviour player = (UdonSharpBehaviour)preferences.GetProgramVariable("player");
            float scale = (float)player.GetProgramVariable("_mapScale");
            float inverse = (float)player.GetProgramVariable("_inverseScale");

            // As another player's change arrives: 2x the map and 2x the heights.
            controls.SetProgramVariable("_live", false);
            controls.SetProgramVariable("_syncedViewSet", true);
            controls.SetProgramVariable("_syncedMap", 6 | 3 << 4);
            controls.OnDeserialization();
            Check("the shared replay's map scale shows", Mathf.Approximately((float)player.GetProgramVariable("_mapScale"), 2f), player.GetProgramVariable("_mapScale").ToString());
            Check("and its heights", Mathf.Approximately((float)player.GetProgramVariable("_heightScale"), 2f), player.GetProgramVariable("_heightScale").ToString());
            float ratio = (float)player.GetProgramVariable("_inverseScale") / inverse;
            Check("the map draws that much bigger", Mathf.Abs(ratio - 2f / scale) < 0.001f, ratio + " for " + scale + " to 2");

            controls.SetProgramVariable("_live", true);
            controls.SetProgramVariable("_syncedMap", 4 | 4 << 4); // 1x and 3x.
            controls.OnDeserialization();
            Check("live's shows too", Mathf.Approximately((float)player.GetProgramVariable("_mapScale"), 1f) && Mathf.Approximately((float)player.GetProgramVariable("_heightScale"), 3f),
                player.GetProgramVariable("_mapScale") + ", " + player.GetProgramVariable("_heightScale"));

            preferences._ToggleTableView(); // Their own view.
            int own = (int)preferences.GetProgramVariable("_map");
            float ownScale = (float)player.GetProgramVariable("_mapScale");
            controls.SetProgramVariable("_syncedMap", 8 | 6 << 4);
            controls.OnDeserialization();
            Check("their own view keeps theirs", Mathf.Approximately((float)player.GetProgramVariable("_mapScale"), ownScale) && (int)preferences.GetProgramVariable("_map") == own,
                player.GetProgramVariable("_mapScale").ToString());

            // Back as it was.
            controls.SetProgramVariable("_syncedMap", table);
            controls.SetProgramVariable("_syncedViewSet", set);
            controls.SetProgramVariable("_live", live);
            if (!ownView) preferences._ToggleTableView();
            controls.OnDeserialization();
        }

        #endregion // MAP SCALE

        #region INTERNAL

        private void Begin(string test)
        {
            _test = test;
            _log += "TEST " + test + "\n";
        }

        private void Check(string name, bool ok) => Check(name, ok, "");

        private void Check(string name, bool ok, string detail)
        {
            if (!ok) _failures++;
            _log += (ok ? "PASS " : "FAIL ") + _test + ": " + name + (detail == "" ? "" : " (" + detail + ")") + "\n";
        }

        private void PreviewFrom(TV_CompactReader reader)
        {
            controls.SetProgramVariable("_tableEncoding", false);
            controls.SetProgramVariable("_previewing", true);
            controls.SetProgramVariable("_previewSaved", true);
            controls.SetProgramVariable("_previewReader", reader);
        }

        private void ClearPreview()
        {
            controls.SetProgramVariable("_tableEncoding", false);
            controls.SetProgramVariable("_previewing", false);
            controls.SetProgramVariable("_previewSaved", false);
            controls.SetProgramVariable("_previewReader", null);
        }

        private bool GetBool(UdonSharpBehaviour target, string name) => (bool)target.GetProgramVariable(name);

        private bool Same(object a, object b) => a == b;

        #endregion // INTERNAL
    }
}
