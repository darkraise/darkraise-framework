// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_fields.cc, fields.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// The writing side of JxlFields: each call writes its field or, without a writer, only notes whether the field holds its
// default. One bundle's code serves both, so what decides all_default is what would be written.
internal sealed class JxlFieldWriter(JxlBitWriter? writer)
{
    private const float DefaultTolerance = 1e-6f;

    private bool _allDefault = true;

    public static bool IsDefault(Action<JxlFieldWriter> bundle)
    {
        var check = new JxlFieldWriter(null);
        bundle(check);
        return check._allDefault;
    }

    public void Bool(bool defaultValue, bool value)
    {
        if (!Compares(value == defaultValue))
        {
            writer!.WriteBool(value);
        }
    }

    public void Bits(int count, uint defaultValue, uint value)
    {
        if (Compares(value == defaultValue))
        {
            return;
        }

        if ((ulong)value >> count != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"The JPEG XL header field holds {count} bits.");
        }

        writer!.WriteBits(value, count);
    }

    public void U32(JxlU32 d0, JxlU32 d1, JxlU32 d2, JxlU32 d3, uint defaultValue, uint value)
    {
        if (!Compares(value == defaultValue))
        {
            writer!.WriteU32(value, d0, d1, d2, d3);
        }
    }

    public void U64(ulong defaultValue, ulong value)
    {
        if (!Compares(value == defaultValue))
        {
            writer!.WriteU64(value);
        }
    }

    public void Enum(uint defaultValue, uint value) =>
        U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(6, 18), defaultValue, value);

    public void F16(float defaultValue, float value)
    {
        if (!Compares(Math.Abs(value - defaultValue) < DefaultTolerance))
        {
            writer!.WriteF16(value);
        }
    }

    public void F16s(ReadOnlySpan<float> defaultValues, ReadOnlySpan<float> values)
    {
        for (int i = 0; i < defaultValues.Length; i++)
        {
            F16(defaultValues[i], values[i]);
        }
    }

    // VisitNameString.
    public void Name(string name)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(name);
        U32(JxlU32.Val(0), JxlU32.BitsOffset(4, 0), JxlU32.BitsOffset(5, 16), JxlU32.BitsOffset(10, 48), 0, (uint)bytes.Length);
        foreach (byte value in bytes)
        {
            Bits(8, 0, value);
        }
    }

    // A bundle with an all_default flag: the flag alone when every field holds its default.
    public void Bundle(Action<JxlFieldWriter> bundle)
    {
        if (writer is not null)
        {
            bool allDefault = IsDefault(bundle);
            writer.WriteBool(allDefault);
            if (allDefault)
            {
                return;
            }
        }

        bundle(this);
    }

    // Fields behind a flag that says one of them is not its default.
    public void Custom(Action<JxlFieldWriter> fields)
    {
        bool custom = !IsDefault(fields);
        Bool(false, custom);
        if (custom)
        {
            fields(this);
        }
    }

    // No extension of a bundle is known, so none is written.
    public void NoExtensions() => U64(0, 0);

    // True without a writer, once the field's comparison is noted.
    private bool Compares(bool isDefault)
    {
        _allDefault &= isDefault;
        return writer is null;
    }
}
