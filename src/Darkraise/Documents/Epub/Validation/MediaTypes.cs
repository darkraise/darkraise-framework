namespace Darkraise.Documents.Epub.Validation;

/// <summary>The media types that every reading system shows, and how files of them begin.</summary>
internal static class MediaTypes
{
    internal const string Xhtml = "application/xhtml+xml";
    internal const string Svg = "image/svg+xml";
    internal const string Css = "text/css";
    internal const string Ncx = "application/x-dtbncx+xml";
    internal const string Smil = "application/smil+xml";

    private static readonly HashSet<string> s_core = Vocabularies.Words(
        """
        image/avif image/gif image/jpeg image/jxl image/png image/svg+xml image/webp audio/mpeg audio/mp4 audio/ogg text/css font/ttf
        application/font-sfnt font/otf application/vnd.ms-opentype font/woff application/font-woff font/woff2 application/xhtml+xml
        application/javascript application/ecmascript text/javascript application/x-dtbncx+xml application/smil+xml application/pls+xml
        """
    );
    private static readonly HashSet<string> s_fonts = Vocabularies.Words(
        """
        application/font-sfnt application/vnd.ms-opentype application/font-woff application/x-font-ttf application/x-font-otf
        application/x-font-truetype application/x-font-opentype application/vnd.ms-fontobject application/font-woff2
        application/vnd.dafont
        """
    );

    /// <summary>A media type without its parameters.</summary>
    internal static string Clean(string? type) => (type ?? "").Split(';')[0].Trim().ToLowerInvariant();

    /// <summary>A media type without its parameters, but for a codec that not every reading system has.</summary>
    internal static string OfManifest(string? type)
    {
        string clean = Clean(type);
        int codecs = (type ?? "").IndexOf("codecs=", StringComparison.OrdinalIgnoreCase);
        if (codecs < 0 || clean is not ("audio/mp4" or "audio/ogg"))
            return clean;
        string codec = type![(codecs + 7)..].Trim(' ', '"', '\'');
        bool isCore =
            clean == "audio/ogg"
                ? codec.Equals("opus", StringComparison.OrdinalIgnoreCase)
                : codec.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase)
                    || codec.Equals("aac", StringComparison.OrdinalIgnoreCase)
                    || codec.Equals("opus", StringComparison.OrdinalIgnoreCase);
        return isCore ? clean : $"{clean};codecs={codec}";
    }

    /// <summary>Whether a type is an old name of one that has another now.</summary>
    internal static bool IsOld(string type) =>
        type is "application/font-sfnt" or "application/font-woff" or "application/vnd.ms-opentype";

    /// <summary>Whether a document of a type may have a document type with an external identifier.</summary>
    internal static bool AllowsIdentifier(string type, string? publicId, string? systemId) =>
        type switch
        {
            Svg => publicId == "-//W3C//DTD SVG 1.1//EN" && systemId == "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd",
            Ncx => publicId == "-//NISO//DTD ncx 2005-1//EN" && systemId == "http://www.daisy.org/z3986/2005/ncx-2005-1.dtd",
            "application/mathml+xml" or "application/mathml-presentation+xml" or "application/mathml-content+xml" => publicId
                == "-//W3C//DTD MathML 3.0//EN"
                && systemId == "http://www.w3.org/Math/DTD/mathml3/mathml3.dtd",
            _ => false,
        };

    internal static bool IsCore(string type) => s_core.Contains(type);

    internal static bool IsFont(string type) => type.StartsWith("font/", StringComparison.Ordinal) || s_fonts.Contains(type);

    internal static bool IsImage(string type) => type.StartsWith("image/", StringComparison.Ordinal);

    internal static bool IsAudio(string type) => type.StartsWith("audio/", StringComparison.Ordinal);

    internal static bool IsVideo(string type) => type.StartsWith("video/", StringComparison.Ordinal);

    internal static bool IsScript(string type) =>
        type
            is "text/javascript"
                or "application/javascript"
                or "application/ecmascript"
                or "application/x-ecmascript"
                or "application/x-javascript"
                or "text/ecmascript"
                or "text/jscript"
                or "text/livescript"
                or "text/x-ecmascript"
                or "text/x-javascript"
                or "module"
        || (type.StartsWith("text/javascript1.", StringComparison.Ordinal) && type.Length == 18);

    internal static bool IsContentDocument(string type, bool isEpub2) =>
        type is Xhtml or Svg || (isEpub2 && type is "application/x-dtbook+xml" or "text/x-oeb1-document");

    /// <summary>The media type of the first bytes of a picture; null when they are of none.</summary>
    internal static string? ImageOf(ReadOnlySpan<byte> start) =>
        start switch
        {
            [0xFF, 0xD8, ..] => "image/jpeg",
            [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => "image/png",
            [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] => "image/gif",
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] =>
                "image/webp",
            _ => null,
        };

    internal static string[] ExtensionsOf(string type) =>
        type switch
        {
            "image/jpeg" => ["jpg", "jpeg", "jpe", "jif", "jfif", "jfi"],
            "image/png" => ["png"],
            "image/gif" => ["gif"],
            "image/webp" => ["webp"],
            _ => [],
        };
}
