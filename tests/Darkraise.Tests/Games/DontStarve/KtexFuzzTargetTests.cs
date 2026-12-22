using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Games.DontStarve;

public sealed class KtexFuzzTargetTests
{
    private const string DecodeId = "games-ktex-decode";
    private const string FileId = "games-ktex-file";

    private static readonly string[] SeedNames = ["dxt1", "dxt3", "dxt5", "rgba", "chain", "rgb"];

    private static FuzzTarget Target(string id) => FuzzTargets.Find(id) ?? throw new InvalidOperationException($"no target {id}");

    private static IReadOnlyList<(string Name, byte[] Bytes)> Seeds(string id) =>
        id == DecodeId ? KtexDecodeTarget.Seeds() : KtexFileTarget.Seeds();

    private static DecodeLimits Limits(string id) => id == DecodeId ? KtexDecodeTarget.Limits : KtexFileTarget.Limits;

    private static byte[] Texture(int format, int width, int height, int size)
    {
        var bytes = new byte[18 + size];
        "KTEX"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), ((uint)format << 4) | (1u << 13));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), (ushort)height);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(14), (uint)size);
        for (int i = 0; i < size; i++)
            bytes[18 + i] = (byte)(i * 31 % 251);
        return bytes;
    }

    private static FuzzVerdict Evaluate(string id, byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(Target(id), input, FuzzOracle.TheoryDeadline);
    }

    [Theory]
    [InlineData(DecodeId)]
    [InlineData(FileId)]
    public void Targets_are_registered(string id)
    {
        FuzzTarget? target = FuzzTargets.Find(id);

        Assert.NotNull(target);
        Assert.Equal(new FuzzBudgets(0, 0, 0, 67_108_864), target.Budgets);
        Assert.Null(target.Expected);
        Assert.Null(target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Equal(["Darkraise.Games.DontStarve"], target.InstrumentPrefixes);
        Assert.Equal(1_048_576, id == DecodeId ? KtexDecodeTarget.MaxInputBytes : KtexFileTarget.MaxInputBytes);
        DecodeLimits limits = Limits(id);
        Assert.Equal(4_096, limits.MaxWidth);
        Assert.Equal(4_096, limits.MaxHeight);
        Assert.Equal(4_194_304, limits.MaxPixels);
    }

    [Theory]
    [InlineData(DecodeId)]
    [InlineData(FileId)]
    public void Peak_input_passes_within_budget(string id)
    {
        byte[] input = Texture(0, 2000, 2000, 1_000_001);
        Assert.Equal(1_000_019, input.Length);

        FuzzVerdict verdict = Evaluate(id, input);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.Null(verdict.ExceptionType);
        Assert.Equal(0, verdict.BufferBytes);
        Assert.Equal(0, verdict.MaxRequestBytes);
        Assert.InRange(verdict.HeapBytes, 16_000_000, 67_108_864);
    }

    [Theory]
    [InlineData(DecodeId)]
    [InlineData(FileId)]
    public void Malformed_inputs_pass(string id)
    {
        byte[] seed = Seeds(id)[0].Bytes;
        byte[] inverted = [.. seed];
        inverted[^1] ^= 0xFF;
        (string Name, byte[] Bytes)[] inputs =
        [
            ("empty", []),
            ("ten bytes of a seed", seed[..10]),
            ("last byte inverted", inverted),
            ("over MaxWidth", Texture(0, 4100, 8, 16_400)),
            ("over the input ceiling", new byte[1_048_577]),
            ("format 3", Texture(3, 8, 8, 256)),
        ];

        foreach (var (name, bytes) in inputs)
        {
            FuzzVerdict verdict = Evaluate(id, bytes);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}: {verdict.Kind}: {verdict.Message}");
        }
    }

    [Theory]
    [InlineData(DecodeId)]
    [InlineData(FileId)]
    public void Seeds_pass_without_an_exception(string id)
    {
        var seeds = Seeds(id);
        Assert.Equal(SeedNames, seeds.Select(seed => seed.Name));

        foreach (var (name, bytes) in seeds)
        {
            Assert.True(KtexDecoder.TryDecode(bytes, out _, Limits(id)), name);
            FuzzVerdict verdict = Evaluate(id, bytes);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}: {verdict.Kind}: {verdict.Message}");
            Assert.Null(verdict.ExceptionType);
        }
    }
}
