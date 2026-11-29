namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>Cuts a recording to a time range, the same way for the compact format and for trimmed exports.</summary>
public static class Trimming
{
    /// <summary>
    /// The part of a recording between two times. It keeps the frames from the last one at or before the start to the
    /// first one at or after the end, and its times start at the first kept frame. The start time moves by the same
    /// amount. Each vehicle's pilot is the pilot at that frame, and the events keep the state the range starts in.
    /// </summary>
    public static Recording Trimmed(this Recording recording, float start, float end)
    {
        Recording.Frame[] allFrames = recording.Frames;
        if (allFrames.Length == 0) return recording;

        int first = 0;
        while (first + 1 < allFrames.Length && allFrames[first + 1].Time <= start) first++;
        int last = allFrames.Length - 1;
        while (last - 1 > first && allFrames[last - 1].Time >= end) last--;
        float shift = allFrames[first].Time;
        float stop = allFrames[last].Time;

        // Weapons that fly at some point in the range, with their samples, moved like everything else.
        int[] keptTracks = Enumerable.Range(0, recording.Weapons.Length)
            .Where(t => recording.Weapons[t].End >= shift && recording.Weapons[t].Start <= stop).ToArray();
        var newIndex = new Dictionary<int, int>();
        for (int k = 0; k < keptTracks.Length; k++) newIndex[keptTracks[k]] = k;

        return new Recording
        {
            ReferenceLatitude = recording.ReferenceLatitude,
            ReferenceLongitude = recording.ReferenceLongitude,
            SeaLevel = recording.SeaLevel,
            StartUtc = recording.StartUtc.AddSeconds(shift),
            Gravity = recording.Gravity,
            RecordedBy = recording.RecordedBy,
            Title = recording.Title,
            Comments = recording.Comments,
            Source = recording.Source,
            Vehicles = recording.Vehicles.Select((v, i) => v with { Pilot = PilotAt(recording, i, shift) }).ToArray(),
            Frames = allFrames[first..(last + 1)].Select(f => f with { Time = f.Time - shift }).ToArray(),
            Bullets = recording.Bullets.Where(b => b.DeathTime >= shift && b.SpawnTime <= stop)
                .Select(b => b with { SampleTime = b.SampleTime - shift, SpawnTime = b.SpawnTime - shift, DeathTime = b.DeathTime - shift }).ToArray(),
            Hits = recording.Hits.Where(h => h.Time >= shift && h.Time <= stop).Select(h => h with { Time = h.Time - shift }).ToArray(),
            Events = EventsFrom(recording, shift, stop).Select(e => e with { Time = e.Time - shift }).ToArray(),
            Weapons = keptTracks.Select(t => recording.Weapons[t])
                .Select(w => w with { Start = w.Start - shift, End = w.End - shift, ReleaseTime = w.ReleaseTime - shift }).ToArray(),
            WeaponSamples = recording.WeaponSamples.Where(s => newIndex.ContainsKey(s.Track))
                .Select(s => s with { Time = s.Time - shift, Track = newIndex[s.Track] }).ToArray(),
        };
    }

    /// <summary>The pilot at a time: the last pilot event up to then, or the one the recording started with.</summary>
    public static string PilotAt(Recording recording, int vehicle, float time)
    {
        string pilot = recording.Vehicles[vehicle].Pilot;
        foreach (Recording.VehicleEvent e in recording.Events)
            if (e.Kind == Recording.EventKind.Pilot && e.Vehicle == vehicle && e.Time <= time) pilot = e.Text;
        return pilot;
    }

    /// <summary>
    /// The events between two times, plus the state the range starts in: a vehicle that's left is left at the start,
    /// and one that's still destroyed keeps its Destroyed event, before the start, so it stays hidden until it respawns.
    /// Pilots at the start go in the vehicle list instead.
    /// </summary>
    public static List<Recording.VehicleEvent> EventsFrom(Recording recording, float start, float end)
    {
        var events = new List<Recording.VehicleEvent>();
        for (int v = 0; v < recording.Vehicles.Length; v++)
        {
            Recording.VehicleEvent? presence = null, death = null;
            foreach (Recording.VehicleEvent e in recording.Events)
            {
                if (e.Vehicle != v || e.Time > start) continue;
                if (e.Kind is Recording.EventKind.Left or Recording.EventKind.Returned) presence = e;
                if (e.Kind == Recording.EventKind.Destroyed) death = e;
                if (e.Kind is Recording.EventKind.Respawned or Recording.EventKind.Returned) death = null;
            }
            if (presence?.Kind == Recording.EventKind.Left) events.Add(presence with { Time = start });
            if (death != null) events.Add(death);
        }

        events.AddRange(recording.Events.Where(e => e.Time > start && e.Time <= end));
        return events.OrderBy(e => e.Time).ToList();
    }
}
