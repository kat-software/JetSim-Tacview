using System.Buffers.Binary;
using System.Numerics;
using static KatSoftware.JetSim.Tacview.Converter.CompactCoding;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>
/// The compact format, version 9: what the world shares, saves and exports. A plain header, then every value predicted
/// from the ones before it and coded with a range coder or Huffman-coded bit lengths. See Docs/Compression.md for why, and
/// Docs/Playback.md for the layout. Versions 3 to 8 are read here too, and versions 1 and 2
/// by CompactV2.
/// </summary>
/// <remarks>The reference implementation. TV_CompactWriter and TV_CompactReader follow it in Udon, value for value.</remarks>
public static class Compact
{
    // 4 added bursts and said how bullets are stored; 5 health and fuel; 6 a checksum; 7 the drift, texts by number and
    // trained statistics; 8 keeps rotations and positions on frames of their own; 9 has where
    // the recorded point is in each model.
    public const int Version = 9;
    public const float PositionTolerance = 2f; // Metres.
    public const float RotationTolerance = 2f; // Degrees.
    public const int MaxGap = 32; // Frames between kept frames, at most, unless the vehicle sits still.
    public const float RepeatWindow = 2f; // Seconds back to look for a bullet found twice.
    public const float SpeedUnit = 2f; // m/s.
    public const float BulletPositionUnit = 2f, BulletVelocityUnit = 4f; // m and m/s.
    public const float HitPositionUnit = 4f, HitTimeSteps = 20f; // m, and steps a second.
    public const float DragScale = 100000f, StepScale = 1000000f;

    public const int FuelInterval = 1000; // Hundredths of a second between looks at the fuel, which changes slowly.
    public const int FuelJump = 5; // Percent of change that's stored at once, like refuelling.

    public enum Coder
    {
        Range = 0, // The default: the smallest.
        Huffman = 1, // About 8% bigger, and faster to decode in Udon.
    }

    public enum BulletDetail
    {
        All = 0, // Every recorded bullet, and the hits.
        Bursts = 1, // When each gun fired and where it aimed. About half the size of a gunfight.
    }

    static readonly byte[] _magic = "JSTC"u8.ToArray();

    const int _checksumBytes = 4;
    internal const int MaxCount = 1 << 22; // More of anything than a recording could hold.

    /// <summary>Over everything before it, 8 bytes at a time, then the bytes left over and the length. TV_Checksum does the same.</summary>
    public static uint Checksum(ReadOnlySpan<byte> data)
    {
        const ulong multiplier = 0x9E3779B97F4A7C15UL;
        ulong sum = 0xCBF29CE484222325UL;
        void Add(ulong word)
        {
            sum = unchecked((sum ^ word) * multiplier);
            sum ^= sum >> 32;
        }
        int words = data.Length / 8;
        for (int i = 0; i < words; i++) Add(BinaryPrimitives.ReadUInt64LittleEndian(data[(i * 8)..]));
        ulong rest = 0;
        for (int i = data.Length - 1; i >= words * 8; i--) rest = (rest << 8) | data[i];
        Add(rest);
        Add((ulong)data.Length);
        return (uint)sum;
    }

    #region ENCODING

    /// <summary>Encodes the part of a recording between two times. Frames bracketing the range are kept, and times start at the first one.</summary>
    public static byte[] Encode(Recording recording, float trimStart = 0f, float trimEnd = float.PositiveInfinity, Coder coder = Coder.Range,
        BulletDetail detail = BulletDetail.All)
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
        float end = frameCount > 0 ? frames[^1].Time : 0f;

        // The header, in plain bits, so a list of saved recordings can read it without decoding.
        var header = new CompactV2.BitWriter();
        foreach (byte b in _magic) header.Bits(b, 8);
        header.UInt(Version);
        header.UInt((int)coder);
        // Bursts need to know which gun fired each bullet, which older recordings don't say.
        if (recording.Bullets.Any(b => b.Gun < 0)) detail = BulletDetail.All;
        header.UInt((int)detail);
        header.Int((int)Math.Round(recording.ReferenceLatitude * 1e7));
        header.Int((int)Math.Round(recording.ReferenceLongitude * 1e7));
        header.Int((int)Math.Round(recording.SeaLevel * 1000));
        long startMs = (long)Math.Round((recording.StartUtc.AddSeconds(shift) - DateTime.UnixEpoch).TotalMilliseconds);
        header.UInt((int)(startMs / 1000));
        header.UInt((int)(startMs % 1000));
        header.UInt(frameCount > 0 ? Cs(end - shift) : 0);
        header.Int(Mm(recording.Gravity.X));
        header.Int(Mm(recording.Gravity.Y));
        header.Int(Mm(recording.Gravity.Z));
        var texts = new TextTable();
        void Text(string text)
        {
            int reference = texts.Reference(text);
            header.UInt(reference);
            if (reference == TextTable.New) header.Text(text);
        }
        Text(recording.RecordedBy);
        header.UInt(n);
        for (int v = 0; v < n; v++)
        {
            Recording.Vehicle vehicle = recording.Vehicles[v];
            Text(vehicle.Name);
            Text(vehicle.ObjectType);
            Text(vehicle.Color);
            Text(vehicle.Callsign);
            Text(Trimming.PilotAt(recording, v, shift));
            header.UInt((int)MathF.Round(vehicle.FullFuelKilograms));
            header.Int((int)MathF.Round(vehicle.Centre.X * 100));
            header.Int((int)MathF.Round(vehicle.Centre.Y * 100));
            header.Int((int)MathF.Round(vehicle.Centre.Z * 100));
        }

        var w = new ValueWriter();

        // Frame times, in hundredths of a second, on a straight line through the two before.
        var times = new int[frameCount];
        for (int f = 0; f < frameCount; f++) times[f] = Cs(frames[f].Time - shift);
        w.Write(Count, frameCount);
        for (int f = 0; f < frameCount; f++) w.Write(FrameTime, times[f] - Linear(times, f));

        // Each vehicle's kept rotations, by time, then its kept positions, along the nose.
        for (int v = 0; v < n; v++)
        {
            Quantized q = Quantize(frames.Select(f => f.States[v]).ToArray());
            WriteTrack(w, q, times, KeptGap, Yaw, PositionGap, Speed, PositionX, true);
        }

        for (int v = 0; v < n; v++)
        {
            WriteLevel(w, frames, times, v, Recording.TelemetryIndex.Health, HealthGap, HealthValue, 0);
            // What was decoded has its fuel at that rate already. Looking at it that rarely again would make it late twice.
            WriteLevel(w, frames, times, v, Recording.TelemetryIndex.Fuel, FuelGap, FuelValue, recording.Source == Recording.Quality.Full ? FuelInterval : 0);
        }

