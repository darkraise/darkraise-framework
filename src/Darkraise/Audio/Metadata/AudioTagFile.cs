using Darkraise.Audio.Metadata.Flac;
using Darkraise.Audio.Metadata.Id3;
using Darkraise.Audio.Metadata.Mp4;
using Darkraise.Audio.Metadata.Ogg;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio.Metadata;

/// <summary>
/// Reads and writes the tags of audio files: MP3 (ID3v1 and ID3v2.2 to 2.4), MP4 with its chapters, FLAC, and Vorbis and Opus in
/// Ogg. The sound itself is copied and never changed.
/// </summary>
/// <example>
/// <code>
/// AudioTags tags = AudioTagFile.Read("book.m4b").Tags;
/// AudioTagFile.Save("book.m4b", tags with { Title = "A book", Chapters = [new(TimeSpan.Zero, "One")] });
/// </code>
/// </example>
public static class AudioTagFile
{
    /// <summary>Reads the tags of a file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">The limits; null for <see cref="AudioTagOptions.Default"/>.</param>
    /// <returns>What the file says about itself.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="FileFormatException">It is no audio file whose tags are known, or it is damaged.</exception>
    public static AudioTagInfo Read(string path, AudioTagOptions? options = null)
    {
        using IByteSource source = ByteSource.FromFile(path);
        return Read(source, options);
    }

    /// <summary>Reads the tags of a file from bytes.</summary>
    /// <param name="source">The file. It is not disposed.</param>
    /// <param name="options">The limits; null for <see cref="AudioTagOptions.Default"/>.</param>
    /// <returns>What the file says about itself.</returns>
    /// <exception cref="FileFormatException">It is no audio file whose tags are known, or it is damaged.</exception>
    public static AudioTagInfo Read(IByteSource source, AudioTagOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Open(new TagSource(source, options ?? AudioTagOptions.Default)).Info;
    }

    /// <summary>
    /// Writes a copy of a file with other tags. What the given tags have as the file has it stays as it is, and so do tags that
    /// <see cref="AudioTags"/> has no place for. An ID3 tag becomes one of version 2.4; an ID3v1 tag is changed too, if the file
    /// has one.
    /// </summary>
    /// <param name="source">The file. It is not disposed.</param>
    /// <param name="tags">All tags that the copy shall have, usually those of <see cref="Read(IByteSource, AudioTagOptions?)"/> with some changed.</param>
    /// <param name="destination">Takes the copy. It is not disposed.</param>
    /// <param name="options">The limits; null for <see cref="AudioTagOptions.Default"/>.</param>
    /// <exception cref="FileFormatException">The file is damaged, or of a kind whose tags cannot be written.</exception>
    /// <exception cref="ArgumentException">The tags have something that a file of this kind cannot hold.</exception>
    public static void Write(IByteSource source, AudioTags tags, Stream destination, AudioTagOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(destination);
        var file = new TagSource(source, options ?? AudioTagOptions.Default);
        (AudioTagInfo info, Action<TagChanges, Stream> write) = Open(file);
        var changes = new TagChanges(info.Tags, tags);
        changes.Check();
        if (changes.IsEmpty)
            file.Copy(0, file.Length, destination);
        else
            write(changes, destination);
    }

    /// <summary>Gives a file other tags. It is replaced when the new one is whole, so nothing can leave it half written.</summary>
    /// <param name="path">The file.</param>
    /// <param name="tags">All tags that it shall have.</param>
    /// <param name="options">The limits; null for <see cref="AudioTagOptions.Default"/>.</param>
    /// <exception cref="IOException">The file cannot be read or replaced.</exception>
    /// <inheritdoc cref="Write" path="/exception"/>
    public static void Save(string path, AudioTags tags, AudioTagOptions? options = null)
    {
        // A link stays one, and leads to the new file.
        string target = File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? Path.GetFullPath(path);
        string temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (IByteSource source = ByteSource.FromFile(target))
            using (var file = new FileStream(temporary, NewFile()))
            {
                // Before the first byte: what is in the file may be for its owner only.
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(file.SafeFileHandle, File.GetUnixFileMode(target));
                Write(source, tags, file, options);
                file.Flush(flushToDisk: true);
            }

            File.Move(temporary, target, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static FileStreamOptions NewFile()
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return options;
    }

    private static (AudioTagInfo Info, Action<TagChanges, Stream> Write) Open(TagSource source)
    {
        Span<byte> buffer = stackalloc byte[8];
        ReadOnlySpan<byte> start = source.Peek(0, buffer);
        long tag = Id3Reader.LengthAt(source, 0);
        if (tag > 0)
            start = source.Peek(tag, buffer);
        // Some programs put an ID3 tag before other files. It stays there, and is not read.
        if (start.StartsWith("fLaC"u8))
        {
            var flac = new FlacTags(source, tag);
            return (flac.Info, flac.Write);
        }

        if (tag == 0 && start.StartsWith("OggS"u8))
        {
            var ogg = new OggTags(source);
            return (ogg.Info, ogg.Write);
        }

        if (tag == 0 && start.Length == 8 && IsMp4(start[4..]))
        {
            var mp4 = new Mp4Tags(source);
            return (mp4.Info, mp4.Write);
        }

        if (IsOther(start))
            throw new UnsupportedFormatException("The file is of a kind whose tags are not read here.");
        var mp3 = new Id3Tags(source, tag);
        return (mp3.Info, mp3.Write);
    }

    // Files that can have MPEG sound in them, or bytes that look like it.
    private static bool IsOther(ReadOnlySpan<byte> start) =>
        start.StartsWith("RIFF"u8)
        || start.StartsWith("RF64"u8)
        || start.StartsWith("FORM"u8)
        || start.StartsWith("OggS"u8)
        || start.StartsWith("MAC "u8)
        || start.StartsWith("wvpk"u8)
        || start.StartsWith("caff"u8)
        || start.StartsWith("DSD "u8)
        || start.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3])
        || start.StartsWith((ReadOnlySpan<byte>)[0x30, 0x26, 0xB2, 0x75])
        || (start.Length == 8 && IsMp4(start[4..]));

    private static bool IsMp4(ReadOnlySpan<byte> type) =>
        type.SequenceEqual("ftyp"u8)
        || type.SequenceEqual("moov"u8)
        || type.SequenceEqual("mdat"u8)
        || type.SequenceEqual("wide"u8)
        || type.SequenceEqual("free"u8)
        || type.SequenceEqual("skip"u8);
}
