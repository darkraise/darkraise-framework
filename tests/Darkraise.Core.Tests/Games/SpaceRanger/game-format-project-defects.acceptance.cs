using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Extensions;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Games.SpaceRanger.Res.Formats.Gai;
using Darkraise.Games.SpaceRanger.ServiceModels;
using Darkraise.Games.SpaceRanger.Services;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Tests.Games.SpaceRanger;

// Acceptance tests for the game format and project defects spec (Space Rangers statements), written from the spec's statements.
public sealed class GameFormatProjectDefectsSpaceRangerAcceptanceTests : IDisposable
{
    private static readonly long[] HugeSizes = [2_147_483_591L, 2_147_483_592L, 4_294_967_295L];

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"sr_accept_{Guid.NewGuid():N}");
    private readonly ModScanner _scanner = new();

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
            bytes[i] = (byte)(i * 31 % 251);
        return bytes;
    }

    private static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(data);
        return ms.ToArray();
    }

    private static byte[] Header(string signature, long size, bool bigEndian, byte[] stream)
    {
        var bytes = new byte[8 + stream.Length];
        Encoding.ASCII.GetBytes(signature).CopyTo(bytes, 0);
        if (bigEndian)
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), (uint)size);
        else
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)size);
        stream.CopyTo(bytes, 8);
        return bytes;
    }

    private static byte[] NotZlib() =>
        [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

    private static byte[] ValidTiny() => Deflate([1, 2, 3, 4]);

    private static long AllocatedBy(Action call, out Exception? thrown)
    {
        thrown = null;
        var before = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            call();
        }
        catch (Exception e)
        {
            thrown = e;
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // Runs the call once to warm the code, then measures the second run.
    private static long Measure(Action call, out Exception? thrown)
    {
        AllocatedBy(call, out _);
        return AllocatedBy(call, out thrown);
    }

    private static void ExpectThrows<T>(Action call, string what)
        where T : Exception
    {
        Exception? thrown = null;
        try
        {
            call();
        }
        catch (Exception e)
        {
            thrown = e;
        }
        Assert.True(thrown is T, $"{what}: expected {typeof(T).Name}, got {thrown?.GetType().Name ?? "no exception"}");
    }

    private static string Outcome(Func<byte[]?> call)
    {
        try
        {
            var r = call();
            return r is null ? "null" : "ok:" + Convert.ToBase64String(r);
        }
        catch (Exception e)
        {
            return e.GetType().Name + ":" + e.Message;
        }
    }

    // ---------- A8 ----------

    [Fact]
    public void a8_UnpackZL_round_trips_PackZL01_and_PackZL02_at_each_size()
    {
        foreach (var length in new[] { 0, 1, 1_048_576 })
        {
            var original = Pattern(length);
            Assert.Equal(original, Zlib.UnpackZL(Zlib.PackZL01(original)));
            Assert.Equal(original, Zlib.UnpackZL(Zlib.PackZL02(original)));
        }
    }

    // ---------- A9 ----------

    [Fact]
    public void a9_UnpackZL_refuses_a_huge_declared_size_without_allocating_it()
    {
        foreach (var bigEndian in new[] { false, true })
        {
            var signature = bigEndian ? "ZL02" : "ZL01";
            foreach (var size in HugeSizes)
            {
                foreach (var stream in new[] { ValidTiny(), NotZlib() })
                {
                    var src = Header(signature, size, bigEndian, stream);
                    var allocated = Measure(() => Zlib.UnpackZL(src), out var thrown);
                    Assert.True(
                        thrown is ResFormatException,
                        $"{signature} {size}: got {thrown?.GetType().Name ?? "no exception"}"
                    );
                    Assert.True(allocated < 1024 * 1024, $"{signature} {size}: allocated {allocated}");
                }
            }
        }
    }

    // ---------- A10, A11 ----------

    [Fact]
    public void a10_UnpackZL_refuses_a_stream_longer_than_declared()
    {
        var data = Pattern(1_000);
        foreach (var bigEndian in new[] { false, true })
        {
            var src = Header(bigEndian ? "ZL02" : "ZL01", 999, bigEndian, Deflate(data));
            ExpectThrows<ResFormatException>(() => Zlib.UnpackZL(src), "longer stream");
        }
    }

    [Fact]
    public void a11_UnpackZL_refuses_a_stream_shorter_than_declared_and_FromDatFile_refuses_that_file()
    {
        var data = Pattern(1_000);
        foreach (var bigEndian in new[] { false, true })
        {
            var src = Header(bigEndian ? "ZL02" : "ZL01", 1_001, bigEndian, Deflate(data));
            ExpectThrows<ResFormatException>(() => Zlib.UnpackZL(src), "shorter stream");
        }

        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, "short.dat");
        DatFileLoader.FromText("Player=Hero\nScore=100").SaveToDatFile(path);
        Assert.NotNull(DatFileLoader.FromDatFile(path));
        var format = DatCryptor.TryDecrypt(File.ReadAllBytes(path), out var zl01);
        Assert.NotNull(format);
        BinaryPrimitives.WriteUInt32LittleEndian(zl01.AsSpan(4), BinaryPrimitives.ReadUInt32LittleEndian(zl01.AsSpan(4)) + 10);
        File.WriteAllBytes(path, DatCryptor.Encrypt(zl01, format.Value));

        ExpectThrows<ResFormatException>(() => DatFileLoader.FromDatFile(path), "short DAT file");
    }

    // ---------- A12 ----------

    [Fact]
    public void a12_UnpackZL_signature_and_length_rules()
    {
        Assert.Null(Zlib.UnpackZL([1, 2, 3]));
        for (var length = 4; length <= 7; length++)
            Assert.Null(Zlib.UnpackZL([.. Enumerable.Repeat((byte)'X', length)]));
        Assert.Null(Zlib.UnpackZL([.. Encoding.ASCII.GetBytes("ABCD"), .. new byte[40]]));
        ExpectThrows<ResFormatException>(() => Zlib.UnpackZL([(byte)'Z', (byte)'L', (byte)'0', (byte)'1', 0, 0]), "6-byte ZL01");
    }

    // ---------- A13 ----------

    [Fact]
    public void a13_Zl01Stream_round_trips_at_each_size()
    {
        foreach (var length in new[] { 0, 1, 1_048_576 })
        {
            var original = Pattern(length);
            Assert.Equal(original, Zl01Stream.Decompress(Zl01Stream.Compress(original)));
        }
    }

    // ---------- A14 ----------

    [Fact]
    public void a14_Zl01Stream_refuses_a_huge_declared_size_without_allocating_it()
    {
        foreach (var size in HugeSizes)
        {
            foreach (var stream in new[] { ValidTiny(), NotZlib() })
            {
                var src = Header("ZL01", size, false, stream);
                var allocated = Measure(() => Zl01Stream.Decompress(src), out var thrown);
                Assert.True(thrown is ResFormatException, $"{size}: got {thrown?.GetType().Name ?? "no exception"}");
                Assert.True(allocated < 1024 * 1024, $"{size}: allocated {allocated}");
            }
        }
    }

    // ---------- A15 ----------

    [Fact]
    public void a15_ZlibChunkStream_refuses_an_impossible_expected_size_without_allocating_it()
    {
        var input = new byte[32];
        var allocated = Measure(() => ZlibChunkStream.Decompress(input, 2_147_483_591, 8), out var thrown);
        Assert.True(thrown is ResFormatException, $"got {thrown?.GetType().Name ?? "no exception"}");
        Assert.True(allocated < 64 * 1024, $"allocated {allocated}");

        var original = Pattern(3_000);
        var packed = ZlibChunkStream.Compress(original, chunkSize: 1_000);
        Assert.Equal(original, ZlibChunkStream.Decompress(packed, 3_000, 8));
    }

    // ---------- A16 ----------

    [Fact]
    public void a16_FromDatFile_loads_a_file_the_framework_wrote()
    {
        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, "ok.dat");
        DatFileLoader.FromText("Player=Hero\nScore=100").SaveToDatFile(path);

        var loaded = DatFileLoader.FromDatFile(path);

        Assert.NotNull(loaded);
    }

    // ---------- comparator helpers ----------

    private string CreateMod(string side)
    {
        var modDir = Path.Combine(_tempDir, side, "Mod");
        Directory.CreateDirectory(modDir);
        File.WriteAllText(Path.Combine(modDir, "ModuleInfo.txt"), "Name=Mod\nAuthor=Dev", Encoding.UTF8);
        return modDir;
    }

    private async Task<ModDiff?> CompareAsync(string newDir, string oldDir)
    {
        var newMod = (await _scanner.PopulateModDetailsAsync(newDir, scanModFiles: true)).Data!;
        var oldMod = (await _scanner.PopulateModDetailsAsync(oldDir, scanModFiles: true)).Data!;
        return await new ModComparator(_scanner).CompareModsAsync(newMod, oldMod, []);
    }

    private static FileDiff? DiffFor(ModDiff? diff, string name) => diff?.FileDiffs.SingleOrDefault(f => f.FileName == name);

    private async Task<FileDiff?> PkgDiff(byte[] newBytes, byte[] oldBytes)
    {
        var newDir = CreateMod("new");
        var oldDir = CreateMod("old");
        File.WriteAllBytes(Path.Combine(newDir, "data.pkg"), newBytes);
        File.WriteAllBytes(Path.Combine(oldDir, "data.pkg"), oldBytes);
        return DiffFor(await CompareAsync(newDir, oldDir), "data.pkg");
    }

    // ---------- A17, A18, A19 ----------

    [Fact]
    public async Task a17_pkg_of_equal_length_and_one_different_byte_is_Modified()
    {
        var a = Pattern(4_096);
        var b = (byte[])a.Clone();
        b[2_000] ^= 0x55;

        var diff = await PkgDiff(a, b);

        Assert.NotNull(diff);
        Assert.Equal(DiffType.Modified, diff!.DiffType);
    }

    [Fact]
    public async Task a18_pkg_with_equal_bytes_has_no_FileDiff_and_the_ModDiff_is_null()
    {
        var a = Pattern(4_096);
        var newDir = CreateMod("new");
        var oldDir = CreateMod("old");
        File.WriteAllBytes(Path.Combine(newDir, "data.pkg"), a);
        File.WriteAllBytes(Path.Combine(oldDir, "data.pkg"), (byte[])a.Clone());

        var diff = await CompareAsync(newDir, oldDir);

        Assert.Null(DiffFor(diff, "data.pkg"));
        Assert.Null(diff);

        // Another file differs: the ModDiff exists and still names no FileDiff for the pkg.
        File.WriteAllText(Path.Combine(newDir, "ModuleInfo.txt"), "Name=Mod\nAuthor=Other", Encoding.UTF8);
        var other = await CompareAsync(newDir, oldDir);
        Assert.Null(DiffFor(other, "data.pkg"));
    }

    [Fact]
    public async Task a19_pkg_of_different_length_is_Modified()
    {
        var diff = await PkgDiff(Pattern(4_096), Pattern(4_097));

        Assert.NotNull(diff);
        Assert.Equal(DiffType.Modified, diff!.DiffType);
    }

    // ---------- A24 ----------

    [Fact]
    public void a24_Zl01Stream_refuses_a_mismatched_stream_in_both_directions_and_for_size_zero()
    {
        var packed = Zl01Stream.Compress(Pattern(1_000));
        var more = (byte[])packed.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(more.AsSpan(4), 999);
        ExpectThrows<ResFormatException>(() => Zl01Stream.Decompress(more), "stream longer than declared");

        var fewer = (byte[])packed.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(fewer.AsSpan(4), 1_001);
        ExpectThrows<ResFormatException>(() => Zl01Stream.Decompress(fewer), "stream shorter than declared");

        var zeroWithData = (byte[])packed.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(zeroWithData.AsSpan(4), 0);
        ExpectThrows<ResFormatException>(() => Zl01Stream.Decompress(zeroWithData), "declared size zero over data");

        var emptyStream = Zl01Stream.Compress([]);
        BinaryPrimitives.WriteUInt32LittleEndian(emptyStream.AsSpan(4), 1);
        ExpectThrows<ResFormatException>(() => Zl01Stream.Decompress(emptyStream), "declared 1 over an empty stream");

        Assert.Empty(Zl01Stream.Decompress(Zl01Stream.Compress([])));

        foreach (var (bytes, what) in new[] { (more, "frame longer than declared"), (fewer, "frame shorter than declared") })
        {
            var animation = new GaiAnimation(
                RawBytes: bytes,
                Header: new GaiHeader(
                    Version: 1,
                    StartX: 0,
                    StartY: 0,
                    FinishX: 0,
                    FinishY: 0,
                    FrameCount: 1,
                    HaveBg: 0,
                    WaitSeek: 0,
                    WaitSize: 0,
                    Reserved1: 0,
                    Reserved2: 0
                ),
                Frames: [new GaiFrame(Seek: 0, Size: bytes.Length, IsZl01Compressed: true)],
                WaitTable: []
            );
            ExpectZl01Refusal(() => GaiFrameDecoder.Decode(animation, 0), $"Decode, {what}");
            ExpectZl01Refusal(() => GaiFrameDecoder.DecodeOnCanvas(animation, 0), $"DecodeOnCanvas, {what}");
        }
    }

    private static void ExpectZl01Refusal(Action call, string what)
    {
        Exception? thrown = null;
        try
        {
            call();
        }
        catch (Exception e)
        {
            thrown = e;
        }
        Assert.True(
            thrown is ResFormatException,
            $"{what}: expected ResFormatException, got {thrown?.GetType().Name ?? "no exception"}"
        );
        Assert.Equal("zl01", ((ResFormatException)thrown!).FormatName);
    }

    // ---------- A25 ----------

    [Fact]
    public void a25_FromDatFile_message_starts_with_the_path_and_keeps_the_inner_exception()
    {
        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, "mismatch.dat");
        DatFileLoader.FromText("Player=Hero\nScore=100").SaveToDatFile(path);
        var format = DatCryptor.TryDecrypt(File.ReadAllBytes(path), out var zl01);
        Assert.NotNull(format);
        BinaryPrimitives.WriteUInt32LittleEndian(zl01.AsSpan(4), BinaryPrimitives.ReadUInt32LittleEndian(zl01.AsSpan(4)) + 1);
        File.WriteAllBytes(path, DatCryptor.Encrypt(zl01, format.Value));

        Exception? thrown = null;
        try
        {
            DatFileLoader.FromDatFile(path);
        }
        catch (Exception e)
        {
            thrown = e;
        }

        Assert.True(thrown is ResFormatException, $"got {thrown?.GetType().Name ?? "no exception"}");
        Assert.StartsWith(path, thrown!.Message);
        Assert.NotNull(thrown.InnerException);
    }

    // ---------- A28, A29 ----------

    private static byte[] Unloadable(byte last) => [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, last];

    private async Task<FileDiff?> DatDiff(Action<string> writeNew, Action<string> writeOld)
    {
        var newDir = CreateMod("new");
        var oldDir = CreateMod("old");
        var newPath = Path.Combine(newDir, "main.dat");
        var oldPath = Path.Combine(oldDir, "main.dat");
        writeNew(newPath);
        writeOld(oldPath);
        return DiffFor(await CompareAsync(newDir, oldDir), "main.dat");
    }

    [Fact]
    public async Task a28_dat_that_does_not_load_and_differs_is_Modified()
    {
        var both = await DatDiff(p => File.WriteAllBytes(p, Unloadable(12)), p => File.WriteAllBytes(p, Unloadable(13)));
        Assert.NotNull(both);
        Assert.Equal(DiffType.Modified, both!.DiffType);

        var newLoads = await DatDiff(
            p => DatFileLoader.FromText("Key=value").SaveToDatFile(p),
            p => File.WriteAllBytes(p, Unloadable(12))
        );
        Assert.NotNull(newLoads);
        Assert.Equal(DiffType.Modified, newLoads!.DiffType);

        var oldLoads = await DatDiff(
            p => File.WriteAllBytes(p, Unloadable(12)),
            p => DatFileLoader.FromText("Key=value").SaveToDatFile(p)
        );
        Assert.NotNull(oldLoads);
        Assert.Equal(DiffType.Modified, oldLoads!.DiffType);
    }

    [Fact]
    public async Task a29_dat_that_does_not_load_and_is_equal_has_no_FileDiff()
    {
        var diff = await DatDiff(p => File.WriteAllBytes(p, Unloadable(12)), p => File.WriteAllBytes(p, Unloadable(12)));
        Assert.Null(diff);
    }

    // ---------- A31 ----------

    [Fact]
    public void a31_MaxDecompressedBytes_refuses_one_over_and_admits_the_limit()
    {
        var zeros = new byte[65_536];
        var zl01 = Zlib.PackZL01(zeros);
        var zl02 = Zlib.PackZL02(zeros);
        var stream = Zl01Stream.Compress(zeros);
        var chunks = ZlibChunkStream.Compress(zeros);
        var under = new DecodeLimits { MaxDecompressedBytes = 65_535 };
        var exact = new DecodeLimits { MaxDecompressedBytes = 65_536 };

        var refusals = new (string Name, Action Call)[]
        {
            ("zl01", () => Zlib.UnpackZL(zl01, under)),
            ("zl02", () => Zlib.UnpackZL(zl02, under)),
            ("Zl01Stream", () => Zl01Stream.Decompress(stream, under)),
            ("chunks", () => ZlibChunkStream.Decompress(chunks, 65_536, 8, under)),
        };
        foreach (var (name, call) in refusals)
        {
            var allocated = Measure(call, out var thrown);
            Assert.True(thrown is LimitExceededException, $"{name}: got {thrown?.GetType().Name ?? "no exception"}");
            Assert.True(allocated < 32 * 1024, $"{name}: allocated {allocated}");
        }

        Assert.Equal(zeros, Zlib.UnpackZL(zl01, exact));
        Assert.Equal(zeros, Zlib.UnpackZL(zl02, exact));
        Assert.Equal(zeros, Zl01Stream.Decompress(stream, exact));
        Assert.Equal(zeros, ZlibChunkStream.Decompress(chunks, 65_536, 8, exact));
    }

    // ---------- A32 ----------

    [Fact]
    public void a32_a_token_cancelled_before_the_call_ends_it_with_OperationCanceledException()
    {
        var data = Pattern(16_384);
        var zl01 = Zlib.PackZL01(data);
        var stream = Zl01Stream.Compress(data);
        var chunks = ZlibChunkStream.Compress(data, chunkSize: 4_096);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var token = cts.Token;

        var calls = new (string Name, Action Call)[]
        {
            ("UnpackZL", () => Zlib.UnpackZL(zl01, DecodeLimits.Default, token)),
            ("Zl01Stream", () => Zl01Stream.Decompress(stream, DecodeLimits.Default, token)),
            ("ZlibChunkStream", () => ZlibChunkStream.Decompress(chunks, 16_384, 8, DecodeLimits.Default, token)),
        };
        foreach (var (name, call) in calls)
        {
            var allocated = Measure(call, out var thrown);
            Assert.True(thrown is OperationCanceledException, $"{name}: got {thrown?.GetType().Name ?? "no exception"}");
            Assert.True(allocated < 8 * 1024, $"{name}: allocated {allocated}");
        }
    }

    // ---------- A33 ----------

    [Fact]
    public void a33_old_signatures_equal_the_new_overloads_with_default_limits_and_null_limits_throw()
    {
        var data = Pattern(5_000);
        var goodZl = Zlib.PackZL01(data);
        var badZl = Header("ZL01", 5_000, false, NotZlib());
        var goodStream = Zl01Stream.Compress(data);
        var badStream = Header("ZL01", 5_000, false, NotZlib());
        var goodChunks = ZlibChunkStream.Compress(data, chunkSize: 2_000);
        var badChunks = new byte[] { 4, 0, 0, 0, 1, 2, 3, 4 };

        Assert.Equal(
            Outcome(() => Zlib.UnpackZL(goodZl)),
            Outcome(() => Zlib.UnpackZL(goodZl, DecodeLimits.Default, CancellationToken.None))
        );
        Assert.Equal(
            Outcome(() => Zlib.UnpackZL(badZl)),
            Outcome(() => Zlib.UnpackZL(badZl, DecodeLimits.Default, CancellationToken.None))
        );
        Assert.Equal(
            Outcome(() => Zl01Stream.Decompress(goodStream)),
            Outcome(() => Zl01Stream.Decompress(goodStream, DecodeLimits.Default, CancellationToken.None))
        );
        Assert.Equal(
            Outcome(() => Zl01Stream.Decompress(badStream)),
            Outcome(() => Zl01Stream.Decompress(badStream, DecodeLimits.Default, CancellationToken.None))
        );
        Assert.Equal(
            Outcome(() => ZlibChunkStream.Decompress(goodChunks, 5_000, 8)),
            Outcome(() => ZlibChunkStream.Decompress(goodChunks, 5_000, 8, DecodeLimits.Default, CancellationToken.None))
        );
        Assert.Equal(
            Outcome(() => ZlibChunkStream.Decompress(badChunks, 5_000, 8)),
            Outcome(() => ZlibChunkStream.Decompress(badChunks, 5_000, 8, DecodeLimits.Default, CancellationToken.None))
        );
        Assert.StartsWith("ok:", Outcome(() => Zlib.UnpackZL(goodZl)));
        Assert.StartsWith("ResFormatException", Outcome(() => Zlib.UnpackZL(badZl)));

        ExpectThrows<ArgumentNullException>(() => Zlib.UnpackZL(goodZl, null!), "UnpackZL null limits");
        ExpectThrows<ArgumentNullException>(() => Zl01Stream.Decompress(goodStream, null!), "Zl01Stream null limits");
        ExpectThrows<ArgumentNullException>(() => ZlibChunkStream.Decompress(goodChunks, 5_000, 8, null!), "chunks null limits");
    }

    // ---------- A34 (Space Rangers half) ----------

    [Fact]
    public void a34_ResFormatException_is_a_FileFormatException()
    {
        Assert.True(typeof(FileFormatException).IsAssignableFrom(typeof(ResFormatException)));
    }

    // ---------- A35 ----------

    [Fact]
    public void a35_corrupt_zlib_data_ends_as_ResFormatException_with_the_BCL_InvalidDataException_inside()
    {
        byte[] corrupt = [0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
        var chunk = new byte[4 + 8 + corrupt.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(chunk, (uint)(8 + corrupt.Length));
        "ZL02"u8.CopyTo(chunk.AsSpan(4));
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(8), 100);
        corrupt.CopyTo(chunk, 12);

        var calls = new (string Name, Action Call)[]
        {
            ("ZL01", () => Zlib.UnpackZL(Header("ZL01", 100, false, corrupt))),
            ("ZL02", () => Zlib.UnpackZL(Header("ZL02", 100, true, corrupt))),
            ("Zl01Stream", () => Zl01Stream.Decompress(Header("ZL01", 100, false, corrupt))),
            ("chunks", () => ZlibChunkStream.Decompress(chunk, 100, 8)),
        };
        foreach (var (name, call) in calls)
        {
            AllocatedBy(call, out var thrown);
            Assert.True(thrown is ResFormatException, $"{name}: got {thrown?.GetType().Name ?? "no exception"}");
            Assert.True(
                thrown!.InnerException is InvalidDataException,
                $"{name}: inner {thrown.InnerException?.GetType().Name ?? "none"}"
            );
        }
    }

    [Fact]
    public void a35_chunk_framing_failures_are_ResFormatException_and_negative_arguments_stay_argument_exceptions()
    {
        var packed = ZlibChunkStream.Compress(Pattern(1_000), chunkSize: 1_000);

        // A chunk whose length is below the chunk header size.
        byte[] tooShort = [4, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8];
        ExpectThrows<ResFormatException>(() => ZlibChunkStream.Decompress(tooShort, 100, 8), "length below chunkHeaderSize");

        // One to three bytes where a chunk length is due, after one complete chunk that does not fill the size.
        for (var extra = 1; extra <= 3; extra++)
        {
            var input = new byte[packed.Length + extra];
            packed.CopyTo(input, 0);
            ExpectThrows<ResFormatException>(() => ZlibChunkStream.Decompress(input, 2_000, 8), $"{extra} stray bytes");
        }
        // The stray bytes with nothing before them.
        for (var extra = 1; extra <= 3; extra++)
        {
            var input = new byte[extra];
            ExpectThrows<ResFormatException>(() => ZlibChunkStream.Decompress(input, 100, 8), $"{extra} bytes alone");
        }

        // A chunk length beyond the input.
        var beyond = (byte[])packed.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(beyond, (uint)packed.Length + 1_000);
        ExpectThrows<ResFormatException>(() => ZlibChunkStream.Decompress(beyond, 1_000, 8), "chunk length beyond the input");

        ExpectThrows<ArgumentOutOfRangeException>(() => ZlibChunkStream.Decompress(packed, -1, 8), "negative expectedSize");
        ExpectThrows<ArgumentOutOfRangeException>(
            () => ZlibChunkStream.Decompress(packed, 1_000, -1),
            "negative chunkHeaderSize"
        );
    }
}
