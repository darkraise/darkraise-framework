using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Streaming;
using Darkraise.Tests.Media;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>media-read</c> target: a media file whose packets are read, from the start and from a time within it, and copied into
/// every container that can hold them. A copy in MP4 or Matroska has the same packets.
/// </summary>
public static class MediaReadTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "media-read",
            ["Darkraise.Media"],
            [
                "src/Darkraise/Media",
                "tests/Darkraise.Core.Tests/Media/SampleTracks.cs",
                "tests/Darkraise.Core.Tests/Media/SampleFiles.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/MediaReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 26, BufferBudget: 1 << 28, HeapCeiling: 1 << 28),
            "media-read.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    /// <summary>The seeds, by their names.</summary>
    internal static SortedDictionary<string, byte[]> Seeds() => SampleFiles.Create();

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        // A few bytes can stand for many packets without data, and all of them are written into every container.
        const int MostPackets = 4_000;
        if (input.Length > MaxFileBytes)
            return;
        var options = new MediaReadOptions
        {
            Limits = new MediaLimits
            {
                MaxTracks = 16,
                MaxPacketBytes = 1 << 20,
                MaxIndexBytes = 1 << 22,
            },
        };
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(input), options, context.CancellationToken);
        context.MarkIdentifyDone();

        List<MediaPacket>? packets = ReadAll(reader);
        reader.Seek(TimeSpan.FromSeconds(1), context.CancellationToken);
        ReadAll(reader);
        if (packets is null)
            return;
        foreach (MediaFormat format in Enum.GetValues<MediaFormat>())
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            int[] kept = [.. reader.Tracks.Where(track => MediaWriter.CanHold(format, track)).Select(track => track.Index)];
            if (format == MediaFormat.Ivf)
                kept = [.. kept.Take(1)];
            if (kept.Length == 0 || Copy(reader.Tracks, packets, kept, format, input.Length % 2 == 1) is not { } file)
                continue;
            using MediaReader copy = MediaReader.Open(ByteSource.FromMemory(file));
            if (copy.Format != format)
                throw new InvalidOperationException($"A copy in {format} looks like {copy.Format}.");
            var copied = new List<MediaPacket>();
            while (copy.TryRead(out MediaPacket packet, context.CancellationToken))
                copied.Add(packet);
            if (format is not (MediaFormat.Mp4 or MediaFormat.Matroska))
                continue;
            for (int i = 0; i < kept.Length; i++)
                Compare(reader.Tracks[kept[i]], packets, copied.Where(packet => packet.Track == i), format);
        }

        Package(reader, input.Length, context.CancellationToken);

        List<MediaPacket>? ReadAll(MediaReader from)
        {
            var all = new List<MediaPacket>();
            while (from.TryRead(out MediaPacket packet, context.CancellationToken))
            {
                if ((uint)packet.Track >= (uint)from.Tracks.Count || packet.Duration < 0)
                    throw new InvalidOperationException($"A packet is of track {packet.Track} and lasts {packet.Duration}.");
                all.Add(packet);
                if (all.Count > MostPackets)
                    return null;
            }

            return all;
        }
    }

    private static void Package(MediaReader reader, int length, CancellationToken cancellationToken)
    {
        var options = new StreamPackageOptions
        {
            Format = length % 3 == 0 ? MediaFormat.MpegTs : MediaFormat.Mp4,
            SegmentDuration = TimeSpan.FromSeconds(0.5),
            IsSingleFile = length % 2 == 0,
        };
        try
        {
            StreamPackager.Write([reader, reader], _ => new MemoryStream(), options, cancellationToken);
        }
        catch (ArgumentException)
        {
            // It has nothing for players, or a packet that is not what its container needs.
        }
    }

    // Null when a packet is not what its container needs: the order of times or the data of a damaged file can be wrong.
    private static byte[]? Copy(
        IReadOnlyList<MediaTrack> tracks,
        List<MediaPacket> packets,
        int[] kept,
        MediaFormat format,
        bool isFragmented
    )
    {
        using var stream = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(
            stream,
            format,
            new MediaWriteOptions { IsFragmented = isFragmented && !kept.Any(track => tracks[track].BitsPerSample > 0) }
        );
        try
        {
            foreach (int track in kept)
                writer.AddTrack(tracks[track]);
            foreach (MediaPacket packet in packets)
            {
                if (Array.IndexOf(kept, packet.Track) is >= 0 and var track)
                    writer.Write(packet with { Track = track });
            }

            writer.Finish();
        }
        catch (ArgumentException)
        {
            return null;
        }

        return stream.ToArray();
    }

    private static void Compare(MediaTrack track, List<MediaPacket> packets, IEnumerable<MediaPacket> copied, MediaFormat format)
    {
        // Uncompressed sound can be cut elsewhere, and texts are written in other ways.
        if (track.BitsPerSample > 0 || track.Kind == MediaKind.Text)
            return;
        MediaPacket[] own = [.. packets.Where(packet => packet.Track == track.Index)],
            others = [.. copied];
        if (own.Length != others.Length)
            throw new InvalidOperationException($"The copy in {format} has {others.Length} of {own.Length} packets.");
        for (int i = 0; i < own.Length; i++)
        {
            if (!own[i].Data.Span.SequenceEqual(others[i].Data.Span))
                throw new InvalidOperationException($"Packet {i} of the copy in {format} has other bytes.");
        }
    }
}
