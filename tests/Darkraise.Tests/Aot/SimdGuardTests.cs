using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Darkraise.AotTests;
using Darkraise.AotTests.Modules;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Tests.Aot;

public sealed class SimdGuardTests
{
    // The AV1 transform lanes: the generic kernels call them through ITransformLane's static abstract members, which
    // the IL call graph does not follow to the lane type, so no check can list them as helpers.
    private static readonly string[] AvifLaneMembers =
    [
        "AddTo",
        "Clamp",
        "Dot4RoundShift",
        "HalfBtf",
        "Load",
        "MulRoundShift",
        "Reverse",
        "RoundShift",
        "Shift",
        "Store",
        "Turn",
        "op_Addition",
        "op_Multiply",
        "op_Subtraction",
        "op_UnaryNegation",
    ];

    // The JPEG XL kernels' lanes, reached the same way.
    private static readonly string[] JxlLaneMembers =
    [
        "Abs",
        "CopySign",
        "Floor",
        "IfLess",
        "IfLessOrEqual",
        "Load",
        "LoadIntegers",
        "Mantissa",
        "Max",
        "Min",
        "MulAdd",
        "PowerOfTwo",
        "Splat",
        "Sqrt",
        "Store",
        "op_Addition",
        "op_Division",
        "op_Multiply",
        "op_Subtraction",
    ];

    // The demosaic lanes, reached the same way.
    private static readonly string[] RawLaneMembers =
    [
        .. new[]
        {
            "Abs",
            "Less",
            "LessOrEqual",
            "Load",
            "Lookup",
            "Max",
            "Min",
            "Select",
            "Splat",
            "Store",
            "ToFloat",
            "op_Addition",
            "op_BitwiseAnd",
            "op_LeftShift",
            "op_Multiply",
            "op_RightShift",
            "op_Subtraction",
        }.Select(member => $"IntLane{{0}}.{member}"),
        .. new[]
        {
            "Less",
            "LessOrEqual",
            "Load",
            "Min",
            "Splat",
            "Store",
            "Truncate",
            "op_Addition",
            "op_Division",
            "op_Multiply",
            "op_Subtraction",
        }.Select(member => $"FloatLane{{0}}.{member}"),
    ];

    // The JPEG XL encoder's code over JxlFloat8, by member of its type.
    private static readonly string[] JxlEightLaneMembers =
    [
        .. JxlLaneMembers.Append("Sum").Append("get_Value").Select(m => $"JxlFloat8.{m}"),
        "JxlAcQuantizer.Levels",
        "JxlAnsEncoder.FastLog2f",
        "JxlHistogram.Distance",
        "JxlHistogram.Lanes",
        "JxlHistogram.UpdateEntropy",
        "JxlQuantWeights.FastPowf",
        "JxlStrategySearch.QuantNorm",
        "JxlStrategySearch.Quantise",
        "JxlTreeLearner.Bits",
        "JxlTreeLearner.EstimateBits",
        "JxlTreeLearner.Move",
        "JxlTreeLearner.Sum",
        "JxlXybConverter.BiasedCubeRoot",
    ];

    // The lanes of VP9's transforms, reached the same way.
    private static readonly string[] Vp9LaneMembers =
    [
        "Add",
        "Load",
        "Mix",
        "Store",
        "Transpose",
        "op_Addition",
        "op_Subtraction",
        "op_UnaryNegation",
    ];

    private const string Vp9Lane = "a lane of VP9's transforms; simd Vp9Transforms.Add runs them at every width",
        Vp9Wide = "16 samples of VP9 at a time with Avx2; Arm takes 8, which simd Vp9Motion.Filter compares";

    // The video encoders' code that takes 256 bits.
    private static readonly string[] VideoEncoderMembers =
    [
        "Av1ForwardTransforms.Flat",
        "Av1ForwardTransforms.Load",
        "Av1ForwardTransforms.Upright",
        "H264Quantiser.TurnLarge",
        "SampleMatch.Differences",
        "SampleMatch.Squares",
        "SampleMatch.Subtract",
        "Vp9ForwardTransforms.Multiply",
        "Vp9ForwardTransforms.MultiplyOdd",
        "Vp9ForwardTransforms.Ones",
        "Vp9ForwardTransforms.Pass",
        "Vp9ForwardTransforms.Transform",
        "Vp9ForwardTransforms.Transpose",
        "Vp9ForwardTransforms.Twos",
        "Vp9Quantiser.Divide",
    ];

    private const string VideoEncoderLanes =
        "the video encoders always take 256 bits, so that a video is the same everywhere; the runtime splits a vector where the "
        + "processor has none, and the simd checks compare each with plain code";

