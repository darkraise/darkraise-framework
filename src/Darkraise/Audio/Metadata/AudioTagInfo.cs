namespace Darkraise.Audio.Metadata;

/// <summary>An audio file as its headers and tags describe it.</summary>
/// <param name="Format">What the file is.</param>
/// <param name="Duration">
/// How long it plays, if the file says so. An estimate for an MP3 file whose bit rate changes and that does not count its
/// frames. Ogg files behind each other in one file, and one without a page of its sound in the last MiB, have to be read whole for
/// it, so it is null when they are longer than <see cref="AudioTagOptions.MaxTagBytes"/>.
/// </param>
/// <param name="Tags">Its tags.</param>
public sealed record AudioTagInfo(AudioFormat Format, TimeSpan? Duration, AudioTags Tags);

/// <summary>The files whose tags are read and written.</summary>
public enum AudioFormat
{
    /// <summary>MPEG audio, layers I to III, with ID3 tags.</summary>
    Mp3,

    /// <summary>MP4: M4A, M4B and also video.</summary>
    Mp4,

    /// <summary>FLAC.</summary>
    Flac,

    /// <summary>Vorbis in Ogg.</summary>
    OggVorbis,

    /// <summary>Opus in Ogg.</summary>
    OggOpus,
}

/// <summary>What tags may cost. A file that is over a limit throws an <see cref="AudioLimitExceededException"/>.</summary>
public sealed record AudioTagOptions
{
    /// <summary>The settings a call without any uses.</summary>
    public static AudioTagOptions Default { get; } = new();

    /// <summary>
    /// The most bytes that are read into memory: the tags with their pictures and, for MP4, the tables of the file. 256 MiB by
    /// default. It is also how much of an Ogg file is read at most only to find its <see cref="AudioTagInfo.Duration"/>, which is
    /// null past that and does not make the file one that is refused.
    /// </summary>
    public int MaxTagBytes { get; init; } = 1 << 28;

    /// <summary>The most fields, pictures, chapters and parts of a container. 1,000,000 by default.</summary>
    public int MaxItems { get; init; } = 1_000_000;
}
