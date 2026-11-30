
using System.Numerics;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>
/// Where flares and chaff go. Recordings only store when an aircraft dropped them and how many, so the rest is worked out
/// from the aircraft, here and in TV_Player the same way.
/// </summary>
/// <remarks>
/// They leave the aircraft downwards, spread to the sides, and slow down in the air as they fall: with the aircraft's
/// velocity v0 plus the ejection, v = vt + (v0 - vt) e^(-kt), where vt = g / k is how fast they end up falling.
/// </remarks>
public static class Decoys
{
    public const float EjectSpeed = 50f; // m/s
    public const float Spread = 0.3f; // How far the outermost go to the side, as a share of how far they go down.
    public const float Drag = 1.5f; // k, per second.
    public const float Life = 5f; // Seconds.
    public const int Most = 8; // At once.

    /// <param name="Index">Which of the ones dropped at once.</param>
    public sealed record Decoy(int Vehicle, float Time, bool Chaff, int Index, Vector3 Start, Vector3 Velocity, Vector3 Gravity)
    {
        public Vector3 PositionAt(float time)
        {
            float t = time - Time;
            Vector3 terminal = Gravity / Drag;
            return Start + terminal * t + (Velocity - terminal) * ((1f - MathF.Exp(-Drag * t)) / Drag);
        }
    }

    public static List<Decoy> Find(Recording recording)
    {
        var decoys = new List<Decoy>();
        foreach (Recording.VehicleEvent e in recording.Events)
        {
            if (e.Kind is not (Recording.EventKind.Flares or Recording.EventKind.Chaff)) continue;
            if (e.Time < 0f || e.Vehicle < 0 || e.Vehicle >= recording.Vehicles.Length || recording.Frames.Length == 0) continue;
            (Vector3 position, Vector3 velocity, Quaternion rotation) = At(recording, e.Vehicle, e.Time);
            int count = Math.Clamp(e.Other, 1, Most);
            for (int i = 0; i < count; i++)
            {
                float side = count > 1 ? Spread * (2f * i / (count - 1) - 1f) : 0f;
                Vector3 ejection = Vector3.Normalize(Vector3.Transform(new Vector3(side, -1f, 0f), rotation)) * EjectSpeed;
                decoys.Add(new Decoy(e.Vehicle, e.Time, e.Kind == Recording.EventKind.Chaff, i, position, velocity + ejection, recording.Gravity));
            }
        }
        return decoys;
    }

    private static (Vector3 Position, Vector3 Velocity, Quaternion Rotation) At(Recording recording, int vehicle, float time)
    {
        Recording.Frame[] frames = recording.Frames;
        int after = 1;
        while (after < frames.Length - 1 && frames[after].Time < time) after++;
        if (frames.Length == 1) return (frames[0].States[vehicle].Position, Vector3.Zero, frames[0].States[vehicle].Rotation);

        Recording.Frame a = frames[after - 1], b = frames[after];
        float length = b.Time - a.Time;
        float s = length > 0f ? Math.Clamp((time - a.Time) / length, 0f, 1f) : 0f;
        Vector3 from = a.States[vehicle].Position, to = b.States[vehicle].Position;
        return (Vector3.Lerp(from, to, s), length > 0f ? (to - from) / length : Vector3.Zero, Quaternion.Slerp(a.States[vehicle].Rotation, b.States[vehicle].Rotation, s));
    }
}
