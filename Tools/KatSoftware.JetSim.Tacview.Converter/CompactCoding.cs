namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>
/// The coding under compact format versions 3 to 7: every value after the header is an integer with a context, coded either by
/// an adaptive range coder or by Huffman-coded bit lengths. TV_CompactWriter and TV_CompactReader do the same in Udon, so
/// everything a prediction depends on is integer arithmetic that both sides get exactly the same.
/// </summary>
public static class CompactCoding
{
    #region CONTEXTS

    // Each kind of value has its own context: its own adaptive model, or its own Huffman table.
    public const int Count = 0; // Counts of frames, kept frames, bullets, hits, events, weapons, samples.
    public const int FrameTime = 1;
    public const int KeptGap = 2;
    public const int Yaw = 3, Pitch = 4, Roll = 5;
    public const int Speed = 6;
    public const int PositionX = 7, PositionY = 8, PositionZ = 9;
    public const int BulletSample = 10, BulletAge = 11, BulletLife = 12;
    public const int BulletX = 13, BulletY = 14, BulletZ = 15;
    public const int BulletVelocityX = 16, BulletVelocityY = 17, BulletVelocityZ = 18;
    public const int BulletGravity = 19;
    public const int HitTime = 20, HitX = 21, HitY = 22, HitZ = 23, HitRadius = 24;
    public const int EventTime = 25, EventKind = 26, EventVehicle = 27, EventOther = 28;
    public const int TextByte = 29; // Text lengths and UTF-8 bytes.
    public const int WeaponField = 30;
    public const int WeaponTime = 31, WeaponGap = 32;
    public const int WeaponYaw = 33, WeaponPitch = 34, WeaponRoll = 35;
    public const int WeaponX = 36, WeaponY = 37, WeaponZ = 38;
    // Version 4: guns and their bursts.
    public const int GunField = 39;
    public const int BurstStart = 40, BurstLength = 41, BurstGun = 42, BurstCount = 43, BurstLife = 44;
    public const int AimCode = 45, AimYaw = 46, AimPitch = 47;
    // Version 5: health and fuel.
    public const int HealthGap = 48, HealthValue = 49, FuelGap = 50, FuelValue = 51;
    // Version 7: which text it is.
    public const int TextRef = 52;
    /// <summary>Gaps between the frames positions are kept on, which from version 8 aren't the ones rotations are.</summary>
    public const int PositionGap = 53, WeaponPositionGap = 54;
    public const int Contexts = 55;

    /// <summary>Huffman's tables come one per context, so a reader has to know how many each version had.</summary>
    public static int ContextsIn(int version) => version == 3 ? 39 : version == 4 ? 48 : version < 7 ? 52 : version == 7 ? 53 : Contexts;

    #endregion

    #region INTEGER MATHS

    /// <summary>Rotation steps per turn, so 0.7° each.</summary>
    public const int Steps = 512;

    /// <summary>A quarter of a sine wave in 1/16384 units, for steps 0 to 128. Udon has the same table.</summary>
    static readonly int[] _quarterSine =
    [
        0, 201, 402, 603, 804, 1005, 1205, 1406, 1606, 1806, 2006, 2205, 2404, 2603, 2801, 2999, 3196, 3393, 3590, 3786, 3981, 4176,
        4370, 4563, 4756, 4948, 5139, 5330, 5520, 5708, 5897, 6084, 6270, 6455, 6639, 6823, 7005, 7186, 7366, 7545, 7723, 7900, 8076,
        8250, 8423, 8595, 8765, 8935, 9102, 9269, 9434, 9598, 9760, 9921, 10080, 10238, 10394, 10549, 10702, 10853, 11003, 11151, 11297,
        11442, 11585, 11727, 11866, 12004, 12140, 12274, 12406, 12537, 12665, 12792, 12916, 13039, 13160, 13279, 13395, 13510, 13623,
        13733, 13842, 13949, 14053, 14155, 14256, 14354, 14449, 14543, 14635, 14724, 14811, 14896, 14978, 15059, 15137, 15213, 15286,
        15357, 15426, 15493, 15557, 15619, 15679, 15736, 15791, 15843, 15893, 15941, 15986, 16029, 16069, 16107, 16143, 16176, 16207,
        16235, 16261, 16284, 16305, 16324, 16340, 16353, 16364, 16373, 16379, 16383, 16384,
    ];

