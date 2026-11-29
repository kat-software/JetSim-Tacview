using System.Numerics;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>
/// Shooting as bursts instead of bullets: when each gun fired, how many recorded bullets, and where it aimed relative to
/// its vehicle. Bullets are made up from that and the vehicle's flight, so they only look right; none is a real one.
/// </summary>
/// <remarks>
/// Everything about a gun comes from its bullets, so angled guns and turrets need no setup. The aim is stored at evenly
/// spaced moments of a burst, one for a fixed gun and more for a turret that turns. TV_CompactWriter and TV_CompactReader
/// do the same in Udon.
/// </remarks>
public static class CompactBursts
{
    public const int AimSteps = 2048; // Per turn, so 0.18° each.
    public const float BurstGap = 1f; // Seconds between a gun's shots that start a new burst.
    public const float RepeatGap = 0.1f; // Seconds within which a gun's bullet with the same ID is the same bullet.
    public const float GoodFit = 5f; // Aim steps of error, rms, that are good enough without another aim.
    public const int MaxAimCode = 6; // 33 aims.
    const float StepsPerRadian = AimSteps / (2f * MathF.PI);

    /// <summary>A vehicle of -1 is a gun that isn't on one, in the world's axes. Offset is in decimetres, spread in 1/1000 rad, gravity scale in 1/1000.</summary>
    public sealed record Gun(int Vehicle, int X, int Y, int Z, int Speed, int Spread, int Gravity);

    /// <summary>Times in hundredths of a second. Aims are (yaw, pitch) in steps, relative to the vehicle.</summary>
    public sealed record Burst(int Start, int Length, int Gun, int Count, int Life, (int Yaw, int Pitch)[] Aims);

    /// <summary>How many aims a code stands for: 1, 2, 3, 5, 9, 17 or 33.</summary>
    public static int AimCount(int code) => code == 0 ? 1 : (1 << (code - 1)) + 1;

    /// <summary>A vehicle's position, rotation and velocity between frames. Velocity is the frames' central differences.</summary>
    public static (Vector3 Position, Quaternion Rotation, Vector3 Velocity) Pose(Recording.Frame[] frames, int vehicle, float time)
    {
        if (vehicle < 0) return (Vector3.Zero, Quaternion.Identity, Vector3.Zero);
        int last = frames.Length - 1;
        int a = 0;
        while (a + 2 <= last && frames[a + 1].Time <= time) a++;
        if (last == 0) return (frames[0].States[vehicle].Position, frames[0].States[vehicle].Rotation, Vector3.Zero);
        float length = frames[a + 1].Time - frames[a].Time;
        float s = length > 0f ? Math.Clamp((time - frames[a].Time) / length, 0f, 1f) : 0f;
        Recording.VehicleState from = frames[a].States[vehicle], to = frames[a + 1].States[vehicle];
        return (Vector3.Lerp(from.Position, to.Position, s), Quaternion.Slerp(from.Rotation, to.Rotation, s), Vector3.Lerp(Velocity(a), Velocity(a + 1), s));

        Vector3 Velocity(int f)
        {
            int before = Math.Max(f - 1, 0), after = Math.Min(f + 1, last);
            float span = frames[after].Time - frames[before].Time;
            return span > 0f ? (frames[after].States[vehicle].Position - frames[before].States[vehicle].Position) / span : Vector3.Zero;
        }
    }

