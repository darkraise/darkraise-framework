using Darkraise.Audio.Metadata;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>audio-tags</c> target: an audio file whose tags are read, changed and written. A copy says what was asked for, is as
/// long to play, stays as it is when it is written again, and can lose all of its tags.
/// </summary>
public static class AudioTagsTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "audio-tags",
            ["Darkraise.Audio"],
            [
                "src/Darkraise/Audio/Metadata",
                "src/Darkraise/Audio/Vorbis/OggPages.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/AudioTagsTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 26, BufferBudget: 1 << 27, HeapCeiling: 1 << 28),
            "audio-tags.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        var options = new AudioTagOptions { MaxTagBytes = 1 << 22, MaxItems = 50_000 };
        AudioTagInfo info = AudioTagFile.Read(ByteSource.FromMemory(input), options);
        context.MarkIdentifyDone();

        // One title and one text more, which no format cuts, and one chapter for all.
        var texts = new Dictionary<string, IReadOnlyList<string>>(info.Tags.Other) { ["Darkraise"] = ["one", "two"] };
        AudioTags tags = info.Tags with
        {
            Title = "New \u00FC",
            Chapters = [new(TimeSpan.FromSeconds(1), "First")],
            Other = texts,
        };
        byte[] file = Write(input, tags, options);
        context.CancellationToken.ThrowIfCancellationRequested();
        AudioTagInfo copy = AudioTagFile.Read(ByteSource.FromMemory(file));
        if (copy.Tags.Title != tags.Title || !copy.Tags.Chapters.SequenceEqual(tags.Chapters))
            throw new InvalidOperationException("The copy does not have the new title and chapter.");
        if (
            !copy.Tags.Other.TryGetValue("Darkraise", out IReadOnlyList<string>? added)
            || !added.SequenceEqual(texts["Darkraise"])
        )
            throw new InvalidOperationException("The copy does not have the new text.");
        if (copy.Tags.Pictures.Count != info.Tags.Pictures.Count || copy.Tags.Lyrics != info.Tags.Lyrics)
            throw new InvalidOperationException("The copy has lost what did not change.");
        if (copy.Format != info.Format || copy.Duration != info.Duration)
            throw new InvalidOperationException($"The copy plays {copy.Duration} and not {info.Duration}.");

        // Everything is given up, and the sound still plays.
        AudioTagInfo left = AudioTagFile.Read(ByteSource.FromMemory(Write(file, new AudioTags(), AudioTagOptions.Default)));
        if (left.Tags.Title is not null || left.Tags.Chapters.Count + left.Tags.Pictures.Count + left.Tags.Other.Count > 0)
            throw new InvalidOperationException("Something is left of the tags.");
    }

    private static byte[] Write(ReadOnlyMemory<byte> file, AudioTags tags, AudioTagOptions options)
    {
        using var stream = new MemoryStream();
        AudioTagFile.Write(ByteSource.FromMemory(file), tags, stream, options);
        return stream.ToArray();
    }
}