    /// <summary>The sine of a step angle, in 1/16384 units.</summary>
    public static int Sine(int step)
    {
        int k = ((step % Steps) + Steps) % Steps;
        if (k <= 128) return _quarterSine[k];
        if (k <= 256) return _quarterSine[256 - k];
        if (k <= 384) return -_quarterSine[k - 256];
        return -_quarterSine[512 - k];
    }

    public static int Cosine(int step) => Sine(step + 128);

    /// <summary>A division rounded to the nearest, halves away from zero, for a positive divisor.</summary>
    public static long RoundDiv(long value, long divisor) => value >= 0 ? (value + divisor / 2) / divisor : -((-value + divisor / 2) / divisor);

    /// <summary>A straight line through the two values before, by index.</summary>
    public static int Linear(int[] values, int i) => unchecked(i >= 2 ? 2 * values[i - 1] - values[i - 2] : i == 1 ? values[0] : 0);

    /// <summary>A straight line through the two values before, by their times.</summary>
    public static int ByTime(int[] values, int[] times, int i)
    {
        if (i == 0) return 0;
        if (i == 1) return values[0];
        int span = times[i - 1] - times[i - 2];
        if (span <= 0) return values[i - 1];
        return values[i - 1] + (int)RoundDiv((long)(values[i - 1] - values[i - 2]) * (times[i] - times[i - 1]), span);
    }

    /// <summary>
    /// How far a vehicle moves between two frames, along the average of their noses at their speeds: rotations in steps,
    /// speeds in 2 m/s, the time between in hundredths, and the result in metres.
    /// </summary>
    public static void NoseStep(int yaw0, int pitch0, int speed0, int yaw1, int pitch1, int speed1, int dt, out int x, out int y, out int z)
    {
        // The nose is (sin yaw cos pitch, -sin pitch, cos yaw cos pitch), in 1/16384² units here, times the speed.
        long c0 = Cosine(pitch0), c1 = Cosine(pitch1);
        long fx = Sine(yaw0) * c0 * speed0 + Sine(yaw1) * c1 * speed1;
        long fy = -(Sine(pitch0) * 16384L * speed0) - Sine(pitch1) * 16384L * speed1;
        long fz = Cosine(yaw0) * c0 * speed0 + Cosine(yaw1) * c1 * speed1;
        // Times dt/100 s, times 2 m/s a unit, over 2 for the average, over 16384².
        const long divisor = 100L * 16384L * 16384L;
        x = (int)RoundDiv(fx * dt, divisor);
        y = (int)RoundDiv(fy * dt, divisor);
        z = (int)RoundDiv(fz * dt, divisor);
    }

    public static uint Zigzag(int value) => (uint)((value << 1) ^ (value >> 31));
    public static int Unzigzag(uint value) => (int)(value >> 1) ^ -(int)(value & 1);
    public static int BitLength(uint u) => u == 0 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount(u);

    #endregion

    #region VALUES

    /// <summary>Values in the order a reader reads them, each with its context, coded once they're all in.</summary>
    public sealed class ValueWriter
    {
        public readonly List<int> Values = [];
        public readonly List<int> ContextsOf = [];

        public void Write(int context, int value)
        {
            ContextsOf.Add(context);
            Values.Add(value);
        }

        /// <summary>A text: 0 for an empty one, 1 for a new one, or 2 and up for one there's been already.</summary>
        public void Text(string text, TextTable texts)
        {
            int reference = texts.Reference(text);
            Write(TextRef, reference);
            if (reference != TextTable.New) return;
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(text);
            Write(TextByte, utf8.Length);
            foreach (byte b in utf8) Write(TextByte, b);
        }

        /// <summary>The coded bytes: the range coder's, or the Huffman tables and codes.</summary>
        public byte[] Code(bool huffman) => huffman ? HuffmanCode(this) : RangeCode(this);
    }

    public interface IValueReader
    {
        int Read(int context);
    }

    /// <param name="texts">The texts so far, or null before version 7, which wrote each one out.</param>
    public static string ReadText(IValueReader r, TextTable texts)
    {
        if (texts == null) return ReadText(r);
        int reference = r.Read(TextRef);
        return reference == TextTable.New ? texts.Add(ReadText(r)) : texts.Get(reference);
    }

