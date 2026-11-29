using System.Numerics;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>
/// Where a bomb is during its fall. Bombs fall with gravity and their rigidbody's drag, so only their release is
/// recorded, and this works out the rest, as TV_Player does on the table and SaccFlight's CCIP trajectory predictor does.
/// </summary>
/// <remarks>
/// Each physics step Unity does v = (v + g dt)(1 - drag dt), then x += v dt. With a = 1 - drag dt, after n steps
/// v = a^n v0 + g dt (a + ... + a^n) and x = x0 + dt (v0 (a + ... + a^n) + g dt a / (1 - a) (n - (a + ... + a^n))).
/// n doesn't have to be whole, so it gives a position at any time.
/// </remarks>
public static class Weapons
{
    public static Vector3 BombPosition(Recording.WeaponTrack bomb, Vector3 gravity, float time)
    {
        float dt = bomb.FixedStep > 0f ? bomb.FixedStep : 0.02f;
        float n = Math.Max(time - bomb.ReleaseTime, 0f) / dt;
        float a = 1f - bomb.Drag * dt;
        if (Math.Abs(1f - a) < 1e-7f) return bomb.ReleasePosition + dt * (n * bomb.ReleaseVelocity + gravity * (dt * n * (n + 1f) / 2f));
        float sum = SumOfPowers(a, n);
        return bomb.ReleasePosition + dt * (bomb.ReleaseVelocity * sum + gravity * (dt * a / (1f - a) * (n - sum)));
    }

    public static Vector3 BombVelocity(Recording.WeaponTrack bomb, Vector3 gravity, float time)
    {
        float dt = bomb.FixedStep > 0f ? bomb.FixedStep : 0.02f;
        float n = Math.Max(time - bomb.ReleaseTime, 0f) / dt;
        float a = 1f - bomb.Drag * dt;
        if (Math.Abs(1f - a) < 1e-7f) return bomb.ReleaseVelocity + gravity * (dt * n);
        return bomb.ReleaseVelocity * MathF.Pow(a, n) + gravity * (dt * SumOfPowers(a, n));
    }

    /// <summary>a + a^2 + ... + a^n.</summary>
    private static float SumOfPowers(float a, float n) => a * (1f - MathF.Pow(a, n)) / (1f - a);

    /// <summary>Unity's Quaternion.LookRotation: z along forward, y as near up as it can be.</summary>
    public static Quaternion LookRotation(Vector3 forward, Vector3 up)
    {
        if (forward.LengthSquared() < 1e-12f) return Quaternion.Identity;
        forward = Vector3.Normalize(forward);
        Vector3 right = Vector3.Cross(up, forward);
        if (right.LengthSquared() < 1e-12f) right = Vector3.Cross(Vector3.UnitZ, forward);
        right = Vector3.Normalize(right);
        Vector3 newUp = Vector3.Cross(forward, right);
        var m = new Matrix4x4(right.X, right.Y, right.Z, 0f, newUp.X, newUp.Y, newUp.Z, 0f, forward.X, forward.Y, forward.Z, 0f, 0f, 0f, 0f, 1f);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }
}
