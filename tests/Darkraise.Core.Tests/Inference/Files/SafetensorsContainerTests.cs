using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.IO;
using static Darkraise.Tests.Inference.Files.SafetensorsFile;

namespace Darkraise.Tests.Inference.Files;

public sealed class SafetensorsContainerTests
{
    private static readonly byte[] Six = Ct2File.Floats(1, 2, 3, 4, 5, 6);
    private static readonly byte[] Small = Write(("w", "F32", [2, 3], Six), ("b", "F16", [1], [0, 60]));

    [Fact]
    public void Weights_are_read_and_buffers_left_out()
    {
        using SafetensorsContainer container = Read(
            Write(
                ("one", "U8", [1], [1]),
                ("w", "F32", [2, 3], Six),
                ("half", "F16", [2], [0, 60, 0, 192]),
                ("brain", "BF16", [1], [128, 63]),
                ("whole", "I32", [1], [7, 0, 0, 0]),
                ("scalar", "F32", [], [0, 0, 128, 63]),
                ("empty", "F32", [0, 4], []),
                ("embeddings.position_ids", "I64", [1, 2], new byte[16]),
                ("mask", "BOOL", [3], [1, 0, 1]),
                ("i8", "I8", [1], [1]),
                ("i16", "I16", [1], [1, 0]),
                ("u16", "U16", [1], [1, 0]),
                ("u32", "U32", [1], [1, 0, 0, 0]),
                ("u64", "U64", [1], new byte[8])
            )
        );

        Assert.Equal(
            [
                ("brain", TensorType.BF16, "1", 2L),
                ("empty", TensorType.F32, "0x4", 0),
                ("half", TensorType.F16, "2", 4),
                ("scalar", TensorType.F32, "", 4),
                ("w", TensorType.F32, "2x3", 24),
                ("whole", TensorType.I32, "1", 4),
            ],
            container
                .Weights.OrderBy(w => w.Key, StringComparer.Ordinal)
                .Select(w => (w.Key, w.Value.Type, string.Join('x', w.Value.Shape), w.Value.Length))
        );
        Assert.Equal(Six, container.Slice(container.Weights["w"], 0, 24).ToArray());
        Assert.Equal([0, 192], container.Slice(container.Weights["half"], 2, 2).ToArray());
        Assert.Equal([7, 0, 0, 0], container.Slice(container.Weights["whole"], 0, 4).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => container.Slice(container.Weights["w"], 1, 24).Length);
    }

    [Fact]
    public void Several_files_are_one_by_their_index()
    {
        byte[] other = Write(("b", "F16", [1], [0, 60]), ("ids", "I64", [1], new byte[8]), ("w", "F16", [1], [1, 2]));
        byte[] first = Write(("w", "F32", [2, 3], Six));
        SafetensorsIndex index = Index(("b", "b.safetensors"), ("w", "a.safetensors"), ("ids", "b.safetensors"));
        Assert.Equal(["b.safetensors", "a.safetensors"], index.Files);

        using (SafetensorsContainer container = Read(index, other, first))
        {
            Assert.Equal(["b", "w"], container.Weights.Keys.Order(StringComparer.Ordinal));
            Assert.Equal([0, 60], container.Slice(container.Weights["b"], 0, 2).ToArray());
            // The file that the index does not name for it has one of this name too.
            Assert.Equal(Six, container.Slice(container.Weights["w"], 0, 24).ToArray());
        }

        Assert.Contains(
            "'b' is not in the file",
            Assert.Throws<MalformedFileException>(() => Read(Index(("b", "a.safetensors")), first)).Message
        );
        Assert.Contains(
            "file 2 of 2 of the model is damaged",
            Assert.Throws<MalformedFileException>(() => Read(index, other, first[..^1])).Message
        );
    }

