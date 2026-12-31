// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cff/dict.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Globalization;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Cff;

// Walks a DICT, in which the operands of an operator come before it. Version 2 allows more of them.
internal ref struct CffDictReader(ReadOnlySpan<byte> data, string structure, bool isVersion2 = false)
{
    private const int MaxOperands = 48;
    private const int MaxOperandsOfVersion2 = 513;
    private const int MaxDigits = 64;
    private const int Escape = 12;
    private const int EndOfNumber = 15;

    private readonly string _structure = structure;
    private readonly double[] _operands = new double[isVersion2 ? MaxOperandsOfVersion2 : MaxOperands];
    private FontReader _reader = new(data, structure);
    private int _count;

    // A two-byte operator, 12 and a second byte, is 0x0C00 plus that byte.
    public int Operator { get; private set; }

    public readonly ReadOnlySpan<double> Operands => _operands.AsSpan(0, _count);

    // False at the end; operands no operator follows are dropped.
    public bool Read()
    {
        _count = 0;
        while (_reader.Remaining > 0)
        {
            int first = _reader.ReadByte();
            if (first is <= 27 or 31 or 255)
            {
                Operator = first == Escape ? (Escape << 8) | _reader.ReadByte() : first;
                return true;
            }

            if (_count == _operands.Length)
            {
                throw new MalformedFileException($"The {_structure} gives an operator more than {_operands.Length} operands.");
            }

            _operands[_count++] = first switch
            {
                28 => _reader.ReadInt16(),
                29 => _reader.ReadInt32(),
                30 => ReadReal(),
                <= 246 => first - 139,
                <= 250 => ((first - 247) * 256) + _reader.ReadByte() + 108,
                _ => ((251 - first) * 256) - _reader.ReadByte() - 108,
            };
        }

        return false;
    }

    // A number an operator places something with: a whole one, at least 0.
    public readonly int ReadOffset(int operand, int count)
    {
        double value = _count == count ? _operands[operand] : -1;
        return value is >= 0 and <= int.MaxValue && value == Math.Floor(value)
            ? (int)value
            : throw new MalformedFileException($"The operator 0x{Operator:X} of the {_structure} has no valid offset.");
    }

    // Digits, signs and exponents packed two to a byte.
    private double ReadReal()
    {
        Span<char> text = stackalloc char[MaxDigits + 1];
        int length = 0;
        while (true)
        {
            int pair = _reader.ReadByte();
            foreach (int nibble in (ReadOnlySpan<int>)[pair >> 4, pair & 15])
            {
                if (nibble == EndOfNumber)
                {
                    // Some programs write numbers that are none; other readers take them for 0.
                    return
                        double.TryParse(text[..length], NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                        && float.IsFinite((float)value)
                        ? value
                        : 0;
                }

                if (nibble == 13 || length >= MaxDigits)
                {
                    throw new MalformedFileException($"The {_structure} holds a number that cannot be read.");
                }

                text[length++] = "0123456789.EE -"[nibble];
                if (nibble == 12)
                {
                    text[length++] = '-';
                }
            }
        }
    }
}
