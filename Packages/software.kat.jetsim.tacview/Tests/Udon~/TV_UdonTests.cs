
using System;
using System.IO;
using System.Linq;
using System.Reflection;

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

using UdonSharp;
using UdonSharpEditor;
using VRC.SDK3.Components;
using VRC.Udon;

using KatSoftware.JetSim.Tacview.Runtime;

using Object = UnityEngine.Object;

/// <summary>
/// Runs the regression tests in the Udon VM: compiles every U# program, plays a scene with the Tacview prefabs under
/// ClientSim and sends TV_UdonTestDriver's tests one at a time. Logs "[UT]" lines and exits with the number of failures.
/// </summary>
/// <remarks>
/// Batch mode only, in a test project with this file in Assets/Editor and TV_UdonTestDriver.cs in the package's Runtime
/// folder: run.sh in this folder sets that up.
/// </remarks>
[InitializeOnLoad]
public static class TV_UdonTests
{
    private const string _PHASE = "ut_phase";
    private const string _FAILS = "ut_fails";
    private const string _STARTED = "ut_started";
    private const string _SCENE = "Assets/TV_UdonTests.unity";
    private const string _PACKAGE = "Packages/software.kat.jetsim.tacview/";
    private const string _DRIVER = _PACKAGE + "Runtime/TV_UdonTestDriver";
    private const float _TIME_LIMIT = 1800f; // Seconds, a fresh project's import included.

    private static readonly string[] _tests =
    {
        "_TestPrepareLoadClosesSameReader", "_TestPrepareLoadKeepsOtherReader", "_TestPrepareLoadRefusesWhileEncoding",
        "_TestOpenPreviewSaysWhenItCouldnt", "_TestSavedLoadedWhileEncoding",
        "_TestShareStopsWhenTakenOver", "_TestShareTakenOverAfterSending",
        "_TestKeepChangesCarries", "_TestKeepChangesInPlace", "_TestKeepChangesNothingBefore",
        "_TestStoreWaitsForRestore", "_TestKeybindsWaitForRestore", "_TestPreferencesWaitForRestore", "_TestSortWaitsForRestore",
        "_TestSavedLoadRefusesWhileEncoding", "_TestSavedLoadClosesSameReader",
        "_TestUrlLoadRefusesWhileEncoding", _DELIVER, "_CheckUrlLoadRefusesWhileEncoding",
        "_TestUrlLoadClosesSameReader", _DELIVER, "_CheckUrlLoadClosesSameReader",
        "_TestMapScaleIsTheTables", "_TestMapScaleArrives",
    };
    private const string _DELIVER = "deliver"; // A download to the URL loader, as VRCStringDownloader sends it.

    private static int _wait;
    private static bool _testing;
    private static bool _ran;

    static TV_UdonTests()
    {
        if (SessionState.GetString(_PHASE, "") == "") return;
        EditorApplication.update += Update;
        Application.logMessageReceived += OnLog;
    }

    public static void Run()
    {
        SessionState.SetString(_PHASE, "setup");
        SessionState.SetInt(_FAILS, 0);
        SessionState.SetFloat(_STARTED, (float)EditorApplication.timeSinceStartup);
        EditorApplication.update += Update;
        Application.logMessageReceived += OnLog;
    }

    #region PHASES

    private static void Update()
    {
        float elapsed = (float)EditorApplication.timeSinceStartup - SessionState.GetFloat(_STARTED, 0f);
        if (elapsed > _TIME_LIMIT && SessionState.GetString(_PHASE, "") != "exit")
        {
            Check("finishes in time", false, "stuck in " + SessionState.GetString(_PHASE, ""));
            SessionState.SetString(_PHASE, "exit");
        }

        try
        {
            switch (SessionState.GetString(_PHASE, ""))
            {
                case "setup":
                    if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                    Setup();
                    break;
                case "compile":
                    if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                    if (!ProgramsReady(++_wait)) return;
                    BuildScene();
                    break;
                case "play":
                    if (!EditorApplication.isPlaying) return;
                    PlayTick();
                    break;
                case "exit":
                    if (EditorApplication.isPlaying)
                    {
                        EditorApplication.ExitPlaymode();
                        return;
                    }
                    int fails = SessionState.GetInt(_FAILS, 0);
                    Log("DONE fails=" + fails);
                    EditorApplication.update -= Update;
                    EditorApplication.Exit(fails);
                    break;
            }
        }
        catch (Exception e)
        {
            Check("harness", false, e.ToString());
            SessionState.SetString(_PHASE, "exit");
        }
    }

