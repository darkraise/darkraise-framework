namespace Darkraise.Documents.Office.Packaging;

/// <summary>The vocabularies of Office Open XML, each in its transitional and its strict spelling.</summary>
internal enum OfficeNamespace
{
    Other,
    Word,
    Sheet,
    Slides,
    Drawing,
    WordDrawing,
    Picture,
    Relations,
    Math,
    Vml,
    VmlOffice,
    Compatibility,
    WordShape,
}

internal static class OfficeNamespaces
{
    internal const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    internal const string Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    internal const string Slides = "http://schemas.openxmlformats.org/presentationml/2006/main";
    internal const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    internal const string WordDrawing = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    internal const string Picture = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    internal const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    internal const string StrictRelations = "http://purl.oclc.org/ooxml/officeDocument/relationships";
    internal const string PackageRelations = "http://schemas.openxmlformats.org/package/2006/relationships";
    internal const string PackageMetadata = PackageRelations + "/metadata/";

    private static readonly Dictionary<string, OfficeNamespace> s_known = new(StringComparer.Ordinal)
    {
        [Word] = OfficeNamespace.Word,
        ["http://purl.oclc.org/ooxml/wordprocessingml/main"] = OfficeNamespace.Word,
        [Sheet] = OfficeNamespace.Sheet,
        ["http://purl.oclc.org/ooxml/spreadsheetml/main"] = OfficeNamespace.Sheet,
        [Slides] = OfficeNamespace.Slides,
        ["http://purl.oclc.org/ooxml/presentationml/main"] = OfficeNamespace.Slides,
        [Drawing] = OfficeNamespace.Drawing,
        ["http://purl.oclc.org/ooxml/drawingml/main"] = OfficeNamespace.Drawing,
        [WordDrawing] = OfficeNamespace.WordDrawing,
        ["http://purl.oclc.org/ooxml/drawingml/wordprocessingDrawing"] = OfficeNamespace.WordDrawing,
        [Picture] = OfficeNamespace.Picture,
        ["http://purl.oclc.org/ooxml/drawingml/picture"] = OfficeNamespace.Picture,
        [Relations] = OfficeNamespace.Relations,
        [StrictRelations] = OfficeNamespace.Relations,
        ["http://schemas.openxmlformats.org/officeDocument/2006/math"] = OfficeNamespace.Math,
        ["http://purl.oclc.org/ooxml/officeDocument/math"] = OfficeNamespace.Math,
        ["urn:schemas-microsoft-com:vml"] = OfficeNamespace.Vml,
        ["urn:schemas-microsoft-com:office:office"] = OfficeNamespace.VmlOffice,
        ["http://schemas.openxmlformats.org/markup-compatibility/2006"] = OfficeNamespace.Compatibility,
        ["http://schemas.microsoft.com/office/word/2010/wordprocessingShape"] = OfficeNamespace.WordShape,
        ["http://schemas.microsoft.com/office/word/2010/wordprocessingGroup"] = OfficeNamespace.WordShape,
        ["http://schemas.microsoft.com/office/word/2010/wordprocessingCanvas"] = OfficeNamespace.WordShape,
    };

    internal static OfficeNamespace Find(string uri) => s_known.GetValueOrDefault(uri);
}
