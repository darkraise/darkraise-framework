using System.Buffers.Binary;
using Darkraise.Documents.Djvu.Content;
using Darkraise.Documents.Djvu.Rendering;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Documents.Djvu;

/// <summary>A page of a <see cref="DjvuDocument"/>.</summary>
public sealed class DjvuPage
{
    private readonly DjvuDocument _document;
    private readonly DjvuComponent _component;
    private PageInfo? _info;

    internal DjvuPage(DjvuDocument document, DjvuComponent component, int index) =>
        (_document, _component, Index) = (document, component, index);

    /// <summary>Its place in <see cref="DjvuDocument.Pages"/>.</summary>
    public int Index { get; }

    /// <summary>The width in scanned pixels, as the page is shown.</summary>
    /// <exception cref="MalformedFileException">The page is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">The page needs a later reader, or a file that is not there.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public int Width => Info.Rotation is 90 or 270 ? Info.Height : Info.Width;

    /// <summary>The height in scanned pixels, as the page is shown.</summary>
    /// <exception cref="MalformedFileException">The page is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">The page needs a later reader, or a file that is not there.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public int Height => Info.Rotation is 90 or 270 ? Info.Width : Info.Height;

    /// <summary>How many scanned pixels an inch has.</summary>
    /// <exception cref="MalformedFileException">The page is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">The page needs a later reader, or a file that is not there.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public int Dpi => Info.Dpi;

    internal PageInfo Info => _info ??= PageInfo.Read(GetOwnParts());

    /// <summary>Reads the text of the page, which is not kept.</summary>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="MalformedFileException">The page is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">The page needs a later reader, or a file that is not there.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="LimitExceededException">There is more than the options allow.</exception>
    public DjvuPageText GetText(CancellationToken cancellationToken = default) => PageTextReader.Read(this, cancellationToken);

    /// <summary>Lists the links of the page, which are not kept.</summary>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="MalformedFileException">The page is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">The page needs a later reader, or a file that is not there.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="LimitExceededException">There is more than the options allow.</exception>
    public IReadOnlyList<DjvuLink> GetLinks(CancellationToken cancellationToken = default) =>
        LinkReader.Read(this, _document, cancellationToken);

    /// <summary>Draws the page.</summary>
    /// <param name="options">How large; null for <see cref="DjvuRenderOptions.Default"/>.</param>
    /// <param name="cancellationToken">Stops the drawing.</param>
    /// <returns>A picture of <see cref="PixelFormat.Rgba8"/>, which the caller disposes.</returns>
    /// <exception cref="MalformedFileException">The page is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">The page needs a later reader, or a file that is not there.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="LimitExceededException">There is more than the options allow.</exception>
    /// <exception cref="OperationCanceledException">The drawing was stopped.</exception>
    public PixelBuffer Render(DjvuRenderOptions? options = null, CancellationToken cancellationToken = default) =>
        PagePainter.Paint(this, _document, options ?? DjvuRenderOptions.Default, cancellationToken);

    internal List<DjvuPart> GetOwnParts() => _document.File.ReadOwnParts(_component);

    internal List<DjvuPart> GetParts() => _document.File.ReadParts(_component);

    internal DjvuOptions Options => _document.File.Options;
}

/// <summary>What a page says about itself (DjVu 3 specification, 8.3.1).</summary>
/// <param name="Width">The width as it is stored.</param>
/// <param name="Height">The height as it is stored.</param>
/// <param name="Dpi">How many pixels an inch has.</param>
/// <param name="Gamma">The gamma of the screen the colours were made for.</param>
/// <param name="Rotation">By how many degrees the page is turned clockwise to be shown.</param>
internal sealed record PageInfo(int Width, int Height, int Dpi, double Gamma, int Rotation)
{
    // The first version that a reader of version 3 cannot show.
    private const int FirstUnknownVersion = 50;

    internal static PageInfo Read(List<DjvuPart> parts)
    {
        foreach (DjvuPart part in parts)
        {
            if (part.Name is "BM44" or "PM44")
            {
                byte[] picture = part.Read(8);
                return picture.Length < 8
                    ? throw DjvuFile.Damaged("a picture has no size")
                    : Create(
                        BinaryPrimitives.ReadUInt16BigEndian(picture.AsSpan(4)),
                        BinaryPrimitives.ReadUInt16BigEndian(picture.AsSpan(6)),
                        100,
                        22,
                        0
                    );
            }

            if (part.Name != "INFO")
                continue;
            byte[] info = part.Read(10);
            if (info.Length < 4)
                break;
            // Only the first four bytes were always there.
            int version = info.Length > 5 && info[5] != 0xFF ? (info[5] << 8) | info[4] : info.ElementAtOrDefault(4);
            if (version >= FirstUnknownVersion)
                throw new UnsupportedFormatException($"A page of the DjVu file needs a reader of version {version}.");
            int dpi = info.Length > 7 ? BinaryPrimitives.ReadUInt16LittleEndian(info.AsSpan(6)) : 300;
            return Create(
                BinaryPrimitives.ReadUInt16BigEndian(info),
                BinaryPrimitives.ReadUInt16BigEndian(info.AsSpan(2)),
                dpi is >= 25 and <= 6000 ? dpi : 300,
                info.Length > 8 ? info[8] : 22,
                info.Length > 9 ? info[9] & 7 : 0
            );
        }

        throw DjvuFile.Damaged("a page has no size");
    }

    private static PageInfo Create(int width, int height, int dpi, int gamma, int turn) =>
        width == 0 || height == 0
            ? throw DjvuFile.Damaged("a page has no size")
            : new PageInfo(
                width,
                height,
                dpi,
                Math.Clamp(gamma / 10.0, 0.3, 5),
                turn switch
                {
                    5 => 90,
                    2 => 180,
                    6 => 270,
                    _ => 0,
                }
            );
}