    static string ReadText(IValueReader r)
    {
        var utf8 = new byte[r.Read(TextByte)];
        for (int i = 0; i < utf8.Length; i++) utf8[i] = (byte)r.Read(TextByte);
        return System.Text.Encoding.UTF8.GetString(utf8);
    }

    #endregion

    /// <summary>Every text in a recording, header and all, is written once. After that it's a number.</summary>
    public sealed class TextTable
    {
        public const int New = 1;
        readonly List<string> _texts = [];

        /// <summary>What to write for a text. A new one is in the table from here on.</summary>
        public int Reference(string text)
        {
            if (text == "") return 0;
            int index = _texts.IndexOf(text);
            if (index >= 0) return index + 2;
            _texts.Add(text);
            return New;
        }

        public string Add(string text)
        {
            _texts.Add(text);
            return text;
        }

        public string Get(int reference)
        {
            if (reference == 0) return "";
            if (reference < 2 || reference - 2 >= _texts.Count) throw new FormatException($"Unknown text {reference}.");
            return _texts[reference - 2];
        }
    }

    #region RANGE CODER

    // LZMA's binary range coder, with each value's bit length as one symbol of an adaptive frequency table per context,
    // the two bits under its leading one as adaptive bits, and the rest plain in groups of up to 16.
    const int ProbBits = 11, MoveBits = 5, AdaptiveBits = 2;
    const uint Top = 1u << 24, FrequencyStep = 24, FrequencyLimit = 1 << 16;

    /// <summary>
    /// What the tracks' statistics usually are, which a range coder starts from in version 7: per context from 0 to 9, how
    /// often each bit length comes up, from 0 to 12. Trained on real dogfights; see Docs/Compression.md. TV_CompactTables has them too.
    /// </summary>
    static readonly uint[] _trainedFrequencies =
    [
        185, 1, 2, 5, 5, 3, 2, 7, 6, 16, 30, 21, 1,
        299, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
        79, 1, 71, 100, 29, 12, 7, 1, 1, 1, 1, 1, 1,
        70, 37, 59, 53, 43, 24, 8, 2, 1, 2, 1, 1, 1,
        76, 38, 61, 57, 42, 20, 5, 1, 1, 1, 1, 1, 1,
        50, 18, 27, 35, 50, 62, 43, 10, 2, 1, 1, 1, 1,
        60, 47, 75, 76, 31, 7, 2, 1, 1, 1, 1, 1, 1,
        44, 37, 61, 71, 54, 24, 6, 1, 1, 1, 1, 1, 1,
        56, 40, 67, 65, 45, 21, 3, 1, 1, 1, 1, 1, 1,
        44, 38, 63, 72, 51, 24, 5, 1, 1, 1, 1, 1, 1,
    ];

    /// <summary>The same for the two adaptive bits of each bit length.</summary>
    static readonly ushort[] _trainedBits =
    [
        1024, 1024, 1024, 1024, 1025, 1024, 1024, 1029, 1026, 1026, 1024, 1027, 1022, 1024, 1018, 1016, 1023, 1018, 1014, 1019, 1051, 1046, 1055, 995, 1024, 1024,
        1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 992, 1056, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024, 1024,
        1024, 1024, 1024, 1024, 1920, 1024, 1343, 1920, 1355, 1228, 1085, 1027, 1100, 1073, 1025, 1027, 1025, 1023, 1025, 1025, 1024, 1024, 1024, 1024, 1024, 1024,
        1024, 1024, 1024, 1024, 1297, 1024, 1250, 1223, 1220, 1149, 1288, 1189, 1174, 1111, 1092, 1070, 1024, 1016, 1068, 1043, 1027, 1026, 1024, 1024, 1024, 1024,
        1024, 1024, 1024, 1024, 1277, 1024, 1229, 1237, 1306, 1145, 1283, 1181, 1185, 1108, 1049, 1040, 1021, 1032, 1025, 1023, 1024, 1024, 1024, 1024, 1024, 1024,
        1024, 1024, 1024, 1024, 1184, 1024, 1112, 1145, 1101, 1078, 1198, 1075, 1418, 1222, 1261, 1187, 1061, 1047, 1043, 1035, 984, 988, 1037, 1037, 1024, 1024,
        1024, 1024, 1024, 1024, 1204, 1024, 1287, 1341, 1421, 1240, 1172, 1106, 1060, 1045, 1027, 1024, 1001, 1026, 1055, 1041, 1026, 1022, 1024, 1024, 1024, 1024,
        1024, 1024, 1024, 1024, 1181, 1024, 1183, 1230, 1315, 1216, 1381, 1195, 1169, 1103, 1062, 1036, 1035, 1033, 1027, 1024, 1024, 1026, 1024, 1024, 1023, 1025,
        1024, 1024, 1024, 1024, 1272, 1024, 1234, 1287, 1292, 1132, 1317, 1199, 1149, 1101, 1039, 1037, 1030, 1023, 1027, 1028, 1025, 1023, 1033, 1031, 1031, 1019,
        1024, 1024, 1024, 1024, 1193, 1024, 1205, 1198, 1314, 1192, 1358, 1212, 1136, 1100, 1055, 1042, 1032, 1025, 1023, 1030, 1027, 1027, 1026, 1026, 1022, 1024,
    ];
    const int TrainedContexts = 10, TrainedLengths = 13;

