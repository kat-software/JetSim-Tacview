
using System.Numerics;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>
/// What follows a Destroyed event. Recordings only store the event, so the explosion and the plane fading out are worked
/// out from it, here and in TV_Player the same way.
/// </summary>
/// <remarks>
/// The plane fades out over <see cref="PlaneFade"/> seconds and stays hidden until it respawns: the first frame it moves
/// faster than <see cref="TeleportSpeed"/>, or it returns after its object turned off. An explosion grows at the plane's
/// position to <see cref="ExplosionRadius"/>, slowing as it grows, and fades out over <see cref="ExplosionDuration"/> seconds.
/// </remarks>
public static class Deaths
{
    public const float PlaneFade = 1f;
    public const float ExplosionDuration = 1.5f;
    public const float ExplosionRadius = 60f;
    public const float TeleportSpeed = 1500f;

    /// <param name="Position">Where the plane was when it died, between the frames on either side.</param>
    /// <param name="RespawnTime">When the plane shows again, or infinity if it doesn't in the recording.</param>
    /// <param name="Teleported">Whether it respawned by moving, rather than by its object turning back on.</param>
    /// <param name="LeftTime">When its object turned off after dying, which removes it from Tacview, or infinity.</param>
    public sealed record Death(int Vehicle, float Time, Vector3 Position, float RespawnTime, bool Teleported, float LeftTime);

    public static List<Death> Infer(Recording recording)
    {
        var deaths = new List<Death>();
        foreach (Recording.VehicleEvent e in recording.Events)
        {
            if (e.Kind != Recording.EventKind.Destroyed || e.Vehicle < 0 || e.Vehicle >= recording.Vehicles.Length) continue;
            if (recording.Frames.Length == 0) continue;
            (float respawn, bool teleported) = Respawn(recording, e.Vehicle, e.Time);
            float left = recording.Events
                .Where(l => l.Kind == Recording.EventKind.Left && l.Vehicle == e.Vehicle && l.Time >= e.Time)
                .Select(l => l.Time)
                .DefaultIfEmpty(float.PositiveInfinity)
                .Min();
            deaths.Add(new Death(e.Vehicle, e.Time, PositionAt(recording, e.Vehicle, e.Time), respawn, teleported, left));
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

    private static (float Time, bool Teleported) Respawn(Recording recording, int vehicle, float deathTime)
    {
        float respawn = float.PositiveInfinity;

        foreach (Recording.VehicleEvent e in recording.Events)
            if (e.Kind == Recording.EventKind.Returned && e.Vehicle == vehicle && e.Time > deathTime)
                respawn = Math.Min(respawn, e.Time);

        Recording.Frame[] frames = recording.Frames;
        for (int f = 1; f < frames.Length; f++)
        {
            if (frames[f].Time <= deathTime) continue;
            if (frames[f].Time >= respawn) break;
            float dt = frames[f].Time - frames[f - 1].Time;
            float moved = Vector3.Distance(frames[f].States[vehicle].Position, frames[f - 1].States[vehicle].Position);
            if (dt > 0f && moved > TeleportSpeed * dt) return (frames[f].Time, true);
        }

        return (respawn, false);
    }
}