        if (detail == BulletDetail.Bursts) WriteBursts(w, recording, shift, end);
        else
        {
            WriteBullets(w, recording, shift, end);
            WriteHits(w, recording, shift, end);
        }

        List<Recording.VehicleEvent> events = Trimming.EventsFrom(recording, shift, end);
        w.Write(Count, events.Count);
        int lastTime = 0;
        foreach (Recording.VehicleEvent e in events)
        {
            int time = Cs(e.Time - shift);
            w.Write(EventTime, time - lastTime);
            lastTime = time;
            w.Write(EventKind, (int)e.Kind);
            w.Write(EventVehicle, e.Vehicle);
            w.Write(EventOther, e.Other);
            w.Text(e.Text, texts);
        }

        WriteWeapons(w, recording.Trimmed(trimStart, trimEnd), texts);
        byte[] all = [.. header.ToArray(), .. w.Code(coder == Coder.Huffman)];
        var sum = new byte[_checksumBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(sum, Checksum(all));
        return [.. all, .. sum];
    }

    /// <summary>
    /// A track's kept rotations: their count and gaps, then yaw, pitch and roll by time. Then its kept positions: their count
    /// and gaps, then speed by time, then x, y and z: along the nose when there's a speed, else by time.
    /// </summary>
    static void WriteTrack(ValueWriter w, Quantized q, int[] times, int rotationGapContext, int yawContext, int positionGapContext, int speedContext,
        int positionContext, bool hasSpeed)
    {
        (int[] turned, int[] turnedTimes) = WriteKept(w, Keep(q, times, Part.Rotation), times, rotationGapContext);
        int[][] angles = q.Values[Quantized.Yaw..(Quantized.Roll + 1)].Select(c => turned.Select(f => c[f]).ToArray()).ToArray();
        for (int c = 0; c < 3; c++)
            for (int i = 0; i < turned.Length; i++) w.Write(yawContext + c, angles[c][i] - ByTime(angles[c], turnedTimes, i));

        (int[] moved, int[] movedTimes) = WriteKept(w, Keep(q, times, Part.Position), times, positionGapContext);
        int[] speeds = hasSpeed ? moved.Select(f => q.Values[Quantized.Speed][f]).ToArray() : null;
        for (int i = 0; hasSpeed && i < moved.Length; i++) w.Write(speedContext, speeds[i] - ByTime(speeds, movedTimes, i));
        int[][] steps = hasSpeed ? NoseSteps(angles, turnedTimes, speeds, movedTimes) : null;
        for (int c = 0; c < 3; c++)
        {
            int[] axis = moved.Select(f => q.Values[c][f]).ToArray();
            for (int i = 0; i < moved.Length; i++) w.Write(positionContext + c, axis[i] - PredictPosition(axis, movedTimes, steps?[c], i, true));
        }
    }

    static (int[] kept, int[] times) WriteKept(ValueWriter w, int[] kept, int[] times, int gapContext)
    {
        w.Write(Count, kept.Length);
        for (int i = 0; i < kept.Length; i++) w.Write(gapContext, i == 0 ? kept[0] : kept[i] - kept[i - 1] - 1);
        return (kept, kept.Select(f => times[f]).ToArray());
    }

    /// <summary>
    /// As the other, with rotations kept at times of their own: the nose at each kept position is on a line by time between
    /// the kept rotations around it.
    /// </summary>
    static int[][] NoseSteps(int[][] angles, int[] turnedTimes, int[] speeds, int[] times)
    {
        int k = times.Length;
        var yaws = new int[k];
        var pitches = new int[k];
        for (int i = 0, r = 0; i < k; i++)
        {
            while (r + 1 < turnedTimes.Length && turnedTimes[r + 1] <= times[i]) r++;
            yaws[i] = Between(angles[0], turnedTimes, r, times[i]);
            pitches[i] = Between(angles[1], turnedTimes, r, times[i]);
        }
        int[][] steps = [new int[k], new int[k], new int[k]];
        for (int i = 1; i < k; i++)
            NoseStep(yaws[i - 1], pitches[i - 1], speeds[i - 1], yaws[i], pitches[i], speeds[i], times[i] - times[i - 1], out steps[0][i], out steps[1][i], out steps[2][i]);
        return steps;
    }

    /// <summary>A value on the line by time from the one at r to the next. It holds before the first and after the last.</summary>
    static int Between(int[] values, int[] times, int r, int time)
    {
        if (values.Length == 0) return 0;
        if (r + 1 >= values.Length || time <= times[r]) return values[r];
        return unchecked(values[r] + (int)RoundDiv((long)(values[r + 1] - values[r]) * (time - times[r]), Math.Max(times[r + 1] - times[r], 1)));
    }

    /// <summary>How far the nose and speed move a vehicle into each kept frame from the one before, by axis.</summary>
    static int[][] NoseSteps(int[][] channels, int[] times)
    {
        int k = times.Length;
        int[][] steps = [new int[k], new int[k], new int[k]];
        for (int i = 1; i < k; i++)
            NoseStep(channels[Quantized.Yaw][i - 1], channels[Quantized.Pitch][i - 1], channels[Quantized.Speed][i - 1],
                channels[Quantized.Yaw][i], channels[Quantized.Pitch][i], channels[Quantized.Speed][i], times[i] - times[i - 1],
                out steps[0][i], out steps[1][i], out steps[2][i]);
        return steps;
    }

    /// <summary>
    /// Where a kept position is predicted to be: the last one moved along the nose at the recorded speed, and from version 7
    /// with the drift too, which is how fast the last one was off, such as from the angle of attack. Without a speed, a
    /// straight line through the two before by time. Only the axis's own earlier values are needed.
    /// </summary>
    static int PredictPosition(int[] axis, int[] times, int[] steps, int i, bool drift)
    {
        if (steps == null) return ByTime(axis, times, i);
        if (i == 0) return 0;
        int along = axis[i - 1] + steps[i];
        if (!drift || i == 1) return along;
        int off = unchecked(axis[i - 1] - axis[i - 2] - steps[i - 1]);
        return along + (int)RoundDiv((long)off * (times[i] - times[i - 1]), Math.Max(times[i - 1] - times[i - 2], 1));
    }

