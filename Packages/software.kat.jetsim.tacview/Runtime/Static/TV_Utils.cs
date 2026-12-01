
using System.Globalization;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    public static class TV_Utils
    {
        /// <summary>Formats a number with a decimal point no matter what the system locale is.</summary>
        /// <remarks>A decimal comma would break the export, and the ACMI file after it.</remarks>
        public static string Format(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>Minutes and seconds, such as 4:05.</summary>
        public static string FormatTime(float seconds)
        {
            int whole = UnityEngine.Mathf.FloorToInt(seconds);
            return (whole / 60) + ":" + (whole % 60).ToString("00");
        }

        private const float _DISABLED_ALPHA = 0.25f;

        /// <summary>Turns a button on or off. Its tint only reaches its background, so a CanvasGroup on it, if there's one, dims its text and icon too.</summary>
        public static void SetInteractable(UnityEngine.UI.Selectable selectable, bool interactable)
        {
            if (selectable.interactable == interactable) return;
            selectable.interactable = interactable;
            UnityEngine.CanvasGroup group = selectable.GetComponent<UnityEngine.CanvasGroup>();
            if (group) group.alpha = interactable ? 1f : _DISABLED_ALPHA;
        }

        /// <summary>An icon's part of a pack's texture, for a RawImage.</summary>
        public static UnityEngine.Rect IconRect(int icon) => new UnityEngine.Rect(icon % 8 * 0.125f, 0.75f - icon / 8 * 0.25f, 0.125f, 0.25f);

        /// <summary>How strong sounds or haptics are, from 0 to 2, from the display preferences. Step 0 is what's saved from before there were any.</summary>
        public static float FeedbackStrength(int display, int shift)
        {
            int step = (display >> shift) & 15;
            return step == 0 ? 1f : UnityEngine.Mathf.Min((step - 1) * 0.25f, 2f);
        }

        /// <summary>Makes a text value safe to put in the space separated export. The converter undoes it.</summary>
        /// <remarks>An empty value becomes %00 so it still takes up a token.</remarks>
        public static string EscapeToken(string text)
        {
            if (string.IsNullOrEmpty(text)) return "%00";
            return text.Replace("%", "%25").Replace(" ", "%20").Replace("\n", "%0A").Replace("\r", "%0D");
        }
    }
}
