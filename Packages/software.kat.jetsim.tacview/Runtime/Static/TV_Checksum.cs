
using System;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// The checksum at the end of a compact recording, as Compact.Checksum in the converter. It takes 8 bytes at a time,
    /// since Udon pays per step.
    /// </summary>
    internal static class TV_Checksum
    {
        internal const ulong _START = 0xCBF29CE484222325UL;
        private const ulong _MULTIPLIER = 0x9E3779B97F4A7C15UL;

        /// <summary>Adds the 8-byte words from one to before another.</summary>
        internal static ulong Add(ulong sum, byte[] data, int from, int to)
        {
            int last = to * 8;
            for (int i = from * 8; i < last; i += 8)
            {
                sum = (sum ^ BitConverter.ToUInt64(data, i)) * _MULTIPLIER;
                sum ^= sum >> 32;
            }
            return sum;
        }

        /// <summary>Adds the bytes after the last whole word, and the length.</summary>
        internal static uint Finish(ulong sum, byte[] data, int length)
        {
            ulong rest = 0UL;
            int at = length / 8 * 8;
            for (int i = length - 1; i >= at; i--) rest = (rest << 8) | data[i];
            sum = (sum ^ rest) * _MULTIPLIER;
            sum ^= sum >> 32;
            sum = (sum ^ (ulong)length) * _MULTIPLIER;
            sum ^= sum >> 32;
            return (uint)(sum & 0xFFFFFFFFUL);
        }
    }
}
