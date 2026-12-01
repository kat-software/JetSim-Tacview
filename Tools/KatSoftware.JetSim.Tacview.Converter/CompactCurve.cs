using System.Numerics;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>The curve between kept frames, the same one TV_Player plays.</summary>
internal static class CompactCurve
{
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
}
