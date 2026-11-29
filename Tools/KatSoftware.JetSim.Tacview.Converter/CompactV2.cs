using System.Numerics;
using System.Text;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>
/// The compact recording format: what's shared over the network, saved to persistence and exported for old recordings.
/// This is the reference implementation. TV_CompactWriter and TV_CompactReader in Udon follow it, and the tests check
/// that they agree. See Docs/Playback.md, "Compact format", for the layout.
/// </summary>
/// <remarks>
/// Everything is integers in one bit stream. Each vehicle keeps only the frames the reader can't rebuild within the
/// tolerances, and the reader rebuilds the rest with the same Hermite curve as TV_Player, so readers get a full frame
/// grid back.
/// </remarks>
public static class CompactV2
{
    public const int Version = 2; // 2 added the length and who recorded it to the header. Version 1 still decodes.
    public const float PositionTolerance = 2f; // Metres.
    public const float RotationTolerance = 2f; // Degrees.
    public const int MaxGap = 32; // Frames between kept frames, at most.
    public const float RotationScale = 256f;
    public const float RepeatWindow = 2f; // Seconds back to look for a bullet found twice.
    private const int _BLOCK = 16;
    private const int _WIDTH_BITS = 6;
    private static readonly byte[] _magic = "JSTC"u8.ToArray();

    #region ENCODING

