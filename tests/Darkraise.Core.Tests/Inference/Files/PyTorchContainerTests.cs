using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.IO;
using static Darkraise.Tests.Inference.Files.TorchFile;

namespace Darkraise.Tests.Inference.Files;

public sealed class PyTorchContainerTests
{
    private static readonly byte[] Four = Ct2File.Floats(1, 2, 3, 4);
    private static readonly byte[] Halves = [0x00, 0x3C, 0x00, 0xC0];

    // Two names on one storage, a part of another one, a dimension of one with a stride that says nothing.
    private static byte[] TwoStorages(byte[]? view) =>
        State(
            ("shared.weight", Tensor(Storage("7", 4, view: view), 0, [2, 2], [2, 1])),
            ("head.weight", Tensor(Storage("7", 4, view: view), 0, [2, 2], [2, 1])),
            ("part", Tensor(Storage("7", 4, view: view), 1, [1, 2], [99, 1])),
            ("bias", Tensor(Storage("9", 2, HalfType, view), 0, [2], [1]))
        );

    private static readonly byte[] Legacy = TorchFile.Legacy(TwoStorages(None), ("9", 2, Halves), ("7", 4, Four));
    private static readonly byte[] Zip = TorchFile.Zip(TwoStorages(null), ("7", Four), ("9", Halves));

    [Fact]
    public void Both_containers_give_the_same_weights()
    {
        foreach (byte[] file in new[] { Legacy, Zip, Archive(ZipParts(TwoStorages(null), is64: true)) })
        {
            using PyTorchContainer container = Read(file);

            Assert.Equal(4, container.Weights.Count);
            WeightEntry shared = container.Weights["shared.weight"];
            Assert.Equal(TensorType.F32, shared.Type);
            Assert.Equal([2, 2], shared.Shape);
            Assert.Null(shared.Scales);
            Assert.Equal(Four, container.Slice(shared, 0, 16).ToArray());
            Assert.Equal(shared.Offset, container.Weights["head.weight"].Offset);

            WeightEntry part = container.Weights["part"];
            Assert.Equal([1, 2], part.Shape);
            Assert.Equal(Ct2File.Floats(2, 3), container.Slice(part, 0, 8).ToArray());

            WeightEntry bias = container.Weights["bias"];
            Assert.Equal((TensorType.F16, 4L), (bias.Type, bias.Length));
            Assert.Equal(Halves, container.Slice(bias, 0, 4).ToArray());
        }
    }

    [Fact]
    public void A_pickle_that_does_more_than_describe_weights_is_refused()
    {
        byte[] storage = Storage("7", 4);
        Refuses([Global("os", "system"), Tuple(Name("true")), "R"u8.ToArray()], "names 'os.system'");
        Refuses([Global("builtins", "eval")], "names 'builtins.eval'");
        Refuses([Global("collections", "defaultdict")], "names 'collections.defaultdict'");
        Refuses([Global("torch", "LongStorage")], "names 'torch.LongStorage'");
        Refuses([Global("torch", "_utils._rebuild_tensor_v2")], "names 'torch._utils._rebuild_tensor_v2'");
        Refuses([FloatType, ")R"u8.ToArray()], "calls something");
        Refuses([Global("collections", "OrderedDict"), Tuple(Int(1)), "R"u8.ToArray()], "calls something");
        Refuses([Int(1), ")R"u8.ToArray()], "calls something");
        Refuses([FloatType, "}b"u8.ToArray()], "sets the state");
        Refuses([OrderedDictionary, Tuple(None, None), "b"u8.ToArray()], "sets the state");
        Refuses([Global("torch._utils", "_rebuild_tensor_v2"), Tuple(storage, Int(0)), "R"u8.ToArray()], "describes a tensor");
        Refuses([Storage("7", 4, view: Tuple(Name("8"), Int(0), Int(4)))], "a view of another one");
        Refuses([Tensor(storage, 0, [2, 2], [1, 2])], "do not lie one after the other");
        Refuses([Tensor(storage, 0, [2], [2])], "do not lie one after the other");
        Refuses([Tensor(storage, 0, [3], [0])], "do not lie one after the other");
        // INST, OBJ, REDUCE's relatives of later protocols, a persistent id in text, and a byte that is no operation.
        foreach (byte operation in new byte[] { (byte)'i', (byte)'o', 0x81, 0x92, 0x93, 0x95, (byte)'P', (byte)'0', 0xFF })
            Refuses(
                [
                    [operation],
                ],
                $"operation 0x{operation:X2}"
            );
        Refuses(
            [
                [0x80, 4],
            ],
            "pickle protocol 4"
        );

        static void Refuses(byte[][] parts, string reason)
        {
            byte[] state = Pickle([OrderedDictionary, .. parts]);
            Assert.Contains(reason, Throws<UnsupportedFormatException>(TorchFile.Zip(state, ("7", Four))));
            Assert.Contains(reason, Throws<UnsupportedFormatException>(TorchFile.Legacy(state, ("7", 4, Four))));
        }
    }

