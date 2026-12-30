namespace Darkraise.Models;

/// <summary>
/// What a reader tells about the file it reads. A file can name any number of things that are not loaded, with names of any
/// length, so both are held: the first notes are kept, each cut to a length, and one more says that there were others.
/// </summary>
internal sealed class ModelNotes
{
    public const int Most = 1_000;
    private const int LongestNote = 1_000;
    private const int LongestName = 200;

    private readonly List<ModelLoadNote> _notes = [];

    public ModelLoadReport Report => _notes.Count == 0 ? ModelLoadReport.Empty : new ModelLoadReport([.. _notes]);

    public void Add(ModelLoadNoteKind kind, string message)
    {
        if (_notes.Count < Most)
            _notes.Add(new ModelLoadNote(kind, Cut(message, LongestNote)));
        else if (_notes.Count == Most)
            _notes.Add(new ModelLoadNote(kind, $"There are more than {Most} notes; the others were left out."));
    }

    /// <summary>A name of the file as a note shows it, so that a long one is not copied for each note.</summary>
    public static string Short(string? name) => Cut(name ?? "", LongestName);

    private static string Cut(string text, int most)
    {
        if (text.Length <= most)
            return text;
        return string.Concat(text.AsSpan(0, char.IsHighSurrogate(text[most - 1]) ? most - 1 : most), "…");
    }
}
