namespace Darkraise.Imaging.Formats.Hardening;

public static class FormatCaps
{
    public const long ManifestBytes = 64L * 1024 * 1024;
    public const long IccBytes = 16L * 1024 * 1024;

    // A camera profile is untrusted user-importable input (NFR-10). 16 MiB matches the ICC cap and is
    // orders of magnitude above any real profile; Adobe's own are tens of kilobytes.
    public const long DcpBytes = 16L * 1024 * 1024;

    // One IFD of 12-byte entries. Adobe's profiles carry fewer than 30; the bound exists so a corrupt
    // count cannot drive an allocation loop before any value is read.
    public const int DcpIfdEntries = 4_096;

    // A raw capture named by a .dfp's develop section, read back to recover the camera colour a
    // pre-v0.23 file never persisted. Far larger than the other caps because raw frames genuinely are:
    // the 25 MB corpus ARW is small, and a 150 MP medium-format capture runs to a few hundred. The
    // bound exists because the path comes out of the document rather than from the person opening it.
    public const long RawFileBytes = 512L * 1024 * 1024;

    public const long XmpPacketBytes = 16L * 1024 * 1024;
    public const long ExifBlockBytes = 16L * 1024 * 1024;
    public const long IptcBlockBytes = 16L * 1024 * 1024;
    public const int LayerNameChars = 512;
    public const long TextContentBytes = 1L * 1024 * 1024;
    public const int StyleRuns = 4_096;
    public const int PathPoints = 65_536;
    public const int GradientStops = 256;
    public const long UnknownParamBytes = 1L * 1024 * 1024;
    public const int XmlElementDepth = 64;
}
