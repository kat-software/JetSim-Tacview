
using System.Numerics;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>
/// What follows a Destroyed event. Recordings only store it and the Respawned event, so the explosion and the plane fading
/// out are worked out from them, here and in TV_Player the same way.
/// </summary>
/// <remarks>
/// The plane fades out over <see cref="PlaneFade"/> seconds and stays hidden until its next Respawned event, or until it
/// returns after its object turned off. An explosion grows at the plane's
/// position to <see cref="ExplosionRadius"/>, slowing as it grows, and fades out over <see cref="ExplosionDuration"/> seconds.
/// </remarks>
public static class Deaths
{
    public const float PlaneFade = 1f;
    public const float ExplosionDuration = 1.5f;
    public const float ExplosionRadius = 60f;

    /// <param name="Position">Where the plane was when it died, between the frames on either side.</param>
    /// <param name="RespawnTime">When the plane shows again, or infinity if it doesn't in the recording.</param>
    /// <param name="Respawned">Whether a Respawned event brought it back, rather than its object turning back on.</param>
    /// <param name="LeftTime">When its object turned off after dying, which removes it from Tacview, or infinity.</param>
    public sealed record Death(int Vehicle, float Time, Vector3 Position, float RespawnTime, bool Respawned, float LeftTime);

    public static List<Death> Infer(Recording recording)
    {
        var deaths = new List<Death>();
        foreach (Recording.VehicleEvent e in recording.Events)
        {
            if (e.Kind != Recording.EventKind.Destroyed || e.Vehicle < 0 || e.Vehicle >= recording.Vehicles.Length) continue;
            if (recording.Frames.Length == 0) continue;
            (float respawn, bool respawned) = Respawn(recording, e.Vehicle, e.Time);
            float left = recording.Events
                .Where(l => l.Kind == Recording.EventKind.Left && l.Vehicle == e.Vehicle && l.Time >= e.Time)
                .Select(l => l.Time)
                .DefaultIfEmpty(float.PositiveInfinity)
                .Min();
            deaths.Add(new Death(e.Vehicle, e.Time, PositionAt(recording, e.Vehicle, e.Time), respawn, respawned, left));
        }
        return deaths;
    }

    /// <summary>The explosion's radius in metres and its visibility from 1 to 0, at a time since the death.</summary>
    public static (float Radius, float Visible) Explosion(float sinceDeath)
    {
        float s = Math.Clamp(sinceDeath / ExplosionDuration, 0f, 1f);
        float grown = 1f - (1f - s) * (1f - s);
        return (ExplosionRadius * grown, 1f - s);
    }

    /// <summary>The plane's visibility from 1 to 0, at a time since the death.</summary>
    public static float PlaneVisible(float sinceDeath) => Math.Clamp(1f - sinceDeath / PlaneFade, 0f, 1f);

    private static Vector3 PositionAt(Recording recording, int vehicle, float time)
    {
        Recording.Frame[] frames = recording.Frames;
        int after = 0;
        while (after < frames.Length && frames[after].Time < time) after++;
        if (after == 0) return frames[0].States[vehicle].Position;
        if (after == frames.Length) return frames[^1].States[vehicle].Position;

        Recording.Frame a = frames[after - 1], b = frames[after];
        float s = b.Time > a.Time ? (time - a.Time) / (b.Time - a.Time) : 0f;
        return Vector3.Lerp(a.States[vehicle].Position, b.States[vehicle].Position, s);
    }

    /// <summary>The first Respawned or Returned event for the vehicle after it died.</summary>
    private static (float Time, bool Respawned) Respawn(Recording recording, int vehicle, float deathTime)
    {
        Recording.VehicleEvent? next = recording.Events
            .Where(e => e.Kind is Recording.EventKind.Respawned or Recording.EventKind.Returned && e.Vehicle == vehicle && e.Time > deathTime)
            .MinBy(e => e.Time);
        return next == null ? (float.PositiveInfinity, false) : (next.Time, next.Kind == Recording.EventKind.Respawned);
    }
}
