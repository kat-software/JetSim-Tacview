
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
        [SerializeField, HideInInspector, FindObjectsOfType] private TV_VehicleRecorder[] vehicleRecorders;

        // The table model for each vehicle type, worked out at build time.
        [SerializeField, HideInInspector] private string[] modelTypes;
        [SerializeField, HideInInspector] private GameObject[] modelPrefabs;

#if !COMPILER_UDONSHARP
        [RunOnBuild(1001)] // After field automation
        private void RunOnBuild()
        {
            var types = new string[vehicleRecorders.Length];
            var prefabs = new GameObject[vehicleRecorders.Length];
            int count = 0;
            foreach (TV_VehicleRecorder vehicle in vehicleRecorders)
            {
                if (!vehicle.TableModel) continue;
                int existing = System.Array.IndexOf(types, vehicle.VehicleType, 0, count);
                if (existing < 0)
                {
                    types[count] = vehicle.VehicleType;
                    prefabs[count] = vehicle.TableModel;
                    count++;
                }
                else if (prefabs[existing] != vehicle.TableModel)
                {
                    Debug.LogWarning($"[Tacview] {vehicle.name} has a different table model from another {vehicle.VehicleType}. The table shows {prefabs[existing].name} for both.", vehicle);
                }
            }

            modelTypes = new string[count];
            modelPrefabs = new GameObject[count];
            System.Array.Copy(types, modelTypes, count);
            System.Array.Copy(prefabs, modelPrefabs, count);

            if (!fallbackModel) Debug.LogError("[Tacview] The player needs a fallback model for vehicles without a table model.", this);
        }