    private const string JxlEightLanes =
        "the JPEG XL encoder always sums and rounds in eight lanes, the order of libjxl's AVX2 build, because its choices and "
        + "so its files must be libjxl's; the runtime splits a vector where the processor has none of 256 bits, and the "
        + "check app's jpegxl.encode checks pin the files' hashes at every width";

    private static readonly Dictionary<string, string> Allowlist = new Dictionary<string, string>
    {
        ["ColorRows.Gather"] = "the 256-bit Avx2 gather has no Arm counterpart; arm64 runs the element-wise fallback",
        ["Vp9Quantiser.Divide"] = VideoEncoderLanes,
    }
        .Concat(
            AvifLaneMembers
                .SelectMany(m => new[] { $"Vector128Lane.{m}", $"Vector256Lane.{m}" })
                .Select(key =>
                    KeyValuePair.Create(
                        key,
                        "an AV1 transform lane; simd ForwardTransform.Apply and InverseTransform.AddTo run it at every width"
                    )
                )
        )
        .Concat(
            JxlLaneMembers
                .SelectMany(m => new[] { $"JxlLane128.{m}", $"JxlLane256.{m}" })
                .Select(key =>
                    KeyValuePair.Create(
                        key,
                        "a JPEG XL lane; the simd checks of SimdChecks.JpegXl run every kernel at every width"
                    )
                )
        )
        .Concat(
            RawLaneMembers
                .SelectMany(m => new[] { m.Replace("{0}", "4"), m.Replace("{0}", "8") })
                .Select(key =>
                    KeyValuePair.Create(key, "a demosaic lane; the simd checks of RawDemosaic run every method at every width")
                )
        )
        .Concat(JxlEightLaneMembers.Select(key => KeyValuePair.Create(key, JxlEightLanes)))
        .Concat(
            Vp9LaneMembers
                .SelectMany(m => new[] { $"Vp9Four`1.{m}", $"Vp9Eight`1.{m}" })
                .Append("Vp9Four`1.Zip")
                .Append("Vp9Eight`1.Quarter")
                .Select(key => KeyValuePair.Create(key, Vp9Lane))
        )
        .Concat(
            new[] { "Vp9Motion.AddWide", "Vp9Motion.Filter", "Vp9Motion.FilterWide" }.Select(key =>
                KeyValuePair.Create(key, Vp9Wide)
            )
        )
        .Append(
            KeyValuePair.Create(
                "SimdOps.NarrowHalves",
                "Arm takes two halves with Vector128; simd MotionSimd.Filter runs it at every width"
            )
        )
        .ToDictionary();

    // 256-bit helpers whose 128-bit twin carries another name than an overload or a V128 suffix.
    private static readonly Dictionary<string, string> NamedTwins = new Dictionary<string, string>
    {
        ["ColorRows.Load"] = "ColorRows.Load128",
        ["NoiseReduction.Load"] = "NoiseReduction.Load128",
        ["SpatialKernels.Load"] = "SpatialKernels.Load128",
        ["JpegColor.Load256"] = "JpegColor.Load128",
        ["JpegColor.Pair256"] = "JpegColor.Pair128",
        ["JxlDct.Transpose8x8"] = "JxlDct.Transpose4x4",
        ["JpegColor.Store256"] = "JpegColor.Store128",
        ["JpegColor.Widen256"] = "JpegColor.Widen128",
        ["JpegResample.ColumnSums256"] = "JpegResample.ColumnSums128",
        ["JpegResample.PairSums256"] = "JpegResample.PairSums128",
        ["PixelConverter.Narrow256"] = "PixelConverter.Narrow128",
        ["PixelConverter.Widen256"] = "PixelConverter.Widen128",
        ["PyramidMath.Downsample8Bgra"] = "PyramidMath.Downsample8Bgra128",
        ["YCbCrMatrix.Vector256Path"] = "YCbCrMatrix.Vector128Path",
        ["Vp9Motion.AddWide"] = "Vp9Motion.Add",
        ["Vp9Eight`1.Quarter"] = "Vp9Four`1.Zip",
    }
        .Concat(Vp9LaneMembers.Select(m => KeyValuePair.Create($"Vp9Eight`1.{m}", $"Vp9Four`1.{m}")))
        .Concat(AvifLaneMembers.Select(m => KeyValuePair.Create($"Vector256Lane.{m}", $"Vector128Lane.{m}")))
        .Concat(JxlLaneMembers.Select(m => KeyValuePair.Create($"JxlLane256.{m}", $"JxlLane128.{m}")))
        .Concat(RawLaneMembers.Select(m => KeyValuePair.Create(m.Replace("{0}", "8"), m.Replace("{0}", "4"))))
        .ToDictionary();

