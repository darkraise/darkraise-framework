namespace Darkraise.Imaging.Codecs;

// The cancellation checks of the codecs' loops, each named so a test can count them and cancel at one of them. A
// band check reports the band's first row; a check inside a loop that consumes input without finishing a row
// reports the bytes that loop has consumed since it started.
internal static class CodecCheckpoints
{
    internal const string BmpBand = "bmp.band";
    internal const string BmpRleScan = "bmp.rle-scan";
    internal const string BmpRleBand = "bmp.rle-band";

    // The encoder writes the image's last row first: the position is the count of rows written before the band.
    internal const string BmpEncodeBand = "bmp.encode-band";

    // One check per directory entry; the position is the entry's index.
    internal const string IcoEntry = "ico.entry";

    // A bitmap entry is written last row first: the position is the count of rows written before the band.
    internal const string IcoEncodeBand = "ico.encode-band";

    internal const string TgaBand = "tga.band";

    // The first pass over a bottom-up run-length file; its boundary is the end of a packet.
    internal const string TgaRleScan = "tga.rle-scan";

    // The position is the count of rows written before the band, in the file's row order.
    internal const string TgaEncodeBand = "tga.encode-band";

    // One check before the header is read; the position is 0.
    internal const string PnmHeader = "pnm.header";

    internal const string PnmBand = "pnm.band";

    // The tokens of a plain raster; every byte the tokenizer consumes is a boundary, whitespace and comments included.
    internal const string PnmToken = "pnm.token";

    // The position is the count of rows written before the band, in the file's row order.
    internal const string PnmEncodeBand = "pnm.encode-band";

    internal const string QoiBand = "qoi.band";

    // The chunk stream; its boundary is the end of a chunk.
    internal const string QoiRun = "qoi.run";

    // The position is the count of rows written before the band.
    internal const string QoiEncodeBand = "qoi.encode-band";

    // One check per band of YUV-to-RGB rows of a HEIF image; the position is the band's first row in the delivered extent.
    internal const string HeifConvertBand = "heif.convert-band";

    // One check per grid tile a HEIF composition decodes; the position is the tile's index in its grid's dimg order.
    internal const string HeifGridTile = "heif.grid-tile";

    // One check per band of auxiliary gray rows; the position is the band's first row in the delivered image.
    internal const string HeifAuxiliaryBand = "heif.auxiliary-band";

    // Such a loop checks at the first command, packet or chunk boundary this many bytes past its last check.
    internal const int InputInterval = 1 << 20;

    [ThreadStatic]
    internal static Action<string, long>? Hook;

    internal static void Check(string id, long position, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Hook?.Invoke(id, position);
    }
}