    /// <summary>Encodes the part of a recording between two times. Frames bracketing the range are kept, and times start at the first one.</summary>
    public static byte[] Encode(Recording recording, float trimStart = 0f, float trimEnd = float.PositiveInfinity)
    {
        Recording.Frame[] allFrames = recording.Frames;
        int first = 0;
        while (first + 1 < allFrames.Length && allFrames[first + 1].Time <= trimStart) first++;
        int last = allFrames.Length - 1;
        while (last - 1 > first && allFrames[last - 1].Time >= trimEnd) last--;
        float shift = allFrames.Length > 0 ? allFrames[first].Time : 0f;
        Recording.Frame[] frames = allFrames[first..(last + 1)];
        int n = recording.Vehicles.Length;
        int frameCount = frames.Length;

        var w = new BitWriter();
        foreach (byte b in _magic) w.Bits(b, 8);
        w.UInt(Version);

        // Reference point and start time, in whole units so nothing needs float bits.
        w.Int((int)Math.Round(recording.ReferenceLatitude * 1e7));
        w.Int((int)Math.Round(recording.ReferenceLongitude * 1e7));
        w.Int((int)Math.Round(recording.SeaLevel * 1000));
        DateTime start = recording.StartUtc.AddSeconds(shift);
        long startMs = (long)Math.Round((start - DateTime.UnixEpoch).TotalMilliseconds);
        w.UInt((int)(startMs / 1000));
        w.UInt((int)(startMs % 1000));
        // The length, so a saved recording can be listed without decoding it.
        w.UInt(frameCount > 0 ? Cs(frames[frameCount - 1].Time - shift) : 0);
        w.Int(Mm(recording.Gravity.X));
        w.Int(Mm(recording.Gravity.Y));
        w.Int(Mm(recording.Gravity.Z));
        w.Text(recording.RecordedBy);

        // Vehicles, with each one's pilot as of the first frame.
        w.UInt(n);
        for (int v = 0; v < n; v++)
        {
            Recording.Vehicle vehicle = recording.Vehicles[v];
            w.Text(vehicle.Name);
            w.Text(vehicle.ObjectType);
            w.Text(vehicle.Color);
            w.Text(vehicle.Callsign);
            w.Text(Trimming.PilotAt(recording, v, shift));
        }

        // Frame times, in hundredths of a second: about 3% smaller than milliseconds, and at most 5 ms off.
        var times = new int[frameCount];
        for (int f = 0; f < frameCount; f++) times[f] = Cs(frames[f].Time - shift);
        w.UInt(frameCount);
        w.PredictedChannel(times, frameCount);

        // Each vehicle's kept frames, then its values on them.
        for (int v = 0; v < n; v++)
        {
            Quantized q = Quantize(frames, v);
            int[] kept = Keep(q, times);
            w.UInt(kept.Length);
            var gaps = new int[kept.Length];
            for (int k = 0; k < kept.Length; k++) gaps[k] = k == 0 ? kept[0] : kept[k] - kept[k - 1] - 1;
            w.Channel(gaps, gaps.Length);
            for (int c = 0; c < Quantized.Channels; c++)
            {
                var values = new int[kept.Length];
                for (int k = 0; k < kept.Length; k++) values[k] = q.Values[c][kept[k]];
                w.PredictedChannel(values, values.Length);
            }
        }

        // Bullets alive in the range, sorted by their sample time, without repeats. They have no IDs: readers number them.
        // The sample time stays in milliseconds, since bullets found in the same check share it, so it's nearly free, and
        // a bullet covers a metre a millisecond. The rest is in hundredths of a second and whole metres.
        float end = frames.Length > 0 ? frames[^1].Time : 0f;
        Recording.Bullet[] bullets = WithoutRepeats(recording.Bullets.Where(b => b.DeathTime >= shift && b.SpawnTime <= end).OrderBy(b => b.SampleTime).ToArray());
        w.UInt(bullets.Length);
        int bulletCount = bullets.Length;
        w.DeltaChannel(bullets.Select(b => Ms(b.SampleTime - shift)).ToArray(), bulletCount);
        w.Channel(bullets.Select(b => Cs(b.SampleTime - b.SpawnTime)).ToArray(), bulletCount);
        w.Channel(bullets.Select(b => Cs(b.DeathTime - b.SampleTime)).ToArray(), bulletCount);
        w.DeltaChannel(bullets.Select(b => M(b.Position.X)).ToArray(), bulletCount);
        w.DeltaChannel(bullets.Select(b => M(b.Position.Y)).ToArray(), bulletCount);
        w.DeltaChannel(bullets.Select(b => M(b.Position.Z)).ToArray(), bulletCount);
        w.DeltaChannel(bullets.Select(b => M(b.Velocity.X)).ToArray(), bulletCount);
        w.DeltaChannel(bullets.Select(b => M(b.Velocity.Y)).ToArray(), bulletCount);
        w.DeltaChannel(bullets.Select(b => M(b.Velocity.Z)).ToArray(), bulletCount);
        w.DeltaChannel(bullets.Select(b => Mm(b.GravityScale)).ToArray(), bulletCount);

        // Hits in the range, in hundredths of a second and whole metres. Their radii are 10 m or more.
        Recording.Hit[] hits = recording.Hits.Where(h => h.Time >= shift && h.Time <= end).OrderBy(h => h.Time).ToArray();
        w.UInt(hits.Length);
        w.DeltaChannel(hits.Select(h => Cs(h.Time - shift)).ToArray(), hits.Length);
        w.DeltaChannel(hits.Select(h => M(h.Position.X)).ToArray(), hits.Length);
        w.DeltaChannel(hits.Select(h => M(h.Position.Y)).ToArray(), hits.Length);
        w.DeltaChannel(hits.Select(h => M(h.Position.Z)).ToArray(), hits.Length);
        w.Channel(hits.Select(h => M(h.Radius)).ToArray(), hits.Length);

        // Events in the range, plus what the range starts with.
        List<Recording.VehicleEvent> events = Trimming.EventsFrom(recording, shift, end);
        w.UInt(events.Count);
        int lastTime = 0;
        foreach (Recording.VehicleEvent e in events)
        {
            int time = Ms(e.Time - shift);
            w.Int(time - lastTime);
            lastTime = time;
            w.UInt((int)e.Kind);
            w.Int(e.Vehicle);
            w.Int(e.Other);
            w.Text(e.Text);
        }

        WriteWeapons(w, recording.Trimmed(trimStart, trimEnd));
        return w.ToArray();
    }

