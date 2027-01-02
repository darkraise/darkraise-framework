using Darkraise.AotTests;
using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Aot;

public sealed class SimdHarnessTests
{
    private delegate void FakeKernel(SimdWidth width, Guarded<float> source, Guarded<float> destination);

    private static readonly float NaN = BitConverter.UInt32BitsToSingle(0x7FC00000);
    private static readonly float OtherNaN = BitConverter.UInt32BitsToSingle(0x7FC12345);

    [Fact]
    public void A_differing_lane_is_reported()
    {
        (int exit, string output) = RunFake(
            (width, source, destination) =>
            {
                source.Body.CopyTo(destination.Body);
                if (width == SimdWidth.V128)
                    destination.Body[37] = BitConverter.Int32BitsToSingle(
                        BitConverter.SingleToInt32Bits(destination.Body[37]) + 1
                    );
            }
        );

        Assert.Equal(1, exit);
        Assert.Contains(
            "\n  fake: V128 differs from Scalar at element 37: 0x3F800000 / 0x3F800001\n",
            output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void A_write_past_the_destination_is_reported()
    {
        foreach (int delta in new[] { 0, -1 })
        {
            (int exit, string output) = RunFake(
                (width, source, destination) =>
                {
                    source.Body.CopyTo(destination.Body);
                    if (width == SimdWidth.V256)
                        destination.Array[delta == 0 ? destination.Offset + destination.Body.Length : destination.Offset - 1] =
                            0f;
                }
            );

            Assert.Equal(1, exit);
            Assert.Contains("\n  fake: V256 wrote outside its destination\n", output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_changed_source_is_reported()
    {
        (int exit, string output) = RunFake(
            (width, source, destination) =>
            {
                source.Body.CopyTo(destination.Body);
                if (width == SimdWidth.V128)
                    source.Body[3] = 2f;
            }
        );

        Assert.Equal(1, exit);
        Assert.Contains("\n  fake: V128 changed its source\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public void The_nan_rule_relaxes_only_mixed_float_runs()
    {
        Assert.Equal(NaNRule.BitExact, SimdHarness.RuleFor([1f, NaN], moveOrSelect: false));
        Assert.Equal(NaNRule.BitExact, SimdHarness.RuleFor([1f, 2f], moveOrSelect: false));
        Assert.Equal(NaNRule.BitExact, SimdHarness.RuleFor([NaN, OtherNaN], moveOrSelect: true));
        Assert.Equal(NaNRule.NaNWhereScalarIsNaN, SimdHarness.RuleFor([NaN, OtherNaN], moveOrSelect: false));
        Assert.Equal(NaNRule.NaNWhereScalarIsNaN, SimdHarness.RuleFor([NaN, float.PositiveInfinity], moveOrSelect: false));

        Assert.True(Agrees([NaN], [OtherNaN], NaNRule.NaNWhereScalarIsNaN));
        Assert.False(Agrees([1f], [BitConverter.UInt32BitsToSingle(0x3F800001)], NaNRule.NaNWhereScalarIsNaN));
        Assert.False(Agrees([NaN], [OtherNaN], NaNRule.BitExact));
    }

    [Fact]
    public void A_tolerance_is_relative_down_to_its_floor()
    {
        Assert.True(AgreesWithin([1000f, 0f, NaN], [1000.9f, 0f, OtherNaN], 1e-3f));
        Assert.False(AgreesWithin([1000f], [1001.1f], 1e-3f));
        Assert.False(AgreesWithin([0.001f], [0.0011f], 1e-3f));
        Assert.True(AgreesWithin([0.001f], [0.0011f], 1e-3f, floor: 1f));
        Assert.False(AgreesWithin([1f], [NaN], 1f));
        Assert.False(AgreesWithin([float.MaxValue], [float.PositiveInfinity], 1f));
        Assert.False(AgreesWithin([float.PositiveInfinity], [float.MaxValue], 1f));
        Assert.False(AgreesWithin([1f, 2f], [1f], 1f));
    }

    [Fact]
    public void The_inputs_hold_the_edge_values_and_repeat_per_seed()
    {
        uint[] mixedEdges =
        [
            0x00000000,
            0x80000000,
            0x7F800000,
            0xFF800000,
            0x7FC00000,
            0x7FC12345,
            0x00000001,
            0x7F7FFFFF,
            0xFF7FFFFF,
        ];

        uint[] mixed = Bits(SimdHarness.Floats(new Random(1), 10_000, mixed: true));
        foreach (uint edge in mixedEdges)
            Assert.Contains(edge, mixed);

        float[] plain = SimdHarness.Floats(new Random(1), 10_000, mixed: false);
        Assert.DoesNotContain(plain, float.IsInfinity);
        Assert.All(plain.Where(float.IsNaN), v => Assert.Equal(0x7FC00000u, BitConverter.SingleToUInt32Bits(v)));
        Assert.Contains(0x7FC00000u, Bits(plain));

        Assert.Equal(Bits(SimdHarness.Floats(new Random(1), 10_000, mixed: true)), mixed);
        Assert.Equal([0x00000000u, 0x80000000u], Bits(SimdHarness.Floats(new Random(1), 2, mixed: true)));
        Assert.Empty(SimdHarness.Floats(new Random(1), 0, mixed: false));
        Assert.Equal(mixedEdges, Bits(SimdHarness.Floats(new Random(1), 9, mixed: true)));

        short[] integers = SimdHarness.Integers<short>(new Random(1), 100);
        Assert.Contains(short.MinValue, integers);
        Assert.Contains(short.MaxValue, integers);
        Assert.Contains((short)0, integers);

        Assert.Equal(Enumerable.Range(0, 18), SimdHarness.Lengths(8));
    }

    [Fact]
    public void Guards_surround_the_body()
    {
        Guarded<float> guarded = Guarded<float>.Copy([1f, 2f, 3f]);
        Assert.Equal([1f, 2f, 3f], guarded.Body.ToArray());
        Assert.True(guarded.Offset * 4 >= 64);
        Assert.True((guarded.Array.Length - guarded.Offset - 3) * 4 >= 64);
        Assert.True(guarded.GuardsIntact);
        foreach (float guard in guarded.Array[..guarded.Offset].Concat(guarded.Array[(guarded.Offset + 3)..]))
            Assert.Equal(0xA5A5A5A5u, BitConverter.SingleToUInt32Bits(guard));

        foreach (int index in new[] { guarded.Offset - 1, guarded.Offset + 3 })
        {
            Guarded<float> written = Guarded<float>.Copy([1f, 2f, 3f]);
            written.Array[index] = 0f;
            Assert.False(written.GuardsIntact);
        }

        Assert.Equal(new byte[5], Guarded<byte>.Zeroed(5).Body.ToArray());

        Guarded<float> trailing = Guarded<float>.Trailing([1f]);
        Assert.Equal(0, trailing.Offset);
        Assert.True((trailing.Array.Length - 1) * 4 >= 64);
    }

    private static (int Exit, string Output) RunFake(FakeKernel kernel)
    {
        Check check = new(
            "Fake",
            "simd fake",
            c =>
            {
                float[] input = new float[64];
                input[37] = 1f;
                Dictionary<SimdWidth, float[]> results = [];
                foreach (SimdWidth width in SimdHarness.Widths)
                {
                    Guarded<float> source = Guarded<float>.Copy(input);
                    Guarded<float> destination = Guarded<float>.Zeroed(input.Length);
                    kernel(width, source, destination);
                    SimdHarness.Intact(c, "fake", width, destination);
                    SimdHarness.Unchanged(c, "fake", width, source, input);
                    results[width] = destination.Body.ToArray();
                }

                foreach (SimdWidth width in new[] { SimdWidth.V128, SimdWidth.V256 })
                    SimdHarness.Agree<float>(c, "fake", width, results[SimdWidth.Scalar], results[width], NaNRule.BitExact);
            }
        );
        using StringWriter output = new();
        using StringWriter error = new();
        int exit = CheckHost.Run([], [check], Platform.Current(), output, error, () => DateTimeOffset.UtcNow);
        return (exit, output.ToString());
    }

    private static bool Agrees(float[] scalar, float[] other, NaNRule rule)
    {
        using CheckContext context = new();
        try
        {
            SimdHarness.Agree<float>(context, "x", SimdWidth.V128, scalar, other, rule);
            return true;
        }
        catch (CheckFailedException)
        {
            return false;
        }
    }

    private static bool AgreesWithin(float[] scalar, float[] other, float relative, float floor = 0)
    {
        using CheckContext context = new();
        try
        {
            SimdHarness.AgreeWithin(context, "x", SimdWidth.V128, scalar, other, relative, floor);
            return true;
        }
        catch (CheckFailedException)
        {
            return false;
        }
    }

    private static uint[] Bits(float[] values) => [.. values.Select(BitConverter.SingleToUInt32Bits)];
}
