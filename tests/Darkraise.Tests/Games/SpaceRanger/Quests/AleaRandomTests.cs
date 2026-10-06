using Darkraise.Games.SpaceRanger.Quests.Formula;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public sealed class AleaRandomTests
{
    [Theory]
    [InlineData(
        "",
        new[] { 0.86332892300561070, 0.15019597788341343, 0.91769529948942363, 1.0 },
        new[] { 0.44518653280101717, 0.76540452404879034, 0.27860190346837044 },
        new[] { 51.0, 95.0, 4.0, 1582574504.0 },
        new[] { 0.95349369244650006, 0.60714142885990441, 0.79128725221380591, 1076625.0 }
    )]
    [InlineData(
        "quest",
        new[] { 0.10555237787775695, 0.11307701095938683, 0.89827487641014159, 1.0 },
        new[] { 0.47011185390874743, 0.28617748455144465, 0.76427470031194389 },
        new[] { 28.0, 98.0, 5.0, 1029575238.0 },
        new[] { 0.98783864243887365, 0.77002514153718948, 0.51478761946782470, 603302.0 }
    )]
    [InlineData(
        "Ранг",
        new[] { 0.86304290336556733, 0.96048843301832676, 0.62856920482590795, 1.0 },
        new[] { 0.19535265211015940, 0.065970319788902998, 0.86348061286844313 },
        new[] { 22.0, 9.0, 5.0, 508012072.0 },
        new[] { 0.093808077508583665, 0.72565166489221156, 0.25400603609159589, 473156.0 }
    )]
    public void Matches_upstream_for_a_seed(string seed, double[] state, double[] raw, double[] ints, double[] after)
    {
        var random = new AleaRandom(seed);

        Assert.Equal(state, random.ExportState());
        Assert.Equal(raw, new[] { random.NextDouble(), random.NextDouble(), random.NextDouble() });
        Assert.Equal(ints, new[] { random.Next(100), random.Next(100), random.Next(7), random.Next(2000000000) });
        Assert.Equal(after, random.ExportState());
    }

    [Fact]
    public void A_restored_state_continues_the_sequence()
    {
        var first = new AleaRandom("quest");
        first.NextDouble();
        var second = new AleaRandom(first.ExportState());

        for (int i = 0; i < 5; i++)
            Assert.Equal(first.NextDouble(), second.NextDouble());
    }
}