    /// <summary>
    /// Missiles and bombs, with times from the first kept frame. A guided weapon is stored like a vehicle: all its sample
    /// times, then only the samples the curve can't rebuild, so its hard turns keep the samples they need. A bomb is its
    /// release, from which its fall is worked out.
    /// </summary>
    private static void WriteWeapons(BitWriter w, Recording range)
    {
        w.UInt(range.Weapons.Length);
        for (int t = 0; t < range.Weapons.Length; t++)
        {
            Recording.WeaponTrack track = range.Weapons[t];
            w.UInt((int)track.Kind);
            w.Int(track.Launcher);
            w.Text(track.Name);
            int start = Cs(track.Start);
            w.Int(start);
            w.UInt(Math.Max(Cs(track.End) - start, 0));
            w.UInt(track.Exploded ? 1 : 0);
            w.Int(M(track.EndPosition.X));
            w.Int(M(track.EndPosition.Y));
            w.Int(M(track.EndPosition.Z));

            if (track.Kind == Recording.WeaponKind.Bomb)
            {
                w.Int(Cs(track.ReleaseTime));
                w.Int(M(track.ReleasePosition.X));
                w.Int(M(track.ReleasePosition.Y));
                w.Int(M(track.ReleasePosition.Z));
                w.Int(Dm(track.ReleaseVelocity.X));
                w.Int(Dm(track.ReleaseVelocity.Y));
                w.Int(Dm(track.ReleaseVelocity.Z));
                w.UInt((int)MathF.Round(track.Drag * DragScale));
                w.UInt((int)MathF.Round(track.FixedStep * StepScale));
                continue;
            }

            Recording.WeaponSample[] samples = range.WeaponSamples.Where(x => x.Track == t).OrderBy(x => x.Time).ToArray();
            var times = samples.Select(x => Cs(x.Time)).ToArray();
            w.UInt(samples.Length);
            w.PredictedChannel(times, times.Length);
            Quantized q = QuantizeSamples(samples);
            int[] kept = Keep(q, times);
            w.UInt(kept.Length);
            var gaps = new int[kept.Length];
            for (int k = 0; k < kept.Length; k++) gaps[k] = k == 0 ? kept[0] : kept[k] - kept[k - 1] - 1;
            w.Channel(gaps, gaps.Length);
            for (int c = 0; c < WeaponChannels; c++)
            {
                var values = new int[kept.Length];
                for (int k = 0; k < kept.Length; k++) values[k] = q.Values[c][kept[k]];
                w.PredictedChannel(values, values.Length);
            }
        }
    }

    public const float DragScale = 100000f; // Drag in hundred-thousandths.
    public const float StepScale = 1000000f; // The fixed timestep in microseconds.
    private const int WeaponChannels = 7; // Position x, y, z; rotation x, y, z, w. No speed.

    private static Quantized QuantizeSamples(Recording.WeaponSample[] samples)
    {
        var q = new Quantized(samples.Length);
        Quaternion previous = Quaternion.Identity;
        for (int i = 0; i < samples.Length; i++)
        {
            q.Values[0][i] = (int)MathF.Round(samples[i].Position.X);
            q.Values[1][i] = (int)MathF.Round(samples[i].Position.Y);
            q.Values[2][i] = (int)MathF.Round(samples[i].Position.Z);
            Quaternion rotation = samples[i].Rotation;
            if (i > 0 && Quaternion.Dot(rotation, previous) < 0f) rotation = -rotation;
            previous = rotation;
            q.Values[3][i] = (int)MathF.Round(rotation.X * RotationScale);
            q.Values[4][i] = (int)MathF.Round(rotation.Y * RotationScale);
            q.Values[5][i] = (int)MathF.Round(rotation.Z * RotationScale);
            q.Values[6][i] = (int)MathF.Round(rotation.W * RotationScale);
        }
        return q;
    }

    /// <summary>The quantized values of one vehicle on every frame, by channel.</summary>
    private sealed class Quantized
    {
        public const int Channels = 8; // Position x, y, z; rotation x, y, z, w; speed.
        public readonly int[][] Values;

        public Quantized(int frameCount)
        {
            Values = new int[Channels][];
            for (int c = 0; c < Channels; c++) Values[c] = new int[frameCount];
        }

        public Vector3 Position(int f) => new(Values[0][f], Values[1][f], Values[2][f]);
        public Quaternion Rotation(int f) => Quaternion.Normalize(new Quaternion(Values[3][f], Values[4][f], Values[5][f], Values[6][f]));
    }

    private static Quantized Quantize(Recording.Frame[] frames, int vehicle)
    {
        var q = new Quantized(frames.Length);
        Quaternion previous = Quaternion.Identity;
        for (int f = 0; f < frames.Length; f++)
        {
            Recording.VehicleState state = frames[f].States[vehicle];
            q.Values[0][f] = (int)MathF.Round(state.Position.X);
            q.Values[1][f] = (int)MathF.Round(state.Position.Y);
            q.Values[2][f] = (int)MathF.Round(state.Position.Z);

            // The sign nearest the last frame's, so the components move smoothly and predict well.
            Quaternion rotation = state.Rotation;
            if (f > 0 && Quaternion.Dot(rotation, previous) < 0f) rotation = -rotation;
            previous = rotation;
            q.Values[3][f] = (int)MathF.Round(rotation.X * RotationScale);
            q.Values[4][f] = (int)MathF.Round(rotation.Y * RotationScale);
            q.Values[5][f] = (int)MathF.Round(rotation.Z * RotationScale);
            q.Values[6][f] = (int)MathF.Round(rotation.W * RotationScale);
            q.Values[7][f] = (int)MathF.Round(state.TrueAirSpeed);
        }
        return q;
    }

