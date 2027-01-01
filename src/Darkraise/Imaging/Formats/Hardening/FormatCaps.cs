namespace Darkraise.Imaging.Formats.Hardening;

/// <summary>The most a reader of a document accepts from one, whatever the file says.</summary>
internal static class FormatCaps
{
    /// <summary>The bytes of a manifest.</summary>
    public const long ManifestBytes = 64L * 1024 * 1024;

    /// <summary>The bytes of a colour profile.</summary>
    public const long IccBytes = 16L * 1024 * 1024;

    // A camera profile is untrusted user-importable input (NFR-10). 16 MiB matches the ICC cap and is
    // orders of magnitude above any real profile; Adobe's own are tens of kilobytes.
    /// <summary>The bytes of a camera profile.</summary>
    public const long DcpBytes = 16L * 1024 * 1024;

    // One IFD of 12-byte entries. Adobe's profiles carry fewer than 30; the bound exists so a corrupt
    // count cannot drive an allocation loop before any value is read.
    /// <summary>The entries of a camera profile's directory.</summary>
    public const int DcpIfdEntries = 4_096;

    // A raw capture named by a .dfp's develop section, read back to recover the camera colour a
    // pre-v0.23 file never persisted. Far larger than the other caps because raw frames genuinely are:
    // the 25 MB corpus ARW is small, and a 150 MP medium-format capture runs to a few hundred. The
    // bound exists because the path comes out of the document rather than from the person opening it.
    /// <summary>The bytes of a camera raw file that a document names.</summary>
    public const long RawFileBytes = 512L * 1024 * 1024;

    /// <summary>The bytes of an XMP packet.</summary>
    public const long XmpPacketBytes = 16L * 1024 * 1024;

    /// <summary>The bytes of an EXIF block.</summary>
    public const long ExifBlockBytes = 16L * 1024 * 1024;

    /// <summary>The bytes of an IPTC block.</summary>
    public const long IptcBlockBytes = 16L * 1024 * 1024;

    /// <summary>The characters of a layer's name.</summary>
    public const int LayerNameChars = 512;

    /// <summary>The bytes of a text layer's content.</summary>
    public const long TextContentBytes = 1L * 1024 * 1024;

    /// <summary>The runs of one style in a text layer.</summary>
    public const int StyleRuns = 4_096;

    // Each channel names a surface of its own, and a surface costs kilobytes even when the file holds no tile of it.
    /// <summary>The saved alpha channels of a document.</summary>
    public const int AlphaChannels = 1_000;

    /// <summary>The points of a path.</summary>
    public const int PathPoints = 65_536;

    /// <summary>The stops of a gradient.</summary>
    public const int GradientStops = 256;

    /// <summary>The bytes of parameters this version does not know.</summary>
    public const long UnknownParamBytes = 1L * 1024 * 1024;

    /// <summary>The depth of nested XML elements.</summary>
    public const int XmlElementDepth = 64;
}