    [Fact]
    public void A_damaged_pickle_is_malformed()
    {
        byte[] storage = Storage("7", 4);
        Damaged([Tensor(storage, 1, [2, 2], [2, 1])], "goes over the end of the storage '7'");
        Damaged([Tensor(storage, 5, [0], [1])], "goes over the end");
        Damaged([Tensor(storage, -1, [2], [1])], "goes over the end");
        Damaged([Tensor(storage, 0, [int.MaxValue, int.MaxValue, int.MaxValue], [1, 1, 1])], "goes over the end");
        Damaged([Tensor(storage, 0, [-1], [1])], "impossible size");
        Damaged([Tensor(storage, 0, [2, 2], [1])], "2 dimensions and 1 strides");
        Damaged([Tensor(storage, 0, [1, 1, 1, 1, 1, 1, 1, 1, 1], new int[9])], "9 dimensions");
        Damaged([storage, Storage("7", 5)], "'7' is described in two ways");
        Damaged([storage, Storage("7", 4, HalfType)], "'7' is described in two ways");
        Damaged([Storage("7", -1)], "-1 numbers");
        Damaged([Storage("7", 4, Global("collections", "OrderedDict"))], "no type of numbers");
        Damaged([Tuple(Name("storage"), FloatType), "Q"u8.ToArray()], "not described as PyTorch");
        Damaged([Name("7"), "Q"u8.ToArray()], "not described as PyTorch");

        Damaged(["("u8.ToArray(), Name("x"), "u"u8.ToArray()], "a key without a value");
        Damaged([Int(1), Int(2), "s"u8.ToArray()], "no dictionary of names");
        Damaged([Int(1), Name("x"), Int(2), "s"u8.ToArray()], "no dictionary of names");
        Damaged([Items(("x", None), ("x", None))], "'x' is there twice");
        Damaged([Int(1), "a"u8.ToArray()], "no list");
        Damaged(["(e"u8.ToArray()], "no list");
        Damaged(["t"u8.ToArray()], "did not begin");
        Damaged(
            [
                [(byte)'(', 0x85],
            ],
            "not there"
        );
        Damaged(["h\t"u8.ToArray()], "asks for value 9");
        Damaged([Int(1)], "more than one value");
        Damaged(
            [
                [(byte)'X', 0xFF, 0xFF, 0xFF, 0xFF],
            ],
            "4294967295 bytes"
        );
        Damaged([Name(new string('a', PickleReader.MaxTextBytes + 1))], "4097 bytes");
        Damaged(
            [
                [(byte)'X', 1, 0, 0, 0, 0xFF],
            ],
            "not UTF-8"
        );
        Damaged(
            [
                [(byte)'c'],
                new byte[PickleReader.MaxTextBytes + 1],
            ],
            "without an end"
        );

        static void Damaged(byte[][] parts, string reason) =>
            Assert.Contains(
                reason,
                Throws<MalformedFileException>(TorchFile.Zip(Pickle([OrderedDictionary, .. parts]), ("7", Four)))
            );
    }

