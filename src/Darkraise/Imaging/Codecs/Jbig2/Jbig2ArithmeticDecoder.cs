// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_arith_decoder.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jbig2;

// The arithmetic decoder of Annex E in its software conventions (E.3, Figure G.1), over one run of coded data and
// nothing past it: past the end it reads FF, as E.3.4 has it after a marker.
//
// A context is a byte, its index into Table E.1 times two plus its more probable symbol, zero to begin with.
internal ref struct Jbig2ArithmeticDecoder
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;
    private uint _a;
    private uint _c;
    private int _count;

    // INITDEC.
    public Jbig2ArithmeticDecoder(ReadOnlySpan<byte> data)
    {
        _data = data;
        _c = (At(0) ^ 0xFF) << 16;
        ReadByte();
        _c <<= 7;
        _count -= 7;
        _a = 0x8000;
    }

    // Table E.1, a row for each context: Qe in the upper half, then the contexts that follow the more probable symbol
    // and the less probable one.
    // csharpier-ignore
    private static ReadOnlySpan<uint> States =>
        [
            0x56010203, 0x56010302, 0x3401040C, 0x3401050D, 0x18010612, 0x18010713, 0x0AC10818, 0x0AC10919,
            0x05210A3A, 0x05210B3B, 0x02214C42, 0x02214D43, 0x56010E0D, 0x56010F0C, 0x5401101C, 0x5401111D,
            0x4801121C, 0x4801131D, 0x3801141C, 0x3801151D, 0x30011622, 0x30011723, 0x24011824, 0x24011925,
            0x1C011A28, 0x1C011B29, 0x16013A2A, 0x16013B2B, 0x56011E1D, 0x56011F1C, 0x5401201C, 0x5401211D,
            0x5101221E, 0x5101231F, 0x48012420, 0x48012521, 0x38012622, 0x38012723, 0x34012824, 0x34012925,
            0x30012A26, 0x30012B27, 0x28012C26, 0x28012D27, 0x24012E28, 0x24012F29, 0x2201302A, 0x2201312B,
            0x1C01322C, 0x1C01332D, 0x1801342E, 0x1801352F, 0x16013630, 0x16013731, 0x14013832, 0x14013933,
            0x12013A34, 0x12013B35, 0x11013C36, 0x11013D37, 0x0AC13E38, 0x0AC13F39, 0x09C1403A, 0x09C1413B,
            0x08A1423C, 0x08A1433D, 0x0521443E, 0x0521453F, 0x04414640, 0x04414741, 0x02A14842, 0x02A14943,
            0x02214A44, 0x02214B45, 0x01414C46, 0x01414D47, 0x01114E48, 0x01114F49, 0x0085504A, 0x0085514B,
            0x0049524C, 0x0049534D, 0x0025544E, 0x0025554F, 0x00155650, 0x00155751, 0x00095852, 0x00095953,
            0x00055A54, 0x00055B55, 0x00015A56, 0x00015B57, 0x56015C5C, 0x56015D5D,
        ];

    // Charges and allocates contexts that all begin at zero.
    public static byte[] NewContexts(long count, Jbig2Work work)
    {
        work.Charge(count);
        if (count > Array.MaxLength)
        {
            throw new ImageLimitExceededException($"The JBIG2 segment needs {count} arithmetic contexts.");
        }

        return AllocationHook.Allocate<byte>(count);
    }

    // The same from a copy of the states an earlier dictionary left.
    public static byte[] NewContexts(int count, byte[]? inherited, Jbig2Work work)
    {
        byte[] contexts = NewContexts(count, work);
        if (inherited is not null)
        {
            // The second condition is what Decode's unchecked read of States rests on.
            if (inherited.Length != count || inherited.AsSpan().ContainsAnyExceptInRange((byte)0, (byte)(States.Length - 1)))
            {
                throw new MalformedFileException("A JBIG2 symbol dictionary reuses the contexts of another kind of dictionary.");
            }

            inherited.CopyTo(contexts, 0);
        }

        return contexts;
    }

    // DECODE. Every context is zero, a state States gave, or one NewContexts has checked, so below States' length.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Decode(ref byte context)
    {
        uint state = Unsafe.Add(ref MemoryMarshal.GetReference(States), context);
        uint a = _a - (state >> 16);
        if ((_c >> 16) < a && (a & 0x8000) != 0)
        {
            _a = a;
            return context & 1;
        }

        return Exchange(ref context, state, a);
    }

    // Decodes count more probable symbols in one context at once, or nothing when a renormalisation or a less probable
    // symbol may come among them.
    public bool TryDecodeRun(byte context, uint count)
    {
        long a = _a - ((long)count * (States[context] >> 16));
        if (a < 0x8000 || a <= _c >> 16)
        {
            return false;
        }

        _a = (uint)a;
        return true;
    }

    // MPS_EXCHANGE, LPS_EXCHANGE and RENORMD.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int Exchange(ref byte context, uint state, uint a)
    {
        uint qe = state >> 16;
        bool lessProbable;
        if ((_c >> 16) < a)
        {
            lessProbable = a < qe;
        }
        else
        {
            _c -= a << 16;
            lessProbable = a >= qe;
            a = qe;
        }

        int bit = (context & 1) ^ (lessProbable ? 1 : 0);
        context = lessProbable ? (byte)state : (byte)(state >> 8);
        do
        {
            if (_count == 0)
            {
                ReadByte();
            }

            a <<= 1;
            _c <<= 1;
            _count--;
        } while ((a & 0x8000) == 0);

        _a = a;
        return bit;
    }

    // BYTEIN.
    private void ReadByte()
    {
        if (At(_position) == 0xFF)
        {
            uint next = At(_position + 1);
            if (next > 0x8F)
            {
                _count = 8;
                return;
            }

            _position++;
            _c += 0xFE00 - (next << 9);
            _count = 7;
            return;
        }

        _position++;
        _c += 0xFF00 - (At(_position) << 8);
        _count = 8;
    }

    private readonly uint At(int position) => (uint)position < (uint)_data.Length ? _data[position] : 0xFFu;
}