    /// <summary>
    /// Picks the frames to keep. A greedy pass skips as far ahead as it can, guessing the tangents. Then the frames are
    /// rebuilt from the kept ones exactly as a reader would, and any frame still out of tolerance is kept, until none is.
    /// The tolerances compare the rebuilt frames with the quantized ones.
    /// </summary>
    private static int[] Keep(Quantized q, int[] times)
    {
        int count = times.Length;
        if (count <= 2) return Enumerable.Range(0, count).ToArray();

        var keep = new bool[count];
        keep[0] = true;
        keep[count - 1] = true;
        int a = 0;
        while (a < count - 1)
        {
            // While every frame since a is the same, like a parked aircraft, there's nothing to check and no cap. After
            // that, at most MaxGap frames, and only as far as the guessed curve fits.
            int b = a + 1;
            bool still = Same(q, a, b);
            while (b + 1 < count)
            {
                still = still && Same(q, a, b + 1);
                if (!still && (b + 1 - a > MaxGap || !Fits(q, times, a, b + 1))) break;
                b++;
            }
            keep[b] = true;
            a = b;
        }

        // Rebuilding can still miss, since the tangents depend on frames kept after the guess.
        for (int pass = 0; pass < 16; pass++)
        {
            int[] kept = Indices(keep);
            bool added = false;
            Rebuild(kept, times, k => q.Position(kept[k]), k => q.Rotation(kept[k]), (f, position, rotation) =>
            {
                if (keep[f]) return;
                if (Vector3.Distance(position, q.Position(f)) > PositionTolerance || Angle(rotation, q.Rotation(f)) > RotationTolerance)
                {
                    keep[f] = true;
                    added = true;
                }
            });
            if (!added) break;
        }
        return Indices(keep);
    }

    /// <summary>Whether skipping from frame a to frame b keeps every frame between within tolerance, with guessed tangents.</summary>
    private static bool Fits(Quantized q, int[] times, int a, int b)
    {
        int before = Math.Max(a - 1, 0);
        int after = Math.Min(b + 1, times.Length - 1);
        Vector3 p0 = q.Position(a), p1 = q.Position(b);
        float length = times[b] - times[a];
        Vector3 m0 = Tangent(q.Position(before), p1, times[before], times[b], length);
        Vector3 m1 = Tangent(p0, q.Position(after), times[a], times[after], length);
        Quaternion q0 = q.Rotation(a), q1 = q.Rotation(b);
        for (int f = a + 1; f < b; f++)
        {
            float s = (times[f] - times[a]) / length;
            if (Vector3.Distance(Hermite(p0, p1, m0, m1, s), q.Position(f)) > PositionTolerance) return false;
            if (Angle(Quaternion.Slerp(q0, q1, s), q.Rotation(f)) > RotationTolerance) return false;
        }
        return true;
    }

    /// <summary>
    /// Drops bullets found twice: one with the same ID as an earlier one, spawned within a second of it, is the same
    /// bullet seen again at the edge of a check. Bullets come sorted by sample time, and repeats are sampled within a
    /// check or two of the first, so only the last 2 seconds are searched.
    /// </summary>
    public static Recording.Bullet[] WithoutRepeats(Recording.Bullet[] bullets)
    {
        var kept = new List<Recording.Bullet>();
        foreach (Recording.Bullet bullet in bullets)
        {
            bool repeat = false;
            for (int k = kept.Count - 1; k >= 0 && kept[k].SampleTime > bullet.SampleTime - RepeatWindow; k--)
                if (kept[k].Id == bullet.Id && Math.Abs(bullet.SpawnTime - kept[k].SpawnTime) < 1f)
                {
                    repeat = true;
                    break;
                }
            if (!repeat) kept.Add(bullet);
        }
        return kept.ToArray();
    }

    /// <summary>Whether two frames have the same quantized values in every channel.</summary>
    private static bool Same(Quantized q, int a, int b)
    {
        foreach (int[] channel in q.Values)
            if (channel[a] != channel[b]) return false;
        return true;
    }

