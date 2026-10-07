using System.Buffers.Binary;
using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// A stand-in for a host's own format (modder-adoption spec §3.1): four magic bytes the built-in table
/// does not know, a width and a height, then BGRA8 rows. <see cref="FixturePluginCodec"/> probes and
/// decodes it.
/// </summary>
internal static class FixturePluginFormat
{
    internal static byte[] Encode(ReadOnlySpan<byte> magic, byte[] bgra, SizeI size)
    {
        var file = new byte[12 + bgra.Length];
        magic[..4].CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), size.Width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), size.Height);
        bgra.CopyTo(file.AsSpan(12));
        return file;
    }
}

/// <summary>A FileFormat.Plugin codec that counts what the registry asks of it.</summary>
internal sealed class FixturePluginCodec(string formatId, byte[] magic, params string[] extensions) : IImageCodecPlugin
{
    public FileFormat Format => FileFormat.Plugin;

    public string FormatId => formatId;

    public ImmutableArray<string> Extensions { get; } = [.. extensions];

    public bool AdvertisesEncode => false;

    public int ProbeCalls { get; private set; }

    public int DecodeCalls { get; private set; }

    public string? LastExtension { get; private set; }

    public bool Probe(ReadOnlySpan<byte> header, string extension)
    {
        ProbeCalls++;
        LastExtension = extension;
        return header.Length >= magic.Length && header[..magic.Length].SequenceEqual(magic) && Extensions.Contains(extension);
    }

    public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)
    {
        DecodeCalls++;
        if (file.Length < 12 || !file[..magic.Length].SequenceEqual(magic))
            throw new MalformedFileException("Not a fixture plug-in file.");
        var size = new SizeI(
            BinaryPrimitives.ReadInt32LittleEndian(file[4..]),
            BinaryPrimitives.ReadInt32LittleEndian(file[8..])
        );
        int stride = size.Width * 4;
        if (file.Length - 12 < (long)stride * size.Height)
            throw new MalformedFileException("The fixture plug-in file is truncated.");
        sink.Begin(size, TileFormat.Bgra8);
        sink.WriteRows(0, size.Height, file[12..], stride);
    }
}
