using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.IO;
using static Darkraise.Tests.Inference.Files.GgufFile;

namespace Darkraise.Tests.Inference.Files;

public sealed class GgufContainerTests
{
    private static readonly byte[] Six = Ct2File.Floats(1, 2, 3, 4, 5, 6);

    private static readonly byte[][] Items =
    [
        Item("general.architecture", "qwen3"),
        Item("qwen3.block_count", 28),
        List("tokens", Str, 3, Name("a"), Name(""), Name("Ġж")),
        List("flags", Bool, 2, [1], [0]),
        Item("on", Bool, [1]),
    ];

    private static readonly byte[] Small = Write(Items, ("w", F32, [3, 2], Six), ("b", F16, [1], [0, 60]));

    [Fact]
    public void Weights_have_the_shape_of_PyTorch()
    {
        byte[] block = [.. Enumerable.Range(0, 34).Select(i => (byte)i)];
        foreach (uint version in new uint[] { 2, 3 })
        {
            byte[] file = Write(
                64,
                [Item("general.alignment", 64), Item("general.quantization_version", 2)],
                ("w", F32, [3, 2], Six),
                ("half", F16, [2], [0, 60, 0, 192]),
                ("brain", 30, [1], [128, 63]),
                ("whole", 26, [1], [7, 0, 0, 0]),
                ("q8", 8, [32, 2], [.. block, .. block]),
                ("q4", 2, [32], new byte[18]),
                ("q50", 6, [32], new byte[22]),
                ("q51", 7, [64, 2], new byte[96]),
                ("k4", 12, [256], new byte[144]),
                ("k5", 13, [256], new byte[176]),
                ("k6", 14, [256, 2], new byte[420]),
                ("scalar", F32, [], [0, 0, 128, 63]),
                ("empty", F32, [4, 0], [])
            );
            file[4] = (byte)version;

            using GgufContainer container = Read(file);

            Assert.Equal(
                [
                    ("w", TensorType.F32, "2x3", 24L),
                    ("half", TensorType.F16, "2", 4),
                    ("brain", TensorType.BF16, "1", 2),
                    ("whole", TensorType.I32, "1", 4),
                    ("q8", TensorType.Q8_0, "2x32", 68),
                    ("q4", TensorType.Q4_0, "32", 18),
                    ("q50", TensorType.Q5_0, "32", 22),
                    ("q51", TensorType.Q5_1, "2x64", 96),
                    ("k4", TensorType.Q4_K, "256", 144),
                    ("k5", TensorType.Q5_K, "256", 176),
                    ("k6", TensorType.Q6_K, "2x256", 420),
                    ("scalar", TensorType.F32, "", 4),
                    ("empty", TensorType.F32, "0x4", 0),
                ],
                container.Weights.Select(w => (w.Key, w.Value.Type, string.Join('x', w.Value.Shape), w.Value.Length))
            );
            Assert.Equal(Six, container.Slice(container.Weights["w"], 0, 24).ToArray());
            Assert.Equal(block, container.Slice(container.Weights["q8"], 34, 34).ToArray());
            Assert.All(container.Weights.Values, weight => Assert.Equal(0, weight.Offset % 64));
            Assert.Throws<ArgumentOutOfRangeException>(() => container.Slice(container.Weights["w"], 1, 24).Length);
        }
    }

    [Fact]
    public void Metadata_is_given_by_its_type()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using GgufContainer container = Read(
            Write([
                .. Items,
                Item("u8", U8, [200]),
                Item("i8", I8, [200]),
                Item("u16", U16, [0, 128]),
                Item("i16", I16, [0, 128]),
                Item("i32", I32, BitConverter.GetBytes(-5)),
                Item("f32", Fp32, BitConverter.GetBytes(0.5f)),
                Item("u64", U64, BitConverter.GetBytes(1UL << 40)),
                Item("i64", I64, BitConverter.GetBytes(-1L)),
                Item("f64", Fp64, BitConverter.GetBytes(1e-6)),
                List("scores", Fp32, 2, Ct2File.Floats(-1.5f, 2)),
                List("nested", Arr, 2, List(U8, 1, [9]), List(Str, 0)),
                List("none", Str, 0),
                List("flagged", Bool, 3, [1], [0], [1]),
                List("unflagged", Bool, 0),
                List("one", U32, 1, BitConverter.GetBytes(7)),
            ])
        );
        GgufMetadata metadata = container.Metadata;

