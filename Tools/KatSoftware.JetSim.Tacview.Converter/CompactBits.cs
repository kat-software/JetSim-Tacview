using System.Text;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>The header's bits, and Huffman's. Writes bits from the lowest up, into bytes from the first.</summary>
public sealed class BitWriter
{
    private readonly List<byte> _bytes = [];
    private uint _acc;
    private int _count;

    public void Bits(uint value, int width)
    {
        for (int i = 0; i < width; i++)
        {
            _acc |= ((value >> i) & 1u) << _count;
            if (++_count == 8)
            {
                _bytes.Add((byte)_acc);
                _acc = 0;
                _count = 0;
            }
        }
    }

    /// <summary>7 bits at a time, with a continue bit after each group.</summary>
    public void UInt(int value)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        UInt((uint)value);
    }

    private void UInt(uint v)
    {
        do
        {
            Bits(v & 127u, 7);
            v >>= 7;
            Bits(v != 0 ? 1u : 0u, 1);
        } while (v != 0);
    }

    public void Int(int value) => UInt(CompactCoding.Zigzag(value));

    public void Text(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        UInt(utf8.Length);
        foreach (byte b in utf8) Bits(b, 8);
    }

    public byte[] ToArray()
    {
        var bytes = new List<byte>(_bytes);
        if (_count > 0) bytes.Add((byte)_acc);
        return bytes.ToArray();
    }
}

public sealed class BitReader(byte[] data)
{
    private int _bit;

    /// <summary>How many bits have been read.</summary>
    public int BitPosition => _bit;

    public uint Bits(int width)
    {
        uint value = 0;
        for (int i = 0; i < width; i++, _bit++)
        {
            if (_bit >> 3 >= data.Length) throw new FormatException("The compact recording ended early.");
            value |= (uint)((data[_bit >> 3] >> (_bit & 7)) & 1) << i;
        }
        return value;
    }

    public int UInt()
    {
        uint value = 0;
        for (int shift = 0; ; shift += 7)
        {
            value |= Bits(7) << shift;
            if (Bits(1) == 0) return (int)value;
        }
    }

    /// <summary>A count, which can't be more than a recording could hold, so damage can't ask for gigabytes.</summary>
    public int Count()
    {
        int count = UInt();
        if (count < 0 || count > Compact.MaxCount) throw new FormatException($"A count of {count}.");
        return count;
    }

    public int Int() => CompactCoding.Unzigzag((uint)UInt());

    public string Text()
    {
        var utf8 = new byte[Count()];
        for (int i = 0; i < utf8.Length; i++) utf8[i] = (byte)Bits(8);
        return Encoding.UTF8.GetString(utf8);
    }
}
