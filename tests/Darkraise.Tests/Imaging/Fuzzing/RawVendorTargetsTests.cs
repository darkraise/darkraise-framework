using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Tests.Imaging.Formats.Raw;
using Darkraise.Tests.Imaging.Formats.Raw.Fujifilm;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The targets of the makers' raw files. A campaign starts from the cuts of conformance/raw-vendor-*, packed by
// tools/fuzz/raw_vendor_seeds.py; the stores hold no seed of their own.
public sealed class RawVendorTargetsTests(ITestOutputHelper output)
{
    // The parts of the corpus each target reads; "libraw" holds the later compressions of several makers.
    private static readonly Dictionary<string, (string Part, string? Extension)[]> s_parts = new()
    {
        ["raw-canon"] = [("canon", null)],
        ["raw-crx"] = [("crx", null), ("libraw", ".cr3")],
        ["raw-nikon-sony"] = [("nikon-sony", null), ("libraw", ".nef")],
        ["raw-fujifilm"] = [("fujifilm", null), ("libraw", ".raf")],
        ["raw-compact"] = [("compact", null), ("libraw", ".rw2"), ("libraw", ".orf")],
        ["raw-medium"] = [("medium", null), ("libraw", ".iiq")],
        ["raw-vc5"] = [("gopro", null)],
        ["raw-legacy"] = [("legacy", null)],
        ["raw-x3f"] = [("sigma", null)],
    };

    public static TheoryData<string, string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string, string>();
            foreach ((string target, (string Part, string? Extension)[] parts) in s_parts)
            {
                foreach ((string part, string? extension) in parts)
                {
                    foreach (
                        VendorCase item in VendorCase.Load(part).Where(item => extension is null || item.Extension == extension)
                    )
                        cases.Add(target, part, item.Id);
                }
            }

            return cases;
        }
    }

    [Fact]
    public void Every_target_is_registered_and_every_cut_is_a_seed_of_one()
    {
        Assert.Equal(s_parts.Keys, RawVendorTargets.All.Select(target => target.Id));
        Assert.All(RawVendorTargets.All, target => Assert.Same(target, FuzzTargets.Find(target.Id)));
        Assert.All(RawVendorTargets.All, target => Assert.False(target.SelfTest));
        Assert.Equal(
            VendorCorpusTests.Parts.Sum(part => VendorCase.Load(part.Data).Count),
            Cases.Select(row => (row.Data.Item2, row.Data.Item3)).Distinct().Count()
        );
    }

    [Fact]
    public void Run_takes_every_step()
    {
        byte[] file = new RafTestFile { Data = new byte[20_000] }
            .Entry(0x100, 100, 100)
            .Build();
        var steps = new List<string>();
        var context = new FuzzContext(CancellationToken.None);
        RawVendorTargets.RunHook = steps.Add;
        try
        {
            Target("raw-fujifilm").Run(file, context);
        }
        finally
        {
            RawVendorTargets.RunHook = null;
        }

        Assert.Equal(["facts", "previews", "picture"], steps);
        Assert.Null(context.Sink?.Violation);
        Assert.Equal([100], context.Sink!.RowsSeen);
    }

    // Another maker's file and damaged ranges end the run, or fail it as the decoder documents.
    [Theory]
    [InlineData("")]
    [InlineData("KEPT")]
    [InlineData("KEPT\u0010\0\0\0\u0001\0")]
    [InlineData("FUJIFILMCCD-RAW ")]
    public void Any_input_ends_well(string text)
    {
        byte[] input = [.. text.Select(letter => (byte)letter)];

        Assert.All(RawVendorTargets.All, target => Assert.Equal(FuzzKind.Pass, Evaluate(target, input).Kind));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_cut_passes_its_target(string target, string part, string id)
    {
        FuzzVerdict verdict = Evaluate(Target(target), Packed(part, id));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        if (LaterFolder.IsPresent && id != "canon-powershot-sx70-hs--one-plane")
            Assert.True(verdict.ExceptionType is null, $"{verdict.ExceptionType}: {verdict.Message}");
        output.WriteLine(
            $"{id}: MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}; {verdict.Elapsed.TotalMilliseconds:F0} ms"
        );
    }

    // libFuzzer's -timeout is 10 s and instrumentation about doubles the time, so a Release run stays under 4 s.
    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Category", "Timing")]
    public void A_cut_runs_within_the_bound(string target, string part, string id)
    {
        Assert.SkipWhen(
            typeof(RawDecodeException).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        byte[] input = Packed(part, id);
        Evaluate(Target(target), input);

        TimeSpan elapsed = Evaluate(Target(target), input).Elapsed;

        Assert.True(elapsed < TimeSpan.FromSeconds(4), $"{elapsed.TotalMilliseconds:F0} ms");
    }

    private static FuzzTarget Target(string id) => RawVendorTargets.All.Single(target => target.Id == id);

    private static byte[] Packed(string part, string id)
    {
        VendorCase item = VendorCase.Load(part).Single(item => item.Id == id);
        byte[] kept = File.ReadAllBytes(VerificationAssets.Path($"conformance/raw-vendor-{part}/{item.File}"));
        return RawVendorTargets.Pack(item.Length, item.Ranges, kept);
    }

    private static FuzzVerdict Evaluate(FuzzTarget target, byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(target, input, FuzzOracle.TheoryDeadline);
    }
}
