
using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// Replays a recording on a TV_Table: one model per vehicle, moved along the recorded path, with a label above it.
    /// </summary>
    /// <remarks>
    /// Recordings have a few frames a second, so positions follow a Hermite curve through the frames, with tangents from
    /// the neighbouring frames, and rotations are slerped. The models sit exactly on the recorded frames at frame times.
    /// Each vehicle gets the table model of its vehicle type, found by type name because saved recordings only keep the
    /// names. The player turns its Update off while paused, unless it has labels to turn towards the viewer.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Player")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public partial class TV_Player : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector] private TV_Recorder recorder_Singleton;

        // The models from the model databases, given by TV_ModelImporter on build: by name, and by object type, best first.
        [SerializeField, HideInInspector] private string[] modelNames = System.Array.Empty<string>();
        [SerializeField, HideInInspector] private GameObject[] namedModels = System.Array.Empty<GameObject>();
        [SerializeField, HideInInspector] private string[] modelObjectTypes = System.Array.Empty<string>();
        [SerializeField, HideInInspector] private GameObject[] typeModels = System.Array.Empty<GameObject>();

        // The model for each name and type, worked out at build time.
        [SerializeField, HideInInspector] private string[] modelTypes;
        [SerializeField, HideInInspector] private string[] modelKeys; // The same names as Key makes them, for a loose match.
        [SerializeField, HideInInspector] private GameObject[] modelPrefabs; // The named ones, then the ones by type.
        [SerializeField, HideInInspector] private float[] modelSpans; // How wide each is, in metres.
        // The models by type, the most specific first, each with its tags in typeTags from its start to the next one's.
        [SerializeField, HideInInspector] private string[] typeTags = System.Array.Empty<string>(); // Each as "+Air+", to find in "+Air+Rotorcraft+".
        [SerializeField, HideInInspector] private int[] typeTagStarts = { 0 };
        [SerializeField, HideInInspector] private float fallbackSpan;

#if !COMPILER_UDONSHARP
        [RunOnBuild(1001)] // After field automation
        private void RunOnBuild()
        {
            // The models by name.
            int named = namedModels != null ? namedModels.Length : 0;
            var types = new string[named];
            var prefabs = new GameObject[named];
            int count = 0;
            for (int i = 0; i < named; i++)
            {
                string name = i < modelNames.Length ? modelNames[i] : null;
                if (string.IsNullOrEmpty(name) || !namedModels[i]) continue;
                if (System.Array.IndexOf(types, name, 0, count) >= 0) continue;
                types[count] = name;
                prefabs[count] = namedModels[i];
                count++;
            }
            if (modelNames.Length != named) Debug.LogWarning($"[Tacview] The player has {modelNames.Length} model names for {named} models by name. Each needs one.", this);

            // Then the models by type, for names with no model, the ones with the most tags first: "Air+Rotorcraft" before "Air".
            // Of ones with as many tags, the database's order: the better match first.
            int typed = typeModels != null ? typeModels.Length : 0;
            if (modelObjectTypes.Length != typed) Debug.LogWarning($"[Tacview] The player has {modelObjectTypes.Length} object types for {typed} models by type. Each needs one.", this);
            var byType = new System.Collections.Generic.List<(string[] tags, GameObject model)>();
            for (int i = 0; i < typed; i++)
            {
                string objectType = i < modelObjectTypes.Length ? modelObjectTypes[i] : null;
                if (string.IsNullOrEmpty(objectType) || !typeModels[i]) continue;
                string[] tags = objectType.Split(new[] { '+' }, System.StringSplitOptions.RemoveEmptyEntries);
                if (tags.Length > 0) byType.Add((tags, typeModels[i]));
            }
            for (int i = 1; i < byType.Count; i++) // Keeps the order of ones with as many tags.
            {
                var entry = byType[i];
                int j = i;
                for (; j > 0 && byType[j - 1].tags.Length < entry.tags.Length; j--) byType[j] = byType[j - 1];
                byType[j] = entry;
            }

            modelTypes = new string[count];
            modelKeys = new string[count];
            for (int i = 0; i < count; i++) modelKeys[i] = Key(types[i]);
            modelPrefabs = new GameObject[count + byType.Count];
            System.Array.Copy(types, modelTypes, count);
            System.Array.Copy(prefabs, modelPrefabs, count);
            var tagList = new System.Collections.Generic.List<string>();
            typeTagStarts = new int[byType.Count + 1];
            for (int i = 0; i < byType.Count; i++)
            {
                typeTagStarts[i] = tagList.Count;
                foreach (string tag in byType[i].tags) tagList.Add("+" + tag.Trim() + "+");
                modelPrefabs[count + i] = byType[i].model;
            }
            typeTagStarts[byType.Count] = tagList.Count;
            typeTags = tagList.ToArray();

            modelSpans = new float[modelPrefabs.Length];
            var spans = new System.Collections.Generic.Dictionary<GameObject, float>(); // Many names share a model.
            for (int i = 0; i < modelPrefabs.Length; i++)
            {
                if (!spans.TryGetValue(modelPrefabs[i], out modelSpans[i])) spans.Add(modelPrefabs[i], modelSpans[i] = Span(modelPrefabs[i]));
            }
            fallbackSpan = fallbackModel ? Span(fallbackModel) : 10f;

            if (!fallbackModel) Debug.LogError("[Tacview] The player needs a fallback model for vehicles with no model in the model databases.", this);
        }

        /// <summary>How wide a model is along its x, the way it's shown: at its root's scale.</summary>
        private static float Span(GameObject model)
        {
            Matrix4x4 toRoot = model.transform.worldToLocalMatrix;
            float least = 0f;
            float most = 0f;
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh) continue;
                Matrix4x4 matrix = toRoot * filter.transform.localToWorldMatrix;
                Bounds bounds = filter.sharedMesh.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 sign = new Vector3((corner & 1) * 2 - 1, (corner & 2) - 1, (corner & 4) / 2 - 1);
                    float x = matrix.MultiplyPoint3x4(bounds.center + Vector3.Scale(bounds.extents, sign)).x;
                    least = Mathf.Min(least, x);
                    most = Mathf.Max(most, x);
                }
            }
            return (most - least) * model.transform.localScale.x;
        }
