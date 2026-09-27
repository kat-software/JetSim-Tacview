
using System;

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

            outputData += CaptureTime();

            int count = vehicleDescriptors.Length;
            for (int i = 0; i < count; i++)
            {
                var descriptor = vehicleDescriptors[i];
                outputData += descriptor.ObjectId + "," + CaptureData(vehicleRigids[i]) + "," + descriptor.GetTrueAirSpeedString() + _NEWLINE;
            }
        }

        public void StartNewRecording()
        {
            _isRecording = true;
            _recordingTimer = 0;
            
            _recordingStartTime = DateTime.UtcNow;
            
            outputData = "FileType=text/acmi/tacview" + _NEWLINE;
            outputData += "FileVersion=2.2" + _NEWLINE;
            outputData += "0,DataSource=SaccFlight in Unity Editor" + _NEWLINE;
            outputData += "0,ReferenceTime=" + _recordingStartTime.ToString("yyyy-MM-ddTHH:mm:ssZ") + _NEWLINE;
            
            outputData += CaptureTime();
            
            int count = vehicleDescriptors.Length;
            for (int i = 0; i < count; i++)
            {
                var descriptor = vehicleDescriptors[i];
                outputData += descriptor.ObjectId + "," + CaptureData(vehicleRigids[i]) + "," + descriptor.VehicleType + "," + descriptor.Color + "," + descriptor.Callsign + _NEWLINE;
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
        
        private string CaptureData(Rigidbody rb)
        {
            Vector3 pos = rb.position;

            GetLongLat(pos, out double latitude, out double longitude);

            Vector3 angles = (rb.rotation * _vehicleRotationCorrection).eulerAngles;
            float roll = angles.z;
            float pitch = angles.x;
            float yaw = angles.y;
            
            return $"T={longitude:0.########}|{latitude:0.########}|{pos.y:0.##}|{roll:0.##}|{pitch:0.##}|{yaw:0.##}";
        }

        private string CaptureTime()
        {
            return "#" + (DateTime.UtcNow - _recordingStartTime).TotalSeconds.ToString("0.##") + _NEWLINE;
        }
        
        public static void GetLongLat(Vector3 p, out double latitude, out double longitude)
        {
            // https://stackoverflow.com/questions/15965166/what-are-the-lengths-of-location-coordinates-latitude-and-longitude
            const double metersPerDegree = 110574.3d;
            latitude = -p.z / metersPerDegree;
            longitude = -p.x / metersPerDegree;
        }

        private string _lastTimeStamp = "";
        public void AddEntry(string entry)
        {
            if (!_isRecording) return;
            string timeStamp = CaptureTime();
            
            if (timeStamp != _lastTimeStamp)
                outputData += timeStamp;
            _lastTimeStamp = timeStamp;
            
            outputData += entry + _NEWLINE;
        }
    }
}
