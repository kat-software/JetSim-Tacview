using JetBrains.Annotations;
using VRC.SDKBase;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    public partial class TV_UrlLoader
    {
        /// <summary>Downloads a recording from a URL, then opens it in the local preview. Returns false while it's busy.</summary>
        [PublicAPI]
        public bool LoadUrl(VRCUrl url) => LoadUrl_Internal(url);

        /// <summary>Loads one of the preset URLs.</summary>
        [PublicAPI]
        public bool LoadPreset(int index) => LoadPreset_Internal(index);

        [PublicAPI]
        public int PresetCount => presetUrls.Length;

        /// <summary>Whether it's downloading or decoding a recording.</summary>
        [PublicAPI]
        public bool IsBusy => _downloading || reader.IsDecoding;

        /// <summary>When it's downloading or loading, or why it couldn't.</summary>
        [PublicAPI]
        public string Status => _status;
    }
}