        Assert.Equal("qwen3", metadata.Text("general.architecture"));
        Assert.Equal(["a", "", "Ġж"], metadata.Texts("tokens", 3, token)!);
        Assert.Empty(metadata.Texts("none", 0, token)!);
        Assert.Equal(true, metadata.Flag("on"));
        Assert.Equal([-1.5, 2], metadata.Numbers("scores", 2, token)!);
        Assert.Equal([28.0], metadata.Numbers("qwen3.block_count", 1, token)!);
        Assert.Equal(
            [28, 200, -56, 32768, -32768, -5, 0.5, 1UL << 40, -1, 1e-6],
            new[] { "qwen3.block_count", "u8", "i8", "u16", "i16", "i32", "f32", "u64", "i64", "f64" }.Select(key =>
                metadata.Number(key)!.Value
            )
        );

        Assert.Equal([true, false, true], metadata.Flags("flagged", 3, token)!);
        Assert.Empty(metadata.Flags("unflagged", 0, token)!);
        Assert.True(metadata.IsList("flagged"));
        Assert.True(metadata.IsList("one"));
        Assert.Equal([7.0], metadata.Numbers("one", 1, token)!);
        Assert.False(metadata.IsList("qwen3.block_count"));
        Assert.False(metadata.IsList("on"));
        Assert.False(metadata.IsList("?"));

        Assert.Null(metadata.Flags("?", 1, token));
        Assert.Null(metadata.Text("?"));
        Assert.Null(metadata.Number("?"));
        Assert.Null(metadata.Flag("?"));
        Assert.Null(metadata.Texts("?", 1, token));
        Assert.Null(metadata.Numbers("?", 1, token));

        Wrong(() => metadata.Text("on"), "'on' is Bool, and not a text");
        Wrong(() => metadata.Text("tokens"), "'tokens' is a list of String, and not a text");
        Wrong(() => metadata.Number("scores"), "'scores' is a list of Float32, and not a number");
        Wrong(() => metadata.Number("on"), "'on' is Bool, and not a number");
        Wrong(() => metadata.Flag("u8"), "'u8' is UInt8, and not true or false");
        Wrong(() => metadata.Flag("flags"), "'flags' is a list of Bool, and not true or false");
        Wrong(() => metadata.Texts("general.architecture", 9, token), "is String, and not a list of texts");
        Wrong(() => metadata.Flags("on", 9, token), "'on' is Bool, and not a list of true and false");
        Wrong(() => metadata.Flags("one", 9, token), "'one' is a list of UInt32, and not a list of true and false");
        Wrong(() => metadata.Texts("nested", 9, token), "is a list of Array, and not a list of texts");
        Wrong(() => metadata.Numbers("tokens", 9, token), "is a list of String, and not a list of numbers");

        Assert.Contains(
            "3 entries",
            Assert.Throws<InferenceLimitExceededException>(() => metadata.Texts("tokens", 2, token)).Message
        );
        Assert.Throws<InferenceLimitExceededException>(() => metadata.Numbers("scores", 1, token));
        Assert.Throws<InferenceLimitExceededException>(() => metadata.Flags("flagged", 2, token));
        Assert.Throws<OperationCanceledException>(() => metadata.Flags("flagged", 3, new CancellationToken(true)));
        Assert.Throws<OperationCanceledException>(() => metadata.Texts("tokens", 3, new CancellationToken(true)));
        Assert.Throws<OperationCanceledException>(() => metadata.Numbers("scores", 2, new CancellationToken(true)));

