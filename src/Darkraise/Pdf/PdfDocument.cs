using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Navigation;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Signatures;

namespace Darkraise.Pdf;

/// <summary>A PDF file that is open for reading.</summary>
/// <remarks>
/// Objects are read from the file when they are needed, so the file stays open until the document is disposed. Any number of
/// threads may use a document at once, but none while it is disposed. A damaged file is opened as far as its pages can be
/// found.
/// </remarks>
public sealed class PdfDocument : IDisposable
{
    private readonly PdfFile _file;
    private readonly SharedValue<IReadOnlyList<PdfPage>> _pages = new();
    private IReadOnlyList<PdfOutlineItem>? _outline;
    private DestinationReader? _destinations;
    private IReadOnlyList<PdfAttachment>? _attachments;
    private StrongBox<PdfForm?>? _form;

    internal PdfDocument(PdfFile file)
    {
        _file = file;
        Version = GetVersion(file);
    }

    /// <summary>The version of PDF the file says it needs, such as 1.7.</summary>
    public string Version { get; }

    /// <summary>Whether the file is encrypted.</summary>
    public bool IsEncrypted => _file.Security is not null;

    /// <summary>What the file's author allows whoever opened it.</summary>
    public PdfPermissions Permissions =>
        _file.Security is { IsOwner: false } security
            ? (PdfPermissions)security.Permissions & PdfPermissions.All
            : PdfPermissions.All;

    /// <summary>Whether the file is damaged, so that it had to be searched for its objects so far.</summary>
    public bool IsRepaired => _file.IsRepaired;

    /// <summary>The pages, which are looked up at the first use.</summary>
    /// <exception cref="ImageLimitExceededException">There are more pages or objects than the limits allow.</exception>
    /// <exception cref="MalformedFileException">The page tree is too deep.</exception>
    public IReadOnlyList<PdfPage> Pages => _pages.Get(ReadPages, PdfFile.Stopping);

    internal PdfFile File => _file;

    /// <summary>Opens a file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">The password and the limits.</param>
    /// <param name="cancellationToken">Stops the search of a damaged file.</param>
    /// <exception cref="PdfPasswordException">The file needs a password, or another one.</exception>
    /// <exception cref="FileFormatException">The file is no PDF file, or damaged, or passes a limit.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static PdfDocument Open(string path, PdfOpenOptions? options = null, CancellationToken cancellationToken = default)
    {
        return Open(ByteSource.FromFile(path), options, cancellationToken);
    }

    /// <summary>Opens a file in memory, which must not change while the document is open.</summary>
    /// <inheritdoc cref="Open(string, PdfOpenOptions?, CancellationToken)"/>
    /// <param name="bytes">The bytes of the file.</param>
    /// <param name="options">The password and the limits.</param>
    /// <param name="cancellationToken">Stops the search of a damaged file.</param>
    public static PdfDocument Open(
        ReadOnlyMemory<byte> bytes,
        PdfOpenOptions? options = null,
        CancellationToken cancellationToken = default
    ) => Open(ByteSource.FromMemory(bytes), options, cancellationToken);