#endif

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [SerializeField] private TV_Table table;
        [Tooltip("The model shown for vehicles whose name and type have no model in the model databases, at its real size in metres.")]
        [SerializeField] private GameObject fallbackModel;
        [Tooltip("How much bigger than real the aircraft and weapons are. 1 is their real size next to the terrain, which is tiny until you zoom in.")]
        [SerializeField] private float modelScale = 1f;
        [Tooltip("Gives each model the colour of its side.")]
        [SerializeField] private bool tintModels = true;
        [Tooltip("The trail behind each aircraft. Needs a MeshFilter and a MeshRenderer with the Ribbon shader. Leave it empty for no trails.")]
        [SerializeField] private GameObject ribbonPrefab;
        [Tooltip("The line behind a missile or a bomb. Needs a MeshFilter and a MeshRenderer with the Weapon Trail shader. Leave it empty for none. They need the aircraft's trails.")]
        [SerializeField] private GameObject weaponTrailPrefab;
        [Tooltip("How many seconds of flight a trail shows.")]
        [SerializeField] private float ribbonSeconds = 20f;
        [Tooltip("Zoomed in, keeps the lowest aircraft just above the table too. Otherwise the view only follows sideways, and the ground stays where it is.")]
        [SerializeField] private bool followHeight;
        [Tooltip("Shown above each model. Needs a TextMeshPro in it. An object called Panel in it becomes as big as the text needs, with its border in the side's colour, and one called Text is kept in its middle. Leave it empty for no labels.")]
        [SerializeField] private GameObject labelPrefab;
        [Tooltip("The lines out of each aircraft. Needs a MeshFilter and a MeshRenderer with the Lines shader. Leave it empty for no lines.")]
        [SerializeField] private GameObject linesPrefab;
        [Tooltip("The line from an aircraft to its nearest bandit, and the border of the distance on it.")]
        [SerializeField] private Color linkColor = new Color(1f, 1f, 1f, 0.6f);
        [Tooltip("The line around each aircraft. Needs a MeshFilter and a MeshRenderer with the Outline shader, and the Outline Depth shader as its second material. Leave it empty for no outlines.")]
        [SerializeField] private GameObject outlinePrefab;
        [Tooltip("Draws the part of the map that fades out at the edge of the view, with the Map Rim shader. Without it, the map stops where the fade would start.")]
        [SerializeField] private Material mapRimMaterial;
        [Tooltip("How far above its model a label sits, in map root units.")]
        [SerializeField] private float labelHeight = 0.02f;
        [Tooltip("Shown where a vehicle was destroyed, growing and fading out. A sphere 1 unit across with a transparent material. Leave it empty for no explosions.")]
        [SerializeField] private GameObject explosionPrefab;
        [Tooltip("The colour property that fades destroyed models and explosions. Their materials need to be transparent for it to show.")]
        [SerializeField] private string fadeColorProperty = "_Color";
        [Tooltip("Shows the bullets in flight. A particle system that simulates in local space, emits nothing by itself, and has room for every bullet in the air at once. Leave it empty for no tracers.")]
        [SerializeField] private ParticleSystem tracerPrefab;
        [Tooltip("Shows flares. A particle system that simulates in local space, emits nothing by itself, and has its Limit Velocity over Lifetime on for drag only. Leave it empty for no flares.")]
        [SerializeField] private ParticleSystem flarePrefab;
        [Tooltip("Shows chaff, like the flares. Leave it empty for no chaff.")]
        [SerializeField] private ParticleSystem chaffPrefab;
        [Tooltip("Shown for each missile in the air whose name and type have no model in the model databases, at its real size in metres, nose along +Z. Leave it empty for none.")]
        [SerializeField] private GameObject missileModel;
        [Tooltip("Shown for each ground attack missile in the air whose name and type have no model in the model databases, at its real size in metres, nose along +Z. Leave it empty to show them as the other missiles.")]
        [SerializeField] private GameObject groundMissileModel;
        [Tooltip("Shown for each bomb in the air whose name and type have no model in the model databases, at its real size in metres, nose along +Z. Leave it empty for none.")]
        [SerializeField] private GameObject bombModel;
        [Tooltip("Lists the kills of the last few seconds as the replay plays, such as a TextMeshPro beside the table. Optional.")]
        [SerializeField] private TMP_Text killFeedText;

        private const float _MAX_SPEED = 8f; // Either way.
        private const float _LEAST_SPEED = 0.001f; // Anything slower is 0.
        private const float _MAP_HEIGHT = 1e9f; // Metres. The map is a column, so any altitude counts as on it.
        private const int _SHORTEST_MATCH = 3; // Letters a name has to start with to match a model's name.
        private string[] _separators = { "-", "_", " ", "/", ".", "(", ")", "'" }; // Left out of names matched loosely.

        private VRCPlayerApi _localPlayer;
        private MaterialPropertyBlock _propertyBlock;

        private bool _isLoaded;
        private bool _isPlaying;
        private bool _awake = true; // Asleep while the local player is away from the table.
        private float _time;
        private float _duration;
        private float _trimStart; // Playback stays between these. A load resets them to the whole recording.
        private float _trimEnd;
        private float _speed = 1f;

        private int _vehicleCount;
        private int _frameCount;
        private float[] _frameTimes;
        private Vector3[] _positions; // [frame * _vehicleCount + vehicle], in world space without the origin offset.
        private Quaternion[] _rotations;
        private string[] _vehicleTypes;
        private string[] _vehicleObjectTypes;
        private string[] _callsigns;
        private string[] _pilots;

        // The table, read once per load so moving a model doesn't call into another behaviour.
        private Transform _mapRoot;
        private Vector3 _worldCentre;
        private float _inverseScale;
        private Bounds _mapBounds; // Around what's in the middle, as high and deep as anything flies.

        // One model and label per vehicle slot, kept between recordings. A slot's model is replaced when its prefab changes.
        private Vector3[] _centres; // Where the recorded points are in the models, in metres.
        private Vector3[] _centreOffsets = new Vector3[0]; // The same on the table.
        private Transform[] _models = new Transform[0];
        private GameObject[] _modelSources = new GameObject[0];
        private Transform[] _labels = new Transform[0];
        private TextMeshPro[] _labelTexts = new TextMeshPro[0];
        private Renderer[][] _modelRenderers = new Renderer[0][];
        private Color[] _modelColors = new Color[0];
        private bool[] _modelFades = new bool[0]; // Whether the model's material has the fade colour property.
        private float[] _modelAlpha = new float[0];
        private bool[] _onMap = new bool[0];
        private bool[] _visible = new bool[0];

        // The frame pair the clock is between, with each vehicle's curve through it in map root space.
        private int _pair = -1;
        private float _pairStart;
        private float _pairLength;
        // The curve's polynomial, cached as in Varneon's VUdon-Splines so evaluating it is one extern per vehicle.
        // Bottom row unused.
        // Columns 0 to 2 hold the s, s² and s³ coefficients, and the translation column the start position, so
        // MultiplyPoint3x4((s, s², s³)) gives the position.
        private Matrix4x4[] _curves;
        private Quaternion[] _q0;
        private Quaternion[] _q1;
        private bool[] _still; // Standing still at all four frames of the pair, unzoomed, so its curve is only a place.
        private bool[] _held; // Still, and its model is already there, so it isn't moved again.
        private Quaternion _labelRotationWas;
        private bool _labelsWereShown;

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

        private void OnValidate()
        {
            labelHeight = Mathf.Max(labelHeight, 0f);
            modelScale = Mathf.Max(modelScale, 0.001f);
            ribbonSeconds = Mathf.Max(ribbonSeconds, 0.5f);
        }

        #endregion // FIELD VALIDATION

        ////////////////

        #region UNITY

        private void Start()
        {
            _localPlayer = Networking.LocalPlayer;
            if (!_isLoaded)
            {
                PrepareMap();
                UpdateCut();
            }
            UpdateEnabled();
        }

        private void Update()
        {
            if (!_awake)
            {
                enabled = false;
                return;
            }
            // Playing applies the replay anyway, a little further down.
            if (_fitting && StepFit() && !_isPlaying && !(_live && _liveFollowing)) ApplyTime();
            if (_live) LiveStep();
            if (_preparing) Prepare();
            if (_ribbonWait > 0f) _ribbonWait -= Time.deltaTime;
            else
            {
                if (_ribbonSlot >= 0) MakeRibbon();
                if (_weaponTrailWanted >= 0) MakeNextWeaponTrail();
                else if (_live) RefreshLiveTrail();
            }
            if (_live && _liveFollowing)
            {
                if (!_isLoaded) return;
                _time = LiveTime();
                ApplyTime();
            }
            else if (_isPlaying)
            {
                _time += Time.deltaTime * _speed;
                if (_live && _speed > 0f && _time >= LiveTime()) GoLive_Internal(); // Caught up.
                else if (_speed > 0f && _time >= _trimEnd)
                {
                    _time = _trimEnd;
                    SetPlaying(false);
                }
                else if (_speed < 0f && _time <= _trimStart)
                {
                    _time = _trimStart;
                    SetPlaying(false);
                }

                ApplyTime();
            }
            else if (_isLoaded && (FacesViewer() || _placing))
            {
                // Placed aircraft follow the table in their shaders, which need its place even while nothing moves.
                if (FacesViewer())
                {
                    FaceLabels();
                    if (ShowsLabels()) UpdateNextLabel();
                }
                UpdateCut();
            }
            else if (!_preparing && _ribbonSlot < 0 && _weaponTrailWanted < 0 && !_fitting)
            {
                enabled = false;
            }
        }

        #endregion // UNITY

        #region LOADING

        private void LoadLastRecording_Internal()
        {
            if (_live) return;
            recorder_Singleton._StopLive(); // Another table's. It goes on after this.
            if (!recorder_Singleton.HasRecording)
            {
                Unload_Internal();
                return;
            }

            ReadRecorder();
            GatherRecorderBullets();
            GatherRecorderWeapons();
            Load();
        }

        /// <summary>Everything of the recorder's but its bullets and weapons.</summary>
        private void ReadRecorder()
        {
            _vehicleCount = recorder_Singleton.VehicleCount;
            _frameCount = recorder_Singleton.FrameCount;
            _frameTimes = recorder_Singleton.FrameTimes;
            _positions = recorder_Singleton.Positions;
            _rotations = recorder_Singleton.Rotations;
            _vehicleTypes = recorder_Singleton.VehicleNames;
            _vehicleObjectTypes = recorder_Singleton.VehicleObjectTypes;
            _callsigns = recorder_Singleton.VehicleCallsigns;
            _pilots = recorder_Singleton.VehiclePilots;
            _colorNames = recorder_Singleton.VehicleColors;
            _speeds = recorder_Singleton.Speeds;
            _verticalGs = recorder_Singleton.VerticalGs;
            _fuels = recorder_Singleton.Fuels;
            _healths = recorder_Singleton.Healths;
            _fullFuels = recorder_Singleton.VehicleFullFuels;
            _centres = recorder_Singleton.VehicleCentres;
            _seaLevel = recorder_Singleton.SeaLevel;
            _eventCount = recorder_Singleton.EventCount;
            _eventTimes = recorder_Singleton.EventTimes;
            _eventKinds = recorder_Singleton.EventKinds;
            _eventVehicles = recorder_Singleton.EventVehicles;
            _eventOthers = recorder_Singleton.EventOthers;
            _eventTexts = recorder_Singleton.EventTexts;
        }

        /// <summary>Puts a decoded compact recording on the table, such as one shared with everyone, paused at the start.</summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _LoadDecoded(TV_CompactReader reader)
        {
            if (_live) return;
            if (!reader.HasRecording || reader.FrameCount == 0)
            {
                Unload_Internal();
                return;
            }

            _vehicleCount = reader.VehicleCount;
            _frameCount = reader.FrameCount;
            _frameTimes = reader.FrameTimes;
            _positions = reader.Positions;
            _rotations = reader.Rotations;
            _vehicleTypes = reader.VehicleNames;
            _vehicleObjectTypes = reader.VehicleObjectTypes;
            _callsigns = reader.VehicleCallsigns;
            _pilots = reader.VehiclePilots;
            _colorNames = reader.VehicleColors;
            _speeds = reader.Speeds;
            _verticalGs = null;
            _fuels = reader.Fuels;
            _healths = reader.Healths;
            _fullFuels = reader.VehicleFullFuels;
            _centres = reader.VehicleCentres;
            _seaLevel = reader.SeaLevel;
            _eventCount = reader.EventCount;
            _eventTimes = reader.EventTimes;
            _eventKinds = reader.EventKinds;
            _eventVehicles = reader.EventVehicles;
            _eventOthers = reader.EventOthers;
            _eventTexts = reader.EventTexts;
            GatherReaderBullets(reader);
            GatherReaderWeapons(reader);
            Load();
        }

        private void Load()
        {
            if (_propertyBlock == null) _propertyBlock = new MaterialPropertyBlock(); // Loading can come before Start.
            PrepareMap();
            if (!_live) FitRecording();
            _busyZoom = _live ? 1f : FitBusy();

            _duration = _frameTimes[_frameCount - 1];
            _trimStart = _frameTimes[0]; // A live capture that dropped its oldest frames starts later.
            _trimEnd = _duration;
            _curves = new Matrix4x4[_vehicleCount];
            _q0 = new Quaternion[_vehicleCount];
            _q1 = new Quaternion[_vehicleCount];
            _still = new bool[_vehicleCount];
            _held = new bool[_vehicleCount];
            _planeAlpha = new float[_vehicleCount];
            _fullAlpha = new float[_vehicleCount];
            for (int i = 0; i < _vehicleCount; i++) _fullAlpha[i] = 1f;
            PreparePlacement();
            PrepareTurns();
            PrepareSides();
            PrepareEvents();
            PrepareModels();
            PrepareLinks();
            PrepareRibbons();
            PrepareDecoys();
            PrepareDeaths();
            PrepareWeapons();
            PrepareTracers();

            _isLoaded = true;
            _pair = -1;
            _time = _trimStart;
            SetPlaying(false);
            ApplyTime();
        }

        private void Unload_Internal()
        {
            _isLoaded = false;
            SetPlaying(false);
            _vehicleCount = 0;
            _frameCount = 0;
            int modelCount = _models.Length;
            for (int i = 0; i < modelCount; i++)
                SetVisible(i, false);
            int explosionCount = _explosions.Length;
            for (int i = 0; i < explosionCount; i++)
                SetExplosionActive(i, false);
            HideLinks();
            HideRibbons();
            _ribbonSlot = -1;
            ClearTracers();
            ClearDecoys();
            ClearWeapons();
        }

        /// <summary>
        /// Which model a vehicle gets, or -1 for the fallback model: its exact name, then its name without case or punctuation,
        /// then the longest known name that its name starts with up to a space or a mark, so "F-16C_50" gets an "F-16C" but
        /// "Su-27" never gets an "Su-2". Tacview's database only says it finds the best match, and recordings name the same
        /// aircraft in many ways. A name with no model gets the model of the most specific object type it has, as in Tacview.
        /// </summary>
        private int ModelFor(string type, string objectType)
        {
            int found = ModelForName(type);
            if (found >= 0 || string.IsNullOrEmpty(objectType)) return found;
            string tags = "+" + objectType + "+";
            int typed = typeTagStarts.Length - 1;
            for (int i = 0; i < typed; i++)
            {
                int end = typeTagStarts[i + 1];
                int t = typeTagStarts[i];
                while (t < end && tags.Contains(typeTags[t])) t++;
                if (t == end) return modelTypes.Length + i;
            }
            return -1;
        }

        private int ModelForName(string type)
        {
            if (string.IsNullOrEmpty(type)) return -1;
            int found = System.Array.IndexOf(modelTypes, type);
            if (found >= 0) return found;
            found = System.Array.IndexOf(modelKeys, Key(type));
            if (found >= 0) return found;
            for (int cut = type.Length - 1; cut >= _SHORTEST_MATCH; cut--)
            {
                if (System.Array.IndexOf(_separators, type.Substring(cut, 1)) < 0) continue;
                string start = Key(type.Substring(0, cut));
                if (start.Length < _SHORTEST_MATCH) return -1;
                found = System.Array.IndexOf(modelKeys, start);
                if (found >= 0) return found;
            }
            return -1;
        }

        /// <summary>A vehicle name in lower case without its punctuation and spaces, for matching names loosely.</summary>
        private string Key(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string key = name.ToLowerInvariant();
            foreach (string separator in _separators) key = key.Replace(separator, "");
            return key;
        }

        /// <summary>Makes sure each vehicle slot has the right model and a label, reusing the ones from earlier recordings.</summary>
        private void PrepareModels()
        {
            if (_models.Length < _vehicleCount) GrowSlots();

            int modelCount = _models.Length;
            for (int i = 0; i < modelCount; i++)
                SetVisible(i, false);

            for (int i = 0; i < _vehicleCount; i++)
            {
                int type = ModelFor(_vehicleTypes[i], _vehicleObjectTypes != null && i < _vehicleObjectTypes.Length ? _vehicleObjectTypes[i] : null);
                GameObject prefab = type >= 0 ? modelPrefabs[type] : fallbackModel;
                _halfSpans[i] = (type >= 0 ? modelSpans[type] : fallbackSpan) * 0.5f;
                if (_modelSources[i] != prefab)
                {
                    if (_models[i]) Destroy(_models[i].gameObject);
                    _lines[i] = null; // They go with it.
                    GameObject model = Instantiate(prefab);
                    model.name = "Replay " + i;
                    model.SetActive(false);
                    _models[i] = model.transform;
                    _modelSources[i] = prefab;

                    Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
                    Material material = renderers.Length > 0 ? renderers[0].sharedMaterial : null;
                    _modelRenderers[i] = renderers;
                    _modelFades[i] = material && material.HasProperty(fadeColorProperty);
                    _modelColors[i] = _modelFades[i] ? material.GetColor(fadeColorProperty) : Color.white;
                    _modelAlpha[i] = 1f;
                    DrawAfterOutlines(renderers);
                    PrepareOutline(i, prefab);
                }
                _models[i].SetParent(_mapRoot, false);
                _models[i].localScale = prefab.transform.localScale * (_inverseScale * _objectScale);
                _centreOffsets[i] = _centres[i] * (_inverseScale * _objectScale);
                if (_held != null && _held.Length > i) _held[i] = false;
                PrepareLines(i);
                // Its model, outline and lines are its children.
                _placed[i] = _placing && i < _PLACED_MAX && _labelsPlaceable && CanPlace(_models[i].GetComponentsInChildren<Renderer>(true));
                SetModelAlpha(i, 1f);
                SetLinesBlock(i);
                Park(i);

                if (!labelPrefab) continue;
                if (!_labels[i])
                {
                    GameObject label = Instantiate(labelPrefab);
                    label.name = "Replay Label " + i;
                    label.SetActive(false);
                    _labels[i] = label.transform;
                    _labelTexts[i] = label.GetComponentInChildren<TextMeshPro>(true);
                    Transform panel = label.transform.Find("Panel");
                    _labelPanels[i] = panel;
                    _labelTextPlaces[i] = label.transform.Find("Text");
                    if (panel) _labelPanelRenderers[i] = LabelRenderer(panel);
                }
                _labels[i].SetParent(_mapRoot, false);
                ScaleLabel(_labels[i]);
                _labelPairs[i] = _UNWRITTEN; // So it's written once it shows.
                _labelEdges[i] = 1f;
                _labelBars[i] = _NO_BARS;
                PlaceLabel(i);
                Park(i);
            }
            ScaleLines();
        }

        private void GrowSlots()
        {
            var models = new Transform[_vehicleCount];
            var sources = new GameObject[_vehicleCount];
            var labels = new Transform[_vehicleCount];
            var labelTexts = new TextMeshPro[_vehicleCount];
            var modelRenderers = new Renderer[_vehicleCount][];
            var modelColors = new Color[_vehicleCount];
            var modelFades = new bool[_vehicleCount];
            var modelAlpha = new float[_vehicleCount];
            var onMap = new bool[_vehicleCount];
            var visible = new bool[_vehicleCount];
            var placed = new bool[_vehicleCount];
            _placed = placed;
            _labelRises = new float[_vehicleCount];
            _models.CopyTo(models, 0);
            _modelRenderers.CopyTo(modelRenderers, 0);
            _modelColors.CopyTo(modelColors, 0);
            _modelFades.CopyTo(modelFades, 0);
            _modelAlpha.CopyTo(modelAlpha, 0);
            _modelSources.CopyTo(sources, 0);
            _labels.CopyTo(labels, 0);
            _labelTexts.CopyTo(labelTexts, 0);
            _visible.CopyTo(visible, 0);
            var panels = new Transform[_vehicleCount];
            var panelRenderers = new Renderer[_vehicleCount];
            var labelSizes = new Vector2[_vehicleCount];
            var lines = new Transform[_vehicleCount];
            var outlines = new Renderer[_vehicleCount];
            _labelPanels.CopyTo(panels, 0);
            var textPlaces = new Transform[_vehicleCount];
            _labelTextPlaces.CopyTo(textPlaces, 0);
            _labelTextPlaces = textPlaces;
            _labelPanelRenderers.CopyTo(panelRenderers, 0);
            _labelSizes.CopyTo(labelSizes, 0);
            _lines.CopyTo(lines, 0);
            _outlines.CopyTo(outlines, 0);
            _labelPanels = panels;
            _labelPanelRenderers = panelRenderers;
            _labelSizes = labelSizes;
            _lines = lines;
            _outlines = outlines;
            _labelPairs = new int[_vehicleCount];
            _labelEdges = new float[_vehicleCount];
            _labelBars = new Vector4[_vehicleCount];
            _labelBarHalves = new float[_vehicleCount];
            _halfSpans = new float[_vehicleCount];
            _centreOffsets = new Vector3[_vehicleCount];
            _models = models;
            _modelSources = sources;
            _labels = labels;
            _labelTexts = labelTexts;
            _modelRenderers = modelRenderers;
            _modelColors = modelColors;
            _modelFades = modelFades;
            _modelAlpha = modelAlpha;
            _onMap = onMap;
            _visible = visible;
        }

        /// <summary>The aircraft and weapons are at the scale of the map.</summary>
        private void ScaleModels()
        {
            float scale = _inverseScale * _objectScale;
            for (int i = 0; i < _vehicleCount; i++)
            {
                if (_models.Length <= i || !_models[i]) continue;
                _models[i].localScale = _modelSources[i].transform.localScale * scale;
                _centreOffsets[i] = _centres[i] * scale;
                if (_held != null && _held.Length > i) _held[i] = false;
                if (!_placed[i]) continue;
                Park(i);
                if (_labels[i]) PlaceLabel(i);
            }
            for (int i = 0; i < _weaponPoolCount; i++) _weaponPool[i].localScale = WeaponPrefab(_weaponPoolModels[i]).transform.localScale * scale;
            ScaleLines();
        }

        #endregion // LOADING

        #region WALKING AWAY

        /// <summary>
        /// Asleep, the player hides everything, pauses, and stops its Update. It keeps what's loaded, so waking only has to
        /// show it again. The controls then play it from the right time.
        /// </summary>
        /// <remarks>Called by TV_PlaybackControls.</remarks>
        internal void _SetAwake(bool awake)
        {
            if (_awake == awake) return;
            _awake = awake;
            SetTracersAwake(awake);
            SetDecoysAwake(awake);
            if (_live) WatchLive(awake);
            if (awake)
            {
                _pair = -1;
                if (_isLoaded) ApplyTime();
                UpdateEnabled();
                return;
            }

            SetPlaying(false);
            enabled = false;
            int modelCount = _models.Length;
            for (int i = 0; i < modelCount; i++)
                SetVisible(i, false);
            int explosionCount = _explosions.Length;
            for (int i = 0; i < explosionCount; i++)
                SetExplosionActive(i, false);
            HideLinks();
            HideRibbons();
            HideWeapons();
            ClearKillFeed();
        }

        #endregion // WALKING AWAY

        #region CLOCK

        private void SetPlaying(bool playing)
        {
            _isPlaying = playing && _isLoaded;
            UpdateEnabled();
            UpdateTracerSpeed();
        }

        /// <summary>
        /// Update runs while playing, while getting missiles and bullets ready, or while paused with labels to turn or aircraft the
        /// shaders place, which follow the table.
        /// </summary>
        private void UpdateEnabled()
        {
            if (_awake && (_live || _isPlaying || _preparing || _ribbonSlot >= 0 || _weaponTrailWanted >= 0 || (_isLoaded && (FacesViewer() || _placing)))) enabled = true;
        }

        private void Play_Internal()
        {
            if (!_isLoaded || (_live && _liveFollowing)) return;
            if (_speed > 0f && _time >= _trimEnd) Seek_Internal(_trimStart);
            else if (_speed < 0f && _time <= _trimStart) Seek_Internal(_trimEnd);
            SetPlaying(true);
        }

        private void Seek_Internal(float time)
        {
            if (!_isLoaded) return;
            if (_live)
            {
                if (time >= LiveTime() - _LIVE_SNAP)
                {
                    GoLive_Internal();
                    return;
                }
                _liveFollowing = false;
            }
            if (_zoomed)
            {
                _focusPair = -1; // The view starts again where it should be.
                _pair = -1;
            }
            time = Mathf.Clamp(time, _trimStart, _trimEnd);
            if (Mathf.Abs(time - _time) > _LONG_SEEK) _ribbonWait = _RIBBON_WAIT;
            _time = time;
            _tracersStale = true;
            _decoysStale = true;
            ApplyTime();
        }

        private void SetTrim_Internal(float start, float end)
        {
            if (!_isLoaded || _live) return;
            _trimStart = Mathf.Clamp(start, 0f, _duration);
            _trimEnd = Mathf.Clamp(end, _trimStart, _duration);
            if (_time < _trimStart || _time > _trimEnd) Seek_Internal(_time);
        }

        private void SetSpeed_Internal(float speed)
        {
            if (_live && _liveFollowing && speed != 1f) _liveFollowing = false; // Faster catches up again at once.
            speed = Mathf.Abs(speed) < _LEAST_SPEED ? 0f : Mathf.Clamp(speed, -_MAX_SPEED, _MAX_SPEED);
            bool turned = speed < 0f != _speed < 0f;
            _speed = speed;
            if (turned)
            {
                // The bullets in the air fly the other way.
                _tracersStale = true;
                _decoysStale = true;
                if (_isLoaded && _awake)
                {
                    ApplyTracers();
                    ApplyDecoys();
                }
            }
            UpdateTracerSpeed();
        }

        #endregion // CLOCK

        #region MOVING

        /// <summary>Moves every model and label to where it was at the clock's time.</summary>
        private void ApplyTime()
        {
            if (!_awake) return;

            // Playing moves forward at most a pair per Update. Anything further, or back, searches.
            int lastPair = _frameCount > 1 ? _frameCount - 2 : 0;
            int pair = _pair;
            if (pair < 0 || _time < _frameTimes[pair] || (pair + 2 <= lastPair && _frameTimes[pair + 2] <= _time)) pair = FindPair(lastPair);
            else if (pair < lastPair && _frameTimes[pair + 1] <= _time) pair++;

            if (pair != _pair) SetPair(pair);
            float s = _pairLength > 0f ? Mathf.Clamp01((_time - _pairStart) / _pairLength) : 0f;
            float s2 = s * s;
            Vector3 powers = new Vector3(s, s2, s2 * s);
            if (_zoomed) SetShift(_focusCurve.MultiplyPoint3x4(powers));
            if (_placing) VRCShader.SetGlobalVector(_powersId, new Vector4(s, s2, s2 * s, 1f));
            UpdateCut();
            if (_ribbonRoot) _ribbonMaterial.SetFloat(_ribbonNowId, _time);
            ApplyEvents();
            ApplyDeaths();
            ApplyTracers();
            ApplyDecoys();
            ApplyWeapons();

            bool hasLabels = labelPrefab && ShowsLabels();
            bool hasLinks = ShowsLinks();
            if (hasLinks)
            {
                // All of them when it's paused, since it's where it'll stay.
                bool found = UpdateNextBandit();
                while (found && !_isPlaying) found = UpdateNextBandit();
            }
            Quaternion labelRotation = hasLabels || hasLinks ? Quaternion.Inverse(_mapRoot.rotation) * LabelRotation() : Quaternion.identity;
            float labelRise = _inverseScale * _objectScale * _LABEL_RISE;
            // Labels of vehicles that stand still only move when they turn, or come back.
            bool placeLabels = hasLabels && (!_labelsWereShown || !labelRotation.Equals(_labelRotationWas));
            _labelRotationWas = labelRotation;
            _labelsWereShown = hasLabels;

            for (int i = 0; i < _vehicleCount; i++)
            {
                float alpha = _planeAlpha[i];
                bool visible = _onMap[i] && _present[i] && alpha > 0f;
                if (_placed[i])
                {
                    // The shaders move it, and fade and hide it at the view's edge. Links need to know that here.
                    if (hasLinks && visible)
                    {
                        Vector3 place = _curves[i].MultiplyPoint3x4(powers);
                        visible = IsOverTable(place) && EdgeShare(place) > 0f;
                        _places[i] = place;
                    }
                    if (_visible[i] != visible) SetVisible(i, visible);
                    if (visible && _modelAlpha[i] != alpha) SetModelAlpha(i, alpha);
                    continue;
                }
                Vector3 position = visible ? _curves[i].MultiplyPoint3x4(powers) : Vector3.zero;
                float edge = 1f;
                if (visible)
                {
                    visible = IsOverTable(position);
                    edge = EdgeShare(position);
                    alpha *= edge;
                    if (edge <= 0f) visible = false;
                }
                if (_visible[i] != visible) SetVisible(i, visible);
                if (!visible) continue;
                if (_modelAlpha[i] != alpha) SetModelAlpha(i, alpha);

                bool held = _held[i];
                if (!held)
                {
                    Quaternion rotation = Quaternion.Slerp(_q0[i], _q1[i], s);
                    _models[i].SetLocalPositionAndRotation(position - rotation * _centreOffsets[i], rotation);
                    _held[i] = _still[i];
                }

                if (hasLinks) _places[i] = position;
                if (!hasLabels) continue;
                if (_labelEdges[i] != edge) SetLabelEdge(i, edge);
                if (held && !placeLabels) continue;
                _labels[i].SetLocalPositionAndRotation(position + new Vector3(0f, Mathf.Max(labelHeight, _halfSpans[i] * labelRise), 0f), labelRotation);
            }
            if (hasLinks) PlaceLinks(labelRotation);
            if (!hasLabels || !_isPlaying) return;
            _labelWait -= Time.deltaTime;
            if (_labelWait <= 0f) UpdateNextLabel();
        }

        /// <summary>The last frame at or before the clock, as the first frame of a pair.</summary>
        private int FindPair(int lastPair)
        {
            int low = 0;
            int high = lastPair;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (_frameTimes[middle] <= _time) low = middle;
                else high = middle - 1;
            }
            return low;
        }

        /// <summary>Works out each vehicle's curve between two frames, so each Update only evaluates it.</summary>
        private void SetPair(int pair)
        {
            _pair = pair;
            if (_fitSlots) WantFit();
            int last = _frameCount - 1;
            int before = pair > 0 ? pair - 1 : 0;
            int next = pair < last ? pair + 1 : last;
            int after = next < last ? next + 1 : last;

            float t0 = _frameTimes[pair];
            float t1 = _frameTimes[next];
            _pairStart = t0;
            _pairLength = t1 - t0;

            // Catmull-Rom tangents, in units per pair, from the frames on either side.
            float spanIn = t1 - _frameTimes[before];
            float spanOut = _frameTimes[after] - t0;
            float a = spanIn > 0f ? _pairLength / spanIn : 0f;
            float b = spanOut > 0f ? _pairLength / spanOut : 0f;

            // The Hermite curve with tangents m0 = a (p1 - before) and m1 = b (after - p0), regrouped by powers of s, is the
            // same weighting of the four points for every vehicle. So it's one basis matrix per pair, scaled down to the
            // table, and each vehicle's curve is its points times it. Its columns weigh (before, p0, p1, after) for s, s², s³
            // and the constant.
            float k = _inverseScale;
            Matrix4x4 basis = new Matrix4x4(
                new Vector4(-a * k, 0f, a * k, 0f),
                new Vector4(2f * a * k, (b - 3f) * k, (3f - 2f * a) * k, -b * k),
                new Vector4(-a * k, (2f - b) * k, (a - 2f) * k, b * k),
                new Vector4(0f, k, 0f, 0f));

            int n = _vehicleCount;
            int rowBefore = before * n;
            int row0 = pair * n;
            int row1 = next * n;
            int rowAfter = after * n;
            Vector3 centre = _worldCentre;
            Vector3 centreBefore = centre;
            Vector3 centre0 = centre;
            Vector3 centre1 = centre;
            Vector3 centreAfter = centre;
            if (_zoomed)
            {
                SetFocus(pair, before, next, after);
                centreBefore = _focusBefore;
                centre0 = _focus0;
                centre1 = _focus1;
                centreAfter = _focusAfter;
                _focusCurve = new Matrix4x4(centreBefore - centre, centre0 - centre, centre1 - centre, centreAfter - centre) * basis;
            }
            bool zoomed = _zoomed;
            for (int i = 0; i < n; i++)
            {
                Vector3 w0 = _positions[row0 + i];
                Vector3 w1 = _positions[row1 + i];
                Vector3 wBefore = _positions[rowBefore + i];
                Vector3 wAfter = _positions[rowAfter + i];
                Quaternion q0 = _rotations[row0 + i];
                Quaternion q1 = _rotations[row1 + i];
                // Relative to what's in the table's middle, so the matrices only scale. MultiplyPoint3x4 ignores their bottom row.
                Vector3 p0 = w0 - centre0;
                Vector3 p1 = w1 - centre1;
                bool still = !zoomed && w0.Equals(w1) && w0.Equals(wBefore) && w0.Equals(wAfter) && q0.Equals(q1);
                if (still)
                {
                    // Only the place: the other columns would come out as rounding errors, which would move it a little.
                    Matrix4x4 was = _curves[i];
                    Matrix4x4 place = new Matrix4x4(Vector4.zero, Vector4.zero, Vector4.zero, new Vector4(p0.x * k, p0.y * k, p0.z * k, 0f));
                    _held[i] = _held[i] && was.m03 == place.m03 && was.m13 == place.m13 && was.m23 == place.m23 && q0.Equals(_q0[i]);
                    _curves[i] = place;
                }
                else
                {
                    _held[i] = false;
                    _curves[i] = new Matrix4x4(wBefore - centreBefore, p0, p1, wAfter - centreAfter) * basis;
                }
                _still[i] = still;
                _q0[i] = q0;
                _q1[i] = q1;
                _onMap[i] = _mapBounds.Contains(p0) || _mapBounds.Contains(p1);
            }
            UploadPair(pair, next);
            ChooseRibbons();
        }

        private void SetVisible(int index, bool visible)
        {
            if (_visible[index] == visible) return;
            _visible[index] = visible;
            if (visible) _held[index] = false; // Its label may have missed a turn.
            _models[index].gameObject.SetActive(visible);
            if (!_labels[index]) return;
            visible = visible && ShowsLabels();
            if (visible && _labelPairs[index] == _UNWRITTEN) SetLabelText(index);
            _labels[index].gameObject.SetActive(visible);
        }

        #endregion // MOVING

        #region LABELS

        /// <summary>
        /// One rotation for every label: upright, facing away from the viewer's head so the text reads the right way round.
        /// The labels are close together next to the table, so the map root stands in for each label's own position.
        /// </summary>
        private Quaternion LabelRotation()
        {
            if (!Utilities.IsValid(_localPlayer)) return _mapRoot.rotation;
            Vector3 away = _mapRoot.position - _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
            away.y = 0f;
            return away.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(away) : _mapRoot.rotation;
        }

        /// <summary>Turns the labels towards the viewer while paused, when the models stay put.</summary>
        private void FaceLabels()
        {
            Quaternion rotation = LabelRotation();
            for (int i = 0; i < _vehicleCount; i++)
            {
                if (_visible[i] && !_placed[i]) _labels[i].rotation = rotation;
                if (_linkShown[i]) _linkLabels[i].rotation = rotation;
            }
        }

        #endregion // LABELS
    }
}
