using System.IO.Compression;
using System.Xml;
using Darkraise.Documents.Office.Packaging;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Office;

/// <summary>What all Office files have in common: what they say about themselves.</summary>
public static class OfficeFile
{
    /// <summary>Tells what a file holds, without reading it.</summary>
    /// <param name="source">The file. It is disposed.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <returns>The kind.</returns>
    /// <exception cref="FileFormatException">It is no file of Office 2007 or later, or it is damaged or protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static OfficeKind GetKind(IByteSource source, CancellationToken cancellationToken = default)
    {
        using OfficePackage package = Open(source, null, cancellationToken);
        return KindOf(package);
    }

    /// <summary>Reads the properties of a file.</summary>
    /// <param name="source">The file. It is disposed.</param>
    /// <param name="options">The limits; null for <see cref="OfficeOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <returns>The properties.</returns>
    /// <exception cref="FileFormatException">It is no file of Office 2007 or later, or it is damaged or protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static OfficeProperties ReadProperties(
        IByteSource source,
        OfficeOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        return OfficePackage.Open(
            source,
            options ?? OfficeOptions.Default,
            package =>
            {
                using (package)
                    return OfficePropertiesReader.Read(package);
            },
            cancellationToken
        );
    }

    /// <summary>
    /// Writes a copy of a file with other properties. The rest of it stays as it is, but a signature that covers the properties
    /// does not hold for the copy.
    /// </summary>
    /// <param name="source">The file. It is disposed.</param>
    /// <param name="destination">Where the copy goes.</param>
    /// <param name="properties">
    /// All properties, commonly those of <see cref="ReadProperties"/> with changes: what is null is removed.
    /// </param>
    /// <param name="options">The limits; null for <see cref="OfficeOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the work before anything is written.</param>
    /// <exception cref="FileFormatException">It is no file of Office 2007 or later, or it is damaged or protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="ArgumentException">A custom property is of a type that a file cannot have.</exception>
    public static void WriteProperties(
        IByteSource source,
        Stream destination,
        OfficeProperties properties,
        OfficeOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(properties);
        // A damaged part is found only when it is read, so nothing is written until all are.
        using var copy = new MemoryStream();
        using (OfficePackage package = Open(source, options, cancellationToken))
        {
            try
            {
                using var archive = new ZipArchive(copy, ZipArchiveMode.Create, leaveOpen: true);
                package.CopyTo(archive, OfficePropertiesWriter.Replace(package, properties), cancellationToken);
            }
            catch (XmlException exception)
            {
                throw new MalformedFileException("The properties of the document are damaged.", exception);
            }
        }

        copy.Position = 0;
        copy.CopyTo(destination);
    }

    private static OfficePackage Open(IByteSource source, OfficeOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return OfficePackage.Open(source, options ?? OfficeOptions.Default, package => package, cancellationToken);
    }

    private static OfficeKind KindOf(OfficePackage package)
    {
        string type = package.Root is null ? "" : package.TypeOf(package.Root);
        return type.Contains("wordprocessingml", StringComparison.Ordinal) || type.Contains("ms-word", StringComparison.Ordinal)
                ? OfficeKind.Document
            : type.Contains("presentationml", StringComparison.Ordinal)
            || type.Contains("ms-powerpoint", StringComparison.Ordinal)
                ? OfficeKind.Presentation
            : type.Contains("spreadsheetml", StringComparison.Ordinal) || type.Contains("ms-excel", StringComparison.Ordinal)
                ? OfficeKind.Workbook
            : OfficeKind.Other;
    }
}