    /// <summary>The bursts of the bullets that spawned in a range. Every bullet has to say which gun fired it. Times start at shift.</summary>
    public static (Gun[] Guns, Burst[] Bursts) Build(Recording.Frame[] frames, IEnumerable<Recording.Bullet> bullets, Vector3 gravity, float shift, float end)
    {
        var guns = new List<Gun>();
        var bursts = new List<Burst>();
        foreach (IGrouping<int, Recording.Bullet> fired in bullets.Where(b => b.SpawnTime >= shift && b.SpawnTime <= end).GroupBy(b => b.Gun).OrderBy(g => g.Key))
        {
            var shots = new List<Recording.Bullet>();
            foreach (Recording.Bullet b in fired.OrderBy(b => b.SpawnTime))
                if (!Enumerable.Reverse(shots).TakeWhile(x => b.SpawnTime - x.SpawnTime < RepeatGap).Any(x => x.Id == b.Id)) shots.Add(b);

            int vehicle = shots[0].Vehicle;
            float gravityScale = shots[0].GravityScale;
            Vector3 offsetSum = Vector3.Zero;
            double speedSum = 0, errorSum = 0;
            var aims = new Vector2[shots.Count];
            for (int i = 0; i < shots.Count; i++)
            {
                Recording.Bullet b = shots[i];
                float age = b.SampleTime - b.SpawnTime;
                Vector3 fall = gravity * b.GravityScale;
                Vector3 velocity = b.Velocity - fall * age;
                Vector3 position = b.Position - velocity * age - fall * (0.5f * age * age);
                var pose = Pose(frames, vehicle, b.SpawnTime);
                Quaternion inverse = Quaternion.Inverse(pose.Rotation);
                offsetSum += Vector3.Transform(position - pose.Position, inverse);
                Vector3 relative = Vector3.Transform(velocity - pose.Velocity, inverse);
                float speed = relative.Length();
                speedSum += speed;
                if (speed < 0.01f) continue;
                aims[i] = new Vector2(MathF.Atan2(relative.X, relative.Z), -MathF.Asin(Math.Clamp(relative.Y / speed, -1f, 1f))) * StepsPerRadian;
            }

            for (int first = 0; first < shots.Count;)
            {
                int past = first + 1;
                while (past < shots.Count && shots[past].SpawnTime - shots[past - 1].SpawnTime <= BurstGap) past++;
                int count = past - first;
                float lifeSum = 0f;
                for (int i = first; i < past; i++)
                {
                    lifeSum += shots[i].DeathTime - shots[i].SpawnTime;
                    // Yaw a whole number of turns from the shot before's, so turning past behind doesn't jump.
                    if (i > first) aims[i].X -= MathF.Round((aims[i].X - aims[i - 1].X) / AimSteps) * AimSteps;
                }
                int start = Cs(shots[first].SpawnTime - shift);
                ((int, int)[] fit, double error) = Fit(aims, first, count);
                errorSum += error;
                bursts.Add(new Burst(start, Cs(shots[past - 1].SpawnTime - shift) - start, guns.Count, count, Math.Max(Cs(lifeSum / count), 1), fit));
                first = past;
            }

            Vector3 offset = offsetSum / shots.Count * 10f;
            guns.Add(new Gun(vehicle, Round(offset.X), Round(offset.Y), Round(offset.Z), Round((float)(speedSum / shots.Count)),
                Round(MathF.Sqrt((float)(errorSum / (2 * shots.Count))) / StepsPerRadian * 1000f), Round(gravityScale * 1000f)));
        }
        return (guns.ToArray(), bursts.OrderBy(b => b.Start).ToArray());
    }

    /// <summary>The fewest evenly spaced aims that follow the shots about as well as more would, and the sum of their squared errors.</summary>
    static ((int, int)[] Aims, double Error) Fit(Vector2[] aims, int first, int count)
    {
        (int, int)[] best = [];
        double bestError = double.MaxValue;
        for (int code = 0; code <= MaxAimCode; code++)
        {
            int n = AimCount(code);
            if (code > 0 && n * 2 > count) break;
            // Least squares: each shot is a blend of two neighbouring aims, so the equations only tie neighbours together,
            // and one pass down and one back up solves them.
            var sums = new Vector2[n];
            var own = new float[n];
            var shared = new float[n];
            for (int i = 0; i < count; i++)
            {
                (int k, float s) = At(i, count, n);
                sums[k] += aims[first + i] * (1f - s);
                own[k] += (1f - s) * (1f - s);
                if (k + 1 >= n) continue;
                sums[k + 1] += aims[first + i] * s;
                own[k + 1] += s * s;
                shared[k] += s * (1f - s);
            }
            for (int k = 1; k < n; k++)
            {
                float factor = shared[k - 1] / own[k - 1];
                own[k] -= factor * shared[k - 1];
                sums[k] -= sums[k - 1] * factor;
            }
            var keys = new (int, int)[n];
            for (int k = n - 1; k >= 0; k--)
            {
                if (k + 1 < n) sums[k] -= sums[k + 1] * shared[k];
                sums[k] /= own[k];
                keys[k] = (Round(sums[k].X), Round(sums[k].Y));
            }
            double error = 0;
            for (int i = 0; i < count; i++)
            {
                (int k, float s) = At(i, count, n);
                (int Yaw, int Pitch) a = keys[k], b = keys[Math.Min(k + 1, n - 1)];
                error += (aims[first + i] - new Vector2(a.Yaw + (b.Yaw - a.Yaw) * s, a.Pitch + (b.Pitch - a.Pitch) * s)).LengthSquared();
            }
            // More aims have to be clearly better, or they're only following the gun's spread.
            if (error < bestError * 0.5)
            {
                best = keys;
                bestError = error;
            }
            if (bestError / (2 * count) <= GoodFit * GoodFit) break;
        }
        return (best, bestError);
    }