    static Model[] Models(bool trained)
    {
        Model[] models = Enumerable.Range(0, Contexts).Select(_ => new Model()).ToArray();
        for (int c = 0; trained && c < TrainedContexts; c++)
        {
            Array.Copy(_trainedFrequencies, c * TrainedLengths, models[c].Frequencies, 0, TrainedLengths);
            Array.Copy(_trainedBits, c * TrainedLengths * AdaptiveBits, models[c].Bits, 0, TrainedLengths * AdaptiveBits);
            models[c].Total = (uint)models[c].Frequencies.Sum(f => f);
        }
        return models;
    }

    sealed class Model
    {
        public readonly uint[] Frequencies = Enumerable.Repeat(1u, 33).ToArray();
        public uint Total = 33;
        public readonly ushort[] Bits = Enumerable.Repeat((ushort)1024, 33 * AdaptiveBits).ToArray();

        public void Seen(int n)
        {
            Frequencies[n] += FrequencyStep;
            Total += FrequencyStep;
            if (Total <= FrequencyLimit) return;
            Total = 0;
            for (int i = 0; i < 33; i++)
            {
                Frequencies[i] = (Frequencies[i] + 1) >> 1;
                Total += Frequencies[i];
            }
        }
    }

    static byte[] RangeCode(ValueWriter w)
    {
        Model[] models = Models(true);
        var output = new List<byte>();
        ulong low = 0;
        uint range = 0xFFFFFFFF;
        byte cache = 0;
        long cacheSize = 1;

        void ShiftLow()
        {
            if ((uint)low < 0xFF000000u || (low >> 32) != 0)
            {
                byte carry = (byte)(low >> 32);
                byte temp = cache;
                do
                {
                    output.Add((byte)(temp + carry));
                    temp = 0xFF;
                } while (--cacheSize != 0);
                cache = (byte)(low >> 24);
            }
            cacheSize++;
            low = (low & 0x00FFFFFF) << 8;
        }

        void Normalize()
        {
            while (range < Top)
            {
                range <<= 8;
                ShiftLow();
            }
        }

        for (int i = 0; i < w.Values.Count; i++)
        {
            Model m = models[w.ContextsOf[i]];
            uint u = Zigzag(w.Values[i]);
            int n = BitLength(u);

            uint cumulative = 0;
            for (int s = 0; s < n; s++) cumulative += m.Frequencies[s];
            uint r = range / m.Total;
            low += (ulong)r * cumulative;
            range = r * m.Frequencies[n];
            Normalize();
            m.Seen(n);

            int adaptive = Math.Min(Math.Max(n - 1, 0), AdaptiveBits);
            for (int j = 0; j < adaptive; j++)
            {
                ref ushort probability = ref m.Bits[n * AdaptiveBits + j];
                uint bound = (range >> ProbBits) * probability;
                if (((u >> (n - 2 - j)) & 1) == 0)
                {
                    range = bound;
                    probability += (ushort)(((1 << ProbBits) - probability) >> MoveBits);
                }
                else
                {
                    low += bound;
                    range -= bound;
                    probability -= (ushort)(probability >> MoveBits);
                }
                Normalize();
            }

            int plain = Math.Max(n - 1 - adaptive, 0);
            while (plain > 0)
            {
                int take = Math.Min(plain, 16);
                plain -= take;
                range >>= take;
                low += (ulong)((u >> plain) & ((1u << take) - 1)) * range;
                Normalize();
            }
        }
        for (int i = 0; i < 5; i++) ShiftLow();
        return output.ToArray();
    }

