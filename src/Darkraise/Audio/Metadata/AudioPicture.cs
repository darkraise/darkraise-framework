namespace Darkraise.Audio.Metadata;

/// <summary>A picture in an audio file.</summary>
/// <param name="Kind">What it shows. MP4 files do not say: theirs are front covers.</param>
/// <param name="MediaType">Its format, for example <c>image/jpeg</c>.</param>
/// <param name="Data">The bytes of the picture's file.</param>
public sealed record AudioPicture(AudioPictureKind Kind, string MediaType, ReadOnlyMemory<byte> Data)
{
    /// <summary>A few words on it. MP4 files have no place for them.</summary>
    public string Description { get; init; } = "";

    /// <summary>Makes a front cover of a file whose format is told by its first bytes.</summary>
    /// <param name="data">The bytes of a JPEG, PNG, GIF, WebP or BMP file.</param>
    /// <returns>The picture.</returns>
    /// <exception cref="ArgumentException">The bytes are none of these.</exception>
    public static AudioPicture FrontCover(ReadOnlyMemory<byte> data) =>
        new(
            AudioPictureKind.FrontCover,
            FindMediaType(data.Span) ?? throw new ArgumentException("The bytes are no picture of a known format.", nameof(data)),
            data
        );

    internal static string? FindMediaType(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : data.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']) ? "image/png"
        : data.StartsWith("GIF8"u8) ? "image/gif"
        : data.Length > 12 && data.StartsWith("RIFF"u8) && data[8..].StartsWith("WEBP"u8) ? "image/webp"
        : data.StartsWith("BM"u8) ? "image/bmp"
        : null;
}

/// <summary>What a picture shows, in the numbers of ID3 and FLAC.</summary>
public enum AudioPictureKind
{
    /// <summary>Something else.</summary>
    Other,

    /// <summary>An icon of 32 by 32 pixels.</summary>
    FileIcon,

    /// <summary>Another icon.</summary>
    OtherFileIcon,

    /// <summary>The front cover.</summary>
    FrontCover,

    /// <summary>The back cover.</summary>
    BackCover,

    /// <summary>A page of the leaflet.</summary>
    Leaflet,

    /// <summary>The label side of the disc.</summary>
    Media,

    /// <summary>The lead artist or soloist.</summary>
    LeadArtist,

    /// <summary>A performer.</summary>
    Artist,

    /// <summary>The conductor.</summary>
    Conductor,

    /// <summary>The band or the orchestra.</summary>
    Band,

    /// <summary>The composer.</summary>
    Composer,

    /// <summary>The writer of the text.</summary>
    Lyricist,

    /// <summary>Where it was recorded.</summary>
    RecordingLocation,

    /// <summary>While it was recorded.</summary>
    DuringRecording,

    /// <summary>While it was performed.</summary>
    DuringPerformance,

    /// <summary>A picture of a film.</summary>
    ScreenCapture,

    /// <summary>A bright coloured fish.</summary>
    BrightFish,

    /// <summary>An illustration.</summary>
    Illustration,

    /// <summary>The logo of the band or the artist.</summary>
    BandLogo,

    /// <summary>The logo of the publisher or the studio.</summary>
    PublisherLogo,
}

/// <summary>A chapter. It ends where the next one starts.</summary>
/// <param name="Start">Its start, counted in milliseconds by most files.</param>
/// <param name="Title">Its name.</param>
public sealed record AudioChapter(TimeSpan Start, string Title);
