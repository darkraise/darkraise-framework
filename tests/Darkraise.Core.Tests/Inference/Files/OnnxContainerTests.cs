using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.IO;
using static Darkraise.Tests.Inference.Files.OnnxFile;
using static Darkraise.Tests.Inference.Tokenization.SentencePieceFile;

namespace Darkraise.Tests.Inference.Files;

public sealed class OnnxContainerTests
{
    private static readonly byte[] Six = Ct2File.Floats(1, 2, 3, 4, 5, 6);

    [Fact]
    public void Weights_get_the_names_of_their_layers()
    {
        byte[] file = Model(
            Node("MatMul", "/net/self/query/MatMul", ["x", "onnx::MatMul_7"], "q"),
            Node("MatMul", "/net/plain/MatMul", ["x", "net.plain.weight"], "p"),
            Node("Identity", "Identity_9", ["net.query.bias"], "net.key.bias"),
            Weight("net.query.bias", F32, [3], Ct2File.Floats(7, 8, 9)),
            Weight("onnx::MatMul_7", F32, [2, 3], Six),
            Weight("net.plain.weight", F16, [1, 2], [1, 2, 3, 4]),
            Weight("scale", F32, [], Ct2File.Floats(1)),
            Weight("steps", I64, [1], new byte[8])
        );

        using OnnxContainer container = Read(file);

        Assert.Equal(
            ["net.key.bias", "net.plain.weight", "net.query.bias", "net.self.query.weight"],
            container.Weights.Keys.Order(StringComparer.Ordinal)
        );
        WeightEntry turned = container.Weights["net.self.query.weight"];
        Assert.Equal([3, 2], turned.Shape);
        Assert.True(turned.IsTransposed);
        Assert.Equal(Six, container.Slice(turned, 0, 24).ToArray());
        WeightEntry plain = container.Weights["net.plain.weight"];
        Assert.Equal((TensorType.F16, 4L, false), (plain.Type, plain.Length, plain.IsTransposed));
        Assert.Equal([1, 2, 3, 4], container.Slice(plain, 0, 4).ToArray());
        Assert.Same(container.Weights["net.query.bias"], container.Weights["net.key.bias"]);
    }

    [Fact]
    public void The_graph_tells_the_heads_and_the_epsilon()
    {
        byte[] norm = Node("LayerNormalization", "", ["x", "g", "b"], "n", Real("epsilon", 1e-6f));
        using OnnxContainer joined = Read(
            Model(
                norm,
                Numbers("minus", -1),
                Numbers("width", 64),
                Node("Concat", "", ["batch", "length", "minus", "width"], "shape"),
                Node("Reshape", "", ["/layer.0/self/query/Add_output_0", "shape"], "r"),
                Node("Erf", "", ["x"], "e")
            )
        );
        Assert.Equal((1e-6f, 64), (joined.Epsilon, joined.HeadWidth));
        Assert.True(joined.Has("Erf"));
        Assert.False(joined.Has("Relu"));

        byte[] reshape = Node("Reshape", "", ["/self/query/Add_output_0", "shape"], "r");
        using OnnxContainer constant = Read(Model(Numbers("shape", 0, -1, 4, 16), reshape));
        Assert.Equal((null, 16), (constant.Epsilon, constant.HeadWidth));

        byte[] other = Node("Reshape", "", ["/layer.1/self/query/Add_output_0", "other"], "r");
        Assert.Contains(
            "differ in the width",
            Throws<UnsupportedFormatException>(
                Model(Numbers("shape", 0, -1, 4, 16), Numbers("other", 0, -1, 2, 32), reshape, other)
            )
        );
        Assert.Contains(
            "differ in the epsilon",
            Throws<UnsupportedFormatException>(Model(norm, Node("LayerNormalization", "", ["x"], "m")))
        );
    }

    [Fact]
    public void What_is_not_supported_is_named()
    {
        foreach (byte[] outside in new[] { Bytes(13, [1]), Number(14, 1) })
            Assert.Contains(
                "'w' lies in another file",
                Throws<UnsupportedFormatException>(Model(Bytes(5, Tensor("w", F32, [1], outside))))
            );
        Assert.Contains(
            "'w' is written as a list of numbers",
            Throws<UnsupportedFormatException>(Model(Bytes(5, Tensor("w", F32, [1], Bytes(4, new byte[4])))))
        );
        Assert.Contains("MatMulInteger", Throws<UnsupportedFormatException>(Model(Node("MatMulInteger", "", ["x"], "y"))));
    }

