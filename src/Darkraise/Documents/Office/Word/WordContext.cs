using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>What the parts of a document share while they are read.</summary>
internal sealed class WordContext(WordStyles styles, WordNumbering numbering, bool hasEvenPages)
{
    private readonly Dictionary<(WordNoteKind, string), WordNote> _marked = [];
    private readonly HashSet<(bool, string)> _known = [];

    internal WordStyles Styles { get; } = styles;

    internal WordNumbering Numbering { get; } = numbering;

    /// <summary>The notes in the order of their marks.</summary>
    internal List<WordNote> Notes { get; } = [];

    internal List<(bool IsHeader, string Path, WordPages Pages)> PageTexts { get; } = [];

    internal WordPage Page { get; set; } = new();

    internal WordNote Mark(WordNoteKind kind, string id)
    {
        if (!_marked.TryGetValue((kind, id), out WordNote? note))
        {
            _marked[(kind, id)] = note = new WordNote(kind);
            Notes.Add(note);
        }

        return note;
    }

    internal void AddPageText(bool isHeader, string path, string? pages)
    {
        if (pages == "even" && !hasEvenPages)
            return;
        if (_known.Add((isHeader, path)))
            PageTexts.Add(
                (
                    isHeader,
                    path,
                    pages switch
                    {
                        "first" => WordPages.First,
                        "even" => WordPages.Even,
                        _ => WordPages.All,
                    }
                )
            );
    }

    /// <summary>Reads the notes of a kind that are marked in the document.</summary>
    internal void ReadNotes(OfficePackage package, string? path, WordNoteKind kind)
    {
        using PartReader? xml = package.OpenXml(path);
        if (xml is null)
            return;
        var reader = new WordReader(package, this, path!);
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Get("id") is not { } id || !_marked.TryGetValue((kind, id), out WordNote? note) || note.Blocks.Count > 0)
                continue;
            note.Author = xml.Get("author");
            note.Date = OfficePropertiesReader.ReadTime(xml.Get("date"));
            reader.ReadBlocks(xml, note.Blocks);
        }
    }
}
