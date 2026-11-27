
using System.Globalization;

namespace KatSoftware.Tacview.Runtime
{
    public static class TV_Utils
    {
        /// <summary>Formats a number with a decimal point no matter what the system locale is.</summary>
        /// <remarks>A decimal comma would break the file, since the comma separates ACMI properties.</remarks>
        public static string Format(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>Escapes the commas in an ACMI text value.</summary>
        public static string EscapeText(string text) => text.Replace(",", "\\,");
    }
}
