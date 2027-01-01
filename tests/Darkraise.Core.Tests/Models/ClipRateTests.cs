using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Editing;
using static Darkraise.Tests.Models.FbxRecord;
using static Darkraise.Tests.Models.FbxTestFiles;

namespace Darkraise.Tests.Models;

/// <summary>How many frames a second a clip has: what its file says, or what its keys show.</summary>
public sealed class ClipRateTests
{
    [Theory]
    [InlineData(6, 30.0)]
    [InlineData(10, 25.0)]
    [InlineData(11, 24.0)]
    [InlineData(3, 60.0)]
    [InlineData(9, 30000.0 / 1001)]
    [InlineData(13, 24000.0 / 1001)]
    public void AnFbxFile_SaysItsRateByItsMode(int mode, double rate) => Assert.Equal(rate, Read(Integer("TimeMode", mode)).Rate);

    [Fact]
    public void AnFbxFile_MaySayARateOfItsOwn() =>
        Assert.Equal(12.5, Read(Integer("TimeMode", 14), Number("CustomFrameRate", 12.5)).Rate);

    [Theory]
    [InlineData(14, 0.0)]
    [InlineData(14, double.NaN)]
    [InlineData(14, 1e9)]
    [InlineData(0, 30.0)]
    [InlineData(99, 30.0)]
    [InlineData(-1, 30.0)]
    public void ARateThatIsNone_IsMissing(int mode, double custom) =>
        Assert.Null(Read(Integer("TimeMode", mode), Number("CustomFrameRate", custom)).Rate);

    [Fact]
    public void AFileWithoutAMode_HasNoRate() => Assert.Null(Read().Rate);

    [Theory]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(30)]
    [InlineData(50)]
    [InlineData(60)]
    public void EvenKeys_ShowTheirRate(int rate)
    {
        // Up to a long clip, where a single number holds a time to some hundredths of a frame.
        float[] times = [.. Enumerable.Range(0, 5000).Select(frame => (float)(frame / (double)rate))];

        Assert.Equal((rate, true), Clip(times).FramesPerSecond());
    }

    [Fact]
    public void KeysThatStartLate_AreCountedFromTheFirst()
    {
        float[] times = [.. Enumerable.Range(0, 40).Select(frame => 0.013f + (frame / 24f))];

        Assert.Equal((24, true), Clip(times).FramesPerSecond());
    }

    [Fact]
    public void KeysOnNoGrid_Give30_AndSaySo() => Assert.Equal((30, false), Clip([0, 0.1f, 0.217f, 0.9f]).FramesPerSecond());

    [Fact]
    public void AFewKeysThatFitMany_Give30() => Assert.Equal((30, true), Clip([0, 1, 2]).FramesPerSecond());

    [Fact]
    public void AClipWithoutKeys_Gives30() => Assert.Equal((30, true), new ModelAnimation().FramesPerSecond());

    [Fact]
    public void TimesThatAreNoNumbers_AreOnNoGrid() =>
        Assert.Equal((30, false), Clip([0, float.NaN, float.PositiveInfinity]).FramesPerSecond());

    [Fact]
    public void WhatTheFileSays_GoesBeforeTheKeys() =>
        Assert.Equal((12.5, true), Clip([0, 1 / 24f, 2 / 24f], 12.5).FramesPerSecond());

    [Fact]
    public void AChangedClip_KeepsItsRate_AndASampledOneHasTheNew()
    {
        ModelAnimation clip = Clip([0, 1 / 24f, 1], 24);

        Assert.Equal(24, AnimationOps.Trim(clip, 0, 0.5f).Rate);
        Assert.Equal(24, AnimationOps.Rename(clip, "other").Rate);
        Assert.Equal(24, AnimationOps.Concat(clip, clip).Rate);
        Assert.Null(AnimationOps.Concat(clip, Clip([0, 1], 30)).Rate);
        Assert.Equal(60, AnimationOps.Resample(clip, 60).Rate);
    }

    private static ModelAnimation Clip(float[] times, double? rate = null) =>
        new()
        {
            Rate = rate,
            Channels =
            [
                new AnimationChannel
                {
                    Path = AnimationPath.Translation,
                    Times = times,
                    Values = new float[times.Length * 3],
                },
            ],
        };

    private static ModelAnimation Read(params (string, string, object[])[] settings)
    {
        byte[] file = Scene(
            [
                Model(1, "Mover", "Null"),
                Stack(100, "Take"),
                AnimationLayer(101, "Base"),
                CurveNode(102, "T", 0, 0, 0),
                Curve(103, [0, 1], [0, 1], [4, 4], new float[8]),
            ],
            [(1, 0, null), (101, 100, null), (102, 101, null), (102, 1, "Lcl Translation"), (103, 102, "d|X")],
            Properties70([Number("UnitScaleFactor", 100), .. settings])
        );
        return Assert.Single(FbxReaderTests.Read(file).Animations);
    }
}