    public sealed class RangeReader : IValueReader
    {
        readonly byte[] _data;
        int _position;
        uint _range = 0xFFFFFFFF, _code;
        readonly Model[] _models;

        /// <param name="trained">From version 7 on.</param>
        public RangeReader(byte[] data, int start, bool trained)
        {
            _models = Models(trained);
            _data = data;
            _position = start;
            for (int i = 0; i < 5; i++) _code = (_code << 8) | Next();
        }

        uint Next()
        {
            // The coder reads a few bytes past its last value. More than that, and the recording was cut off.
            if (_position >= _data.Length + 16) throw new FormatException("The compact recording ended early.");
            uint next = _position < _data.Length ? _data[_position] : 0u;
            _position++;
            return next;
        }

        void Normalize()
        {
            while (_range < Top)
            {
                _range <<= 8;
                _code = (_code << 8) | Next();
            }
        }

        public int Read(int context)
        {
            Model m = _models[context];
            uint r = _range / m.Total;
            uint f = Math.Min(_code / r, m.Total - 1);
            int n = 0;
            uint cumulative = 0;
            while (cumulative + m.Frequencies[n] <= f) cumulative += m.Frequencies[n++];
            _code -= r * cumulative;
            _range = r * m.Frequencies[n];
            Normalize();
            m.Seen(n);
            if (n == 0) return 0;

            uint u = 1;
            int adaptive = Math.Min(n - 1, AdaptiveBits);
            for (int j = 0; j < adaptive; j++)
            {
                ref ushort probability = ref m.Bits[n * AdaptiveBits + j];
                uint bound = (_range >> ProbBits) * probability;
                if (_code < bound)
                {
                    _range = bound;
                    probability += (ushort)(((1 << ProbBits) - probability) >> MoveBits);
                    u <<= 1;
                }
                else
                {
                    _code -= bound;
                    _range -= bound;
                    probability -= (ushort)(probability >> MoveBits);
                    u = (u << 1) | 1;
                }
                Normalize();
            }
            int plain = n - 1 - adaptive;
            while (plain > 0)
            {
                int take = Math.Min(plain, 16);
                plain -= take;
                _range >>= take;
                uint bits = _code / _range;
                _code -= bits * _range;
                u = (u << take) | bits;
                Normalize();
            }
            return Unzigzag(u);
        }
    }

    #endregion

    #region HUFFMAN

    /// <summary>The longest code, so a reader's lookup and tables stay small.</summary>
    public const int MaxCodeLength = 15;

    // Each value's bit length as a canonical Huffman code per context, top bit first, then its bits under the leading one
    // as they are. The tables come first: per context, a bit for whether it's used, then the highest bit length in 6 bits,
    // then each length's code length in 4 bits.
    static byte[] HuffmanCode(ValueWriter w)
    {
        var histograms = new long[Contexts][];
        for (int c = 0; c < Contexts; c++) histograms[c] = new long[33];
        for (int i = 0; i < w.Values.Count; i++) histograms[w.ContextsOf[i]][BitLength(Zigzag(w.Values[i]))]++;

        var bits = new CompactV2.BitWriter();
        var codes = new (uint code, int length)[Contexts][];
        for (int c = 0; c < Contexts; c++)
        {
            int[] lengths = CodeLengths(histograms[c]);
            int highest = Array.FindLastIndex(lengths, l => l > 0);
            bits.Bits(highest >= 0 ? 1u : 0u, 1);
            if (highest < 0) continue;
            bits.Bits((uint)highest, 6);
            for (int s = 0; s <= highest; s++) bits.Bits((uint)lengths[s], 4);
            codes[c] = Canonical(lengths);
        }

        for (int i = 0; i < w.Values.Count; i++)
        {
            uint u = Zigzag(w.Values[i]);
            int n = BitLength(u);
            (uint code, int length) = codes[w.ContextsOf[i]][n];
            for (int b = length - 1; b >= 0; b--) bits.Bits((code >> b) & 1, 1);
            if (n > 1) bits.Bits(u & ((1u << (n - 1)) - 1), n - 1);
        }
        return bits.ToArray();
    }