    [Fact]
    public void An_index_names_plain_files_only()
    {
        foreach (
            string file in new[]
            {
                "../a.safetensors",
                "/etc/a.safetensors",
                "sub/a.safetensors",
                @"..\\a.safetensors",
                "C:a.safetensors",
                @"a\u0000.safetensors",
                "..",
                "",
                "config.json",
            }
        )
            Damaged(SafetensorsFile.Index(("w", file)), "no plain name");

        Damaged("[]"u8.ToArray(), "no JSON object");
        Damaged("""{"weight_map":{"w":"a.safetensors"}"""u8.ToArray(), "is damaged");
        Damaged("""{"weight_map":{"w":"a.safetensors"}} x"""u8.ToArray(), "is damaged");
        Damaged("""{"metadata":{}}"""u8.ToArray(), "no map");
        Damaged("""{"weight_map":[]}"""u8.ToArray(), "no JSON object");
        Damaged("""{"weight_map":{}}"""u8.ToArray(), "is empty");
        Damaged("""{"weight_map":{"w":"a.safetensors"},"weight_map":{"w":"a.safetensors"}}"""u8.ToArray(), "two maps");
        Damaged("""{"weight_map":{"w":1}}"""u8.ToArray(), "no file for the weight 'w'");
        Damaged("""{"weight_map":{"\ud800":"a.safetensors"}}"""u8.ToArray(), "is damaged");
        Damaged(SafetensorsFile.Index(("w", "a.safetensors"), ("w", "b.safetensors")), "'w' is there twice");

        byte[] two = SafetensorsFile.Index(("w", "a.safetensors"), ("x", "a.safetensors"));
        Assert.Throws<InferenceLimitExceededException>(() =>
            SafetensorsIndex.Read(two, InferenceLimits.Default with { MaxTensors = 1 }, CancellationToken.None)
        );
        Assert.Throws<OperationCanceledException>(() =>
            SafetensorsIndex.Read(two, InferenceLimits.Default, new CancellationToken(true))
        );

        static void Damaged(byte[] json, string reason) =>
            Assert.Contains(
                reason,
                Assert
                    .Throws<MalformedFileException>(() =>
                        SafetensorsIndex.Read(json, InferenceLimits.Default, TestContext.Current.CancellationToken)
                    )
                    .Message
            );
    }

    [Fact]
    public void Another_type_is_refused_by_name()
    {
        foreach (string type in new[] { "F64", "F8_E4M3", "F8_E5M2", "F4", "C64", "f32", "" })
            Refuses(Write(("w", type, [1], new byte[8])), $"type '{type}' ('w')");
        // The bytes of a weight that another program made smaller.
        foreach (string type in new[] { "U8", "I8", "BOOL", "I64" })
            Refuses(Write(("layer.weight", type, [1], new byte[8])), $"type '{type}' ('layer.weight')");

        static void Refuses(byte[] file, string reason) => Assert.Contains(reason, Throws<UnsupportedFormatException>(file));
    }

