
using TMPro;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// The recording's events as the clock passes them: pilots change the labels, a vehicle whose object turned off is
    /// hidden until it turns back on, and kills show in a feed for a few seconds. Events are in time order, so playing
    /// walks forward through them, and going back starts over from the beginning.
    /// </remarks>
    public partial class TV_Player
    {
        #region EVENTS

        private const int _EVENT_PILOT = 0;
        private const int _EVENT_TAKEOFF = 2;
        private const int _EVENT_LANDING = 3;
        private const int _EVENT_LEFT = 4;
        private const float _FEED_SECONDS = 6f; // How long a kill stays in the feed.
        private const int _FEED_LINES = 4;

        private int[] _eventOthers;
        private string[] _eventTexts;

        private int _eventCursor; // Events before it have been applied.
        private float _eventTime;
        private bool _eventsStale;
        private bool _pilotsStale; // Someone's pilot may not be the one on their label.
        private string[] _currentPilots = new string[0];
        private string[] _labelPilots = new string[0]; // The pilot each label shows, so a text is only set when it changes.
        private bool[] _present = new bool[0];
        private int _feedFirst = -1; // The feed's window last time, to rebuild its text only when it changes.
        private int _feedLast = -1;
        private string _feed = "";

        private void PrepareEvents()
        {
            if (_present.Length < _vehicleCount)
            {
                _present = new bool[_vehicleCount];
                _currentPilots = new string[_vehicleCount];
                _labelPilots = new string[_vehicleCount];
            }
            for (int i = 0; i < _vehicleCount; i++)
            {
                _present[i] = true;
                _currentPilots[i] = _pilots[i];
            }
            _eventsStale = true;
            _feedFirst = -1;
            _feedLast = -1;
        }

        /// <summary>Brings pilots, presence and the kill feed up to the clock.</summary>
        private void ApplyEvents()
        {
            if (_eventsStale || _time < _eventTime)
            {
                for (int i = 0; i < _vehicleCount; i++)
                {
                    _present[i] = true;
                    _currentPilots[i] = _pilots[i];
                }
                _eventCursor = 0;
                _eventsStale = false;
                _pilotsStale = true;
            }

            while (_eventCursor < _eventCount && _eventTimes[_eventCursor] <= _time)
            {
                ApplyEvent(_eventCursor);
                _eventCursor++;
            }
            _eventTime = _time;

            // A label whose pilot changed is written again when its turn comes.
            if (_pilotsStale) ApplyPilots();

            if (killFeedText) UpdateKillFeed();
        }

        private void ApplyPilots()
        {
            _pilotsStale = false;
            for (int i = 0; i < _vehicleCount; i++)
            {
                if (_labelPilots[i] == _currentPilots[i] || _labelPairs.Length <= i) continue;
                _labelPairs[i] = _UNWRITTEN;
                if (_visible[i] && ShowsLabels()) SetLabelText(i);
            }
        }

        private void ApplyEvent(int e)
        {
            int vehicle = _eventVehicles[e];
            if (vehicle < 0 || vehicle >= _vehicleCount) return;

            int kind = _eventKinds[e];
            if (kind == _EVENT_PILOT)
            {
                _currentPilots[vehicle] = _eventTexts[e];
                _pilotsStale = true;
            }
            else if (kind == _EVENT_LEFT) _present[vehicle] = false;
            else if (kind == _EVENT_RETURNED) _present[vehicle] = true;
        }

        /// <summary>The kills of the last few seconds, newest last. The text is only rebuilt when that changes.</summary>
        private void UpdateKillFeed()
        {
            int first = _eventCursor;
            int lines = 0;
            while (first > 0 && _eventTimes[first - 1] > _time - _FEED_SECONDS && lines < _FEED_LINES)
            {
                first--;
                if (_eventKinds[first] == _EVENT_DESTROYED) lines++;
            }
            if (first == _feedFirst && _eventCursor == _feedLast) return;
            _feedFirst = first;
            _feedLast = _eventCursor;

            string feed = "";
            for (int e = first; e < _eventCursor; e++)
            {
                if (_eventKinds[e] != _EVENT_DESTROYED) continue;
                if (feed != "") feed += "\n";
                feed += KillLine(e);
            }
            if (feed == _feed) return;
            _feed = feed;
            killFeedText.text = feed;
        }

        private void ClearKillFeed()
        {
            if (!killFeedText) return;
            _feed = "";
            killFeedText.text = "";
            _feedFirst = -1; // So it's written again when there's something to show.
            _feedLast = -1;
        }

        private string KillLine(int e)
        {
            int vehicle = _eventVehicles[e];
            string victim = vehicle >= 0 && vehicle < _vehicleCount ? _callsigns[vehicle] : "?";
            int other = _eventOthers[e];
            string killerPilot = _eventTexts[e];
            string killer = other >= 0 && other < _vehicleCount ? _callsigns[other] : "";
            if (killerPilot != "") killer = killer == "" ? killerPilot : killer + " (" + killerPilot + ")";
            return killer == "" ? victim + " was destroyed" : killer + " shot down " + victim;
        }

        /// <summary>The first kill after a time, or -1.</summary>
        private float NextKillTime_Internal(float after)
        {
            for (int e = 0; e < _eventCount; e++)
                if (_eventKinds[e] == _EVENT_DESTROYED && _eventTimes[e] > after) return _eventTimes[e];
            return -1f;
        }

        /// <summary>The last kill before a time, or -1.</summary>
        private float PreviousKillTime_Internal(float before)
        {
            for (int e = _eventCount - 1; e >= 0; e--)
                if (_eventKinds[e] == _EVENT_DESTROYED && _eventTimes[e] < before && _eventTimes[e] >= 0f) return _eventTimes[e];
            return -1f;
        }

        #endregion // EVENTS
    }
}