    [Fact]
    public void A_damaged_file_is_malformed()
    {
        byte[] weight = Weight("w", F32, [2, 3], Six);
        Assert.Contains("has no graph", Throws<MalformedFileException>(Number(1, 8)));
        Assert.Contains("two graphs", Throws<MalformedFileException>([.. Model(weight), .. Model(weight)]));
        Assert.Contains("'w' is there twice", Throws<MalformedFileException>(Model(weight, weight)));
        Assert.Contains("24 bytes", Throws<MalformedFileException>(Model(Weight("w", F32, [2, 4], Six))));
        Assert.Contains("24 bytes", Throws<MalformedFileException>(Model(Weight("w", F32, [int.MaxValue, 3, 9, 9], Six))));
        Assert.Contains("impossible size", Throws<MalformedFileException>(Model(Weight("w", F32, [.. new int[9]], []))));
        Assert.Contains("impossible size", Throws<MalformedFileException>(Model(Weight("w", F32, [-1, 3], Six))));
        Assert.Contains(
            "'onnx::w' of a product is no matrix",
            Throws<MalformedFileException>(
                Model(Node("MatMul", "/a/MatMul", ["x", "onnx::w"], "y"), Weight("onnx::w", F32, [6], Six))
            )
        );

        byte[] file = Model(Node("MatMul", "/net/a/MatMul", ["x", "onnx::w"], "y"), Weight("onnx::w", F32, [2, 3], Six));
        for (int length = 0; length < file.Length; length++)
        {
            // What is cut off behind the graph is not missed.
            try
            {
                using OnnxContainer container = Read(file[..length]);
                Assert.Equal(["net.a.weight"], container.Weights.Keys);
            }
            catch (MalformedFileException) { }
        }
    }

    [Fact]
    public void Limits_hold()
    {
        byte[] file = Model(Weight("a", F32, [2, 3], Six), Weight("b", F32, [2, 3], Six), Node("Erf", "", ["x"], "y"));
        Assert.Throws<InferenceLimitExceededException>(() => Read(file, new() { MaxTensors = 1 }));
        Assert.Throws<InferenceLimitExceededException>(() => Read(file, new() { MaxHeaderBytes = 20 }));
        Assert.Throws<InferenceLimitExceededException>(() => Read(file, new() { MaxFileBytes = 20 }));
        Read(file, new() { MaxTensors = 2, MaxHeaderBytes = 50 }).Dispose();
        Assert.Throws<OperationCanceledException>(() =>
            new OnnxContainer(MappedFile.FromMemory(file), InferenceLimits.Default, new CancellationToken(canceled: true))
        );
    }

    [Fact]
    public void The_parts_of_a_graph_are_counted()
    {
        byte[] empty = Bytes(1, []);
        InferenceLimits limits = new() { MaxMetadataItems = 3, MaxTensors = 2 };
        Read(Model(empty, empty, empty), limits).Dispose();
        Assert.Throws<InferenceLimitExceededException>(() => Read(Model(empty, empty, empty, empty), limits));
        Assert.Throws<InferenceLimitExceededException>(() => Read(Model(Node("Sum", "", ["", "", ""], "")), limits));
        Assert.Throws<InferenceLimitExceededException>(() =>
            Read(Model([.. Enumerable.Repeat(empty, InferenceLimits.Default.MaxMetadataItems + 1)]))
        );

        byte[][] steps = [.. Enumerable.Range(0, 3).Select(i => Weight($"steps{i}", I64, [1], new byte[8]))];
        Read(Model(steps[..2]), limits).Dispose();
        Assert.Throws<InferenceLimitExceededException>(() => Read(Model(steps), limits));
    }

    [Fact]
    public void A_long_name_is_refused_before_it_is_copied()
    {
        string name = new('n', 1 << 20);
        byte[] weight = Model(Weight(name, F32, [2, 3], Six));
        foreach (
            byte[] file in new[]
            {
                weight,
                Model(Node(name, "", [], "")),
                Model(Node("Constant", "", [], "", Bytes(1, new byte[1 << 20]))),
            }
        )
        {
            foreach (
                InferenceLimits limits in new InferenceLimits[]
                {
                    new() { MaxHeaderBytes = 1000 },
                    new() { MaxStringBytes = 1000 },
                }
            )
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                Assert.Throws<InferenceLimitExceededException>(() => Read(file, limits));
                Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
            }
        }

        using OnnxContainer container = Read(weight, new() { MaxStringBytes = name.Length });
        Assert.Equal([name], container.Weights.Keys);
    }

    private static string Throws<TException>(byte[] file)
        where TException : Exception => Assert.Throws<TException>(() => Read(file)).Message;

    private static OnnxContainer Read(byte[] file, InferenceLimits? limits = null) =>
        new(MappedFile.FromMemory(file), limits ?? InferenceLimits.Default, TestContext.Current.CancellationToken);
}
