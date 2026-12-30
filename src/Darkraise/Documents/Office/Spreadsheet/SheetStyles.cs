using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>How the cells of a workbook show their values, by the numbers that the cells name.</summary>
internal sealed class SheetStyles
{
    private readonly OfficePackage _package;
    private readonly List<(string Format, bool IsBold)> _looks = [];
    private readonly Dictionary<string, NumberFormat> _formats = new(StringComparer.Ordinal);

    private SheetStyles(OfficePackage package) => _package = package;

    internal static SheetStyles Read(OfficePackage package, string? path)
    {
        var styles = new SheetStyles(package);
        using PartReader? xml = package.OpenXml(path);
        if (xml is null)
            return styles;
        var formats = new Dictionary<int, string>();
        var fonts = new List<bool>();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            string name = xml.Name;
            if (name is not ("numFmts" or "fonts" or "cellXfs"))
                continue;
            int inner = xml.Depth;
            while (xml.NextChild(inner))
            {
                package.Count();
                switch (name)
                {
                    case "numFmts":
                        if (
                            xml.GetNumber("numFmtId") is { } id
                            && xml.Get("formatCode") is { Length: <= NumberFormat.MaxLength } code
                        )
                            formats[id] = SheetStrings.Decode(code);
                        break;
                    case "fonts":
                        fonts.Add(ReadBold(xml));
                        break;
                    default:
                        int number = xml.GetNumber("numFmtId") ?? 0,
                            font = xml.GetNumber("fontId") ?? 0;
                        styles._looks.Add(
                            (formats.GetValueOrDefault(number) ?? BuiltIn(number), font >= 0 && font < fonts.Count && fonts[font])
                        );
                        break;
                }
            }
        }

        return styles;
    }

    private static bool ReadBold(PartReader xml)
    {
        bool isBold = false;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "b")
                isBold = xml.GetSwitch("val", true);
        }

        return isBold;
    }

    internal (NumberFormat Format, bool IsBold) LookOf(int? number)
    {
        if (number is not (>= 0 and var index) || index >= _looks.Count)
            return (NumberFormat.General, false);
        (string code, bool isBold) = _looks[index];
        if (!_formats.TryGetValue(code, out NumberFormat? format))
        {
            // A format is much larger when it is read than when it is written.
            _package.Count(code.Length);
            _formats.Add(code, format = NumberFormat.ParseAlone(code));
        }

        return (format, isBold);
    }

    /// <summary>The formats that a file names without writing them (ECMA-376 part 1, 18.8.30), as English versions have them.</summary>
    internal static string BuiltIn(int number) =>
        number switch
        {
            1 => "0",
            2 => "0.00",
            3 => "#,##0",
            4 => "#,##0.00",
            5 => "\"$\"#,##0_);(\"$\"#,##0)",
            6 => "\"$\"#,##0_);[Red](\"$\"#,##0)",
            7 => "\"$\"#,##0.00_);(\"$\"#,##0.00)",
            8 => "\"$\"#,##0.00_);[Red](\"$\"#,##0.00)",
            9 => "0%",
            10 => "0.00%",
            11 => "0.00E+00",
            12 => "# ?/?",
            13 => "# ??/??",
            // The programs show this one as the system writes a short date.
            14 or (>= 27 and <= 31) or (>= 50 and <= 58) => "m/d/yyyy",
            15 => "d-mmm-yy",
            16 => "d-mmm",
            17 => "mmm-yy",
            18 => "h:mm AM/PM",
            19 => "h:mm:ss AM/PM",
            20 or 32 => "h:mm",
            21 or 33 => "h:mm:ss",
            22 => "m/d/yyyy h:mm",
            34 or 35 or 36 => "m/d/yyyy",
            37 => "#,##0_);(#,##0)",
            38 => "#,##0_);[Red](#,##0)",
            39 => "#,##0.00_);(#,##0.00)",
            40 => "#,##0.00_);[Red](#,##0.00)",
            41 => "_(* #,##0_);_(* (#,##0);_(* \"-\"_);_(@_)",
            42 => "_(\"$\"* #,##0_);_(\"$\"* (#,##0);_(\"$\"* \"-\"_);_(@_)",
            43 => "_(* #,##0.00_);_(* (#,##0.00);_(* \"-\"??_);_(@_)",
            44 => "_(\"$\"* #,##0.00_);_(\"$\"* (#,##0.00);_(\"$\"* \"-\"??_);_(@_)",
            45 => "mm:ss",
            46 => "[h]:mm:ss",
            47 => "mm:ss.0",
            48 => "##0.0E+0",
            49 => "@",
            _ => "General",
        };
}