    private static int[] Indices(bool[] keep) => Enumerable.Range(0, keep.Length).Where(f => keep[f]).ToArray();

    #endregion // ENCODING

    #region DECODING

    /// <summary>What a saved recording's list shows, read from the header alone. Version 1 has no length or name, so they're 0 and empty.</summary>
    public sealed record Summary(DateTime StartUtc, float Length, string RecordedBy);

    public static Summary Peek(byte[] data)
    {
        var r = new BitReader(data);
        foreach (byte b in _magic)
            if (r.Bits(8) != b) throw new FormatException("Not a compact recording.");
        int version = r.UInt();
        if (version < 1 || version > Version) throw new FormatException($"Unsupported compact version {version}.");
        r.Int();
        r.Int();
        r.Int();
        DateTime start = DateTime.UnixEpoch.AddMilliseconds(r.UInt() * 1000L + r.UInt());
        if (version < 2) return new Summary(start, 0f, "");
        float length = r.UInt() / 100f;
        r.Int();
        r.Int();
        r.Int();
        return new Summary(start, length, r.Text());
    }

    /// <summary>Decodes a compact recording, rebuilding every vehicle's frames on the full frame grid.</summary>
    public static Recording Decode(byte[] data)
    {
        var r = new BitReader(data);
        foreach (byte b in _magic)
            if (r.Bits(8) != b) throw new FormatException("Not a compact recording.");
        int version = r.UInt();
        if (version < 1 || version > Version) throw new FormatException($"Unsupported compact version {version}. This converter reads versions 1 to {Version}.");

        double latitude = r.Int() / 1e7;
        double longitude = r.Int() / 1e7;
        double seaLevel = r.Int() / 1000.0;
        long startMs = r.UInt() * 1000L + r.UInt();
        DateTime start = DateTime.UnixEpoch.AddMilliseconds(startMs);
        if (version >= 2) r.UInt(); // The length. The frame times say it too.
        var gravity = new Vector3(r.Int() / 1000f, r.Int() / 1000f, r.Int() / 1000f);
        string recordedBy = version >= 2 ? r.Text() : "";

        var vehicles = new Recording.Vehicle[r.Count()];
        for (int v = 0; v < vehicles.Length; v++)
            vehicles[v] = new Recording.Vehicle(r.Text(), r.Text(), r.Text(), r.Text(), r.Text());

        int frameCount = r.Count();
        if ((long)frameCount * vehicles.Length > Compact.MaxCount) throw new FormatException("More frames than a recording could hold.");
        int[] times = r.PredictedChannel(frameCount);
        var states = new Recording.VehicleState[frameCount, vehicles.Length];
        for (int v = 0; v < vehicles.Length; v++)
        {
            int keptCount = r.Count();
            int[] gaps = r.Channel(keptCount);
            var kept = new int[keptCount];
            for (int k = 0; k < keptCount; k++) kept[k] = k == 0 ? gaps[0] : kept[k - 1] + gaps[k] + 1;
            var channels = new int[Quantized.Channels][];
            for (int c = 0; c < Quantized.Channels; c++) channels[c] = r.PredictedChannel(keptCount);

            Vector3 Position(int k) => new(channels[0][k], channels[1][k], channels[2][k]);
            Quaternion Rotation(int k) => Quaternion.Normalize(new Quaternion(channels[3][k], channels[4][k], channels[5][k], channels[6][k]));
            int vehicle = v;
            Rebuild(kept, times, Position, Rotation, (f, position, rotation) =>
            {
                // Speed is only for Tacview, so it's a straight line between kept frames.
                int k = Array.BinarySearch(kept, f);
                float speed;
                if (k >= 0) speed = channels[7][k];
                else
                {
                    int after = ~k;
                    if (after == 0) speed = channels[7][0];
                    else if (after == keptCount) speed = channels[7][keptCount - 1];
                    else
                    {
                        float s = (float)(times[f] - times[kept[after - 1]]) / (times[kept[after]] - times[kept[after - 1]]);
                        speed = channels[7][after - 1] + (channels[7][after] - channels[7][after - 1]) * s;
                    }
                }
                states[f, vehicle] = new Recording.VehicleState(position, rotation, speed);
            });
        }

        var frames = new Recording.Frame[frameCount];
        for (int f = 0; f < frameCount; f++)
        {
            var frameStates = new Recording.VehicleState[vehicles.Length];
            for (int v = 0; v < vehicles.Length; v++) frameStates[v] = states[f, v];
            frames[f] = new Recording.Frame(times[f] / 100f, frameStates);
        }

        int bulletCount = r.Count();
        int[] sample = r.DeltaChannel(bulletCount), sinceSpawn = r.Channel(bulletCount), untilDeath = r.Channel(bulletCount);
        int[] px = r.DeltaChannel(bulletCount), py = r.DeltaChannel(bulletCount), pz = r.DeltaChannel(bulletCount);
        int[] vx = r.DeltaChannel(bulletCount), vy = r.DeltaChannel(bulletCount), vz = r.DeltaChannel(bulletCount);
        int[] gravityScales = r.DeltaChannel(bulletCount);
        var bullets = new Recording.Bullet[bulletCount];
        for (int i = 0; i < bulletCount; i++)
            bullets[i] = new Recording.Bullet(sample[i] / 1000f, sample[i] / 1000f - sinceSpawn[i] / 100f, sample[i] / 1000f + untilDeath[i] / 100f, (uint)i,
                new Vector3(px[i], py[i], pz[i]), new Vector3(vx[i], vy[i], vz[i]), gravityScales[i] / 1000f);

        int hitCount = r.Count();
        int[] ht = r.DeltaChannel(hitCount), hx = r.DeltaChannel(hitCount), hy = r.DeltaChannel(hitCount), hz = r.DeltaChannel(hitCount), radii = r.Channel(hitCount);
        var hits = new Recording.Hit[hitCount];
        for (int i = 0; i < hitCount; i++) hits[i] = new Recording.Hit(ht[i] / 100f, new Vector3(hx[i], hy[i], hz[i]), radii[i]);

        var events = new Recording.VehicleEvent[r.Count()];
        int time = 0;
        for (int i = 0; i < events.Length; i++)
        {
            time += r.Int();
            events[i] = new Recording.VehicleEvent(time / 1000f, (Recording.EventKind)r.UInt(), r.Int(), r.Int(), r.Text());
        }

        (Recording.WeaponTrack[] weapons, Recording.WeaponSample[] weaponSamples) = ReadWeapons(r);

        return new Recording
        {
            Source = Recording.Quality.Compact,
            ReferenceLatitude = latitude,
            ReferenceLongitude = longitude,
            SeaLevel = seaLevel,
            StartUtc = start,
            Gravity = gravity,
            RecordedBy = recordedBy,
            Vehicles = vehicles,
            Frames = frames,
            Bullets = bullets,
            Hits = hits,
            Events = events,
            Weapons = weapons,
            WeaponSamples = weaponSamples,
        };
    }