    private static readonly Dictionary<string, string> TwinAllowlist = NamedTwins
        .Select(pair => KeyValuePair.Create(pair.Key, $"its 128-bit twin is {pair.Value}"))
        .Concat(JxlEightLaneMembers.Select(key => KeyValuePair.Create(key, JxlEightLanes)))
        .Concat(VideoEncoderMembers.Select(key => KeyValuePair.Create(key, VideoEncoderLanes)))
        .ToDictionary();

    private static readonly Dictionary<string, IReadOnlyList<string>> NoHelpers = new();

    private static Type[] Core => typeof(SimdSupport).Assembly.GetTypes();

    [Fact]
    public void Every_kernel_has_an_arm_path_two_widths_and_a_check()
    {
        IReadOnlyList<SimdUse> uses = SimdGuard.Inventory(Core);
        IReadOnlySet<string> @checked = SimdGuard.Checked(CheckRegistry.All.Select(c => c.Name), SimdChecks.Helpers);

        IReadOnlyList<string> problems = SimdGuard.Problems(uses, @checked, Allowlist);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        IReadOnlyList<string> unreached = SimdGuard.UnreachedHelpers(SimdChecks.Helpers, SimdGuard.CallGraph(Core));
        Assert.True(unreached.Count == 0, string.Join("\n", unreached));
        Assert.Contains(uses, u => u.Key == "JpegIdct.Islow8x8V128");
        Assert.Contains(uses, u => u.Key == "CompositeKernels.OverNormal8");
        Assert.Contains(uses, u => u.Key == "SpatialKernels.B3Smooth");
        Assert.Contains(uses, u => u.Key == "JxlYCbCrStage.Convert" && u.Above128 && u.Has128);
    }

    [Fact]
    public void Each_kind_of_gap_is_named()
    {
        Assert.Equal(
            ["WideOnly: references a vector above 128 bits but no Vector128<T>"],
            SimdGuard.Problems(SimdGuard.Inventory([typeof(WideOnly)]), Checked("simd WideOnly.Twice"), Allowlist)
        );
        Assert.Equal(
            ["X86Only.Add: calls an x86 intrinsic and no Arm intrinsic"],
            SimdGuard.Problems(SimdGuard.Inventory([typeof(X86Only)]), Checked("simd X86Only.Add"), Allowlist)
        );
        Assert.Equal(
            ["Unchecked.Run: no SIMD check names this method"],
            SimdGuard.Problems(SimdGuard.Inventory([typeof(Unchecked)]), Checked(), Allowlist)
        );
        Assert.Equal(
            ["Holder: references a vector above 128 bits but no Vector128<T>", "Holder.Run: no SIMD check names this method"],
            SimdGuard.Problems(SimdGuard.Inventory(Nested(typeof(Holder))), Checked(), Allowlist)
        );
        Assert.Empty(
            SimdGuard.Problems(
                SimdGuard.Inventory([typeof(X86Only)]),
                Checked(),
                new Dictionary<string, string> { ["X86Only.Add"] = "r" }
            )
        );

        Assert.Equal(
            ["LaneOnly: references a vector above 128 bits but no Vector128<T>", "LaneOnly.Run: no SIMD check names this method"],
            SimdGuard.Problems(SimdGuard.Inventory([typeof(LaneOnly)]), Checked(), Allowlist)
        );

        Assert.Equal(
            ["X86Alone.AddV512: calls an x86 intrinsic and no Arm intrinsic"],
            SimdGuard.Problems(SimdGuard.Inventory([typeof(X86Alone)]), Checked("simd X86Alone.Add"), Allowlist)
        );
        Assert.Empty(SimdGuard.Problems(SimdGuard.Inventory([typeof(ThreeWidths)]), Checked("simd ThreeWidths.Add"), Allowlist));

        IReadOnlySet<string> wide = Checked("simd Wide.Run");
        Assert.Contains("Wide.RunV128", wide);
        Assert.Contains("Wide.RunScalar", wide);
        Assert.Empty(SimdGuard.Problems(SimdGuard.Inventory([typeof(Wide)]), wide, Allowlist));

        Func<string, IReadOnlySet<string>> graph = name =>
            name == "Holder.Run" ? new HashSet<string> { "Holder.Load" } : new HashSet<string>();
        Assert.Equal(
            ["Holder.Stray: listed under simd Holder.Run but not reached from Holder.Run"],
            SimdGuard.UnreachedHelpers(Helpers("simd Holder.Run", "Holder.Stray"), graph)
        );
        Assert.Empty(SimdGuard.UnreachedHelpers(Helpers("simd Holder.Run", "Holder.Load"), graph));
    }