        static void Wrong(Func<object?> read, string reason) =>
            Assert.Contains(reason, Assert.Throws<MalformedFileException>(read).Message);
    }

    [Fact]
    public void A_split_model_is_one()
    {
        byte[][] parts =
        [
            Write([.. Items, .. Part(0, 3, 3)], ("w", F32, [3, 2], Six)),
            Write(Part(1, 3, 3)),
            Write(Part(2, 3, 3), ("b", F16, [1], [0, 60]), ("c", F32, [1], [1, 2, 3, 4])),
        ];

        using (GgufContainer container = Read(parts))
        {
            Assert.Equal(["b", "c", "w"], container.Weights.Keys.Order(StringComparer.Ordinal));
            Assert.Equal(Six, container.Slice(container.Weights["w"], 0, 24).ToArray());
            Assert.Equal([0, 60], container.Slice(container.Weights["b"], 0, 2).ToArray());
            Assert.Equal([3, 4], container.Slice(container.Weights["c"], 2, 2).ToArray());
            Assert.Equal(3, container.Weights.Values.DistinctBy(weight => weight.Offset).Count());
            Assert.Equal("qwen3", container.Metadata.Text("general.architecture"));
        }

        Damaged([parts[0], parts[2], parts[1]], "file 2 of 3 of the model is damaged: it is the part 3 of 3");
        Damaged([parts[0], parts[1]], "it is the part 1 of 3");
        Damaged([Small, parts[1]], "does not say which part it is");
        Damaged([Write([Part(0, 2, 3)[0]]), parts[1]], "does not say which part it is");
        Damaged([Write([Part(0, 2, 3)[1]]), parts[1]], "does not say which part it is");
        Damaged([parts[0], parts[1], Write(Part(2, 3, 3))], "1 weights together");
        Damaged([parts[0], parts[1], Write(Part(2, 3, 3), ("w", F16, [1], [0, 60]))], "'w' is there twice");
        Assert.Contains("one of 3 parts", Assert.Throws<UnsupportedFormatException>(() => Read(parts[0])).Message);
        Assert.Throws<InferenceLimitExceededException>(() => Read(InferenceLimits.Default with { MaxTensors = 2 }, parts));
        Read(Write(Part(0, 1, 0))).Dispose();

        static void Damaged(byte[][] files, string reason) =>
            Assert.Contains(reason, Assert.Throws<MalformedFileException>(() => Read(files)).Message);
    }

    [Fact]
    public void Another_format_is_refused_by_number_and_name()
    {
        Refuses(Start(1, 0, 0), "version 1,");
        Refuses(Start(0, 0, 0), "version 0,");
        Refuses(Start(4, 0, 0), "version 4,");
        Refuses(Start(0x03000000, 0, 0), "big-endian");
        Refuses(Write([], ("w", 11, [256], new byte[110])), "'w' has the type Q3_K,");
        Refuses(Write([], ("w", 23, [256], new byte[136])), "the type IQ4_XS,");
        Refuses(Write([], ("w", 27, [1], new byte[8])), "the type I64,");
        Refuses(Write([], ("w", 43, [1], [1])), "the type F8_E4M3,");
        Refuses(Write([], ("w", 4, [1], [1])), "unknown type 4");
        Refuses(Write([], ("w", uint.MaxValue, [1], [1])), "unknown type 4294967295");
        Refuses(Write([Item("general.quantization_version", 1)], ("w", 8, [32], new byte[34])), "version 1,");
        Read(Write([Item("general.quantization_version", 1)], ("w", F32, [1], new byte[4]))).Dispose();
        byte[][] parts =
        [
            Write([Item("general.quantization_version", 1), .. Part(0, 2, 1)]),
            Write(Part(1, 2, 1), ("w", 8, [32], new byte[34])),
        ];
        Assert.Contains("version 1,", Assert.Throws<UnsupportedFormatException>(() => Read(parts)).Message);

        static void Refuses(byte[] file, string reason) => Assert.Contains(reason, Throws<UnsupportedFormatException>(file));
    }

    [Fact]
    public void Damaged_metadata_is_malformed()
    {
        Damaged([.. "GGML"u8, .. Small[4..]], "does not begin with GGUF");
        Damaged(Start(3, 0, ulong.MaxValue), "18446744073709551615 items");
        Damaged([.. Start(3, 0, 1), .. new byte[12]], "1 items");
        Damaged(Write([Item("a", 1), Item("a", 2)]), "'a' is there twice");
        Damaged(Write([Item(new string('k', 65_536), 1)]), "65536 bytes");
        Read(Write([Item(new string('k', 65_535), 1)])).Dispose();
        Damaged(
            Write([
                [.. BitConverter.GetBytes(1UL), 0xFF, .. BitConverter.GetBytes(U32), .. new byte[4]],
            ]),
            "not UTF-8"
        );

        Damaged(Write([Item("a", 13, new byte[8])]), "the type 13");
        Damaged(Write([List("a", 13, 0)]), "the type 13");
        Damaged(Write([List("a", Arr, 1, List(13, 0))]), "the type 13");
        Damaged(Write([Item("a", Bool, [2])]), "the byte 2");
        Damaged(Write([List("a", Bool, 2, [1, 255])]), "the byte 255");
        Damaged(Write([Item("a", Str, [.. BitConverter.GetBytes(ulong.MaxValue), 1])]), "18446744073709551615 bytes");
        foreach (uint type in new[] { U8, Bool, Str, Arr, U64 })
            Damaged(Write([List("a", type, ulong.MaxValue, new byte[8])]), "18446744073709551615 values");

        Damaged(Write([Nested(9)]), "over 8 deep");
        Read(Write([Nested(8)])).Dispose();

        // A text that is not UTF-8 is found when it is asked for.
        using GgufContainer container = Read(Write([Item("a", Str, [.. BitConverter.GetBytes(1UL), 0xFF])]));
        Assert.Contains("not UTF-8", Assert.Throws<MalformedFileException>(() => container.Metadata.Text("a")).Message);

        static byte[] Nested(int depth)
        {
            byte[] list = List(U8, 1, [1]);
            for (int i = 1; i < depth; i++)
                list = List(Arr, 1, list);
            return Item("a", Arr, list);
        }
    }

    [Fact]
    public void Damaged_weights_are_malformed()
    {
        Damaged(Start(3, ulong.MaxValue, 0), "18446744073709551615 weights");
        Damaged([.. Start(3, 1, 0), .. new byte[23]], "1 weights");
        Damaged(Write([], ("w", F32, [1], Six), ("w", F32, [1], Six)), "'w' is there twice");
        Damaged(Write([], (new string('n', 65), F32, [1], Six)), "65 bytes");
        Read(Write([], (new string('n', 64), F32, [1], Six))).Dispose();
        Damaged(Write([], ("w", F32, [1, 1, 1, 1, 1], Six)), "5 dimensions");
        Damaged(Write([], ("w", F32, [1UL << 31], Six)), "dimension of 2147483648");
        Damaged(Write([], ("w", F32, [int.MaxValue, int.MaxValue, int.MaxValue], Six)), "impossible size");
        Damaged(Write([], ("w", 8, [33], new byte[68])), "rows of 33");
        Damaged(Write([], ("w", 12, [128, 2], new byte[144])), "rows of 128");
        Damaged(Write([], ("w", 8, [], new byte[34])), "rows of 1,");

        foreach (uint alignment in new uint[] { 0, 3, 48 })
            Damaged(Write([Item("general.alignment", alignment)]), $"aligned to {alignment}");
        Damaged(Write([Item("general.alignment", Fp32, Ct2File.Floats(0.5f))]), "aligned to");
        Damaged(Write([Item("general.alignment", "32")]), "not a number");

        Damaged(Placed(16, 100), "no multiple of 32");
        Damaged(Placed(32, 55), "over the end");
        Read(Placed(32, 56)).Dispose();
        Damaged(Placed(64, 56), "over the end");
        Damaged(Placed(1UL << 62, 56), "over the end");
        Damaged(Placed(ulong.MaxValue - 31, 56), "over the end");
        // The file ends before its weights would begin.
        Damaged(Header([], Weight("w", F32, [0], 0)), "over the end");

        // Weights may lie in any order and with room between them, but not on the same bytes.
        foreach ((ulong first, ulong second) in new[] { (0UL, 0UL), (0UL, 32UL), (32UL, 0UL) })
            Damaged(Pair(first, second), "on the bytes of another");
        Read(Pair(0, 64)).Dispose();
        Read(Pair(128, 0)).Dispose();

        static byte[] Pair(ulong first, ulong second)
        {
            byte[] header = Header([], Weight("a", F32, [16], first), Weight("none", F32, [0], 0), Weight("b", 8, [64], second));
            return [.. header, .. new byte[(32 - (header.Length % 32)) % 32], .. new byte[256]];
        }

        static byte[] Placed(ulong offset, int length)
        {
            byte[] header = Header([], Weight("w", F32, [3, 2], offset));
            return [.. header, .. new byte[(32 - (header.Length % 32)) % 32], .. new byte[length]];
        }
    }

    [Fact]
    public void Every_cut_file_is_malformed()
    {
        Read(Small).Dispose();
        for (int length = 0; length < Small.Length; length++)
            Throws<MalformedFileException>(Small[..length]);
    }

    [Fact]
    public void A_limit_is_held_before_anything_is_read()
    {
        InferenceLimits limits = InferenceLimits.Default;

        Assert.Contains(
            "allowed",
            Throws<InferenceLimitExceededException>(Small, limits with { MaxFileBytes = Small.Length - 1 })
        );
        Assert.Contains("2 weights", Throws<InferenceLimitExceededException>(Small, limits with { MaxTensors = 1 }));
        Assert.Contains("5 items", Throws<InferenceLimitExceededException>(Small, limits with { MaxMetadataItems = 4 }));
        Assert.Contains("text of 5 bytes", Throws<InferenceLimitExceededException>(Small, limits with { MaxStringBytes = 4 }));
        Assert.Contains("header", Throws<InferenceLimitExceededException>(Small, limits with { MaxHeaderBytes = 100 }));
        // Lists of numbers are passed over, and count all the same.
        byte[] list = Write([List("a", U8, 1000, new byte[1000])]);
        Assert.Contains("header", Throws<InferenceLimitExceededException>(list, limits with { MaxHeaderBytes = 1000 }));
        Read(limits with { MaxFileBytes = Small.Length, MaxTensors = 2, MaxMetadataItems = 5, MaxStringBytes = 5 }, Small)
            .Dispose();
    }

    [Fact]
    public void Reading_can_be_cancelled()
    {
        using MappedFile file = MappedFile.FromMemory(Small);

        Assert.Throws<OperationCanceledException>(() =>
            new GgufContainer([file], InferenceLimits.Default, new CancellationToken(true))
        );
    }

    [Fact]
    public void A_changed_byte_never_gives_another_failure()
    {
        for (int i = 0; i < Small.Length; i++)
        {
            foreach (byte change in new byte[] { 0x01, 0x7F, 0x80, 0xFF })
            {
                byte[] changed = [.. Small];
                changed[i] ^= change;
                try
                {
                    using GgufContainer container = Read(changed);
                    foreach (WeightEntry weight in container.Weights.Values)
                        container.Slice(weight, 0, (int)weight.Length);
                    container.Metadata.Text("general.architecture");
                    container.Metadata.Number("qwen3.block_count");
                    container.Metadata.Texts("tokens", 3, CancellationToken.None);
                    container.Metadata.Flag("on");
                }
                catch (FileFormatException) { }
            }
        }
    }

    private static void Damaged(byte[] file, string reason) => Assert.Contains(reason, Throws<MalformedFileException>(file));

    private static GgufContainer Read(params byte[][] files) => Read(InferenceLimits.Default, files);

    private static GgufContainer Read(InferenceLimits limits, params byte[][] files) =>
        new([.. files.Select(file => MappedFile.FromMemory(file))], limits, TestContext.Current.CancellationToken);

    private static string Throws<T>(byte[] file, InferenceLimits? limits = null)
        where T : Exception => Assert.Throws<T>(() => Read(limits ?? InferenceLimits.Default, file)).Message;
}
