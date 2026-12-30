using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>What the sheets of a workbook share while they are read.</summary>
internal sealed class WorkbookContext(OfficePackage package, string? strings, string? styles, bool uses1904)
{
    private List<string>? _strings;

    internal OfficePackage Package => package;

    internal bool Uses1904 => uses1904;

    internal SheetStyles Styles { get; } = SheetStyles.Read(package, styles);

    /// <summary>One of the texts that cells share. They are read when the first is asked for.</summary>
    internal string? StringAt(int index)
    {
        _strings ??= SheetStrings.Read(package, strings);
        return index < _strings.Count ? _strings[index] : null;
    }
}