    /// <summary>Huffman code lengths, at most MaxCodeLength: the counts are halved until the tree is shallow enough.</summary>
    public static int[] CodeLengths(long[] histogram)
    {
        long[] counts = (long[])histogram.Clone();
        while (true)
        {
            var lengths = new int[counts.Length];
            var nodes = new PriorityQueue<int[], (long weight, int order)>();
            int order = 0;
            for (int s = 0; s < counts.Length; s++)
                if (counts[s] > 0) nodes.Enqueue([s], (counts[s], order++));
            if (nodes.Count == 0) return lengths;
            if (nodes.Count == 1)
            {
                nodes.TryDequeue(out int[] only, out _);
                lengths[only[0]] = 1;
                return lengths;
            }
            while (nodes.Count > 1)
            {
                nodes.TryDequeue(out int[] a, out var wa);
                nodes.TryDequeue(out int[] b, out var wb);
                foreach (int s in a) lengths[s]++;
                foreach (int s in b) lengths[s]++;
                nodes.Enqueue([.. a, .. b], (wa.weight + wb.weight, order++));
            }
            if (lengths.Max() <= MaxCodeLength) return lengths;
            for (int s = 0; s < counts.Length; s++)
                if (counts[s] > 0) counts[s] = (counts[s] + 1) / 2;
        }
    }

    /// <summary>Canonical codes from code lengths: shortest first, then by symbol.</summary>
    public static (uint code, int length)[] Canonical(int[] lengths)
    {
        var codes = new (uint, int)[lengths.Length];
        uint code = 0;
        int previous = 0;
        foreach (int s in Enumerable.Range(0, lengths.Length).Where(s => lengths[s] > 0).OrderBy(s => lengths[s]).ThenBy(s => s))
        {
            code <<= lengths[s] - previous;
            previous = lengths[s];
            codes[s] = (code, lengths[s]);
            code++;
        }
        return codes;
    }

    public sealed class HuffmanReader : IValueReader
    {
        readonly CompactV2.BitReader _bits;
        // Per context: how many codes of each length, the first code of each length, and the symbols in canonical order.
        readonly int[][] _countOfLength = new int[Contexts][];
        readonly uint[][] _firstOfLength = new uint[Contexts][];
        readonly int[][] _firstIndexOfLength = new int[Contexts][];
        readonly int[][] _symbols = new int[Contexts][];

        public HuffmanReader(CompactV2.BitReader bits, int contexts = Contexts)
        {
            _bits = bits;
            for (int c = 0; c < contexts; c++)
            {
                if (bits.Bits(1) == 0) continue;
                int highest = (int)bits.Bits(6);
                var lengths = new int[33];
                for (int s = 0; s <= highest; s++) lengths[s] = (int)bits.Bits(4);
                var counts = new int[MaxCodeLength + 1];
                foreach (int l in lengths) if (l > 0) counts[l]++;
                var first = new uint[MaxCodeLength + 1];
                var firstIndex = new int[MaxCodeLength + 1];
                uint code = 0;
                int index = 0;
                for (int l = 1; l <= MaxCodeLength; l++)
                {
                    code = (code + (uint)counts[l - 1]) << 1;
                    first[l] = code;
                    firstIndex[l] = index;
                    index += counts[l];
                }
                _countOfLength[c] = counts;
                _firstOfLength[c] = first;
                _firstIndexOfLength[c] = firstIndex;
                _symbols[c] = Enumerable.Range(0, 33).Where(s => lengths[s] > 0).OrderBy(s => lengths[s]).ThenBy(s => s).ToArray();
            }
        }

        public int Read(int context)
        {
            int[] counts = _countOfLength[context] ?? throw new FormatException("A value in a context with no table.");
            uint code = 0;
            for (int l = 1; l <= MaxCodeLength; l++)
            {
                code = (code << 1) | _bits.Bits(1);
                uint offset = code - _firstOfLength[context][l];
                if (offset < (uint)counts[l])
                {
                    int n = _symbols[context][_firstIndexOfLength[context][l] + (int)offset];
                    if (n == 0) return 0;
                    uint u = (1u << (n - 1)) | (n > 1 ? _bits.Bits(n - 1) : 0u);
                    return Unzigzag(u);
                }
            }
            throw new FormatException("A Huffman code that isn't in its table.");
        }
    }

    #endregion
}
