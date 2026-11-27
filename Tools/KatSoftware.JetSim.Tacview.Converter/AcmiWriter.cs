
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>Turns a recording into ACMI 2.2 text. https://raia-software-inc.gitbook.io/tacview/technical-documentation/acmi-telemetry-file-format</summary>
public static class AcmiWriter
{
    /// <summary>Bullet ids start above 32 bits so they can't collide with the vehicle ids, which count up from 1.</summary>
    private const ulong _BULLET_ID_OFFSET = 0x100000000UL;

    public static string FileName(Recording recording) =>
        $"VRChat-{recording.StartUtc.ToString("yyyy-MM-dd'T'HH-mm-ss'Z'", CultureInfo.InvariantCulture)}.zip.acmi";

    /// <summary>Writes the zipped ACMI file Tacview opens. The entry inside is named data.acmi, like the old web converter did.</summary>
    public static void WriteZip(Recording recording, string path)
    {
        using var file = File.Create(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        ZipArchiveEntry entry = zip.CreateEntry("data.acmi", CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(Write(recording));
    }

    public static string Write(Recording recording)
    {
        var acmi = new StringBuilder();
        var projection = new FlatWorldProjection(recording.ReferenceLatitude, recording.SeaLevel);
        string start = recording.StartUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        acmi.Append("FileType=text/acmi/tacview\n");
        acmi.Append("FileVersion=2.2\n");
        acmi.Append("0,DataSource=VRChat\n");
        acmi.Append("0,DataRecorder=JetSim Tacview\n");
        acmi.Append("0,ReferenceTime=").Append(start).Append('\n');
        acmi.Append("0,RecordingTime=").Append(start).Append('\n');
        acmi.Append("0,ReferenceLongitude=").Append(Format(recording.ReferenceLongitude, "0.##########")).Append('\n');
        acmi.Append("0,ReferenceLatitude=").Append(Format(recording.ReferenceLatitude, "0.##########")).Append('\n');

        string? lastTimeStamp = null;
        void TimeFrame(float time)
        {
            string stamp = "#" + Format(time, "0.##");
            if (stamp == lastTimeStamp) return;
            lastTimeStamp = stamp;
            acmi.Append(stamp).Append('\n');
        }

        var liveBullets = new HashSet<uint>();
        int eventIndex = 0;

        for (int f = 0; f < recording.Frames.Length; f++)
        {
            Recording.Frame frame = recording.Frames[f];

            // Events between the last frame and this one go first, so the time stamps keep going up.
            while (eventIndex < recording.Events.Length && recording.Events[eventIndex].Time < frame.Time)
                WriteEvent(recording.Events[eventIndex++]);

            TimeFrame(frame.Time);

            for (int v = 0; v < frame.States.Length; v++)
            {
                Recording.VehicleState state = frame.States[v];
                acmi.Append(Id((ulong)v + 1)).Append(",T=").Append(projection.VehicleTransform(state.Position, state.Rotation));
                acmi.Append(",TAS=").Append(Format(state.TrueAirSpeed, "0.#"));

                if (f == 0)
                {
                    Recording.Vehicle vehicle = recording.Vehicles[v];
                    acmi.Append(",Name=").Append(Escape(vehicle.Name));
                    acmi.Append(",Type=").Append(vehicle.ObjectType);
                    acmi.Append(",Color=").Append(vehicle.Color);
                    acmi.Append(",CallSign=").Append(Escape(vehicle.Callsign));
                    acmi.Append(",Pilot=").Append(Escape(vehicle.Pilot));
                }

                acmi.Append('\n');
            }
        }

        while (eventIndex < recording.Events.Length)
            WriteEvent(recording.Events[eventIndex++]);

        return acmi.ToString();

        void WriteEvent(Recording.RecordedEvent recordedEvent)
        {
            TimeFrame(recordedEvent.Time);
            string id = Id(_BULLET_ID_OFFSET + recordedEvent.Id);

            switch (recordedEvent.Kind)
            {
                case Recording.EventKind.Bullet:
                    acmi.Append(id).Append(",T=").Append(projection.SimpleTransform(recordedEvent.Position));
                    if (liveBullets.Add(recordedEvent.Id)) acmi.Append(",Type=Projectile+Bullet");
                    acmi.Append('\n');
                    break;
                case Recording.EventKind.Removed:
                    if (liveBullets.Remove(recordedEvent.Id)) acmi.Append('-').Append(id).Append('\n');
                    break;
            }
        }
    }

    /// <summary>Object ids are hexadecimal without a prefix or leading zeros.</summary>
    private static string Id(ulong id) => id.ToString("X", CultureInfo.InvariantCulture);

    public static string Format(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>A comma ends an ACMI property, so commas in text values need a backslash.</summary>
    public static string Escape(string text) => text.Replace(",", "\\,").Replace("\r", "").Replace("\n", " ");
}

/// <summary>
/// Places Unity world positions on Tacview's globe. North is -Z and east is -X.
/// Longitude and latitude are offsets from the reference point in the header.
/// </summary>
/// <remarks>
/// One degree of longitude gets shorter away from the equator, so its length is taken at the latitude of the position.
/// That keeps distances on the globe equal to the ones in the world.
/// https://en.wikipedia.org/wiki/Geographic_coordinate_system#Length_of_a_degree
/// </remarks>
public sealed class FlatWorldProjection(double referenceLatitude, double seaLevel)
{
    private readonly double _metersPerDegreeLatitude = MetersPerDegreeLatitude(referenceLatitude * Math.PI / 180d);

    public readonly record struct Projected(double Longitude, double Latitude, double Altitude, double East, double North, double Convergence);

    public Projected Project(Vector3 p)
    {
        double east = -p.X;
        double north = -p.Z;

        double latitude = north / _metersPerDegreeLatitude;
        double phi = (referenceLatitude + latitude) * Math.PI / 180d;
        double longitude = east / MetersPerDegreeLongitude(phi);

        // How far flat world north is rotated clockwise from true north here, in degrees.
        double convergence = longitude * Math.Sin(phi);

        return new Projected(longitude, latitude, p.Y - seaLevel, east, north, convergence);
    }

    /// <summary>Longitude|Latitude|Altitude|Roll|Pitch|Yaw|U|V|Heading</summary>
    public string VehicleTransform(Vector3 position, Quaternion rotation)
    {
        Projected p = Project(position);
        (double roll, double pitch, double heading) = Attitude(rotation);
        double yaw = Repeat(heading + p.Convergence, 360d);

        return Position(p)
            + "|" + Angle(roll)
            + "|" + Angle(pitch)
            + "|" + Angle(yaw, wrap: true)
            + "|" + NativePosition(p)
            + "|" + Angle(heading, wrap: true);
    }

    /// <summary>Longitude|Latitude|Altitude|U|V, for objects without a rotation like bullets.</summary>
    public string SimpleTransform(Vector3 position)
    {
        Projected p = Project(position);
        return Position(p) + "|" + NativePosition(p);
    }

    /// <summary>
    /// Tacview's roll is positive rolling right, pitch is positive nose up, and heading is clockwise from flat world north.
    /// Unity's euler angles have the opposite sign for roll and pitch, and its zero heading faces +Z, which is south here.
    /// </summary>
    public static (double Roll, double Pitch, double Heading) Attitude(Quaternion rotation)
    {
        Vector3 euler = UnityEuler(rotation);
        return (-Wrap180(euler.Z), -Wrap180(euler.X), Repeat(euler.Y + 180d, 360d));
    }

    /// <summary>Matches Unity's Quaternion.eulerAngles, which applies Z, then X, then Y. Results are in degrees from 0 to 360.</summary>
    public static Vector3 UnityEuler(Quaternion q)
    {
        double x = q.X, y = q.Y, z = q.Z, w = q.W;

        double m00 = 1 - 2 * (y * y + z * z);
        double m02 = 2 * (x * z + w * y);
        double m10 = 2 * (x * y + w * z);
        double m11 = 1 - 2 * (x * x + z * z);
        double m12 = 2 * (y * z - w * x);
        double m20 = 2 * (x * z - w * y);
        double m22 = 1 - 2 * (x * x + y * y);

        double pitch, yaw, roll;
        double sinPitch = Math.Clamp(-m12, -1d, 1d);

        if (Math.Abs(sinPitch) < 0.999999d)
        {
            pitch = Math.Asin(sinPitch);
            yaw = Math.Atan2(m02, m22);
            roll = Math.Atan2(m10, m11);
        }
        else
        {
            // Straight up or down, where yaw and roll turn around the same axis. Put it all in yaw.
            pitch = Math.Sign(sinPitch) * Math.PI / 2d;
            yaw = Math.Atan2(-m20, m00);
            roll = 0d;
        }

        const double toDegrees = 180d / Math.PI;
        return new Vector3(
            (float)Repeat(pitch * toDegrees, 360d),
            (float)Repeat(yaw * toDegrees, 360d),
            (float)Repeat(roll * toDegrees, 360d));
    }

    private static string Position(Projected p) =>
        AcmiWriter.Format(p.Longitude, "0.########")
        + "|" + AcmiWriter.Format(p.Latitude, "0.########")
        + "|" + AcmiWriter.Format(p.Altitude, "0.##");

    /// <summary>Rounds before wrapping, so 359.999 comes out as 0 and not 360, and never prints -0.</summary>
    private static string Angle(double degrees, bool wrap = false)
    {
        double rounded = Math.Round(degrees, 2);
        if (wrap) rounded = Repeat(rounded, 360d);
        return AcmiWriter.Format(rounded + 0d, "0.##");
    }

    private static string NativePosition(Projected p) =>
        AcmiWriter.Format(p.East, "0.##") + "|" + AcmiWriter.Format(p.North, "0.##");

    private static double MetersPerDegreeLatitude(double phi) =>
        111132.92d - 559.82d * Math.Cos(2d * phi) + 1.175d * Math.Cos(4d * phi);

    private static double MetersPerDegreeLongitude(double phi) =>
        111412.84d * Math.Cos(phi) - 93.5d * Math.Cos(3d * phi) + 0.118d * Math.Cos(5d * phi);

    private static double Repeat(double value, double length) => value - Math.Floor(value / length) * length;

    private static double Wrap180(double degrees) => Repeat(degrees + 180d, 360d) - 180d;
}