#endif

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [SerializeField] private TV_Table table;
        [Tooltip("The model shown for vehicles without a table model, in map root units.")]
        [SerializeField] private GameObject fallbackModel;
        [Tooltip("Shown above each model with its callsign and pilot. Needs a TextMeshPro in it. Leave it empty for no labels.")]
        [SerializeField] private GameObject labelPrefab;
        [Tooltip("How far above its model a label sits, in map root units.")]
        [SerializeField] private float labelHeight = 0.02f;

        private const float _MIN_SPEED = 0.25f;
        private const float _MAX_SPEED = 8f;

        private VRCPlayerApi _localPlayer;

        private bool _isLoaded;
        private bool _isPlaying;
        private float _time;
        private float _duration;
        private float _speed = 1f;

        private int _vehicleCount;
        private int _frameCount;
        private float[] _frameTimes;
        private Vector3[] _positions; // [frame * _vehicleCount + vehicle], in world space without the origin offset.
        private Quaternion[] _rotations;
        private string[] _vehicleTypes;
        private string[] _callsigns;
        private string[] _pilots;

        // The table, read once per load so moving a model doesn't call into another behaviour.
        private Transform _mapRoot;
        private Vector3 _worldCentre;
        private float _inverseScale;
        private Vector2 _mapHalfSize;

        // One model and label per vehicle slot, kept between recordings. A slot's model is replaced when its prefab changes.
        private Transform[] _models = new Transform[0];
        private GameObject[] _modelSources = new GameObject[0];
        private Transform[] _labels = new Transform[0];
        private TextMeshPro[] _labelTexts = new TextMeshPro[0];
        private bool[] _visible = new bool[0];

        // The frame pair the clock is between, with each vehicle's curve through it in map root space.
        private int _pair = -1;
        private float _pairStart;
        private float _pairLength;
        private Vector3[] _p0;
        private Vector3[] _p1;
        private Vector3[] _m0; // Tangents, scaled to the pair's length.
        private Vector3[] _m1;
        private Quaternion[] _q0;
        private Quaternion[] _q1;

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

        private void OnValidate()
        {
            labelHeight = Mathf.Max(labelHeight, 0f);
        }

        #endregion // FIELD VALIDATION

        ////////////////

        #region UNITY

        private void Start()
        {
            _localPlayer = Networking.LocalPlayer;
            UpdateEnabled();
        }

        private void Update()
        {
            if (_isPlaying)
            {
                _time += Time.deltaTime * _speed;
                if (_time >= _duration)
                {
                    _time = _duration;
                    SetPlaying(false);
                }

                ApplyTime();
            }
            else if (_isLoaded && labelPrefab)
            {
                FaceLabels();
            }
            else
            {
                enabled = false;
            }
        }

        #endregion // UNITY

        #region LOADING

        private void LoadLastRecording_Internal()
        {
            if (!recorder_Singleton.HasRecording)
            {
                Unload_Internal();
                return;
            }

            _vehicleCount = recorder_Singleton.VehicleCount;
            _frameCount = recorder_Singleton.FrameCount;
            _frameTimes = recorder_Singleton.FrameTimes;
            _positions = recorder_Singleton.Positions;
            _rotations = recorder_Singleton.Rotations;
            _vehicleTypes = recorder_Singleton.VehicleNames;
            _callsigns = recorder_Singleton.VehicleCallsigns;
            _pilots = recorder_Singleton.VehiclePilots;
            Load();
        }

        private void Load()
        {
            _mapRoot = table.MapRoot;
            _worldCentre = table.WorldCentre;
            _inverseScale = 1f / table.Scale;
            _mapHalfSize = table.MapHalfSize;

            _duration = _frameTimes[_frameCount - 1];
            _p0 = new Vector3[_vehicleCount];
            _p1 = new Vector3[_vehicleCount];
            _m0 = new Vector3[_vehicleCount];
            _m1 = new Vector3[_vehicleCount];
            _q0 = new Quaternion[_vehicleCount];
            _q1 = new Quaternion[_vehicleCount];
            PrepareModels();

            _isLoaded = true;
            _pair = -1;
            _time = 0f;
            SetPlaying(false);
            ApplyTime();
        }

        private void Unload_Internal()
        {
            _isLoaded = false;
            SetPlaying(false);
            _vehicleCount = 0;
            _frameCount = 0;
            for (int i = 0; i < _models.Length; i++)
                SetVisible(i, false);
        }

        /// <summary>Makes sure each vehicle slot has the right model and a label, reusing the ones from earlier recordings.</summary>
        private void PrepareModels()
        {
            if (_models.Length < _vehicleCount) GrowSlots();

            for (int i = 0; i < _models.Length; i++)
                SetVisible(i, false);

            for (int i = 0; i < _vehicleCount; i++)
            {
                GameObject prefab = ModelFor(_vehicleTypes[i]);
                if (_modelSources[i] != prefab)
                {
                    if (_models[i]) Destroy(_models[i].gameObject);
                    GameObject model = Instantiate(prefab);
                    model.name = "Replay " + i;
                    model.SetActive(false);
                    _models[i] = model.transform;
                    _modelSources[i] = prefab;
                }
                _models[i].SetParent(_mapRoot, false);

                if (!labelPrefab) continue;
                if (!_labels[i])
                {
                    GameObject label = Instantiate(labelPrefab);
                    label.name = "Replay Label " + i;
                    label.SetActive(false);
                    _labels[i] = label.transform;
                    _labelTexts[i] = label.GetComponentInChildren<TextMeshPro>(true);
                }
                _labels[i].SetParent(_mapRoot, false);
                if (_labelTexts[i]) _labelTexts[i].text = LabelText(i);
            }
        }

        private void GrowSlots()
        {
            var models = new Transform[_vehicleCount];
            var sources = new GameObject[_vehicleCount];
            var labels = new Transform[_vehicleCount];
            var labelTexts = new TextMeshPro[_vehicleCount];
            var visible = new bool[_vehicleCount];
            _models.CopyTo(models, 0);
            _modelSources.CopyTo(sources, 0);
            _labels.CopyTo(labels, 0);
            _labelTexts.CopyTo(labelTexts, 0);
            _visible.CopyTo(visible, 0);
            _models = models;
            _modelSources = sources;
            _labels = labels;
            _labelTexts = labelTexts;
            _visible = visible;
        }

        private GameObject ModelFor(string vehicleType)
        {
            int index = System.Array.IndexOf(modelTypes, vehicleType);
            return index >= 0 ? modelPrefabs[index] : fallbackModel;
        }

        private string LabelText(int vehicle)
        {
            string pilot = _pilots[vehicle];
            return string.IsNullOrEmpty(pilot) ? _callsigns[vehicle] : _callsigns[vehicle] + "\n" + pilot;
        }

        #endregion // LOADING

        #region CLOCK

        private void SetPlaying(bool playing)
        {
            _isPlaying = playing && _isLoaded;
            UpdateEnabled();
        }

        /// <summary>Update runs while playing, or while paused with labels to turn.</summary>
        private void UpdateEnabled()
        {
            if (_isPlaying || (_isLoaded && labelPrefab)) enabled = true;
        }

        private void Play_Internal()
        {
            if (!_isLoaded) return;
            if (_time >= _duration) Seek_Internal(0f);
            SetPlaying(true);
        }

        private void Seek_Internal(float time)
        {
            if (!_isLoaded) return;
            _time = Mathf.Clamp(time, 0f, _duration);
            ApplyTime();
        }

        private void SetSpeed_Internal(float speed) => _speed = Mathf.Clamp(speed, _MIN_SPEED, _MAX_SPEED);

        #endregion // CLOCK

        #region MOVING

        /// <summary>Moves every model and label to where it was at the clock's time.</summary>
        private void ApplyTime()
        {
            // Playing only moves forward, at most a frame or two per Update. Anything else searches.
            int lastPair = _frameCount > 1 ? _frameCount - 2 : 0;
            int pair = _pair;
            if (pair < 0 || _time < _frameTimes[pair]) pair = FindPair(lastPair);
            else
                while (pair < lastPair && _frameTimes[pair + 1] <= _time)
                    pair++;

            if (pair != _pair) SetPair(pair);

            float s = _pairLength > 0f ? Mathf.Clamp01((_time - _pairStart) / _pairLength) : 0f;
            float s2 = s * s;
            float s3 = s2 * s;
            float h00 = 2f * s3 - 3f * s2 + 1f;
            float h10 = s3 - 2f * s2 + s;
            float h01 = 3f * s2 - 2f * s3;
            float h11 = s3 - s2;

            bool hasLabels = labelPrefab;
            Quaternion labelRotation = hasLabels ? LabelRotation() : Quaternion.identity;
            Vector3 labelOffset = new Vector3(0f, labelHeight, 0f);

            for (int i = 0; i < _vehicleCount; i++)
            {
                if (!_visible[i]) continue;
                Vector3 position = h00 * _p0[i] + h10 * _m0[i] + h01 * _p1[i] + h11 * _m1[i];
                Transform model = _models[i];
                model.localPosition = position;
                model.localRotation = Quaternion.Slerp(_q0[i], _q1[i], s);

                if (!hasLabels) continue;
                Transform label = _labels[i];
                label.localPosition = position + labelOffset;
                label.rotation = labelRotation;
            }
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
            float scaleIn = spanIn > 0f ? _pairLength / spanIn : 0f;
            float scaleOut = spanOut > 0f ? _pairLength / spanOut : 0f;

            int n = _vehicleCount;
            for (int i = 0; i < n; i++)
            {
                Vector3 world0 = _positions[pair * n + i];
                Vector3 world1 = _positions[next * n + i];
                Vector3 p0 = (world0 - _worldCentre) * _inverseScale;
                Vector3 p1 = (world1 - _worldCentre) * _inverseScale;

                _p0[i] = p0;
                _p1[i] = p1;
                _m0[i] = (p1 - (_positions[before * n + i] - _worldCentre) * _inverseScale) * scaleIn;
                _m1[i] = ((_positions[after * n + i] - _worldCentre) * _inverseScale - p0) * scaleOut;
                _q0[i] = _rotations[pair * n + i];
                _q1[i] = _rotations[next * n + i];

                SetVisible(i, IsOnMap(world0) || IsOnMap(world1));
            }
        }

        private bool IsOnMap(Vector3 world)
        {
            float x = world.x - _worldCentre.x;
            float z = world.z - _worldCentre.z;
            return x >= -_mapHalfSize.x && x <= _mapHalfSize.x && z >= -_mapHalfSize.y && z <= _mapHalfSize.y;
        }

        private void SetVisible(int index, bool visible)
        {
            if (_visible[index] == visible) return;
            _visible[index] = visible;
            _models[index].gameObject.SetActive(visible);
            if (_labels[index]) _labels[index].gameObject.SetActive(visible);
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
                if (_visible[i])
                    _labels[i].rotation = rotation;
        }

        #endregion // LABELS
    }
}
