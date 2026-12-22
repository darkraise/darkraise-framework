namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

// The field reader of ISO/IEC 18181-1 §A: each call reads its field, or, for a bundle that is all_default or a field
// whose condition does not hold, gives the field's default without reading. One bundle's code serves both, as the
// specification's bundles are written once with their defaults.
internal readonly struct JxlFields
{
    private readonly JxlBitReader? _reader;

    private JxlFields(JxlBitReader? reader) => _reader = reader;

    public static JxlFields Reading(JxlBitReader reader) => new(reader ?? throw new ArgumentNullException(nameof(reader)));

    public static JxlFields Defaults => default;

    public bool IsReading => _reader is not null;

    public JxlBitReader Reader => _reader ?? throw new InvalidOperationException("A defaults visit reads no bits.");

    public bool Bool(bool defaultValue) => _reader is null ? defaultValue : _reader.ReadBool();

    public uint Bits(int count, uint defaultValue) => _reader is null ? defaultValue : _reader.ReadBits(count);

    public uint U32(JxlU32 d0, JxlU32 d1, JxlU32 d2, JxlU32 d3, uint defaultValue) =>
        _reader is null ? defaultValue : _reader.ReadU32(d0, d1, d2, d3);

    public ulong U64(ulong defaultValue) => _reader is null ? defaultValue : _reader.ReadU64();

    public uint Enum(uint defaultValue) =>
        _reader is null
            ? defaultValue
            : _reader.ReadU32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(6, 18));

    // A half-precision float; infinities and NaNs are refused, as libjxl's F16 coder does.
    public float F16(float defaultValue)
    {
        if (_reader is null)
        {
            return defaultValue;
        }

        ushort bits = (ushort)_reader.ReadBits(16);
        if (((bits >> 10) & 0x1F) == 31)
        {
            throw new MalformedFileException("A JPEG XL header holds an infinite or NaN half-precision value.");
        }

        return (float)BitConverter.UInt16BitsToHalf(bits);
    }

    // A bundle's all_default flag: true when reading found it set, and always true for a defaults visit.
    public bool AllDefault() => _reader is null || _reader.ReadBool();

    // Extensions this reader does not know: a mask, one bit count per set bit, then that many bits skipped.
    public void SkipExtensions()
    {
        if (_reader is null)
        {
            return;
        }

        ulong extensions = _reader.ReadU64();
        ulong total = 0;
        for (ulong remaining = extensions; remaining != 0; remaining &= remaining - 1)
        {
            ulong bits = _reader.ReadU64();
            total += bits;
            if (total < bits)
            {
                throw new MalformedFileException("A JPEG XL bundle has extension sizes that overflow.");
            }
        }

        while (total > 0)
        {
            int step = (int)Math.Min(total, int.MaxValue);
            _reader.Skip(step);
            total -= (ulong)step;
        }
    }

    // A name of up to 1071 bytes, as libjxl's VisitNameString reads it, read as UTF-8.
    public string Name()
    {
        uint length = U32(JxlU32.Val(0), JxlU32.BitsOffset(4, 0), JxlU32.BitsOffset(5, 16), JxlU32.BitsOffset(10, 48), 0);
        if (length == 0)
        {
            return string.Empty;
        }

        Span<byte> bytes = stackalloc byte[(int)length];
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)Reader.ReadBits(8);
        }

        return System.Text.Encoding.UTF8.GetString(bytes);
    }
}
