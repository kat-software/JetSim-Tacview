
using System.Globalization;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    public static class TV_Utils
    {
        /// <summary>Formats a number with a decimal point no matter what the system locale is.</summary>
        /// <remarks>A decimal comma would break the export, and the ACMI file after it.</remarks>
        public static string Format(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>Makes a text value safe to put in the space separated export. The converter undoes it.</summary>
        /// <remarks>An empty value becomes %00 so it still takes up a token.</remarks>
        public static string EscapeToken(string text)
        {
            if (string.IsNullOrEmpty(text)) return "%00";
            return text.Replace("%", "%25").Replace(" ", "%20").Replace("\n", "%0A").Replace("\r", "%0D");
        }
    }
}