    [Fact]
    public void Only_a_dictionary_of_tensors_is_read()
    {
        Refuses(Pickle(Int(1)), "no dictionary");
        Refuses(State(("epoch", Int(1))), "'epoch', which is no tensor");
        Refuses(State(("model", OrderedDictionary)), "'model', which is no tensor");

        static void Refuses(byte[] state, string reason) =>
            Assert.Contains(reason, Throws<UnsupportedFormatException>(TorchFile.Zip(state)));
    }

    [Fact]
    public void The_operations_and_the_stack_are_limited()
    {
        byte[] deep = Pickle(
            new byte[PickleReader.MaxStacked + 1]
                .Select(_ => (byte)'N')
                .ToArray()
        );
        Assert.Contains("65536 values", Throws<InferenceLimitExceededException>(TorchFile.Zip(deep)));
        byte[] marks = Pickle(
            new byte[PickleReader.MaxStacked + 1]
                .Select(_ => (byte)'(')
                .ToArray()
        );
        Assert.Contains("65536 values", Throws<InferenceLimitExceededException>(TorchFile.Zip(marks)));

        // The value is put into the memo again and again, which needs no room.
        byte[] again = [.. Enumerable.Range(0, PickleReader.MaxOperations / 2).SelectMany(_ => "q\0"u8.ToArray())];
        Read(TorchFile.Zip(Pickle(OrderedDictionary, again))).Dispose();
        byte[] tooLong = Pickle(OrderedDictionary, again, again);
        Assert.Contains("1000000 pickle operations", Throws<InferenceLimitExceededException>(TorchFile.Zip(tooLong)));
        // All pickles of the older container count together.
        byte[] half = Pickle(OrderedDictionary, again);
        byte[] both = [.. LegacyStart, .. half, .. Pickle(new[] { (byte)']' }, again)];
        Assert.Contains("1000000 pickle operations", Throws<InferenceLimitExceededException>(both));
    }

    [Fact]
    public void The_sizes_are_limited()
    {
        InferenceLimits limits = InferenceLimits.Default;
        foreach (byte[] file in new[] { Legacy, Zip })
        {
            Throws<InferenceLimitExceededException>(file, limits with { MaxFileBytes = file.Length - 1 });
            Assert.Contains("3 are allowed", Throws<InferenceLimitExceededException>(file, limits with { MaxTensors = 3 }));
            Throws<InferenceLimitExceededException>(file, limits with { MaxHeaderBytes = 300 });
            Read(file, limits with { MaxFileBytes = file.Length, MaxTensors = 4 }).Dispose();
        }

        byte[] many = Archive([.. Enumerable.Range(0, 20).Select(i => new ZipPart($"model/data/{i}", []))]);
        Assert.Contains("20 entries", Throws<InferenceLimitExceededException>(many, limits with { MaxTensors = 3 }));
    }

    [Fact]
    public void A_damaged_older_container_is_malformed()
    {
        byte[] state = TwoStorages(None);
        Damaged(TorchFile.Legacy(state, ("7", 4, Four)), "1 storages, and its weights name 2");
        Damaged(TorchFile.Legacy(state, ("7", 5, Four), ("9", 2, Halves)), "has 5 numbers, and 4 are expected");
        Damaged(TorchFile.Legacy(state, ("7", 4, Four), ("7", 4, Four)), "'7' is there twice");
        Damaged(TorchFile.Legacy(state, ("8", 4, Four)), "that no weight names");
        Damaged(TorchFile.Legacy(state, ("9", 2, Halves), ("7", 4, Four[..15])), "needs 16 bytes");
        Damaged([.. Legacy, 0], "1 bytes are left over");
        Damaged([.. LegacyStart, .. state, .. Pickle(Int(1))], "no list of its storages");
        Damaged([.. Pickle(Int(5)), .. Legacy], "no PyTorch model");
        Damaged("<html>"u8.ToArray(), "no PyTorch model");
        Damaged([], "no PyTorch model");

        byte[] magic = LegacyStart[..15];
        Refuses([.. magic, .. Pickle(Int(1002))], "another version");
        Refuses([.. magic, .. Pickle(Int(1001)), .. Pickle(Dictionary(("little_endian", False)))], "little-endian");
        Refuses([.. magic, .. Pickle(Int(1001)), .. Pickle(Dictionary())], "little-endian");

        static void Damaged(byte[] file, string reason) => Assert.Contains(reason, Throws<MalformedFileException>(file));
        static void Refuses(byte[] file, string reason) => Assert.Contains(reason, Throws<UnsupportedFormatException>(file));
    }