    private static void OnLog(string message, string stack, LogType type)
    {
        if (message.StartsWith("[UT]")) return;
        bool udonException = message.Contains("An exception occurred during Udon execution");
        // While the tests run, any error is theirs: a renamed field, for one, only shows as an error here.
        if (udonException || (_testing && (type == LogType.Error || type == LogType.Exception)))
            Check("no errors", false, message + "\n" + stack);
    }

    #endregion // PHASES

    #region SETUP

    private static void Setup()
    {
        // ClientSim keeps PlayerData between runs, which would make the persistence tests depend on the last run.
        string storage = Path.Combine(Path.GetDirectoryName(Application.dataPath), "ClientSimStorage");
        if (Directory.Exists(storage)) Directory.Delete(storage, true);

        if (!AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(_DRIVER + ".asset"))
        {
            var asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            asset.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(_DRIVER + ".cs");
            AssetDatabase.CreateAsset(asset, _DRIVER + ".asset");
            AssetDatabase.SaveAssets();
        }

        UdonSharpProgramAsset.CompileAllCsPrograms(true);
        SessionState.SetString(_PHASE, "compile");
    }

    private static readonly FieldInfo _assemblyError = typeof(VRC.Udon.Editor.ProgramSources.UdonAssemblyProgramAsset)
        .GetField("assemblyError", BindingFlags.NonPublic | BindingFlags.Instance);

    private static UdonSharpProgramAsset[] OurPrograms() => UdonSharpProgramAsset.GetAllUdonSharpPrograms()
        .Where(p => AssetDatabase.GetAssetPath(p).StartsWith(_PACKAGE)).ToArray();

    /// <summary>Whether each of the package's programs has compiled or failed. U# compiles in the background.</summary>
    private static bool ProgramsReady(int frames)
    {
        bool ready = OurPrograms().All(p => p.GetRealProgram() != null || !string.IsNullOrEmpty((string)_assemblyError.GetValue(p)));
        if (ready) return true;
        if (frames % 600 == 0) UdonSharpProgramAsset.CompileAllCsPrograms(true);
        return frames > 6000;
    }

    private static void BuildScene()
    {
        bool compiled = true;
        foreach (UdonSharpProgramAsset program in OurPrograms())
        {
            string error = (string)_assemblyError.GetValue(program);
            bool ok = string.IsNullOrEmpty(error) && program.GetRealProgram() != null;
            if (!ok) Check("U# compiles " + program.name, false, error ?? "no program");
            compiled &= ok;
        }
        Check("all " + OurPrograms().Length + " U# programs compile", compiled);
        if (!compiled)
        {
            SessionState.SetString(_PHASE, "exit");
            return;
        }

        EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var spawn = new GameObject("Spawn").transform;
        new GameObject("Descriptor").AddComponent<VRCSceneDescriptor>().spawns = new[] { spawn };
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.transform.localScale = new Vector3(10f, 1f, 10f);
        foreach (string prefab in new[] { "Tacview", "Tacview Table", "Tacview Player Object" })
            PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(_PACKAGE + "Prefabs/" + prefab + ".prefab"));

        var saved = Object.FindObjectOfType<TV_SavedRecordings>(true);
        var url = Object.FindObjectOfType<TV_UrlLoader>(true);
        var savedReader = saved.GetComponent<TV_CompactReader>();
        var urlReader = url.GetComponent<TV_CompactReader>();
        Check("the saved recordings and the URL loader have their own readers", savedReader && urlReader && savedReader != urlReader);