    /// <summary>The aim before shot i of a burst, and how far it is to the next one.</summary>
    static (int Key, float Between) At(int i, int count, int aims)
    {
        if (aims == 1 || count < 2) return (0, 0f);
        float u = (float)i * (aims - 1) / (count - 1);
        int k = Math.Min((int)u, aims - 1);
        return (k, u - k);
    }

    /// <summary>The bullets the bursts stand for, evenly spaced over each burst, with the gun's spread.</summary>
    public static Recording.Bullet[] Rebuild(Recording.Frame[] frames, Gun[] guns, Burst[] bursts)
    {
        var bullets = new List<Recording.Bullet>();
        for (int b = 0; b < bursts.Length; b++)
        {
            Burst burst = bursts[b];
            Gun gun = guns[burst.Gun];
            for (int i = 0; i < burst.Count; i++)
            {
                float time = burst.Count > 1 ? (burst.Start + (float)burst.Length * i / (burst.Count - 1)) / 100f : burst.Start / 100f;
                (int k, float s) = At(i, burst.Count, burst.Aims.Length);
                (int Yaw, int Pitch) from = burst.Aims[k], to = burst.Aims[Math.Min(k + 1, burst.Aims.Length - 1)];
                (float jitterYaw, float jitterPitch) = Jitter(b, i);
                float spread = gun.Spread / 1000f * 1.732f; // Evenly spread noise this wide has the spread as its rms.
                float yaw = (from.Yaw + (to.Yaw - from.Yaw) * s) / StepsPerRadian + jitterYaw * spread;
                float pitch = (from.Pitch + (to.Pitch - from.Pitch) * s) / StepsPerRadian + jitterPitch * spread;
                var direction = new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), -MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
                var pose = Pose(frames, gun.Vehicle, time);
                Vector3 position = pose.Position + Vector3.Transform(new Vector3(gun.X, gun.Y, gun.Z) / 10f, pose.Rotation);
                Vector3 velocity = pose.Velocity + Vector3.Transform(direction * gun.Speed, pose.Rotation);
                bullets.Add(new Recording.Bullet(time, time, time + burst.Life / 100f, (uint)bullets.Count, position, velocity, gun.Gravity / 1000f, gun.Vehicle, burst.Gun));
            }
        }
        return bullets.ToArray();
    }

    /// <summary>Two numbers from -1 to 1 that look random but are always the same for a bullet. Small enough steps for a 32-bit int.</summary>
    static (float, float) Jitter(int burst, int bullet)
    {
        int h = (burst % 100000 * 7919 + bullet % 1000 * 10473) % 65536;
        h = (h * 25173 + 13849) % 65536;
        float yaw = h / 32767.5f - 1f;
        h = (h * 25173 + 13849) % 65536;
        return (yaw, h / 32767.5f - 1f);
    }

    static int Cs(float seconds) => (int)MathF.Round(seconds * 100f);
    static int Round(float value) => (int)MathF.Round(value);
}
