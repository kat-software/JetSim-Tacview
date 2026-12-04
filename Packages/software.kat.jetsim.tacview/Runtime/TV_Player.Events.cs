
using TMPro;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// The recording's events as the clock passes them: pilots change the labels, a vehicle whose object turned off is
    /// hidden until it turns back on, and kills show in a feed for a few seconds. Events are in time order, so playing
    /// walks forward through the ones that change something, and going back undoes them.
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
        private const int _FEED_STEPS = 8; // Events the feed steps past before it searches.

        private int[] _eventOthers;
        private string[] _eventTexts;

        // The pilots, and the vehicles that left or returned, with what each was before.
        private int _stateCount;
        private int[] _stateEvents = new int[0];
        private string[] _pilotsBefore = new string[0];
        private bool[] _presentBefore = new bool[0];
        private int _stateCursor; // Those before it have been applied.

        private int _eventCursor; // The events before it are past, for the feed.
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
            ResetEventStates();
            _stateCount = 0;
            for (int e = 0; e < _eventCount; e++)
            {
                int kind = _eventKinds[e];
                if (kind != _EVENT_PILOT && kind != _EVENT_LEFT && kind != _EVENT_RETURNED) continue;
                int vehicle = _eventVehicles[e];
                if (vehicle < 0 || vehicle >= _vehicleCount) continue;
                if (_stateCount == _stateEvents.Length) GrowStates();
                _stateEvents[_stateCount] = e;
                _pilotsBefore[_stateCount] = _currentPilots[vehicle];
                _presentBefore[_stateCount] = _present[vehicle];
                _stateCount++;
                ApplyEvent(e);
            }
            ResetEventStates();
            _eventsStale = true;
            _eventCursor = 0;
            _feedFirst = -1;
            _feedLast = -1;
        }

        private void ResetEventStates()
        {
            for (int i = 0; i < _vehicleCount; i++)
            {
                _present[i] = true;
                _currentPilots[i] = _pilots[i];
            }
            _stateCursor = 0;
            _pilotsStale = true;
        }

        private void GrowStates()
        {
            int capacity = Mathf.Max(16, _stateCount * 2);
            var events = new int[capacity];
            var pilots = new string[capacity];
            var present = new bool[capacity];
            _stateEvents.CopyTo(events, 0);
            _pilotsBefore.CopyTo(pilots, 0);
            _presentBefore.CopyTo(present, 0);
            _stateEvents = events;
            _pilotsBefore = pilots;
            _presentBefore = present;
        }

        /// <summary>Brings pilots, presence and the kill feed up to the clock.</summary>
        private void ApplyEvents()
        {
            float time = _time;
            if (_eventsStale)
            {
                ResetEventStates();
                _eventsStale = false;
            }
            else if (time < _eventTime)
            {
                while (_stateCursor > 0 && _eventTimes[_stateEvents[_stateCursor - 1]] > time) UndoState(--_stateCursor);
            }
            while (_stateCursor < _stateCount && _eventTimes[_stateEvents[_stateCursor]] <= time) ApplyEvent(_stateEvents[_stateCursor++]);
            _eventTime = time;

            // A label whose pilot changed is written again when its turn comes.
            if (_pilotsStale) ApplyPilots();

            if (!killFeedText) return;
            FindEvent(time);
            UpdateKillFeed();
        }

        private void UndoState(int state)
        {
            int e = _stateEvents[state];
            int vehicle = _eventVehicles[e];
            _present[vehicle] = _presentBefore[state];
            if (_eventKinds[e] != _EVENT_PILOT) return;
            _currentPilots[vehicle] = _pilotsBefore[state];
            _pilotsStale = true;
        }

        /// <summary>Moves the feed's cursor to the first event after a time. Further than a few events, or back, it searches.</summary>
        private void FindEvent(float time)
        {
            int cursor = _eventCursor;
            int far = cursor + _FEED_STEPS;
            if ((cursor > 0 && (cursor > _eventCount || _eventTimes[cursor - 1] > time)) || (far < _eventCount && _eventTimes[far] <= time))
            {
                int low = 0;
                int high = _eventCount;
                while (low < high)
                {
                    int middle = (low + high) / 2;
                    if (_eventTimes[middle] <= time) low = middle + 1;
                    else high = middle;
                }
                cursor = low;
            }
            else
            {
                while (cursor < _eventCount && _eventTimes[cursor] <= time) cursor++;
            }
            _eventCursor = cursor;
        }

        private void ApplyPilots()
        {
            _pilotsStale = false;
            for (int i = 0; i < _vehicleCount; i++)
            {
                if (_labelPilots[i] == _currentPilots[i] || _labelPairs.Length <= i) continue;
                _labelPairs[i] = _UNWRITTEN;
                if (_visible[i] && ShowsOwnLabel(i)) SetLabelText(i);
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
            string victim = vehicle >= 0 && vehicle < _vehicleCount ? Named(vehicle, PilotBefore(vehicle, e)) : "?";
            int other = _eventOthers[e];
            string killerPilot = _eventTexts[e];
            string killer;
            if (other >= 0 && other < _vehicleCount) killer = Named(other, killerPilot != "" ? killerPilot : PilotBefore(other, e));
            else killer = killerPilot != "" ? "<noparse>" + killerPilot + "</noparse>" : "";
            return killer == "" ? victim + " was destroyed" : killer + " shot down " + victim;
        }

        /// <summary>Who's in a vehicle, and its callsign, in its side's light colour.</summary>
        private string Named(int vehicle, string pilot)
        {
            int side = System.Array.IndexOf(_sideNames, _colorNames[vehicle]);
            string name = "<noparse>" + (string.IsNullOrEmpty(pilot) ? _callsigns[vehicle] : pilot + " (" + _callsigns[vehicle] + ")") + "</noparse>";
            return "<color=#" + (side >= 0 ? _topHex[side] : _UNKNOWN_TOP).ToString("X6") + ">" + name + "</color>";
        }

        /// <summary>Who was in a vehicle at an event.</summary>
        private string PilotBefore(int vehicle, int e)
        {
            for (int i = e - 1; i >= 0; i--)
                if (_eventVehicles[i] == vehicle && _eventKinds[i] == _EVENT_PILOT && _eventTexts[i] != "") return _eventTexts[i];
            return _pilots[vehicle];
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