    /// <summary>
    /// Opens a file from any source, which the document owns from now on: it is disposed with the document, or here when the
    /// file cannot be opened.
    /// </summary>
    /// <inheritdoc cref="Open(string, PdfOpenOptions?, CancellationToken)"/>
    /// <param name="source">The bytes of the file.</param>
    /// <param name="options">The password and the limits.</param>
    /// <param name="cancellationToken">Stops the search of a damaged file.</param>
    public static PdfDocument Open(
        IByteSource source,
        PdfOpenOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= new PdfOpenOptions();
        try
        {
            using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
            return new PdfDocument(PdfFile.Open(source, options.Password, options.Limits, cancellationToken));
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Finds the bookmarks, mostly the table of contents; none when the document has none. They are kept for the next call.
    /// </summary>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <exception cref="ImageLimitExceededException">There are more objects than the limits allow.</exception>
    /// <exception cref="OperationCanceledException">The search was stopped.</exception>
    public IReadOnlyList<PdfOutlineItem> GetOutline(CancellationToken cancellationToken = default)
    {
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
        return _outline ??= OutlineReader.Read(this, cancellationToken);
    }

    /// <summary>Lists the files the document carries with it, in its own order. They are kept for the next call.</summary>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <exception cref="ImageLimitExceededException">There are more objects than the limits allow.</exception>
    /// <exception cref="OperationCanceledException">The search was stopped.</exception>
    public IReadOnlyList<PdfAttachment> GetAttachments(CancellationToken cancellationToken = default)
    {
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
        return _attachments ??= PdfAttachment.ReadAll(_file, cancellationToken);
    }

    /// <summary>Reads the document's form. It is kept for the next call.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The form; null when the document has none.</returns>
    /// <exception cref="ImageLimitExceededException">There are more objects than the limits allow.</exception>
    /// <exception cref="MalformedFileException">The fields lie too deep in each other.</exception>
    /// <exception cref="OperationCanceledException">The reading was stopped.</exception>
    public PdfForm? GetForm(CancellationToken cancellationToken = default)
    {
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
        return (_form ??= new StrongBox<PdfForm?>(FormReader.Read(this, cancellationToken))).Value;
    }

    /// <summary>Lists the signatures of the document, and its time stamps, in the order of its form.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="ImageLimitExceededException">There are more objects than the limits allow.</exception>
    /// <exception cref="MalformedFileException">The fields lie too deep in each other.</exception>
    /// <exception cref="OperationCanceledException">The reading was stopped.</exception>
    public IReadOnlyList<PdfSignature> GetSignatures(CancellationToken cancellationToken = default) =>
        PdfSignature.Read(this, cancellationToken);

    // Threads that ask at once may each make one, which are alike.
    internal DestinationReader GetDestinations(CancellationToken cancellationToken) =>
        _destinations ??= new DestinationReader(_file, Pages, cancellationToken);

    /// <summary>Closes the file.</summary>
    public void Dispose() => _file.Dispose();

    // The document may say that it needs a newer version than its first line does.
    private static string GetVersion(PdfFile file) =>
        file.Root.GetName("Version") is { } version && string.CompareOrdinal(version, file.HeaderVersion) > 0
            ? version
            : file.HeaderVersion;

    private IReadOnlyList<PdfPage> ReadPages()
    {
        var pages = new List<PdfPage>();
        if (_file.Root.GetDictionary("Pages") is { } root)
            AddPages(
                root,
                GetNumber(_file.Root.GetWritten("Pages")),
                new PageAttributes(PdfDictionary.Empty, null, null, 0),
                [],
                pages
            );
        return pages.AsReadOnly();
    }

    private static int GetNumber(PdfObject? written) => (written as PdfReference)?.Number ?? 0;

    private void AddPages(
        PdfDictionary node,
        int number,
        PageAttributes inherited,
        List<PdfDictionary> around,
        List<PdfPage> pages
    )
    {
        const int MaxDepth = 256;
        const int NodeBytes = 64;
        _file.Structure.Charge(NodeBytes);
        PageAttributes attributes = inherited.With(node);
        if (node.GetArray("Kids") is not { } kids)
        {
            if (pages.Count == _file.Limits.MaxPages)
                throw new ImageLimitExceededException($"The PDF file has more than {_file.Limits.MaxPages} pages.");
            pages.Add(new PdfPage(pages.Count, node, number, attributes, this));
            return;
        }

        if (around.Count == MaxDepth)
            throw new MalformedFileException($"The PDF file's pages lie more than {MaxDepth} nodes deep.");
        around.Add(node);
        for (int i = 0; i < kids.Count; i++)
        {
            _file.Structure.Charge(1);
            // A node inside itself is left out.
            if (kids.GetDictionary(i) is { } kid && !around.Contains(kid))
                AddPages(kid, GetNumber(kids.Items[i]), attributes, around, pages);
        }

        around.RemoveAt(around.Count - 1);
    }
}
