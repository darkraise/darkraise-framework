using Darkraise.Documents.Office.Packaging;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>An Excel workbook (XLSX, XLSM, XLTX, XLTM), read or made anew.</summary>
/// <remarks>
/// Formulas are read with the results that the last program left; they are not worked out. Saving writes a new file from what is
/// here: of a workbook that was read, it does not keep what this model has no place for, such as charts, colours and macros. An
/// object is not safe for use by several threads at once.
/// </remarks>
/// <example>
/// <code>
/// using Workbook workbook = Workbook.Open("prices.xlsx");
/// foreach (SheetRow row in workbook.Sheets[0].ReadRows())
///     Console.WriteLine(string.Join(" | ", row.Cells.Select(cell => cell.Text)));
/// </code>
/// </example>
public sealed class Workbook : IDisposable
{
    private readonly OfficePackage? _package;

    /// <summary>Makes a workbook without sheets.</summary>
    public Workbook() { }

    private Workbook(OfficePackage package)
    {
        _package = package;
        string root = package.Root ?? throw new MalformedFileException("The file does not say where its workbook is.");
        if (package.TypeOf(root).Contains("binary", StringComparison.OrdinalIgnoreCase))
            throw new UnsupportedFormatException("Binary workbooks (XLSB) are not read.");
        using PartReader xml = package.OpenXml(root)!;
        if (xml.Space is not OfficeNamespace.Sheet)
            throw new UnsupportedFormatException("The file is an Office file, but no Excel workbook.");
        Properties = OfficePropertiesReader.Read(package);

        List<Relationship> parts = package.Relationships(root);
        var sheets = new List<(string Name, string Path, SheetVisibility Visibility)>();
        var names = new List<(string Name, string Formula, int? Sheet)>();
        var all = new List<string>();
        Dictionary<string, Relationship> byId = package.RelationshipsById(root);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            string name = xml.Name;
            if (name == "workbookPr")
                Uses1904Dates = xml.GetSwitch("date1904", false);
            if (name is not ("sheets" or "definedNames"))
                continue;
            int inner = xml.Depth;
            while (xml.NextChild(inner))
            {
                package.Count();
                if (name == "definedNames")
                {
                    int? place = xml.GetNumber("localSheetId");
                    if (xml.Get("name") is { } defined)
                        names.Add((defined, SheetStrings.Decode(xml.ReadText()), place));
                    continue;
                }

                string title = SheetStrings.Decode(xml.Get("name") ?? "");
                all.Add(title);
                // Sheets that are one chart have no cells.
                if (
                    byId.GetValueOrDefault(xml.GetRelation("id") ?? "") is { Type: "worksheet", IsExternal: false } part
                    // No program writes a sheet twice.
                    && paths.Add(part.Target)
                )
                    sheets.Add(
                        (
                            title,
                            part.Target,
                            xml.Get("state") switch
                            {
                                "hidden" => SheetVisibility.Hidden,
                                "veryHidden" => SheetVisibility.VeryHidden,
                                _ => SheetVisibility.Visible,
                            }
                        )
                    );
            }
        }

        var context = new WorkbookContext(package, PathOf("sharedStrings"), PathOf("styles"), Uses1904Dates);
        foreach ((string name, string path, SheetVisibility visibility) in sheets)
            Sheets.Add(new Worksheet(name, context, path) { Visibility = visibility });
        foreach ((string name, string formula, int? sheet) in names)
            Names.Add(new WorkbookName(name, formula, sheet is >= 0 and var at && at < all.Count ? all[at] : null));

        string? PathOf(string type) => parts.Find(one => one.Type == type && !one.IsExternal)?.Target;
    }

    /// <summary>What the workbook says about itself.</summary>
    public OfficeProperties Properties { get; set; } = new();

    /// <summary>The sheets with cells, in their order.</summary>
    public IList<Worksheet> Sheets { get; } = [];

    /// <summary>The names for cells and formulas.</summary>
    public IList<WorkbookName> Names { get; } = [];

    /// <summary>Whether the numbers of dates count the days from the start of 1904, as in workbooks of old Macs.</summary>
    public bool Uses1904Dates { get; }

    /// <summary>Opens a workbook. Its sheets are read when they are asked for, so the file stays open.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">The limits; null for <see cref="OfficeOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <returns>The workbook. Dispose it.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="FileFormatException">It is no workbook of Office 2007 or later, or it is damaged or protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static Workbook Open(string path, OfficeOptions? options = null, CancellationToken cancellationToken = default) =>
        Open(ByteSource.FromFile(path), options, cancellationToken);

    /// <summary>Opens a workbook from bytes.</summary>
    /// <param name="source">The file. The workbook disposes it, also when this method throws.</param>
    /// <param name="options">The limits; null for <see cref="OfficeOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <returns>The workbook. Dispose it.</returns>
    /// <exception cref="FileFormatException">It is no workbook of Office 2007 or later, or it is damaged or protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static Workbook Open(IByteSource source, OfficeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return OfficePackage.Open(source, options ?? OfficeOptions.Default, package => new Workbook(package), cancellationToken);
    }

    /// <summary>Adds an empty sheet.</summary>
    /// <param name="name">Its name, at most 31 characters and none of <c>[ ] : * ? / \</c>.</param>
    /// <returns>The sheet.</returns>
    public Worksheet AddSheet(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var sheet = new Worksheet(name, Uses1904Dates);
        Sheets.Add(sheet);
        return sheet;
    }

    /// <summary>Writes the workbook as a new XLSX file. The same workbook gives the same bytes.</summary>
    /// <param name="path">
    /// The file. It is replaced when all is written, so it may be the one that the sheets are read from, and stays as it was when
    /// this method throws. Other names of it (hard links) keep the old file.
    /// </param>
    /// <param name="cancellationToken">Ends the writing.</param>
    /// <inheritdoc cref="Save(Stream, CancellationToken)" path="/exception"/>
    public void Save(string path, CancellationToken cancellationToken = default) =>
        FileReplacement.Write(path, stream => Save(stream, cancellationToken));

    /// <summary>Writes the workbook as a new XLSX file. The same workbook gives the same bytes.</summary>
    /// <param name="stream">Where to. It stays open.</param>
    /// <param name="cancellationToken">Ends the writing; the stream then has a part of a file.</param>
    /// <exception cref="InvalidOperationException">
    /// There is no sheet that is shown, two have the same name, or a name or a text is one that Excel refuses,
    /// or merged cells, a link or a note are where no cells are.
    /// </exception>
    /// <exception cref="ArgumentException">A custom property is of a type that a file cannot have.</exception>
    /// <exception cref="FileFormatException">A sheet that is read from a file is damaged.</exception>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public void Save(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        WorkbookWriter.Write(this, stream, cancellationToken);
    }

    /// <inheritdoc/>
    public void Dispose() => _package?.Dispose();
}
