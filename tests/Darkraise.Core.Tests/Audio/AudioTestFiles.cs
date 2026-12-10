using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Audio;
using Darkraise.IO;

namespace Darkraise.Tests.Audio;

internal static class AudioTestFiles
{
    public static string Repo { get; } = FindRepo();

    public static string VorbisCase(string id) =>
        Path.Combine(Repo, "tests", "assets", "verification", "conformance", "vorbis", "cases", id + ".ogg");

    public static string Fixture(string relative) => Path.Combine(Repo, "tests", "assets", "verification", "fixtures", relative);

    // A RIFF WAVE file of the given format chunk body and data, with any extra chunks before the data chunk.
    public static byte[] Wav(byte[] fmt, byte[] data, params byte[][] extraChunks)
    {
        var chunks = new List<byte[]> { Chunk("fmt ", fmt) };
        chunks.AddRange(extraChunks);
        chunks.Add(Chunk("data", data));
        int size = 4 + chunks.Sum(chunk => chunk.Length);
        var file = new byte[8 + size];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)size);
        "WAVE"u8.CopyTo(file.AsSpan(8));
        int at = 12;
        foreach (byte[] chunk in chunks)
        {
            chunk.CopyTo(file, at);
            at += chunk.Length;
        }

        return file;
    }

    public static byte[] Chunk(string id, byte[] body)
    {
        var chunk = new byte[8 + body.Length + (body.Length & 1)];
        System.Text.Encoding.ASCII.GetBytes(id).CopyTo(chunk, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), (uint)body.Length);
        body.CopyTo(chunk, 8);
        return chunk;
    }

    public static byte[] Fmt(int tag, int channels, int rate, int bits, int? blockAlign = null)
    {
        int align = blockAlign ?? (channels * ((bits + 7) / 8));
        var fmt = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(fmt, (ushort)tag);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2), (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(4), (uint)rate);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(8), (uint)(rate * align));
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(12), (ushort)align);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14), (ushort)bits);
        return fmt;
    }

    // The extensible format chunk with a standard sub-format GUID for subTag, unless guidTail is given.
    public static byte[] Extensible(int subTag, int channels, int rate, int containerBits, int validBits, byte[]? guidTail = null)
    {
        var fmt = new byte[40];
        Fmt(0xFFFE, channels, rate, containerBits).CopyTo(fmt, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(16), 22);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(18), (ushort)validBits);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(24), (ushort)subTag);
        (guidTail ?? [0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71]).CopyTo(fmt, 26);
        return fmt;
    }

    public static AudioStream Open(IAudioDecoder decoder, byte[] file, AudioLimits? limits = null) =>
        decoder.Open(ByteSource.FromMemory(file), new AudioDecodeOptions { Limits = limits ?? AudioLimits.Default });

    public static float[] ReadAll(AudioStream stream, int chunkFrames = 1000)
    {
        var all = new List<float>();
        var buffer = new float[chunkFrames * stream.Info.Channels];
        int read;
        while ((read = stream.Read(buffer)) > 0)
            all.AddRange(buffer.AsSpan(0, read * stream.Info.Channels));
        return [.. all];
    }

    private static string FindRepo([CallerFilePath] string file = "")
    {
        string root = Path.GetDirectoryName(file)!;
        while (!File.Exists(Path.Combine(root, "Darkraise Framework.slnx")))
            root = Path.GetDirectoryName(root)!;
        return root;
    }
}