    /// <summary>
    /// Bullets alive in the range, sorted by sample time and then age, without repeats. Within one check, each position is
    /// on the line through the two before it, by age, since one gun's bullets lie along a line. A bullet's death is counted
    /// from its spawn, so the many that live their full lifetime cost almost nothing.
    /// </summary>
    static void WriteBullets(ValueWriter w, Recording recording, float shift, float end)
    {
        Recording.Bullet[] bullets = WithoutRepeats(recording.Bullets.Where(b => b.DeathTime >= shift && b.SpawnTime <= end).OrderBy(b => b.SampleTime).ToArray())
            .Select(b => (b, sample: Ms(b.SampleTime - shift), age: Cs(b.SampleTime - b.SpawnTime))).OrderBy(x => x.sample).ThenBy(x => x.age).Select(x => x.b).ToArray();
        int count = bullets.Length;
        w.Write(Count, count);
        int[] sample = bullets.Select(b => Ms(b.SampleTime - shift)).ToArray();
        int[] age = bullets.Select(b => Cs(b.SampleTime - b.SpawnTime)).ToArray();
        int[] life = bullets.Select(b => Cs(b.DeathTime - b.SpawnTime)).ToArray();
        int[][] position = [Units(bullets, b => b.Position.X, BulletPositionUnit), Units(bullets, b => b.Position.Y, BulletPositionUnit), Units(bullets, b => b.Position.Z, BulletPositionUnit)];
        int[][] velocity = [Units(bullets, b => b.Velocity.X, BulletVelocityUnit), Units(bullets, b => b.Velocity.Y, BulletVelocityUnit), Units(bullets, b => b.Velocity.Z, BulletVelocityUnit)];
        int[] gravity = bullets.Select(b => Mm(b.GravityScale)).ToArray();

        for (int i = 0; i < count; i++) w.Write(BulletSample, sample[i] - (i > 0 ? sample[i - 1] : 0));
        for (int i = 0; i < count; i++) w.Write(BulletAge, age[i] - (i > 0 && sample[i] == sample[i - 1] ? age[i - 1] : 0));
        for (int i = 0; i < count; i++) w.Write(BulletLife, life[i] - (i > 0 ? life[i - 1] : 0));
        for (int c = 0; c < 3; c++)
            for (int i = 0; i < count; i++) w.Write(BulletX + c, position[c][i] - BulletPrediction(position[c], sample, age, i));
        for (int c = 0; c < 3; c++)
            for (int i = 0; i < count; i++) w.Write(BulletVelocityX + c, velocity[c][i] - (i > 0 ? velocity[c][i - 1] : 0));
        for (int i = 0; i < count; i++) w.Write(BulletGravity, gravity[i] - (i > 0 ? gravity[i - 1] : 0));
    }

    /// <summary>On the line through the two bullets before, by age, when all three are from one check; else the last one.</summary>
    internal static int BulletPrediction(int[] values, int[] sample, int[] age, int i)
    {
        if (i == 0) return 0;
        if (i >= 2 && sample[i] == sample[i - 1] && sample[i - 1] == sample[i - 2] && age[i - 1] != age[i - 2])
            return values[i - 1] + (int)RoundDiv((long)(values[i - 1] - values[i - 2]) * (age[i] - age[i - 1]), age[i - 1] - age[i - 2]);
        return values[i - 1];
    }

    static int[] Units(Recording.Bullet[] bullets, Func<Recording.Bullet, float> field, float unit) => bullets.Select(b => (int)MathF.Round(field(b) / unit)).ToArray();

    static void WriteHits(ValueWriter w, Recording recording, float shift, float end)
    {
        Recording.Hit[] hits = recording.Hits.Where(h => h.Time >= shift && h.Time <= end).OrderBy(h => h.Time).ToArray();
        int count = hits.Length;
        w.Write(Count, count);
        int[] time = hits.Select(h => (int)MathF.Round((h.Time - shift) * HitTimeSteps)).ToArray();
        int[][] position = [hits.Select(h => (int)MathF.Round(h.Position.X / HitPositionUnit)).ToArray(), hits.Select(h => (int)MathF.Round(h.Position.Y / HitPositionUnit)).ToArray(),
            hits.Select(h => (int)MathF.Round(h.Position.Z / HitPositionUnit)).ToArray()];
        for (int i = 0; i < count; i++) w.Write(HitTime, time[i] - (i > 0 ? time[i - 1] : 0));
        for (int c = 0; c < 3; c++)
            for (int i = 0; i < count; i++) w.Write(HitX + c, position[c][i] - (i > 0 ? position[c][i - 1] : 0));
        for (int i = 0; i < count; i++) w.Write(HitRadius, M(hits[i].Radius));
    }

    /// <summary>
    /// Health or fuel in whole percent, where it changes: the count, then per change the frames since the last one, as a
    /// difference from the gap before it, and the percent as a difference. It's unknown, which is -1, before the first.
    /// It's looked at on the first frame, then on the first frame at least an interval after the last look, or at once when
    /// it jumps, runs out, or becomes known or unknown.
    /// </summary>
    static void WriteLevel(ValueWriter w, Recording.Frame[] frames, int[] times, int vehicle, int index, int gapContext, int valueContext, int interval)
    {
        var changes = new List<(int Frame, int Percent)>();
        int last = -1, look = 0;
        for (int f = 0; f < frames.Length; f++)
        {
            int percent = frames[f].States[vehicle].Telemetry is { } telemetry ? Percent(telemetry[index]) : -1;
            // Between looks, only a jump, running out, or becoming known or unknown.
            if (times[f] < look && Math.Abs(percent - last) < FuelJump && (percent == 0) == (last == 0) && (percent < 0) == (last < 0)) continue;
            look = times[f] + interval;
            if (percent == last) continue;
            last = percent;
            changes.Add((f, percent));
        }
        w.Write(Count, changes.Count);
        int frame = 0, gap = 0, value = 0;
        foreach ((int Frame, int Percent) change in changes)
        {
            w.Write(gapContext, change.Frame - frame - gap);
            gap = change.Frame - frame;
            frame = change.Frame;
            w.Write(valueContext, change.Percent - value);
            value = change.Percent;
        }
    }

    static void ReadLevel(IValueReader r, Recording.Frame[] frames, int vehicle, int index, int gapContext, int valueContext)
    {
        int count = ReadCount(r);
        int frame = 0, gap = 0, value = 0, filled = 0, held = -1;
        for (int i = 0; i <= count; i++)
        {
            int next = frames.Length;
            if (i < count)
            {
                gap += r.Read(gapContext);
                next = frame + gap;
                if (gap < 0 || next >= frames.Length) throw new FormatException("A change past the last frame.");
                frame = next;
                value += r.Read(valueContext);
            }
            for (; filled < next; filled++) frames[filled].States[vehicle].Telemetry![index] = held < 0 ? float.NaN : held / 100f;
            held = value;
        }
    }

