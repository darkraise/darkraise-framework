namespace Darkraise.Documents.Office.Packaging;

/// <summary>A link from a part to another, or to something outside of the file.</summary>
/// <param name="Id">Its name in the part.</param>
/// <param name="Type">The last word of its type, for example "hyperlink".</param>
/// <param name="Target">The path of the part, without a slash before it, or the address outside.</param>
/// <param name="IsExternal">Whether it leads outside.</param>
internal sealed record Relationship(string Id, string Type, string Target, bool IsExternal);
