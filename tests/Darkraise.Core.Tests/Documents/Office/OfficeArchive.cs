using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.IO;

namespace Darkraise.Tests.Documents.Office;

/// <summary>Office files written by hand, part by part.</summary>
internal static class OfficeArchive
{
    internal const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Drawing = "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" ";
    private const string Named = $"xmlns:r=\"{Relations}\"";

    internal const string Word = $"xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" {Drawing}{Named}";
    internal const string Sheet = $"xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" {Named}";
    internal const string Slides = $"xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" {Drawing}{Named}";

    internal static byte[] Make(params ReadOnlySpan<(string Path, string Content)> parts)
    {
        using var file = new MemoryStream();
        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string path, string content) in parts)
            {
                using Stream part = archive.CreateEntry(path).Open();
                part.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return file.ToArray();
    }

    internal static (string, string) Types(string main, string type) =>
        (
            "[Content_Types].xml",
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/>"
                + $"<Override PartName=\"/{main}\" ContentType=\"application/vnd.openxmlformats-officedocument.{type}+xml\"/></Types>"
        );

    /// <summary>What a part names: the type and the target of each, numbered from <c>r1</c>.</summary>
    internal static (string, string) Relate(string part, params ReadOnlySpan<(string Type, string Target)> targets)
    {
        var xml = new StringBuilder("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        int number = 0;
        foreach ((string type, string target) in targets)
            xml.Append(
                    CultureInfo.InvariantCulture,
                    $"<Relationship Id=\"r{++number}\" Type=\"{Relations}/{type}\" Target=\"{target}\""
                )
                .Append(target.Contains(':', StringComparison.Ordinal) ? " TargetMode=\"External\"/>" : "/>");
        int slash = part.LastIndexOf('/');
        return ($"{part[..(slash + 1)]}_rels/{part[(slash + 1)..]}.rels", xml.Append("</Relationships>").ToString());
    }

    internal static byte[] MakeWord(string body, params (string, string)[] others) =>
        Make([
            Types("word/document.xml", "wordprocessingml.document.main"),
            Relate("", ("officeDocument", "word/document.xml")),
            ("word/document.xml", $"<w:document {Word}><w:body>{body}</w:body></w:document>"),
            .. others,
        ]);

    internal static byte[] MakeSheet(string content, params (string, string)[] others) =>
        Make([
            Types("xl/workbook.xml", "spreadsheetml.sheet.main"),
            Relate("", ("officeDocument", "xl/workbook.xml")),
            Relate(
                "xl/workbook.xml",
                ("worksheet", "worksheets/sheet1.xml"),
                ("sharedStrings", "sharedStrings.xml"),
                ("styles", "styles.xml")
            ),
            ("xl/workbook.xml", $"<workbook {Sheet}><sheets><sheet name=\"One\" sheetId=\"1\" r:id=\"r1\"/></sheets></workbook>"),
            ("xl/worksheets/sheet1.xml", $"<worksheet {Sheet}>{content}</worksheet>"),
            .. others,
        ]);

    internal static IByteSource Source(byte[] file) => ByteSource.FromMemory(file);

    internal static byte[] Save(Action<Stream> save)
    {
        using var file = new MemoryStream();
        save(file);
        return file.ToArray();
    }

    internal static byte[] Save(Action<Stream, CancellationToken> save) => Save(stream => save(stream, CancellationToken.None));

    /// <summary>A picture of one point.</summary>
    internal static byte[] Png { get; } =
        Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="
        );
}