    /// <summary>Anything above nothing is at least 1%, so a plane on its last bit of health doesn't look dead. -1 is unknown.</summary>
    static int Percent(float value) => float.IsNaN(value) ? -1 : value <= 0f ? 0 : Math.Max((int)MathF.Round(value * 100f), 1);

    /// <summary>Guns, then their bursts by start time. A burst's life and first aim are differences from its gun's last burst, so a fixed gun's cost almost nothing.</summary>
    static void WriteBursts(ValueWriter w, Recording recording, float shift, float end)
    {
        (CompactBursts.Gun[] guns, CompactBursts.Burst[] bursts) = CompactBursts.Build(recording.Frames, recording.Bullets, recording.Gravity, shift, end);
        w.Write(Count, guns.Length);
        foreach (CompactBursts.Gun gun in guns)
            foreach (int field in new[] { gun.Vehicle, gun.X, gun.Y, gun.Z, gun.Speed, gun.Spread, gun.Gravity }) w.Write(GunField, field);
        w.Write(Count, bursts.Length);
        int lastStart = 0;
        var life = new int[guns.Length];
        var aim = new (int Yaw, int Pitch)[guns.Length];
        foreach (CompactBursts.Burst burst in bursts)
        {
            w.Write(BurstStart, burst.Start - lastStart);
            lastStart = burst.Start;
            w.Write(BurstLength, burst.Length);
            w.Write(BurstGun, burst.Gun);
            w.Write(BurstCount, burst.Count);
            w.Write(BurstLife, burst.Life - life[burst.Gun]);
            life[burst.Gun] = burst.Life;
            int code = 0;
            while (CompactBursts.AimCount(code) < burst.Aims.Length) code++;
            w.Write(AimCode, code);
            foreach ((int Yaw, int Pitch) next in burst.Aims)
            {
                w.Write(AimYaw, next.Yaw - aim[burst.Gun].Yaw);
                w.Write(AimPitch, next.Pitch - aim[burst.Gun].Pitch);
                aim[burst.Gun] = next;
            }
        }
    }

