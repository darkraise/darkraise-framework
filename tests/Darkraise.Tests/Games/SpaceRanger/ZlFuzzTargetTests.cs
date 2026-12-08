using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ZlFuzzTargetTests
{
    private const string UnpackId = "games-zl-unpack";
    private const string Zl01Id = "games-zl01";
    private const string ChunksId = "games-zl-chunks";

    private const int PeakBytes = 33_554_432;

    private static FuzzTarget Target(string id) => FuzzTargets.Find(id) ?? throw new InvalidOperationException($"no target {id}");

    private static IReadOnlyList<(string Name, byte[] Bytes)> Seeds(string id) =>
        id switch
        {
            UnpackId => ZlUnpackTarget.Seeds(),
            Zl01Id => Zl01Target.Seeds(),
            _ => ZlChunksTarget.Seeds(),
        };

    private static string[] SeedNames(string id) =>
        id switch
        {
            UnpackId => ["zl01", "zl02"],
            Zl01Id => ["zl01"],
            _ => ["three-chunks"],
        };

    private static DecodeLimits Limits(string id) =>
        id switch
        {
            UnpackId => ZlUnpackTarget.Limits,
            Zl01Id => Zl01Target.Limits,
            _ => ZlChunksTarget.Limits,
        };

    private static int MaxInputBytes(string id) =>
        id switch
        {
            UnpackId => ZlUnpackTarget.MaxInputBytes,
            Zl01Id => Zl01Target.MaxInputBytes,
            _ => ZlChunksTarget.MaxInputBytes,
        };

    private static int DeclaredSizeOffset(string id) => id == ChunksId ? 1 : 4;

    private static byte[] ChunkPrefixed(int expectedSize, byte[] chunks)
    {
        var bytes = new byte[5 + chunks.Length];
        bytes[0] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(1), expectedSize);
        chunks.CopyTo(bytes, 5);
        return bytes;
    }

    private static byte[] PeakInput(string id)
    {
        var zeros = new byte[PeakBytes];
        return id switch
        {
            UnpackId => Zlib.PackZL01(zeros),
            Zl01Id => Zl01Stream.Compress(zeros),
            _ => ChunkPrefixed(PeakBytes, ZlibChunkStream.Compress(zeros, chunkSize: 1_048_576)),
        };
    }

    private static FuzzVerdict Evaluate(string id, byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(Target(id), input, FuzzOracle.TheoryDeadline);
    }

    [Theory]
    [InlineData(UnpackId)]
    [InlineData(Zl01Id)]
    [InlineData(ChunksId)]
    public void Targets_are_registered(string id)
    {
        FuzzTarget? target = FuzzTargets.Find(id);

        Assert.NotNull(target);
        Assert.Equal(new FuzzBudgets(0, 0, 0, 67_108_864), target.Budgets);
        Assert.Null(target.Expected);
        Assert.Null(target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Equal(["Darkraise.Games.SpaceRanger", "Darkraise.Helpers.InflateBuffer"], target.InstrumentPrefixes);
        Assert.Equal(1_048_576, MaxInputBytes(id));
        Assert.Equal(33_554_432, Limits(id).MaxDecompressedBytes);
    }

    [Theory]
    [InlineData(UnpackId)]
    [InlineData(Zl01Id)]
    [InlineData(ChunksId)]
    public void Peak_input_passes_within_budget(string id)
    {
        byte[] input = PeakInput(id);
        Assert.InRange(input.Length, 1, 1_048_575);

        FuzzVerdict verdict = Evaluate(id, input);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.Null(verdict.ExceptionType);
        Assert.Equal(0, verdict.BufferBytes);
        Assert.Equal(0, verdict.MaxRequestBytes);
        Assert.InRange(verdict.HeapBytes, 33_554_432, 67_108_864);
    }

    [Theory]
    [InlineData(UnpackId)]
    [InlineData(Zl01Id)]
    [InlineData(ChunksId)]
    public void Malformed_inputs_pass(string id)
    {
        byte[] seed = Seeds(id)[0].Bytes;
        byte[] inverted = [.. seed];
        inverted[^1] ^= 0xFF;
        byte[] overLimit = [.. seed];
        BinaryPrimitives.WriteInt32LittleEndian(overLimit.AsSpan(DeclaredSizeOffset(id)), 33_554_433);
        List<(string Name, byte[] Bytes)> inputs =
        [
            ("empty", []),
            ("six bytes of a seed", seed[..6]),
            ("last byte inverted", inverted),
            ("declared size over the limit", overLimit),
            ("over the input ceiling", new byte[1_048_577]),
        ];
        if (id == ChunksId)
            inputs.Add(("four bytes", seed[..4]));

        foreach (var (name, bytes) in inputs)
        {
            FuzzVerdict verdict = Evaluate(id, bytes);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}: {verdict.Kind}: {verdict.Message}");
        }
    }

    [Theory]
    [InlineData(UnpackId)]
    [InlineData(Zl01Id)]
    [InlineData(ChunksId)]
    public void Seeds_pass_without_an_exception(string id)
    {
        var seeds = Seeds(id);
        Assert.Equal(SeedNames(id), seeds.Select(seed => seed.Name));

        foreach (var (name, bytes) in seeds)
        {
            FuzzVerdict verdict = Evaluate(id, bytes);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}: {verdict.Kind}: {verdict.Message}");
            Assert.Null(verdict.ExceptionType);
        }
    }
}
