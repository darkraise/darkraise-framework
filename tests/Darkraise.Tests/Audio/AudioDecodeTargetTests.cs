using System.Buffers.Binary;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Audio;

public sealed class AudioDecodeTargetTests
{
    private const long MiB = 1024 * 1024;

    [Theory]
    [InlineData("wav-decode", "src/Darkraise/Audio/Wav", "Darkraise.Audio")]
    [InlineData("vorbis-decode", "src/Darkraise/Audio/Vorbis", "Darkraise.Audio,Darkraise.Media")]
    public void The_target_is_registered_with_its_sources_and_dictionary(string id, string decoder, string prefixes)
    {
        FuzzTarget? target = FuzzTargets.Find(id);

        Assert.NotNull(target);
        Assert.Equal(prefixes.Split(','), target.InstrumentPrefixes);
        Assert.Equal(id + ".dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains(decoder, target.SourcePaths);
        Assert.Contains("src/Darkraise/Audio/AudioStream.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Audio/AudioLimits.cs", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/AudioDecodeTarget.cs", target.SourcePaths);
    }

    [Theory]
    [InlineData("wav-decode")]
    [InlineData("vorbis-decode")]
    public void Every_seed_and_corpus_file_passes(string id)
    {
        string store = VerificationAssets.Path(Path.Combine("fuzz", id));
        string[] files =
        [
            .. Directory.EnumerateFiles(Path.Combine(store, "seeds")),
            .. Directory.EnumerateFiles(Path.Combine(store, "corpus")).Where(f => Path.GetFileName(f) != ".gitkeep"),
        ];
        Assert.NotEmpty(files);

        foreach (string file in files)
            AssertPass(id, File.ReadAllBytes(file), Path.GetFileName(file));
    }

    [Fact]
    public void Every_vorbis_conformance_case_passes()
    {
        string[] cases = [.. Directory.EnumerateFiles(VerificationAssets.Path(Path.Combine("conformance", "vorbis", "cases")))];
        Assert.NotEmpty(cases);
        foreach (string file in cases)
        {
            byte[] bytes = File.ReadAllBytes(file);
            if (bytes.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8))
                Assert.Skip("the conformance cases are not fetched");
            AssertPass("vorbis-decode", bytes, Path.GetFileName(file));
        }
    }

    [Theory]
    [InlineData("wav-decode", "wav/tone.wav")]
    [InlineData("vorbis-decode", "ogg/tone.ogg")]
    public void Truncated_fixtures_pass(string id, string fixture)
    {
        byte[] file = File.ReadAllBytes(Path.Combine(VerificationAssets.Path("fixtures"), fixture));
        int step = Math.Max(1, file.Length / 61);
        for (int length = 0; length < file.Length; length += step)
            AssertPass(id, file[..length], $"{fixture}[..{length}]");
    }

    [Theory]
    [InlineData("wav-decode")]
    [InlineData("vorbis-decode")]
    public void A_file_for_the_other_decoder_passes(string id)
    {
        string other = id == "wav-decode" ? "ogg/tone.ogg" : "wav/tone.wav";
        byte[] file = File.ReadAllBytes(Path.Combine(VerificationAssets.Path("fixtures"), other));

        Assert.Equal(FuzzKind.Pass, Evaluate(id, file).Kind);
    }

    // The most a file can make the setup header allocate: one codebook of exactly MaxCodebookValues entries, every
    // length 22 (a complete code), declared in a few bits by the ordered length form. The one mode at the end is what the
    // container asks for before it hands the header on.
    [Fact]
    public void The_peak_codebook_passes_within_its_heap_ceiling()
    {
        int entries = (int)AudioDecodeTarget.Limits.MaxCodebookValues;
        var setup = new BitWriter();
        setup.WriteBytes([0x05, .. "vorbis"u8]);
        setup.Write(0, 8);
        setup.Write(0x564342, 24);
        setup.Write(1, 16);
        setup.Write((uint)entries, 24);
        setup.Write(1, 1);
        setup.Write(21, 5);
        setup.Write((uint)entries, 23);
        setup.Write(0, 4);
        setup.Write(0, 6);
        setup.Write(0, 1);
        setup.Write(0, 32);
        setup.Write(0, 8);
        setup.Write(1, 1);
        byte[] file = Ogg(Identification(), Comment(), setup.ToArray());

        FuzzVerdict verdict = Evaluate("vorbis-decode", file);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(verdict.HeapBytes > 16 * MiB, $"the peak codebook allocated only {verdict.HeapBytes} bytes");
        Assert.True(verdict.HeapBytes < FuzzTargets.Find("vorbis-decode")!.Budgets.HeapCeiling);
    }

    private static byte[] Identification()
    {
        var packet = new byte[30];
        packet[0] = 0x01;
        "vorbis"u8.CopyTo(packet.AsSpan(1));
        packet[11] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(12), 44_100);
        packet[28] = 8 | (11 << 4);
        packet[29] = 1;
        return packet;
    }

    private static byte[] Comment() => [0x03, .. "vorbis"u8, 0, 0, 0, 0, 0, 0, 0, 0, 1];

    // One packet per page, each shorter than 255 bytes.
    private static byte[] Ogg(params byte[][] packets)
    {
        var file = new List<byte>();
        for (int i = 0; i < packets.Length; i++)
        {
            byte[] packet = packets[i];
            Assert.True(packet.Length < 255);
            var page = new byte[27 + 1 + packet.Length];
            "OggS"u8.CopyTo(page);
            page[5] = (byte)(
                i == 0 ? 0x02
                : i == packets.Length - 1 ? 0x04
                : 0
            );
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(14), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(18), (uint)i);
            page[26] = 1;
            page[27] = (byte)packet.Length;
            packet.CopyTo(page, 28);
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22), OggCrc(page));
            file.AddRange(page);
        }

        return [.. file];
    }

    private static uint OggCrc(byte[] page)
    {
        uint crc = 0;
        foreach (byte b in page)
        {
            crc ^= (uint)b << 24;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 0x8000_0000) != 0 ? (crc << 1) ^ 0x04C1_1DB7 : crc << 1;
        }

        return crc;
    }

    private static void AssertPass(string id, byte[] input, string name)
    {
        FuzzVerdict verdict = Evaluate(id, input);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{id} {name}: {verdict.Kind}: {verdict.Message}");
    }

    private static FuzzVerdict Evaluate(string id, byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find(id)!, input, FuzzOracle.TheoryDeadline);
    }

    // Vorbis packs fields from each byte's low bit up.
    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private int _bit;

        public void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            foreach (byte b in bytes)
                Write(b, 8);
        }

        public void Write(uint value, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (_bit == 0)
                    _bytes.Add(0);
                if (((value >> i) & 1) != 0)
                    _bytes[^1] |= (byte)(1 << _bit);
                _bit = (_bit + 1) & 7;
            }
        }

        public byte[] ToArray() => [.. _bytes];
    }
}