    [Fact]
    public void A_damaged_archive_is_malformed()
    {
        byte[] state = TwoStorages(null);
        ZipPart[] parts = ZipParts(state);
        Damaged([.. parts, parts[^1]], "'model/data/9' is there twice");
        Damaged(parts[..^1], "no entry 'model/data/9'");
        Damaged(parts[1..], "0 entries /data.pkl");
        Damaged([.. parts, new("other/data.pkl", state)], "2 entries /data.pkl");
        Damaged([.. parts[..^1], parts[^1] with { Data = Four }], "'9' has 16 bytes");
        Damaged([.. parts[..^1], parts[^1] with { PackedLength = 3 }], "two lengths");
        Damaged([parts[0] with { Data = [.. state, 0] }, .. parts[1..]], "left over after its pickle");

        Refuses([.. parts[..^1], parts[^1] with { Method = 8 }], "compressed or encrypted");
        Refuses([.. parts[..^1], parts[^1] with { Flags = 1 }], "compressed or encrypted");
        Refuses([.. parts, new("model/byteorder", "big"u8.ToArray())], "little-endian");

        static void Damaged(ZipPart[] parts, string reason) =>
            Assert.Contains(reason, Throws<MalformedFileException>(Archive(parts)));
        static void Refuses(ZipPart[] parts, string reason) =>
            Assert.Contains(reason, Throws<UnsupportedFormatException>(Archive(parts)));
    }

    [Fact]
    public void Every_cut_file_is_malformed()
    {
        foreach (byte[] file in new[] { Legacy, Zip })
        {
            for (int length = 0; length < file.Length; length++)
                Throws<MalformedFileException>(file[..length]);
        }
    }

    [Fact]
    public void A_changed_byte_never_gives_another_failure()
    {
        foreach (byte[] file in new[] { Legacy, Zip, Archive(ZipParts(TwoStorages(null), is64: true)) })
        {
            for (int i = 0; i < file.Length; i++)
            {
                foreach (byte change in new byte[] { 0x01, 0x7F, 0x80, 0xFF })
                {
                    byte[] changed = [.. file];
                    changed[i] ^= change;
                    try
                    {
                        using PyTorchContainer container = Read(changed);
                        foreach (WeightEntry weight in container.Weights.Values)
                            container.Slice(weight, 0, (int)weight.Length);
                    }
                    catch (FileFormatException) { }
                }
            }
        }
    }

    [Fact]
    public void A_list_that_holds_itself_does_no_harm()
    {
        byte[] state = State(("x", "]q\u0001h\u0001a"u8.ToArray()));

        Assert.Contains("'x', which is no tensor", Throws<UnsupportedFormatException>(TorchFile.Zip(state)));
    }

    private static ZipPart[] ZipParts(byte[] state, bool is64 = false) =>
        [
            new("model/data.pkl", state, Is64: is64),
            new("model/data/7", Four, Is64: is64),
            new("model/data/9", Halves, Is64: is64),
        ];

    private static PyTorchContainer Read(byte[] file, InferenceLimits? limits = null) =>
        new(MappedFile.FromMemory(file), limits ?? InferenceLimits.Default, TestContext.Current.CancellationToken);

    private static string Throws<T>(byte[] file, InferenceLimits? limits = null)
        where T : Exception => Assert.Throws<T>(() => Read(file, limits)).Message;
}