    /// <summary>Missiles and bombs. A guided weapon's samples are rebuilt on all its sample times, the same way as a vehicle's frames.</summary>
    private static (Recording.WeaponTrack[], Recording.WeaponSample[]) ReadWeapons(BitReader r)
    {
        var tracks = new Recording.WeaponTrack[r.Count()];
        var samples = new List<Recording.WeaponSample>();
        for (int t = 0; t < tracks.Length; t++)
        {
            var kind = (Recording.WeaponKind)r.UInt();
            int launcher = r.Int();
            string name = r.Text();
            int start = r.Int();
            int end = start + r.UInt();
            bool exploded = r.UInt() != 0;
            var endPosition = new Vector3(r.Int(), r.Int(), r.Int());

            if (kind == Recording.WeaponKind.Bomb)
            {
                float releaseTime = r.Int() / 100f;
                var releasePosition = new Vector3(r.Int(), r.Int(), r.Int());
                var releaseVelocity = new Vector3(r.Int(), r.Int(), r.Int()) / 10f;
                float drag = r.UInt() / DragScale, step = r.UInt() / StepScale;
                tracks[t] = new Recording.WeaponTrack(kind, name, launcher, start / 100f, end / 100f, exploded, endPosition, releaseTime, releasePosition, releaseVelocity, drag, step);
                continue;
            }

            tracks[t] = new Recording.WeaponTrack(kind, name, launcher, start / 100f, end / 100f, exploded, endPosition, 0f, Vector3.Zero, Vector3.Zero, 0f, 0f);
            int count = r.Count();
            int[] times = r.PredictedChannel(count);
            int keptCount = r.Count();
            int[] gaps = r.Channel(keptCount);
            var kept = new int[keptCount];
            for (int k = 0; k < keptCount; k++) kept[k] = k == 0 ? gaps[0] : kept[k - 1] + gaps[k] + 1;
            var channels = new int[WeaponChannels][];
            for (int c = 0; c < WeaponChannels; c++) channels[c] = r.PredictedChannel(keptCount);
            if (keptCount == 0) continue;

            Vector3 Position(int k) => new(channels[0][k], channels[1][k], channels[2][k]);
            Quaternion Rotation(int k) => Quaternion.Normalize(new Quaternion(channels[3][k], channels[4][k], channels[5][k], channels[6][k]));
            int track = t;
            Rebuild(kept, times, Position, Rotation, (f, position, rotation) => samples.Add(new Recording.WeaponSample(times[f] / 100f, track, position, rotation)));
        }
        return (tracks, samples.OrderBy(x => x.Time).ToArray());
    }

