// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cff/cff1.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.Cff;

// A dictionary that describes a font: the top one, or one of the font dictionaries of a CID-keyed font. Names are string
// ids, and offsets count from the start of the CFF data.
internal sealed class CffFontDict
{
    private const int VersionOperator = 0;
    private const int NoticeOperator = 1;
    private const int FullNameOperator = 2;
    private const int FamilyNameOperator = 3;
    private const int WeightOperator = 4;
    private const int FontBBoxOperator = 5;
    private const int CharsetOperator = 15;
    private const int EncodingOperator = 16;
    private const int CharStringsOperator = 17;
    private const int PrivateOperator = 18;
    private const int VariationsOperator = 24;
    private const int CopyrightOperator = 0x0C00;
    private const int IsFixedPitchOperator = 0x0C01;
    private const int ItalicAngleOperator = 0x0C02;
    private const int UnderlinePositionOperator = 0x0C03;
    private const int UnderlineThicknessOperator = 0x0C04;
    private const int CharstringTypeOperator = 0x0C06;
    private const int FontMatrixOperator = 0x0C07;
    private const int RosOperator = 0x0C1E;
    private const int FontDictsOperator = 0x0C24;
    private const int FontSelectOperator = 0x0C25;
    private const int FontNameOperator = 0x0C26;

    private CffFontDict() { }

    public int? Version { get; private set; }

    public int? Notice { get; private set; }

    public int? Copyright { get; private set; }

    public int? FullName { get; private set; }

    public int? FamilyName { get; private set; }

    public int? FontName { get; private set; }

    public int? Weight { get; private set; }

    public bool IsFixedPitch { get; private set; }

    public double ItalicAngle { get; private set; }

    public double UnderlinePosition { get; private set; } = -100;

    public double UnderlineThickness { get; private set; } = 50;

    public FontBounds Bounds { get; private set; }

    public FontMatrix? Matrix { get; private set; }

    public double CharstringType { get; private set; } = 2;

    // 0, 1 and 2 name a predefined charset, and 0 and 1 a predefined encoding.
    public int Charset { get; private set; }

    public int Encoding { get; private set; }

    public int CharStrings { get; private set; }

    public (int Offset, int Length)? Private { get; private set; }

    public bool IsCidKeyed { get; private set; }

    public int FontDicts { get; private set; }

    public int FontSelect { get; private set; }

    // Where a version 2 font keeps its variation store; 0 for none.
    public int Variations { get; private set; }

    public static CffFontDict Parse(ReadOnlySpan<byte> data, string structure, bool isVersion2 = false)
    {
        var dict = new CffFontDict();
        var reader = new CffDictReader(data, structure, isVersion2);
        while (reader.Read())
        {
            if (isVersion2 && reader.Operator == VariationsOperator)
            {
                dict.Variations = reader.ReadOffset(0, 1);
            }
            else
            {
                dict.Set(reader);
            }
        }

        return dict;
    }

    private void Set(in CffDictReader entry)
    {
        ReadOnlySpan<double> operands = entry.Operands;
        double? number = operands.Length == 1 ? operands[0] : null;
        switch (entry.Operator)
        {
            case VersionOperator:
                Version = (int?)number;
                break;
            case NoticeOperator:
                Notice = (int?)number;
                break;
            case CopyrightOperator:
                Copyright = (int?)number;
                break;
            case FullNameOperator:
                FullName = (int?)number;
                break;
            case FamilyNameOperator:
                FamilyName = (int?)number;
                break;
            case FontNameOperator:
                FontName = (int?)number;
                break;
            case WeightOperator:
                Weight = (int?)number;
                break;
            case IsFixedPitchOperator:
                IsFixedPitch = number is not (null or 0);
                break;
            case ItalicAngleOperator:
                ItalicAngle = number ?? ItalicAngle;
                break;
            case UnderlinePositionOperator:
                UnderlinePosition = number ?? UnderlinePosition;
                break;
            case UnderlineThicknessOperator:
                UnderlineThickness = number ?? UnderlineThickness;
                break;
            case CharstringTypeOperator:
                CharstringType = number ?? CharstringType;
                break;
            case FontBBoxOperator when operands.Length == 4:
                Bounds = new FontBounds((float)operands[0], (float)operands[1], (float)operands[2], (float)operands[3]);
                break;
            case FontMatrixOperator when operands.Length == 6:
                Matrix = new FontMatrix(operands[0], operands[1], operands[2], operands[3], operands[4], operands[5]);
                break;
            case RosOperator:
                IsCidKeyed = true;
                break;
            case CharsetOperator:
                Charset = entry.ReadOffset(0, 1);
                break;
            case EncodingOperator:
                Encoding = entry.ReadOffset(0, 1);
                break;
            case CharStringsOperator:
                CharStrings = entry.ReadOffset(0, 1);
                break;
            case PrivateOperator:
                Private = (entry.ReadOffset(1, 2), entry.ReadOffset(0, 2));
                break;
            case FontDictsOperator:
                FontDicts = entry.ReadOffset(0, 1);
                break;
            case FontSelectOperator:
                FontSelect = entry.ReadOffset(0, 1);
                break;
        }
    }
}