    [Fact]
    public void A_damaged_file_is_malformed()
    {
        Damaged([.. BitConverter.GetBytes(ulong.MaxValue), 1], "18446744073709551615 bytes");
        Damaged([.. BitConverter.GetBytes(100_000_001UL), 1], "100000001 bytes");
        Damaged([.. BitConverter.GetBytes(100_000_000UL), 1], "needs 100000000 bytes");
        Damaged(Raw("", []), "no JSON object");
        Damaged(Raw(" {}", []), "no JSON object");
        Damaged(Raw("[]", []), "no JSON object");
        Read(Raw("{}  \n", [])).Dispose();
        Damaged(Raw("{} x", []), "no JSON data");
        Damaged(Raw("{} {}", []), "no JSON data");
        Damaged(Raw("""{"w":""", []), "no JSON data");
        Damaged(Raw("""{"\ud800":{"dtype":"F32","shape":[0],"data_offsets":[0,0]}}""", []), "no JSON data");
        Damaged([.. BitConverter.GetBytes(6UL), .. "{\""u8, 0xFF, .. "\":1"u8], "no JSON data");

        Damaged(Raw("""{"__metadata__":1}""", []), "no map of texts");
        Damaged(Raw("""{"__metadata__":{"a":1}}""", []), "no map of texts");
        Damaged(Raw("""{"__metadata__":{},"__metadata__":{}}""", []), "__metadata__ is there twice");
        Damaged(One("1"), "not described by a JSON object");
        Damaged(One("""{"shape":[1],"data_offsets":[0,4]}"""), "needs a type");
        Damaged(One("""{"dtype":"F32","data_offsets":[0,4]}"""), "needs a type");
        Damaged(One("""{"dtype":"F32","shape":[1]}"""), "needs a type");
        Damaged(One("""{"dtype":"F32","shape":[1],"data_offsets":[0]}"""), "needs a type");
        Damaged(One("""{"dtype":"F32","shape":[1],"data_offsets":[0,4,4]}"""), "needs a type");
        Damaged(One("""{"dtype":1,"shape":[1],"data_offsets":[0,4]}"""), "no type");
        Damaged(One("""{"dtype":"F32","shape":1,"data_offsets":[0,4]}"""), "no list of numbers");
        foreach (string number in new[] { "-1", "1.5", "1e3", "\"1\"", "9223372036854775808", "[]" })
            Damaged(One($$"""{"dtype":"F32","shape":[{{number}}],"data_offsets":[0,4]}"""), "something else than whole numbers");
        Damaged(One("""{"dtype":"F32","dtype":"F32","shape":[1],"data_offsets":[0,4]}"""), "described twice");
        Damaged(One("""{"dtype":"F32","shape":[1],"shape":[1],"data_offsets":[0,4]}"""), "described twice");
        Damaged(One("""{"dtype":"F32","shape":[1],"data_offsets":[0,4],"data_offsets":[0,4]}"""), "described twice");
        Read(One("""{"dtype":"F32","note":{"a":[1]},"shape":[1],"data_offsets":[0,4]}""")).Dispose();

        Damaged(Placed(4, ("w", [1, 1, 1, 1, 1, 1, 1, 1, 1], 0, 4)), "more than 8 dimensions");
        Damaged(
            Raw("""{"w":{"dtype":"F32","shape":[2147483648],"data_offsets":[0,4]}}""", new byte[4]),
            "dimension of 2147483648"
        );
        Damaged(Placed(4, ("w", [int.MaxValue, int.MaxValue, int.MaxValue], 0, 4)), "from byte 0 to 4");
        Damaged(Placed(4, ("w", [2], 0, 4)), "from byte 0 to 4");
        Damaged(Placed(4, ("w", [1], 4, 0)), "from byte 4 to 0");
        Damaged(Placed(4, ("w", [1], long.MaxValue - 4, long.MaxValue)), "begins at byte 9223372036854775803");
        Damaged(Placed(8, ("w", [1], 4, 8)), "begins at byte 4, and the one before it ends at 0");
        Damaged(Placed(12, ("w", [1], 8, 12), ("v", [1], 0, 4)), "'w' begins at byte 8, and the one before it ends at 4");
        Damaged(Placed(8, ("w", [2], 0, 8), ("v", [1], 0, 4)), "'w' begins at byte 0, and the one before it ends at 4");
        Damaged(Placed(4, ("w", [1], 0, 4), ("v", [1], 0, 4)), "begins at byte 0");
        Damaged(Placed(8, ("w", [1], 0, 4), ("w", [1], 4, 8)), "'w' is there twice");
        Damaged(Placed(3, ("w", [1], 0, 4)), "end at byte 4, and 3 bytes follow");
        Damaged(Placed(5, ("w", [1], 0, 4)), "end at byte 4, and 5 bytes follow");
        Damaged(Placed(1), "end at byte 0, and 1 bytes follow");

        static void Damaged(byte[] file, string reason) => Assert.Contains(reason, Throws<MalformedFileException>(file));
        static byte[] One(string value) => Raw($$"""{"w":{{value}}}""", new byte[4]);
        static byte[] Placed(int length, params (string Name, int[] Shape, long Begin, long End)[] weights) =>
            Raw($"{{{string.Join(',', weights.Select(w => Weight(w.Name, "F32", w.Shape, w.Begin, w.End)))}}}", new byte[length]);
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
        int header = 8 + BitConverter.ToInt32(Small);

        Assert.Contains(
            "allowed",
            Throws<InferenceLimitExceededException>(Small, limits with { MaxFileBytes = Small.Length - 1 })
        );
        Assert.Contains("header", Throws<InferenceLimitExceededException>(Small, limits with { MaxHeaderBytes = header - 1 }));
        Assert.Contains(
            "more weights than the 1",
            Throws<InferenceLimitExceededException>(Small, limits with { MaxTensors = 1 })
        );
        Read(limits with { MaxFileBytes = Small.Length, MaxHeaderBytes = header, MaxTensors = 2 }, null, Small).Dispose();
    }

    [Fact]
    public void Reading_can_be_cancelled()
    {
        using MappedFile file = MappedFile.FromMemory(Small);

        Assert.Throws<OperationCanceledException>(() =>
            new SafetensorsContainer([file], null, InferenceLimits.Default, new CancellationToken(true))
        );
    }

    [Fact]
    public void A_changed_byte_never_gives_another_failure()
    {
        for (int i = 0; i < Small.Length; i++)
        {
            foreach (byte change in new byte[] { 0x01, 0x02, 0x7F, 0x80, 0xFF })
            {
                byte[] changed = [.. Small];
                changed[i] ^= change;
                try
                {
                    using SafetensorsContainer container = Read(changed);
                    foreach (WeightEntry weight in container.Weights.Values)
                        container.Slice(weight, 0, (int)weight.Length);
                }
                catch (FileFormatException) { }
            }
        }
    }

    private static SafetensorsIndex Index(params (string Weight, string File)[] places) =>
        SafetensorsIndex.Read(SafetensorsFile.Index(places), InferenceLimits.Default, TestContext.Current.CancellationToken);

    private static SafetensorsContainer Read(byte[] file) => Read(InferenceLimits.Default, null, file);

    private static SafetensorsContainer Read(SafetensorsIndex index, params byte[][] files) =>
        Read(InferenceLimits.Default, index, files);

    private static SafetensorsContainer Read(InferenceLimits limits, SafetensorsIndex? index, params byte[][] files) =>
        new([.. files.Select(file => MappedFile.FromMemory(file))], index?.Places, limits, TestContext.Current.CancellationToken);

    private static string Throws<T>(byte[] file, InferenceLimits? limits = null)
        where T : Exception => Assert.Throws<T>(() => Read(limits ?? InferenceLimits.Default, null, file)).Message;
}