    #endregion // DECODING

    #region CURVE

    /// <summary>
    /// Rebuilds every frame from the kept ones, the way TV_Player plays frame pairs: a Hermite curve with Catmull-Rom
    /// tangents from the kept frames on either side, and a slerp between rotations. Frames outside the kept ones hold.
    /// </summary>
    internal static void Rebuild(int[] kept, int[] times, Func<int, Vector3> position, Func<int, Quaternion> rotation, Action<int, Vector3, Quaternion> frame)
    {
        int last = kept.Length - 1;
        for (int f = 0; f <= kept[0]; f++) frame(f, position(0), rotation(0));
        for (int k = 0; k < last; k++)
        {
            int before = Math.Max(k - 1, 0), after = Math.Min(k + 2, last);
            int t0 = times[kept[k]], t1 = times[kept[k + 1]];
            float length = t1 - t0;
            Vector3 p0 = position(k), p1 = position(k + 1);
            Vector3 m0 = Tangent(position(before), p1, times[kept[before]], t1, length);
            Vector3 m1 = Tangent(p0, position(after), t0, times[kept[after]], length);
            Quaternion q0 = rotation(k), q1 = rotation(k + 1);
            for (int f = kept[k] + 1; f <= kept[k + 1]; f++)
            {
                float s = length > 0f ? (times[f] - t0) / length : 0f;
                frame(f, f == kept[k + 1] ? p1 : Hermite(p0, p1, m0, m1, s), f == kept[k + 1] ? q1 : Quaternion.Slerp(q0, q1, s));
            }
        }
        for (int f = kept[last] + 1; f < times.Length; f++) frame(f, position(last), rotation(last));
    }

    /// <summary>A Catmull-Rom tangent through two points, scaled to a pair's length.</summary>
    internal static Vector3 Tangent(Vector3 from, Vector3 to, float fromTime, float toTime, float pairLength)
    {
        float span = toTime - fromTime;
        return span > 0f ? (to - from) * (pairLength / span) : Vector3.Zero;
    }

    internal static Vector3 Hermite(Vector3 p0, Vector3 p1, Vector3 m0, Vector3 m1, float s)
    {
        float s2 = s * s, s3 = s2 * s;
        return (2f * s3 - 3f * s2 + 1f) * p0 + (s3 - 2f * s2 + s) * m0 + (3f * s2 - 2f * s3) * p1 + (s3 - s2) * m1;
    }

    internal static float Angle(Quaternion a, Quaternion b) => 2f * MathF.Acos(Math.Min(1f, MathF.Abs(Quaternion.Dot(a, b)))) * (180f / MathF.PI);

    #endregion // CURVE

    #region UNITS

    private static int Ms(float seconds) => (int)MathF.Round(seconds * 1000f);
    private static int Cs(float seconds) => (int)MathF.Round(seconds * 100f);
    private static int Mm(float units) => (int)MathF.Round(units * 1000f);
    private static int M(float metres) => (int)MathF.Round(metres);
    private static int Dm(float metres) => (int)MathF.Round(metres * 10f);

    #endregion // UNITS

    #region BITS

    /// <summary>Writes bits from the lowest up, into bytes from the first.</summary>
    public sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private uint _acc;
        private int _count;

        public void Bits(uint value, int width)
        {
            for (int i = 0; i < width; i++)
            {
                _acc |= ((value >> i) & 1u) << _count;
                if (++_count == 8)
                {
                    _bytes.Add((byte)_acc);
                    _acc = 0;
                    _count = 0;
                }
            }
        }

