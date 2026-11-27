
using System;
using System.Globalization;

using UnityEngine;
using UnityEngine.UI;

using UdonSharp;
using VRRefAssist;

namespace KatSoftware.Tacview.Runtime
{
    [Singleton]
    [AddComponentMenu("/")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_Recorder : UdonSharpBehaviour
    {
        [SerializeField, HideInInspector, FindObjectsOfType] private TV_VehicleRecorder[] vehicleDescriptors;
        [SerializeField, HideInInspector] private Rigidbody[] vehicleRigids;

        [RunOnBuild(1001)] // After field automation
        private void RunOnBuild()
        {
            vehicleRigids = new Rigidbody[vehicleDescriptors.Length];
            for (int i = 0; i < vehicleDescriptors.Length; i++)
            {
                vehicleRigids[i] = vehicleDescriptors[i].GetComponentInChildren<Rigidbody>();
            }
        }
        

        [Header("Settings")]
        [SerializeField] private float framesPerSecond = 4f;

        [Header("World")]
        [Tooltip("Latitude of the world origin in degrees. Positive is north.")]
        [SerializeField] private double referenceLatitude;
        [Tooltip("Longitude of the world origin in degrees. Positive is east.")]
        [SerializeField] private double referenceLongitude;
        [Tooltip("World height of sea level in meters. Match this to SeaLevel on your SaccAirVehicles.")]
        [SerializeField] private float seaLevel = -10f;

        [Header("Output")]
        public string outputData;
        
        public string inputData;

        [ContextMenu("UnBase64ThatShi")]
        private void UnBase64ThatShi()
        {
            byte[] bytes = Convert.FromBase64String(inputData);
            outputData = System.Text.Encoding.UTF8.GetString(bytes);
        }


        private float _secondsPerFrame;
        private float _recordingTimer;
        private bool _isRecording;
        private const char _NEWLINE = '\n';
        private DateTime _recordingStartTime;
        
        private ulong _objectIdCounter;

        public ulong NewObjectId
        {
            get
            {
                _objectIdCounter++;
                return _objectIdCounter;
            }
        }

        
        private void Start()
        {
            SendCustomEventDelayedFrames(nameof(_Initialize), 1);
        }
        
        public void _Initialize()
        {
            _secondsPerFrame = 1f / framesPerSecond;
            
            foreach (TV_VehicleRecorder descriptor in vehicleDescriptors)
            {
                descriptor.SetObjectId(NewObjectId);
            }
        }


        private void Update()
        {
            if (!_isRecording) return;
            
            _recordingTimer += Time.deltaTime;
            if (_recordingTimer < _secondsPerFrame) return;
            _recordingTimer -= _secondsPerFrame;

            WriteTimeFrame();

            int count = vehicleDescriptors.Length;
            for (int i = 0; i < count; i++)
            {
                var descriptor = vehicleDescriptors[i];
                outputData += descriptor.ObjectId + "," + CaptureData(vehicleRigids[i]) + "," + descriptor.GetTrueAirSpeedString() + _NEWLINE;
            }
        }

        public bool IsRecording => _isRecording;

        public void StartNewRecording()
        {
            _isRecording = true;
            _recordingTimer = 0;
            _lastTimeStamp = "";

            _recordingStartTime = DateTime.UtcNow;

            float phi = (float)referenceLatitude * Mathf.Deg2Rad;
            _metersPerDegreeLatitude = 111132.92d - 559.82d * Mathf.Cos(2f * phi) + 1.175d * Mathf.Cos(4f * phi);

            string startTime = _recordingStartTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

            outputData = "FileType=text/acmi/tacview" + _NEWLINE;
            outputData += "FileVersion=2.2" + _NEWLINE;
            outputData += "0,DataSource=SaccFlight in Unity Editor" + _NEWLINE;
            outputData += "0,DataRecorder=JetSim Tacview" + _NEWLINE;
            outputData += "0,ReferenceTime=" + startTime + _NEWLINE;
            outputData += "0,RecordingTime=" + startTime + _NEWLINE;
            outputData += "0,ReferenceLongitude=" + TV_Utils.Format(referenceLongitude, "0.########") + _NEWLINE;
            outputData += "0,ReferenceLatitude=" + TV_Utils.Format(referenceLatitude, "0.########") + _NEWLINE;

            WriteTimeFrame();

            int count = vehicleDescriptors.Length;
            for (int i = 0; i < count; i++)
            {
                var descriptor = vehicleDescriptors[i];
                outputData += descriptor.ObjectId + "," + CaptureData(vehicleRigids[i]) + "," + descriptor.VehicleType + "," + descriptor.ObjectType + "," + descriptor.Color + "," + descriptor.Callsign + "," + descriptor.PilotName + _NEWLINE;
            }
        }

        public void StopRecording()
        {
            _isRecording = false;
            
            
        }

        [SerializeField] private InputField inputField;
        public void ExportRecording()
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(outputData);
            inputField.text = Convert.ToBase64String(bytes);
        }

        private readonly Quaternion _vehicleRotationCorrection = Quaternion.Euler(0f, 180f, 0f);
        
        /// <summary>The flat world transform of a vehicle: Longitude|Latitude|Altitude|Roll|Pitch|Yaw|U|V|Heading</summary>
        private string CaptureData(Rigidbody rb)
        {
            Project(rb.position);

            Vector3 angles = (rb.rotation * _vehicleRotationCorrection).eulerAngles;
            float roll = angles.z;
            float pitch = angles.x;
            float heading = angles.y; // Relative to the north of the flat world.
            float yaw = Mathf.Repeat(heading + _convergence, 360f); // Relative to true north on the globe.

            return "T=" + _projectedPosition
                + "|" + TV_Utils.Format(roll, "0.##")
                + "|" + TV_Utils.Format(pitch, "0.##")
                + "|" + TV_Utils.Format(yaw, "0.##")
                + "|" + _projectedNativePosition
                + "|" + TV_Utils.Format(heading, "0.##");
        }

        /// <summary>The flat world transform of an object without rotation, like a bullet: Longitude|Latitude|Altitude|U|V</summary>
        public string CaptureSimpleTransform(Vector3 worldPosition)
        {
            Project(worldPosition);
            return "T=" + _projectedPosition + "|" + _projectedNativePosition;
        }

        private double _metersPerDegreeLatitude;
        private string _projectedPosition; // Longitude|Latitude|Altitude
        private string _projectedNativePosition; // U|V
        private float _convergence; // How far flat world north is rotated clockwise from true north at the projected position, in degrees.

        /// <summary>
        /// Places a flat world position on Tacview's globe. North is -Z and east is -X.
        /// Longitude and latitude are offsets from the reference point in the header.
        /// </summary>
        /// <remarks>
        /// One degree of longitude gets shorter away from the equator, so its length is taken at the latitude of the position.
        /// That keeps distances on the globe equal to the ones in the world.
        /// https://en.wikipedia.org/wiki/Geographic_coordinate_system#Length_of_a_degree
        /// </remarks>
        private void Project(Vector3 p)
        {
            float east = -p.x;
            float north = -p.z;

            double latitude = north / _metersPerDegreeLatitude;

            float phi = (float)(referenceLatitude + latitude) * Mathf.Deg2Rad;
            double metersPerDegreeLongitude = 111412.84d * Mathf.Cos(phi) - 93.5d * Mathf.Cos(3f * phi) + 0.118d * Mathf.Cos(5f * phi);
            double longitude = east / metersPerDegreeLongitude;

            _convergence = (float)longitude * Mathf.Sin(phi);

            _projectedPosition = TV_Utils.Format(longitude, "0.########")
                + "|" + TV_Utils.Format(latitude, "0.########")
                + "|" + TV_Utils.Format(p.y - seaLevel, "0.##");
            _projectedNativePosition = TV_Utils.Format(east, "0.##") + "|" + TV_Utils.Format(north, "0.##");
        }

        private string _lastTimeStamp = "";

        /// <summary>Starts a new time frame, unless the file is already on the current one.</summary>
        private void WriteTimeFrame()
        {
            string timeStamp = "#" + TV_Utils.Format((DateTime.UtcNow - _recordingStartTime).TotalSeconds, "0.##") + _NEWLINE;
            if (timeStamp == _lastTimeStamp) return;
            _lastTimeStamp = timeStamp;

            outputData += timeStamp;
        }

        public void AddEntry(string entry)
        {
            if (!_isRecording) return;

            WriteTimeFrame();
            outputData += entry + _NEWLINE;
        }
    }
}
