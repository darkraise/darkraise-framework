namespace Darkraise.Imaging.Metadata.Exif;

// Where a read EXIF block came from: its TIFF header's offset and length in the source, and the byte ranges of the
// block (relative to the header) that no IFD, value or IFD1 thumbnail referenced. An absolute-offset maker note may
// point into those ranges, so a layout that keeps the base keeps them at their offsets (spec §3). A TIFF-family
// block spans the whole file and never keeps its base, so its list is empty.
internal sealed record ExifOrigin(
    long Start,
    long Length,
    bool IsTiffFamily,
    IReadOnlyList<(long Offset, long Length)> Unreferenced
);
