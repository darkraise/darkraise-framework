using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf.Navigation;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf;

/// <summary>A file that a document carries with it.</summary>
public sealed class PdfAttachment
{
    private const int BytesPerFile = 128;

    private readonly PdfFile _file;
    private readonly PdfStream? _data;

    private PdfAttachment(PdfFile file, string name, PdfDictionary specification, PdfStream? data)
    {
        _file = file;
        _data = data;
        Name = name;
        Description = specification["Desc"] is PdfString description ? TextString.Read(description.Bytes, file.Structure) : "";
        MediaType = data?.Dictionary.GetName("Subtype");
        PdfDictionary? parameters = data?.Dictionary.GetDictionary("Params");
        Size = parameters?["Size"] is PdfNumber size and { Value: >= 0 } ? size.ToInt64() : null;
        Created = PdfDate.Read(parameters?["CreationDate"], file.Structure);
        Modified = PdfDate.Read(parameters?["ModDate"], file.Structure);
    }

    /// <summary>The file's name.</summary>
    /// <remarks>It comes from the document, and may hold a path or characters a file system refuses.</remarks>
    public string Name { get; }

    /// <summary>What the document says about it; empty when it says nothing.</summary>
    public string Description { get; }

    /// <summary>Its media type, such as <c>text/plain</c>; null when the document does not say.</summary>
    public string? MediaType { get; }

    /// <summary>How many bytes it has, as the document says; null when it does not.</summary>
    public long? Size { get; }

    /// <summary>When it was made; null when the document does not say.</summary>
    public DateTimeOffset? Created { get; }

    /// <summary>When it was last changed; null when the document does not say.</summary>
    public DateTimeOffset? Modified { get; }

    /// <summary>Reads the file's bytes, or as many as a damaged document still has.</summary>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="LimitExceededException">It has more bytes than <see cref="PdfLimits.MaxStreamBytes"/>.</exception>
    /// <exception cref="PdfPasswordException">The attachments alone are encrypted, and need a password.</exception>
    /// <exception cref="UnsupportedFormatException">It is packed in a way that is not known.</exception>
    public ReadOnlyMemory<byte> Read(CancellationToken cancellationToken = default)
    {
        if (_data is null)
            return default;
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
        var work = new PdfWork(_file.Limits.MaxContentBytes, "attachments");
        return _data.Decode(work, _file.Limits.MaxStreamBytes, cancellationToken).Bytes;
    }

    internal static IReadOnlyList<PdfAttachment> ReadAll(PdfFile file, CancellationToken cancellationToken)
    {
        var attachments = new List<PdfAttachment>();
        PdfDictionary? tree = file.Root.GetDictionary("Names")?.GetDictionary("EmbeddedFiles");
        foreach ((byte[] key, PdfObject value) in NameTree.Read(tree, file.Structure, cancellationToken))
        {
            if (value.Resolved is not PdfDictionary specification)
                continue;
            PdfDictionary? files = specification.GetDictionary("EF");
            PdfStream? data = null;
            string? name = null;
            file.Structure.Charge(BytesPerFile);
            // The first is the newest way to write it, and the others are for old programs.
            foreach (string kind in (string[])["UF", "F", "Unix", "DOS", "Mac"])
            {
                data ??= files?[kind] as PdfStream;
                if (name is null or "" && specification[kind] is PdfString text)
                    name = TextString.Read(text.Bytes, file.Structure);
            }

            attachments.Add(
                new PdfAttachment(file, name is null or "" ? Encoding.Latin1.GetString(key) : name, specification, data)
            );
        }

        return attachments.AsReadOnly();
    }
}