    /// <summary>Missiles and bombs. A guided weapon is stored like a vehicle without speed; a bomb is its release.</summary>
    static void WriteWeapons(ValueWriter w, Recording range, TextTable texts)
    {
        w.Write(Count, range.Weapons.Length);
        for (int t = 0; t < range.Weapons.Length; t++)
        {
            Recording.WeaponTrack track = range.Weapons[t];
            w.Write(WeaponField, (int)track.Kind);
            w.Write(WeaponField, track.Launcher);
            int start = Cs(track.Start);
            w.Write(WeaponField, start);
            w.Write(WeaponField, Math.Max(Cs(track.End) - start, 0));
            w.Write(WeaponField, track.Exploded ? 1 : 0);
            w.Write(WeaponField, M(track.EndPosition.X));
            w.Write(WeaponField, M(track.EndPosition.Y));
            w.Write(WeaponField, M(track.EndPosition.Z));
            w.Text(track.Name, texts);

            if (track.Kind == Recording.WeaponKind.Bomb)
            {
                w.Write(WeaponField, Cs(track.ReleaseTime));
                w.Write(WeaponField, M(track.ReleasePosition.X));
                w.Write(WeaponField, M(track.ReleasePosition.Y));
                w.Write(WeaponField, M(track.ReleasePosition.Z));
                w.Write(WeaponField, Dm(track.ReleaseVelocity.X));
                w.Write(WeaponField, Dm(track.ReleaseVelocity.Y));
                w.Write(WeaponField, Dm(track.ReleaseVelocity.Z));
                w.Write(WeaponField, (int)MathF.Round(track.Drag * DragScale));
                w.Write(WeaponField, (int)MathF.Round(track.FixedStep * StepScale));
                continue;
            }

            Recording.WeaponSample[] samples = range.WeaponSamples.Where(x => x.Track == t).OrderBy(x => x.Time).ToArray();
            int[] times = samples.Select(x => Cs(x.Time)).ToArray();
            w.Write(Count, samples.Length);
            for (int i = 0; i < times.Length; i++) w.Write(WeaponTime, times[i] - Linear(times, i));
            Quantized q = Quantize(samples.Select(x => new Recording.VehicleState(x.Position, x.Rotation, 0f)).ToArray(), hasSpeed: false);
            WriteTrack(w, q, times, WeaponGap, WeaponYaw, WeaponPositionGap, -1, WeaponX, false);
        }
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

    #endregion

    #region QUANTIZING AND THINNING

    /// <summary>A track's values on every frame: position in metres, yaw, pitch and roll in steps, unwrapped, and speed in 2 m/s.</summary>
    internal sealed class Quantized
    {
        public const int Yaw = 3, Pitch = 4, Roll = 5, Speed = 6;
        public readonly int[][] Values;
        public Quantized(int count, bool hasSpeed) => Values = Enumerable.Range(0, hasSpeed ? 7 : 6).Select(_ => new int[count]).ToArray();
        public Vector3 Position(int f) => new(Values[0][f], Values[1][f], Values[2][f]);
        public Quaternion Rotation(int f) => FromSteps(Values[Yaw][f], Values[Pitch][f], Values[Roll][f]);
    }

    /// <summary>Unity's order: yaw about Y, then pitch about X, then roll about Z, as Quaternion.Euler(pitch, yaw, roll).</summary>
    public static Quaternion FromSteps(int yaw, int pitch, int roll)
    {
        const float k = 2f * MathF.PI / Steps;
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * k) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * k)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll * k));
    }

    /// <summary>Yaw, pitch and roll in radians, the inverse of FromSteps: the nose gives yaw and pitch, then the rest is roll.</summary>
    public static (float yaw, float pitch, float roll) ToAngles(Quaternion q)
    {
        Vector3 forward = Vector3.Transform(Vector3.UnitZ, q);
        float yaw = MathF.Atan2(forward.X, forward.Z);
        float pitch = -MathF.Asin(Math.Clamp(forward.Y, -1f, 1f));
        Quaternion noRoll = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch);
        Quaternion roll = Quaternion.Inverse(noRoll) * q;
        return (yaw, pitch, 2f * MathF.Atan2(roll.Z, roll.W));
    }

    static Quantized Quantize(Recording.VehicleState[] states, bool hasSpeed = true)
    {
        var q = new Quantized(states.Length, hasSpeed);
        const float k = Steps / (2f * MathF.PI);
        for (int f = 0; f < states.Length; f++)
        {
            Recording.VehicleState state = states[f];
            q.Values[0][f] = M(state.Position.X);
            q.Values[1][f] = M(state.Position.Y);
            q.Values[2][f] = M(state.Position.Z);
            (float yaw, float pitch, float roll) = ToAngles(state.Rotation);
            int[] angles = [(int)MathF.Round(yaw * k), (int)MathF.Round(pitch * k), (int)MathF.Round(roll * k)];
            for (int c = 0; c < 3; c++)
                q.Values[Quantized.Yaw + c][f] = f == 0 ? angles[c] : Unwrap(angles[c], q.Values[Quantized.Yaw + c][f - 1]);
            if (hasSpeed) q.Values[Quantized.Speed][f] = (int)MathF.Round(state.TrueAirSpeed / SpeedUnit);
        }
        return q;
    }

    /// <summary>The angle a whole number of turns from the given one that's nearest the last, so turning past 180° doesn't jump.</summary>
    public static int Unwrap(int angle, int last)
    {
        int delta = ((angle - last) % Steps + Steps) % Steps;
        if (delta > Steps / 2) delta -= Steps;
        return last + delta;
    }

    /// <summary>
    /// Picks the frames to keep. A greedy pass skips as far ahead as it can, guessing the tangents. Then the frames are
    /// rebuilt from the kept ones exactly as a reader would, and any frame still out of tolerance is kept, until none is.
    /// Then Prune takes out the ones that weren't needed after all.
    /// </summary>
    static int[] Keep(Quantized q, int[] times, Part part)
    {
        int count = times.Length;
        if (count <= 2) return Enumerable.Range(0, count).ToArray();
        var keep = new bool[count];
        keep[0] = keep[count - 1] = true;
        int a = 0;
        while (a < count - 1)
        {
            int b = a + 1;
            bool still = Same(q, part, a, b);
            while (b + 1 < count)
            {
                still = still && Same(q, part, a, b + 1);
                if (!still && (b + 1 - a > MaxGap || !Fits(q, times, part, a, b + 1))) break;
                b++;
            }
            keep[b] = true;
            a = b;
        }
        for (int pass = 0; pass < 16; pass++)
        {
            int[] kept = Indices(keep);
            bool added = false;
            CompactV2.Rebuild(kept, times, k => q.Position(kept[k]), k => q.Rotation(kept[k]), (f, position, rotation) =>
            {
                if (keep[f]) return;
                if (part == Part.Position ? Vector3.Distance(position, q.Position(f)) > PositionTolerance : CompactV2.Angle(rotation, q.Rotation(f)) > RotationTolerance)
                {
                    keep[f] = true;
                    added = true;
                }
            });
            if (!added) break;
        }
        return Prune(q, times, part, Indices(keep));
    }

    /// <summary>
    /// Takes out each kept frame the tolerance holds without, and swaps two for the one halfway between them where that
    /// does. Goes through once, so only the two frames before and the few after one matter, and it works in place.
    /// </summary>
    static int[] Prune(Quantized q, int[] times, Part part, int[] kept)
    {
        int last = kept.Length - 1;
        if (last < 2) return kept;
        kept = (int[])kept.Clone();
        int count = 1; // Kept for good, at the front.

        // Whether the frames between a and b hold, with the kept frames before and after them.
        bool Holds(int before, int a, int b, int after)
        {
            if (b - a < 2) return true;
            if (b - a > MaxGap) return false; // A still stretch. Its ends stay as they are.
            return part == Part.Position ? PositionsFit(q, times, before, a, b, after) : RotationsFit(q, times, a, b);
        }
        int At(int i) => kept[Math.Min(i, last)];
        int Before(int back) => kept[Math.Max(count - back, 0)];

        for (int r = 1; r < last; r++)
        {
            int frame = kept[r], previous = Before(1), next = At(r + 1), second = At(r + 2);
            if (Holds(Before(2), previous, next, second) && Holds(Before(3), Before(2), previous, next) && Holds(previous, next, second, At(r + 3))) continue;

            if (r + 1 < last)
            {
                int middle = (frame + next) / 2;
                if (Holds(Before(2), previous, middle, second) && Holds(previous, middle, second, At(r + 3))
                    && Holds(Before(3), Before(2), previous, middle) && Holds(middle, second, At(r + 3), At(r + 4)))
                {
                    kept[r + 1] = middle; // It's looked at next.
                    continue;
                }
            }
            kept[count++] = frame;
        }
        kept[count++] = kept[last];
        return kept[..count];
    }

    /// <summary>What's kept on frames of its own.</summary>
    enum Part
    {
        Position, // And the speed.
        Rotation,
    }

    static bool Fits(Quantized q, int[] times, Part part, int a, int b) =>
        part == Part.Position ? PositionsFit(q, times, Math.Max(a - 1, 0), a, b, Math.Min(b + 1, times.Length - 1)) : RotationsFit(q, times, a, b);

    static bool PositionsFit(Quantized q, int[] times, int before, int a, int b, int after)
    {
        Vector3 p0 = q.Position(a), p1 = q.Position(b);
        float length = times[b] - times[a];
        Vector3 m0 = CompactV2.Tangent(q.Position(before), p1, times[before], times[b], length);
        Vector3 m1 = CompactV2.Tangent(p0, q.Position(after), times[a], times[after], length);
        for (int f = a + 1; f < b; f++)
            if (Vector3.Distance(CompactV2.Hermite(p0, p1, m0, m1, (times[f] - times[a]) / length), q.Position(f)) > PositionTolerance) return false;
        return true;
    }

    static bool RotationsFit(Quantized q, int[] times, int a, int b)
    {
        float length = times[b] - times[a];
        Quaternion q0 = q.Rotation(a), q1 = q.Rotation(b);
        for (int f = a + 1; f < b; f++)
            if (CompactV2.Angle(Quaternion.Slerp(q0, q1, (times[f] - times[a]) / length), q.Rotation(f)) > RotationTolerance) return false;
        return true;
    }

    static bool Same(Quantized q, Part part, int a, int b)
    {
        for (int c = 0; c < q.Values.Length; c++)
            if (c is Quantized.Yaw or Quantized.Pitch or Quantized.Roll == (part == Part.Rotation) && q.Values[c][a] != q.Values[c][b]) return false;
        return true;
    }

    static int[] Indices(bool[] keep) => Enumerable.Range(0, keep.Length).Where(f => keep[f]).ToArray();

    #endregion

    #region DECODING

    /// <summary>What a saved recording's list shows, read from the header alone. Version 1 has no length or name, so they're 0 and empty.</summary>
    public sealed record Summary(DateTime StartUtc, float Length, string RecordedBy);

    public static Summary Peek(byte[] data)
    {
        try
        {
            return PeekAny(data);
        }
        catch (ArgumentException e)
        {
            throw new FormatException($"The recording is damaged: {e.Message}", e);
        }
    }

    static Summary PeekAny(byte[] data)
    {
        var r = new CompactV2.BitReader(data);
        foreach (byte b in _magic)
            if (r.Bits(8) != b) throw new FormatException("Not a compact recording.");
        int version = r.UInt();
        if (version < 3)
        {
            CompactV2.Summary old = CompactV2.Peek(data);
            return new Summary(old.StartUtc, old.Length, old.RecordedBy);
        }
        if (version > Version) throw new FormatException($"Unsupported compact version {version}.");
        r.UInt();
        if (version >= 4) r.UInt();
        r.Int();
        r.Int();
        r.Int();
        DateTime start = DateTime.UnixEpoch.AddMilliseconds(r.UInt() * 1000L + r.UInt());
        float length = r.UInt() / 100f;
        r.Int();
        r.Int();
        r.Int();
        return new Summary(start, length, HeaderText(r, version >= 7 ? new TextTable() : null));
    }

    static string HeaderText(CompactV2.BitReader r, TextTable texts)
    {
        if (texts == null) return r.Text();
        int reference = r.UInt();
        return reference == TextTable.New ? texts.Add(r.Text()) : texts.Get(reference);
    }

    /// <summary>Which coder a version 3 recording uses.</summary>
    public static Coder CoderOf(byte[] data)
    {
        var r = new CompactV2.BitReader(data);
        for (int i = 0; i < 4; i++) r.Bits(8);
        if (r.UInt() < 3) throw new FormatException("Versions 1 and 2 have no coder.");
        return (Coder)r.UInt();
    }

    /// <summary>Decodes a compact recording of any version, rebuilding every vehicle's frames on the full frame grid.</summary>
    public static Recording Decode(byte[] data)
    {
        try
        {
            return DecodeAny(data);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException or DivideByZeroException or OutOfMemoryException)
        {
            throw new FormatException($"The recording is damaged: {e.Message}", e);
        }
    }

    static Recording DecodeAny(byte[] data)
    {
        var r = new CompactV2.BitReader(data);
        foreach (byte b in _magic)
            if (r.Bits(8) != b) throw new FormatException("Not a compact recording.");
        int version = r.UInt();
        if (version < 3) return CompactV2.Decode(data);
        if (version > Version) throw new FormatException($"Unsupported compact version {version}. This converter reads versions 1 to {Version}.");
        if (version >= 6)
        {
            if (data.Length < _checksumBytes || Checksum(data.AsSpan(0, data.Length - _checksumBytes)) != BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(data.Length - _checksumBytes)))
                throw new FormatException("The compact recording is damaged: its checksum doesn't match.");
            data = data[..^_checksumBytes];
            r = new CompactV2.BitReader(data);
            for (int i = 0; i < _magic.Length; i++) r.Bits(8);
            r.UInt();
        }

        var coder = (Coder)r.UInt();
        var detail = version >= 4 ? (BulletDetail)r.UInt() : BulletDetail.All;
        if (detail is not (BulletDetail.All or BulletDetail.Bursts)) throw new FormatException($"Unknown bullet detail {(int)detail}.");
        double latitude = r.Int() / 1e7;
        double longitude = r.Int() / 1e7;
        double seaLevel = r.Int() / 1000.0;
        DateTime start = DateTime.UnixEpoch.AddMilliseconds(r.UInt() * 1000L + r.UInt());
        r.UInt(); // The length. The frame times say it too.
        var gravity = new Vector3(r.Int() / 1000f, r.Int() / 1000f, r.Int() / 1000f);
        TextTable texts = version >= 7 ? new TextTable() : null;
        string recordedBy = HeaderText(r, texts);
        var vehicles = new Recording.Vehicle[r.Count()];
        for (int v = 0; v < vehicles.Length; v++)
        {
            vehicles[v] = new Recording.Vehicle(HeaderText(r, texts), HeaderText(r, texts), HeaderText(r, texts), HeaderText(r, texts), HeaderText(r, texts));
            if (version >= 5) vehicles[v] = vehicles[v] with { FullFuelKilograms = r.UInt() };
            if (version >= 9) vehicles[v] = vehicles[v] with { Centre = new Vector3(r.Int() / 100f, r.Int() / 100f, r.Int() / 100f) };
        }

        int payload = (r.BitPosition + 7) / 8;
        IValueReader values = coder switch
        {
            Coder.Range => new RangeReader(data, payload, version >= 7),
            Coder.Huffman => new HuffmanReader(new CompactV2.BitReader(data[payload..]), ContextsIn(version)),
            _ => throw new FormatException($"Unknown coder {(int)coder}."),
        };

        int frameCount = ReadCount(values, MaxCount / Math.Max(vehicles.Length, 1));
        var times = new int[frameCount];
        for (int f = 0; f < frameCount; f++) times[f] = values.Read(FrameTime) + Linear(times, f);

        var states = new Recording.VehicleState[frameCount, vehicles.Length];
        for (int v = 0; v < vehicles.Length; v++)
        {
            Track track = ReadTrack(values, times, KeptGap, Yaw, PositionGap, Speed, PositionX, true, version);
            if (track.Moved.Length == 0 || track.Turned.Length == 0)
            {
                if (frameCount > 0) throw new FormatException("A vehicle without frames.");
                continue;
            }
            int vehicle = v;
            int[] kept = track.Moved;
            int[][] channels = track.Channels;
            Rebuild(track, times, (f, position, rotation) =>
                {
                    // Speed is only for Tacview, so it's a straight line between kept frames.
                    int[] speeds = channels[Quantized.Speed];
                    int k = Array.BinarySearch(kept, f);
                    float speed;
                    if (k >= 0) speed = speeds[k];
                    else
                    {
                        int after = ~k;
                        if (after == 0) speed = speeds[0];
                        else if (after == kept.Length) speed = speeds[^1];
                        else
                        {
                            float s = (float)(times[f] - times[kept[after - 1]]) / (times[kept[after]] - times[kept[after - 1]]);
                            speed = speeds[after - 1] + (speeds[after] - speeds[after - 1]) * s;
                        }
                    }
                    states[f, vehicle] = new Recording.VehicleState(position, rotation, speed * SpeedUnit);
                });
        }
        var frames = new Recording.Frame[frameCount];
        for (int f = 0; f < frameCount; f++)
        {
            var frameStates = new Recording.VehicleState[vehicles.Length];
            for (int v = 0; v < vehicles.Length; v++) frameStates[v] = states[f, v];
            frames[f] = new Recording.Frame(times[f] / 100f, frameStates);
        }

        if (version >= 5)
            for (int v = 0; v < vehicles.Length; v++)
            {
                foreach (Recording.Frame frame in frames)
                {
                    var telemetry = new float[Recording.TelemetryIndex.Count];
                    Array.Fill(telemetry, float.NaN);
                    frame.States[v] = frame.States[v] with { Telemetry = telemetry };
                }
                ReadLevel(values, frames, v, Recording.TelemetryIndex.Health, HealthGap, HealthValue);
                ReadLevel(values, frames, v, Recording.TelemetryIndex.Fuel, FuelGap, FuelValue);
            }

        Recording.Bullet[] bullets = detail == BulletDetail.Bursts ? ReadBursts(values, frames, vehicles.Length) : ReadBullets(values);
        Recording.Hit[] hits = detail == BulletDetail.Bursts ? [] : ReadHits(values);
        var events = new Recording.VehicleEvent[ReadCount(values)];
        int time = 0;
        for (int i = 0; i < events.Length; i++)
        {
            time += values.Read(EventTime);
            var kind = (Recording.EventKind)values.Read(EventKind);
            int vehicle = values.Read(EventVehicle), other = values.Read(EventOther);
            events[i] = new Recording.VehicleEvent(time / (version >= 7 ? 100f : 1000f), kind, vehicle, other, ReadText(values, texts));
        }
        (Recording.WeaponTrack[] weapons, Recording.WeaponSample[] weaponSamples) = ReadWeapons(values, texts, version);

        return new Recording
        {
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
            Source = detail == BulletDetail.Bursts ? Recording.Quality.CompactBursts : Recording.Quality.Compact,
        };
    }

    /// <summary>A count, which can't be more than a recording could hold, so damage can't ask for gigabytes.</summary>
    static int ReadCount(IValueReader r, int most = MaxCount, int context = Count)
    {
        int count = r.Read(context);
        if (count < 0 || count > most) throw new FormatException($"A count of {count}.");
        return count;
    }

    static Recording.Bullet[] ReadBursts(IValueReader r, Recording.Frame[] frames, int vehicleCount)
    {
        var guns = new CompactBursts.Gun[ReadCount(r)];
        for (int g = 0; g < guns.Length; g++)
        {
            guns[g] = new CompactBursts.Gun(r.Read(GunField), r.Read(GunField), r.Read(GunField), r.Read(GunField), r.Read(GunField), r.Read(GunField), r.Read(GunField));
            if (guns[g].Vehicle < -1 || guns[g].Vehicle >= vehicleCount) throw new FormatException($"A gun on vehicle {guns[g].Vehicle} of {vehicleCount}.");
        }
        var bursts = new CompactBursts.Burst[ReadCount(r)];
        int start = 0;
        long bullets = 0;
        var life = new int[guns.Length];
        var aim = new (int Yaw, int Pitch)[guns.Length];
        for (int b = 0; b < bursts.Length; b++)
        {
            start += r.Read(BurstStart);
            int length = r.Read(BurstLength), gun = r.Read(BurstGun), count = r.Read(BurstCount);
            if (gun < 0 || gun >= guns.Length || count < 1) throw new FormatException("A burst that doesn't fit its guns.");
            if ((bullets += count) > MaxCount) throw new FormatException("More bullets than a recording could hold.");
            life[gun] += r.Read(BurstLife);
            int code = r.Read(AimCode);
            if (code is < 0 or > CompactBursts.MaxAimCode) throw new FormatException($"Unknown aim code {code}.");
            var aims = new (int, int)[CompactBursts.AimCount(code)];
            for (int k = 0; k < aims.Length; k++)
                aims[k] = aim[gun] = (aim[gun].Yaw + r.Read(AimYaw), aim[gun].Pitch + r.Read(AimPitch));
            bursts[b] = new CompactBursts.Burst(start, length, gun, count, life[gun], aims);
        }
        return CompactBursts.Rebuild(frames, guns, bursts);
    }

    /// <summary>
    /// A track as it was kept: the frames with a position and the ones with a rotation, which are the same before version 8,
    /// and the values on them by channel.
    /// </summary>
    sealed record Track(int[] Moved, int[] Turned, int[][] Channels)
    {
        public Vector3 Position(int k) => new(Channels[0][k], Channels[1][k], Channels[2][k]);
        public Quaternion Rotation(int k) => FromSteps(Channels[Quantized.Yaw][k], Channels[Quantized.Pitch][k], Channels[Quantized.Roll][k]);
    }

    /// <summary>A track, as WriteTrack wrote it, or as version 7 and before did.</summary>
    static Track ReadTrack(IValueReader r, int[] times, int gapContext, int yawContext, int positionGapContext, int speedContext, int positionContext,
        bool hasSpeed, int version)
    {
        bool apart = version >= 8;
        (int[] turned, int[] turnedTimes) = ReadKept(r, times, gapContext);
        var channels = new int[hasSpeed ? 7 : 6][];
        for (int c = Quantized.Yaw; c <= Quantized.Roll; c++)
        {
            channels[c] = new int[turned.Length];
            for (int i = 0; i < turned.Length; i++) channels[c][i] = r.Read(yawContext + c - Quantized.Yaw) + ByTime(channels[c], turnedTimes, i);
        }
        (int[] moved, int[] movedTimes) = apart ? ReadKept(r, times, positionGapContext) : (turned, turnedTimes);
        int k = moved.Length;
        if (hasSpeed)
        {
            int[] speeds = channels[Quantized.Speed] = new int[k];
            for (int i = 0; i < k; i++) speeds[i] = r.Read(speedContext) + ByTime(speeds, movedTimes, i);
        }
        int[][] steps = !hasSpeed ? null : apart ? NoseSteps(channels[Quantized.Yaw..(Quantized.Roll + 1)], turnedTimes, channels[Quantized.Speed], movedTimes) : NoseSteps(channels, movedTimes);
        for (int c = 0; c < 3; c++)
        {
            channels[c] = new int[k];
            for (int i = 0; i < k; i++) channels[c][i] = r.Read(positionContext + c) + PredictPosition(channels[c], movedTimes, steps?[c], i, hasSpeed && version >= 7);
        }
        return new Track(moved, turned, channels);
    }

    static (int[] kept, int[] times) ReadKept(IValueReader r, int[] times, int gapContext)
    {
        var kept = new int[ReadCount(r, times.Length)];
        for (int i = 0; i < kept.Length; i++) kept[i] = r.Read(gapContext) + (i == 0 ? 0 : kept[i - 1] + 1);
        return (kept, kept.Select(f => times[f]).ToArray());
    }

    /// <summary>Every frame's position from the kept ones, and its rotation from those.</summary>
    static void Rebuild(Track track, int[] times, Action<int, Vector3, Quaternion> set)
    {
        var positions = new Vector3[times.Length];
        CompactV2.Rebuild(track.Moved, times, track.Position, _ => Quaternion.Identity, (f, position, _) => positions[f] = position);
        CompactV2.Rebuild(track.Turned, times, _ => Vector3.Zero, track.Rotation, (f, _, rotation) => set(f, positions[f], rotation));
    }

    static Recording.Bullet[] ReadBullets(IValueReader r)
    {
        int count = ReadCount(r);
        var sample = new int[count];
        var age = new int[count];
        var life = new int[count];
        for (int i = 0; i < count; i++) sample[i] = r.Read(BulletSample) + (i > 0 ? sample[i - 1] : 0);
        for (int i = 0; i < count; i++) age[i] = r.Read(BulletAge) + (i > 0 && sample[i] == sample[i - 1] ? age[i - 1] : 0);
        for (int i = 0; i < count; i++) life[i] = r.Read(BulletLife) + (i > 0 ? life[i - 1] : 0);
        var position = new int[3][];
        for (int c = 0; c < 3; c++)
        {
            position[c] = new int[count];
            for (int i = 0; i < count; i++) position[c][i] = r.Read(BulletX + c) + BulletPrediction(position[c], sample, age, i);
        }
        var velocity = new int[3][];
        for (int c = 0; c < 3; c++)
        {
            velocity[c] = new int[count];
            for (int i = 0; i < count; i++) velocity[c][i] = r.Read(BulletVelocityX + c) + (i > 0 ? velocity[c][i - 1] : 0);
        }
        var gravity = new int[count];
        for (int i = 0; i < count; i++) gravity[i] = r.Read(BulletGravity) + (i > 0 ? gravity[i - 1] : 0);

        var bullets = new Recording.Bullet[count];
        for (int i = 0; i < count; i++)
        {
            float sampleTime = sample[i] / 1000f, spawn = sampleTime - age[i] / 100f;
            bullets[i] = new Recording.Bullet(sampleTime, spawn, spawn + life[i] / 100f, (uint)i,
                new Vector3(position[0][i], position[1][i], position[2][i]) * BulletPositionUnit,
                new Vector3(velocity[0][i], velocity[1][i], velocity[2][i]) * BulletVelocityUnit, gravity[i] / 1000f);
        }
        return bullets;
    }

    static Recording.Hit[] ReadHits(IValueReader r)
    {
        int count = ReadCount(r);
        var time = new int[count];
        for (int i = 0; i < count; i++) time[i] = r.Read(HitTime) + (i > 0 ? time[i - 1] : 0);
        var position = new int[3][];
        for (int c = 0; c < 3; c++)
        {
            position[c] = new int[count];
            for (int i = 0; i < count; i++) position[c][i] = r.Read(HitX + c) + (i > 0 ? position[c][i - 1] : 0);
        }
        var hits = new Recording.Hit[count];
        for (int i = 0; i < count; i++)
            hits[i] = new Recording.Hit(time[i] / HitTimeSteps, new Vector3(position[0][i], position[1][i], position[2][i]) * HitPositionUnit, r.Read(HitRadius));
        return hits;
    }

    static (Recording.WeaponTrack[], Recording.WeaponSample[]) ReadWeapons(IValueReader r, TextTable texts, int version)
    {
        var tracks = new Recording.WeaponTrack[ReadCount(r)];
        var samples = new List<Recording.WeaponSample>();
        for (int t = 0; t < tracks.Length; t++)
        {
            var kind = (Recording.WeaponKind)r.Read(WeaponField);
            int launcher = r.Read(WeaponField);
            int start = r.Read(WeaponField);
            int end = start + r.Read(WeaponField);
            bool exploded = r.Read(WeaponField) != 0;
            var endPosition = new Vector3(r.Read(WeaponField), r.Read(WeaponField), r.Read(WeaponField));
            string name = ReadText(r, texts);

            if (kind == Recording.WeaponKind.Bomb)
            {
                float releaseTime = r.Read(WeaponField) / 100f;
                var releasePosition = new Vector3(r.Read(WeaponField), r.Read(WeaponField), r.Read(WeaponField));
                var releaseVelocity = new Vector3(r.Read(WeaponField), r.Read(WeaponField), r.Read(WeaponField)) / 10f;
                float drag = r.Read(WeaponField) / DragScale, step = r.Read(WeaponField) / StepScale;
                tracks[t] = new Recording.WeaponTrack(kind, name, launcher, start / 100f, end / 100f, exploded, endPosition, releaseTime, releasePosition, releaseVelocity, drag, step);
                continue;
            }

            tracks[t] = new Recording.WeaponTrack(kind, name, launcher, start / 100f, end / 100f, exploded, endPosition, 0f, Vector3.Zero, Vector3.Zero, 0f, 0f);
            int count = ReadCount(r);
            var times = new int[count];
            for (int i = 0; i < count; i++) times[i] = r.Read(WeaponTime) + Linear(times, i);
            Track path = ReadTrack(r, times, WeaponGap, WeaponYaw, WeaponPositionGap, -1, WeaponX, false, version);
            if (path.Moved.Length == 0 || path.Turned.Length == 0) continue;
            int weapon = t;
            Rebuild(path, times, (f, position, rotation) => samples.Add(new Recording.WeaponSample(times[f] / 100f, weapon, position, rotation)));
        }
        return (tracks, samples.OrderBy(x => x.Time).ToArray());
    }

    #endregion

    #region UNITS

    static int Ms(float seconds) => (int)MathF.Round(seconds * 1000f);
    static int Cs(float seconds) => (int)MathF.Round(seconds * 100f);
    static int Mm(float units) => (int)MathF.Round(units * 1000f);
    static int M(float metres) => (int)MathF.Round(metres);
    static int Dm(float metres) => (int)MathF.Round(metres * 10f);

    #endregion
}