    [Fact]
    public void Only_the_probes_read_the_acceleration_flags()
    {
        // The Remote module's kernels have a probe of their own, because its layer table keeps SimdSupport out of their reach,
        // and those of the Inference module, because only they have a width of 512 bits.
        string[] probes = ["CpuFeatures", "KernelAcceleration", "SimdSupport"];
        Assert.Empty(SimdGuard.FlagReaders(Core).Except(probes));
        Assert.Equal(["FlagReader", "WideFlagReader"], SimdGuard.FlagReaders([typeof(FlagReader), typeof(WideFlagReader)]));
    }

    [Fact]
    public void Every_wide_method_has_a_narrow_twin()
    {
        IReadOnlyList<SimdUse> uses = SimdGuard.Inventory(Core);
        IReadOnlyList<string> missing = SimdGuard.MissingNarrowTwins(uses, TwinAllowlist);
        Assert.True(missing.Count == 0, string.Join("\n", missing));
        Assert.All(NamedTwins.Values, twin => Assert.Contains(uses, u => u.Key == twin && u.Has128 && !u.Above128));

        Assert.Equal(
            ["WideAlone.Run: references a vector above 128 bits but has no Vector128<T> twin"],
            SimdGuard.MissingNarrowTwins(SimdGuard.Inventory([typeof(WideAlone)]), TwinAllowlist)
        );
        Assert.Empty(SimdGuard.MissingNarrowTwins(SimdGuard.Inventory([typeof(Wide)]), TwinAllowlist));
        Assert.Equal(
            ["X86Alone.AddV512: references a vector above 128 bits but has no Vector128<T> twin"],
            SimdGuard.MissingNarrowTwins(SimdGuard.Inventory([typeof(X86Alone)]), TwinAllowlist)
        );
        Assert.Empty(SimdGuard.MissingNarrowTwins(SimdGuard.Inventory([typeof(ThreeWidths)]), TwinAllowlist));
    }

    private static IReadOnlySet<string> Checked(params string[] checks) => SimdGuard.Checked(checks, NoHelpers);

    private static Dictionary<string, IReadOnlyList<string>> Helpers(string check, string helper) => new() { [check] = [helper] };

    private static Type[] Nested(Type type) => [type, .. type.GetNestedTypes(System.Reflection.BindingFlags.NonPublic)];
}

internal static class WideOnly
{
    internal static Vector256<float> Twice(Vector256<float> v) => v + v;
}

internal static class X86Only
{
    internal static Vector128<float> Add(Vector128<float> a, Vector128<float> b) => Sse41.Add(a, b);
}

// A dispatcher that names only a JPEG XL lane, as one that instantiates a generic kernel with it does.
internal static class LaneOnly
{
    internal static Darkraise.Imaging.Codecs.JpegXl.Simd.JxlLane256 Run(Darkraise.Imaging.Codecs.JpegXl.Simd.JxlLane256 v) => v;
}

internal static class Unchecked
{
    internal static Vector128<float> Run(Vector128<float> v) => v;
}

internal static class Holder
{
    internal static float Run(float x)
    {
        Func<float, float> f = v => Vector256.Create(v).GetElement(1);
        return f(x);
    }

    internal static float Load(float x) => x;

    internal static float Stray(float x) => x;
}

internal static class Wide
{
    internal static Vector256<float> Run(Vector256<float> v) => v;

    internal static Vector128<float> Run(Vector128<float> v) => v;

    internal static Vector256<float> RunV256(Vector256<float> v) => v;

    internal static Vector128<float> RunV128(Vector128<float> v) => v;

    internal static float RunScalar(float v) => v;
}

internal static class WideAlone
{
    internal static Vector256<float> Run(Vector256<float> v) => v;
}

// A kernel of 512 bits without the narrower form that Arm would run.
internal static class X86Alone
{
    internal static Vector512<int> AddV512(Vector512<int> a, Vector512<int> b) => Avx512F.Add(a, b);

    internal static Vector128<int> Add(Vector128<int> a, Vector128<int> b) => a + b;
}

internal static class ThreeWidths
{
    internal static Vector512<int> AddV512(Vector512<int> a, Vector512<int> b) => Avx512F.Add(a, b);

    internal static Vector256<int> AddV256(Vector256<int> a, Vector256<int> b) => Avx2.Add(a, b);

    internal static Vector128<int> AddV128(Vector128<int> a, Vector128<int> b) => a + b;
}

internal static class FlagReader
{
    internal static bool Fast() => Vector256.IsHardwareAccelerated;
}

internal static class WideFlagReader
{
    internal static bool Fast() => Vector512.IsHardwareAccelerated;
}
