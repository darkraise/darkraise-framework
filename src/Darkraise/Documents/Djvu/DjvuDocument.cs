using Darkraise.Documents.Djvu.Content;
using Darkraise.Documents.Djvu.Mask;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Djvu;

/// <summary>
/// A DjVu document, read only: scanned pages, their text, links and contents. An instance and its pages are used by one
/// thread at a time.
/// </summary>
public sealed class DjvuDocument : IDisposable
{
    private readonly DjvuFile _file;
    private IReadOnlyList<DjvuOutlineItem>? _outline;

    private DjvuDocument(DjvuFile file)
    {
        _file = file;
        Pages = [.. file.Pages.Select((component, index) => new DjvuPage(this, component, index))];
    }

    /// <summary>The pages.</summary>
    public IReadOnlyList<DjvuPage> Pages { get; }

    internal DjvuFile File => _file;

    /// <summary>
    /// The shapes that the page drawn last took from a component, which the next ones mostly take too: from which bytes, and
    /// what they are.
    /// </summary>
    internal (byte[] Data, List<Shape> Shapes)? SharedShapes { get; set; }

    /// <summary>Opens a document.</summary>
    /// <param name="path">Its file. The other files of a document that is spread over several are looked for beside it.</param>
    /// <param name="options">Its limits; null for <see cref="DjvuOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="UnsupportedFormatException">The file is not a DjVu document.</exception>
    /// <exception cref="MalformedFileException">The document is damaged.</exception>
    /// <exception cref="ImageLimitExceededException">There is more than the options allow.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static DjvuDocument Open(string path, DjvuOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= DjvuOptions.Default;
        if (options.OpenFile is null)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            options = options with
            {
                OpenFile = name =>
                    Path.Combine(folder, name) is var file && System.IO.File.Exists(file) ? ByteSource.FromFile(file) : null,
            };
        }

        return Open(ByteSource.FromFile(path), options, cancellationToken);
    }

    /// <summary>Opens a document.</summary>
    /// <param name="source">Its bytes, which belong to the document from now on and end with it.</param>
    /// <param name="options">Its limits, and where its other files are; null for <see cref="DjvuOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="UnsupportedFormatException">The bytes are not a DjVu document.</exception>
    /// <exception cref="MalformedFileException">The document is damaged.</exception>
    /// <exception cref="ImageLimitExceededException">There is more than the options allow.</exception>
    /// <exception cref="IOException">The bytes cannot be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static DjvuDocument Open(
        IByteSource source,
        DjvuOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            return new DjvuDocument(new DjvuFile(source, options ?? DjvuOptions.Default, cancellationToken));
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    /// <summary>Lists the contents of the document; empty when it has none.</summary>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="MalformedFileException">The contents are damaged.</exception>
    /// <exception cref="ImageLimitExceededException">There is more than the options allow.</exception>
    public IReadOnlyList<DjvuOutlineItem> GetOutline(CancellationToken cancellationToken = default) =>
        _outline ??= OutlineReader.Read(this, cancellationToken);

    /// <summary>
    /// Reads what the document says about itself, on its first page: names such as <c>title</c>, <c>author</c> and <c>year</c>,
    /// which are the same in upper and lower case. It is not kept.
    /// </summary>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="MalformedFileException">The first page is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">The first page needs a file that is not there.</exception>
    /// <exception cref="ImageLimitExceededException">There is more than the options allow.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public IReadOnlyDictionary<string, string> GetMetadata(CancellationToken cancellationToken = default)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Expression note in Pages.Count == 0 ? [] : PageNotes.Read(Pages[0], cancellationToken))
        {
            if (note.Head != "metadata")
                continue;
            foreach (Expression item in note.Items.Skip(1))
            {
                if (item is { Head: { Length: > 0 } name, Items: [_, { Text: { } text }, ..] })
                    all.TryAdd(name, text);
            }
        }

        return all;
    }

    /// <summary>Closes the file.</summary>
    public void Dispose() => _file.Dispose();

    /// <summary>The page a target names, seen from another one; null when it does not name any.</summary>
    internal int? FindPage(string target, int? from)
    {
        if (!target.StartsWith('#'))
            return null;
        string name = target[1..];
        if (_file.FindPage(name) is { } known)
            return known;
        if (!int.TryParse(name, System.Globalization.CultureInfo.InvariantCulture, out int number))
            return null;
        long index = name[0] is '+' or '-'
            ? from is { } start
                ? (long)start + number
                : -1
            : number - 1L;
        return index >= 0 && index < Pages.Count ? (int)index : null;
    }
}