        var driver = new GameObject("Udon Tests").AddUdonSharpComponent<TV_UdonTestDriver>();
        var so = new SerializedObject(driver);
        so.FindProperty("controls").objectReferenceValue = Object.FindObjectOfType<TV_PlaybackControls>(true);
        so.FindProperty("saved").objectReferenceValue = saved;
        so.FindProperty("savedReader").objectReferenceValue = savedReader;
        so.FindProperty("urlReader").objectReferenceValue = urlReader;
        so.FindProperty("urlLoader").objectReferenceValue = url;
        so.FindProperty("share").objectReferenceValue = Object.FindObjectOfType<TV_SharedRecording>(true);
        so.FindProperty("recorder").objectReferenceValue = Object.FindObjectOfType<TV_Recorder>(true);
        so.FindProperty("keybinds").objectReferenceValue = Object.FindObjectOfType<TV_Keybinds>(true);
        so.FindProperty("preferences").objectReferenceValue = Object.FindObjectOfType<TV_Preferences>(true);
        so.ApplyModifiedPropertiesWithoutUndo();
        UdonSharpEditorUtility.CopyProxyToUdon(driver);

        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), _SCENE);
        SessionState.SetString(_PHASE, "play");
        _wait = 0;
        EditorApplication.EnterPlaymode();
    }

    #endregion // SETUP

    #region PLAY

    private static void PlayTick()
    {
        if (!ClientSimReady()) return;
        UdonBehaviour driver = Find("TV_UdonTestDriver").FirstOrDefault();
        if (!driver) return;

        // The local player's data has loaded, and their player object has spawned.
        UdonBehaviour keybinds = Find("TV_Keybinds").FirstOrDefault();
        if (!keybinds || !(bool)keybinds.GetProgramVariable("_restored")) return;
        UdonBehaviour store = Find("TV_RecordingStore").FirstOrDefault(s => (bool)s.GetProgramVariable("_restored"));
        if (!store && ++_wait < 600) return;
        // Let ClientSim and Udon settle.
        if (++_wait < 30) return;

        if (!_ran)
        {
            driver.SetProgramVariable("store", store);
            _testing = true;
            foreach (string test in _tests)
            {
                if (test == _DELIVER) Deliver(Find("TV_UrlLoader").First());
                else driver.SendCustomEvent(test);
            }
            _ran = true;
            _wait = 0;
        }
        // The loads decode over the next frames: errors from them are the tests' too.
        bool decoding = Find("TV_CompactReader").Any(r => (bool)r.GetProgramVariable("_decoding"));
        if (decoding && ++_wait < 3000) return;
        _testing = false;
        Check("the loads finish decoding", !decoding);

        string log = (string)driver.GetProgramVariable("_log");
        foreach (string line in log.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)) Log(line);
        int failures = (int)driver.GetProgramVariable("_failures");
        int tests = log.Split('\n').Count(l => l.StartsWith("TEST "));
        int expected = _tests.Count(t => t.StartsWith("_Test"));
        Check("all " + expected + " tests ran", tests == expected, tests + " ran");
        if (failures > 0) SessionState.SetInt(_FAILS, SessionState.GetInt(_FAILS, 0) + failures);
        SessionState.SetString(_PHASE, "exit");
    }

    /// <summary>Runs the loader's OnStringLoadSuccess with a junk download.</summary>
    private static void Deliver(UdonBehaviour loader)
    {
        var program = loader.programSource.SerializedProgramAsset.RetrieveProgram();
        string parameter = program.SymbolTable.GetSymbols().FirstOrDefault(s => s.StartsWith("onStringLoadSuccess"));
        Check("found OnStringLoadSuccess's parameter", parameter != null, string.Join(", ", program.SymbolTable.GetSymbols()));
        if (parameter == null) return;
        // Unmangled, as it's the program's own name for it.
        loader.RunEventAdvanced("_onStringLoadSuccess", false, false, (parameter, (object)new JunkDownload(loader)));
    }

    private class JunkDownload : VRC.SDK3.StringLoading.IVRCStringDownload
    {
        public JunkDownload(UdonBehaviour receiver) => UdonBehaviour = receiver;
        public string Result => "";
        public byte[] ResultBytes => new byte[] { 1, 2, 3, 4 };
        public string Error => null;
        public int ErrorCode => 200;
        public VRC.SDKBase.VRCUrl Url => new VRC.SDKBase.VRCUrl("https://example.invalid/test.tvc");
        public VRC.Udon.Common.Interfaces.IUdonEventReceiver UdonBehaviour { get; }
        public void StartDownload() { }
        public void CancelDownload() { }
    }

    private static UdonBehaviour[] Find(string program) => Object.FindObjectsOfType<UdonBehaviour>()
        .Where(u => u.programSource && u.programSource.name == program).ToArray();

    private static bool ClientSimReady()
    {
        Type main = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VRC.SDK3.ClientSim.ClientSimMain")).FirstOrDefault(t => t != null);
        if (main == null) return false;
        const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        object instance = main.GetField("_instance", any).GetValue(null);
        return instance != null && (bool)main.GetField("_isReady", any).GetValue(instance);
    }

    #endregion // PLAY

    #region INTERNAL

    private static void Log(string line) => Debug.Log("[UT] " + line);

    private static void Check(string name, bool ok, string detail = "")
    {
        Log((ok ? "PASS " : "FAIL ") + name + (detail == "" ? "" : ": " + detail));
        if (!ok) SessionState.SetInt(_FAILS, SessionState.GetInt(_FAILS, 0) + 1);
    }

    #endregion // INTERNAL
}
