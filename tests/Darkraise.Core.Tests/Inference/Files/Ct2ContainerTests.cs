using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.IO;
using static Darkraise.Tests.Inference.Files.Ct2File;

namespace Darkraise.Tests.Inference.Files;

public sealed class Ct2ContainerTests
{
    private static readonly byte[] Weight = Variable("a/weight", I8, [2, 3], Bytes(1, -2, 3, 127, 0, -127));
    private static readonly byte[] Scales = Variable("a/weight_scale", F32, [2], Floats(2, 254));

    [Fact]
    public void Reads_weights_with_their_scales_attributes_and_aliases()
    {
        byte[] file = Write(
            [
                Weight,
                Scales,
                Variable("bias", F32, [2], Floats(0.5f, -1)),
                Variable("half", F16, [1, 2], [0x00, 0x3C, 0x00, 0xC0]),
                Variable("brain", BF16, [1], [0x80, 0x3F]),
                Variable("heads", I16, [], [8, 0]),
                Variable("activation", I8, [], [0xFF]),
                Variable("scale", F32, [], Floats(22.627417f)),
                Variable("count", I32, [], [0, 0, 1, 0]),
            ],
            ("b/weight", "a/weight"),
            ("decoder/heads", "heads")
        );

        using Ct2Container container = Read(file);

        Assert.Equal(["a/weight", "b/weight", "bias", "brain", "half"], container.Weights.Keys.Order(StringComparer.Ordinal));
        WeightEntry weight = container.Weights["a/weight"];
        Assert.Equal(TensorType.I8Row, weight.Type);
        Assert.Equal([2, 3], weight.Shape);
        Assert.Equal(Bytes(1, -2, 3, 127, 0, -127), container.Slice(weight, 0, 6).ToArray());
        Assert.Equal(Bytes(127, 0, -127), container.Slice(weight, 3, 3).ToArray());
        Assert.Equal([2], weight.Scales!.Shape);
        Assert.Equal(Floats(2, 254), container.Slice(weight.Scales, 0, 8).ToArray());
        Assert.Equal(weight, container.Weights["b/weight"]);

        Assert.Equal(TensorType.F32, container.Weights["bias"].Type);
        Assert.Null(container.Weights["bias"].Scales);
        Assert.Equal((TensorType.F16, 4L), (container.Weights["half"].Type, container.Weights["half"].Length));
        Assert.Equal((TensorType.BF16, 2L), (container.Weights["brain"].Type, container.Weights["brain"].Length));

        Assert.Equal(
            [("activation", -1.0), ("count", 65536), ("decoder/heads", 8), ("heads", 8), ("scale", 22.627417f)],
            container.Attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value))
        );
    }

    [Fact]
    public void Scales_can_have_aliases_of_their_own()
    {
        using Ct2Container container = Read(
            Write(
                [Weight, Scales],
                ("b/weight_scale", "a/weight_scale"),
                ("b/weight", "a/weight"),
                ("c/weight", "b/weight"),
                ("c/weight_scale", "b/weight_scale")
            )
        );

        Assert.Equal(["a/weight", "b/weight", "c/weight"], container.Weights.Keys.Order(StringComparer.Ordinal));
        Assert.Same(container.Weights["a/weight"], container.Weights["c/weight"]);
    }

    [Fact]
    public void A_slice_stays_inside_its_weight()
    {
        using Ct2Container container = Read(Write([Weight, Scales]));
        WeightEntry weight = container.Weights["a/weight"];

        Assert.Equal(0, container.Slice(weight, 6, 0).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => container.Slice(weight, 0, 7).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => container.Slice(weight, 7, 0).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => container.Slice(weight, -1, 1).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => container.Slice(weight, 0, -1).Length);
    }

    [Fact]
    public void Another_format_is_refused_by_number_and_name()
    {
        byte[] empty = new byte[8];
        Refuses([.. Header(version: 5), .. empty], "binary version 5");
        Refuses([.. Header(specification: "WhisperSpec"), .. empty], "'WhisperSpec'");
        Refuses([.. Header(revision: 8), .. empty], "revision 8");
        Refuses(Write([Variable("x", 6, [1], [0])]), "unknown type 6");
        Refuses(Write([Variable("x", I16, [1], [0, 0])]), "I16 weights ('x')");
        Refuses(Write([Variable("x", I32, [1], [0, 0, 0, 0])]), "I32 weights ('x')");
        Refuses(Write([Weight, Scales, Variable("a/weight_zero", I8, [2], [0, 0])]), "zero point ('a/weight_zero')");
        Refuses(Write([Weight, Scales, Variable("a/weight_zero", I8, [], [0])]), "zero point ('a/weight_zero')");

        static void Refuses(byte[] file, string reason) => Assert.Contains(reason, Throws<UnsupportedFormatException>(file));
    }

    [Fact]
    public void A_damaged_file_is_malformed()
    {
        byte[] start = Header();
        Damaged([.. start, .. UInt32(uint.MaxValue)], "4294967295 variables");
        Damaged([.. start, .. UInt32(0), .. UInt32(uint.MaxValue)], "4294967295 aliases");
        Damaged([.. Write([Weight, Scales]), 0], "1 bytes are left over");

        Damaged([.. start, .. UInt32(1), 0, 0, .. new byte[20]], "empty or has no zero");
        Damaged([.. start, .. UInt32(1), 1, 0, 0, .. new byte[20]], "empty or has no zero");
        Damaged([.. start, .. UInt32(1), 2, 0, (byte)'a', (byte)'b', .. new byte[20]], "empty or has no zero");
        Damaged([.. start, .. UInt32(1), 2, 0, 0xFF, 0, .. new byte[20]], "not UTF-8");
        Damaged([.. start, .. UInt32(1), 0xFF, 0xFF, .. new byte[20]], "needs 65535 bytes");
        Damaged(Write([Weight, Scales, Weight]), "'a/weight' is there twice");

        Damaged(Write([Variable("x", F32, [1, 1, 1, 1, 1, 1, 1, 1, 1], Floats(1))]), "9 dimensions");
        Damaged(Write([Variable("x", F32, [0], [])]), "dimension of 0");
        Damaged(Write([Variable("x", F32, [0x80000000], Floats(1))]), "dimension of 2147483648");
        Damaged(Write([Variable("x", F32, [2], Floats(1))]), "4 bytes");
        Damaged(Write([Variable("x", F32, [1], Floats(1), bytes: 3)]), "3 bytes");
        Damaged(Write([Variable("x", I8, [65536, 65536, 65536, 65536], [])]), "0 bytes");
        Damaged(Write([Variable("x", F32, [1u << 30], Floats(1), bytes: 0)]), "0 bytes");
        Damaged(Write([Variable("x", F32, [1000], Floats(1), bytes: 4000)]), "needs 4000 bytes");

        Damaged(Write([Weight]), "not one scale for each of its 2 rows");
        Damaged(Write([Weight, Variable("a/weight_scale", F32, [], Floats(1))]), "not one scale");
        Damaged(Write([Weight, Variable("a/weight_scale", F32, [3], Floats(1, 1, 1))]), "not one scale");
        Damaged(Write([Weight, Variable("a/weight_scale", F16, [2], [0, 60, 0, 60])]), "not one scale");
        foreach (float scale in new[] { 0, -1, float.NaN, float.PositiveInfinity })
            Damaged(Write([Weight, Variable("a/weight_scale", F32, [2], Floats(1, scale))]), "not above zero");

        Damaged(Write([Weight, Scales], ("b", "c")), "'b' is an alias of 'c'");
        Damaged(Write([Weight, Scales], ("a/weight", "a/weight")), "'a/weight' is there twice");
        Damaged(Write([Weight, Scales], ("b", "a/weight"), ("b", "a/weight")), "'b' is there twice");

        (string, string) scales = ("b/weight_scale", "a/weight_scale");
        Damaged(Write([Weight, Scales], scales), "'b/weight_scale' is an alias of 'a/weight_scale', which are not the scales");
        Damaged(Write([Weight, Scales], ("b/weight", "a/weight"), scales, scales), "'b/weight_scale' is there twice");
        Damaged(
            Write([Weight, Scales], ("b/weight", "a/weight"), ("b/weight_scale", "c_scale")),
            "'c_scale', which is not there"
        );
        Damaged(
            Write(
                [Weight, Scales, Variable("b/weight", I8, [1, 1], Bytes(1)), Variable("b/weight_scale", F32, [1], Floats(1))],
                scales
            ),
            "'b/weight_scale' is there twice"
        );

        static void Damaged(byte[] file, string reason) => Assert.Contains(reason, Throws<MalformedFileException>(file));
    }

    [Fact]
    public void Every_cut_file_is_malformed()
    {
        byte[] file = Write([Weight, Scales, Variable("heads", I16, [], [8, 0])], ("b", "a/weight"));
        Read(file).Dispose();
        for (int length = 0; length < file.Length; length++)
            Throws<MalformedFileException>(file[..length]);
    }

    [Fact]
    public void A_limit_is_held_before_anything_is_read()
    {
        byte[] file = Write([Weight, Scales], ("b", "a/weight"), ("c", "a/weight"), ("d", "a/weight"));
        InferenceLimits limits = InferenceLimits.Default;

        Assert.Contains("allowed", Throws<InferenceLimitExceededException>(file, limits with { MaxFileBytes = file.Length - 1 }));
        Assert.Contains("2 variables", Throws<InferenceLimitExceededException>(file, limits with { MaxTensors = 1 }));
        Assert.Contains("3 aliases", Throws<InferenceLimitExceededException>(file, limits with { MaxTensors = 2 }));
        Assert.Contains("header", Throws<InferenceLimitExceededException>(file, limits with { MaxHeaderBytes = 60 }));
        Read(file, limits with { MaxFileBytes = file.Length, MaxTensors = 3 }).Dispose();
    }

    [Fact]
    public void Reading_can_be_cancelled()
    {
        using MappedFile file = MappedFile.FromMemory(Write([Weight, Scales]));

        Assert.Throws<OperationCanceledException>(() =>
            new Ct2Container(file, InferenceLimits.Default, new CancellationToken(true))
        );
    }

    [Fact]
    public void A_changed_byte_never_gives_another_failure()
    {
        byte[] file = Write([Weight, Scales, Variable("heads", I16, [], [8, 0])], ("b", "a/weight"));
        for (int i = 0; i < file.Length; i++)
        {
            foreach (byte change in new byte[] { 0x01, 0x7F, 0x80, 0xFF })
            {
                byte[] changed = [.. file];
                changed[i] ^= change;
                try
                {
                    using Ct2Container container = Read(changed);
                    foreach (WeightEntry weight in container.Weights.Values)
                        container.Slice(weight, 0, (int)weight.Length);
                }
                catch (FileFormatException) { }
            }
        }
    }

    private static Ct2Container Read(byte[] file, InferenceLimits? limits = null) =>
        new(MappedFile.FromMemory(file), limits ?? InferenceLimits.Default, TestContext.Current.CancellationToken);

    private static string Throws<T>(byte[] file, InferenceLimits? limits = null)
        where T : Exception => Assert.Throws<T>(() => Read(file, limits)).Message;
}