        /// <summary>7 bits at a time, with a continue bit after each group.</summary>
        public void UInt(int value)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            UInt((uint)value);
        }

        private void UInt(uint v)
        {
            do
            {
                Bits(v & 127u, 7);
                v >>= 7;
                Bits(v != 0 ? 1u : 0u, 1);
            } while (v != 0);
        }

        public void Int(int value) => UInt(Zigzag(value));

        public void Text(string text)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            UInt(utf8.Length);
            foreach (byte b in utf8) Bits(b, 8);
        }

        /// <summary>Blocks of 16 values: a 6-bit width from 0 to 32, then each value zigzagged at that width.</summary>
        public void Channel(int[] values, int count)
        {
            for (int start = 0; start < count; start += _BLOCK)
            {
                int end = Math.Min(start + _BLOCK, count);
                uint widest = 0;
                for (int i = start; i < end; i++) widest |= Zigzag(values[i]);
                int width = 32 - System.Numerics.BitOperations.LeadingZeroCount(widest);
                Bits((uint)width, _WIDTH_BITS);
                for (int i = start; i < end; i++) Bits(Zigzag(values[i]), width);
            }
        }

        /// <summary>Each value as its difference from the one before.</summary>
        public void DeltaChannel(int[] values, int count)
        {
            var residuals = new int[count];
            for (int i = 0; i < count; i++) residuals[i] = values[i] - (i > 0 ? values[i - 1] : 0);
            Channel(residuals, count);
        }

        /// <summary>Each value as its difference from a straight line through the two before it.</summary>
        public void PredictedChannel(int[] values, int count)
        {
            var residuals = new int[count];
            for (int i = 0; i < count; i++) residuals[i] = values[i] - Predict(values, i);
            Channel(residuals, count);
        }

        public byte[] ToArray()
        {
            var bytes = new List<byte>(_bytes);
            if (_count > 0) bytes.Add((byte)_acc);
            return bytes.ToArray();
        }
    }

    public sealed class BitReader(byte[] data)
    {
        private int _bit;

        /// <summary>How many bits have been read.</summary>
        public int BitPosition => _bit;

        public uint Bits(int width)
        {
            uint value = 0;
            for (int i = 0; i < width; i++, _bit++)
            {
                if (_bit >> 3 >= data.Length) throw new FormatException("The compact recording ended early.");
                value |= (uint)((data[_bit >> 3] >> (_bit & 7)) & 1) << i;
            }
            return value;
        }

        public int UInt()
        {
            uint value = 0;
            for (int shift = 0; ; shift += 7)
            {
                value |= Bits(7) << shift;
                if (Bits(1) == 0) return (int)value;
            }
        }

        /// <summary>A count, which can't be more than a recording could hold, so damage can't ask for gigabytes.</summary>
        public int Count()
        {
            int count = UInt();
            if (count < 0 || count > Compact.MaxCount) throw new FormatException($"A count of {count}.");
            return count;
        }

        public int Int() => Unzigzag((uint)UInt());

        public string Text()
        {
            var utf8 = new byte[Count()];
            for (int i = 0; i < utf8.Length; i++) utf8[i] = (byte)Bits(8);
            return Encoding.UTF8.GetString(utf8);
        }

        public int[] Channel(int count)
        {
            var values = new int[count];
            for (int start = 0; start < count; start += _BLOCK)
            {
                int width = (int)Bits(_WIDTH_BITS);
                int end = Math.Min(start + _BLOCK, count);
                for (int i = start; i < end; i++) values[i] = Unzigzag(Bits(width));
            }
            return values;
        }

        public int[] DeltaChannel(int count)
        {
            int[] values = Channel(count);
            for (int i = 1; i < count; i++) values[i] += values[i - 1];
            return values;
        }

        public int[] PredictedChannel(int count)
        {
            int[] values = Channel(count);
            for (int i = 0; i < count; i++) values[i] += Predict(values, i);
            return values;
        }
    }

    /// <summary>A straight line through the two values before, or the one before, or 0.</summary>
    private static int Predict(int[] values, int i) => unchecked(i >= 2 ? 2 * values[i - 1] - values[i - 2] : i == 1 ? values[0] : 0);

    private static uint Zigzag(int value) => (uint)((value << 1) ^ (value >> 31));
    private static int Unzigzag(uint value) => (int)(value >> 1) ^ -(int)(value & 1);

    #endregion // BITS
}
