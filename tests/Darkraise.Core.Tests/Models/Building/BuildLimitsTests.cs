using Darkraise.Models;
using Darkraise.Models.Building;

namespace Darkraise.Tests.Models.Building;

/// <summary>What asks for too much is refused while the file is read, before anything is made of it.</summary>
public sealed class BuildLimitsTests
{
    private const string Ring = "[[0, 0, 0], [9, 0, 0], [9, 9, 0]]";

    [Theory]
    [InlineData(
        """{ "name": "a", "shape": "loft", "columns": 2048, "steps": 4096, "rows": { "0": [0, 1, 0, 1], "9": [0, 1, 0, 1] } }"""
    )]
    [InlineData(
        """{ "name": "a", "shape": "tube", "columns": 512, "steps": 512, "path": [[0, 0, 1, 1], [0, 0, 5, 1], [0, 0, 9, 1]] }"""
    )]
    [InlineData("""{ "name": "a", "shape": "outlines", "columns": 2048, "steps": 512, "lines": [""" + Ring + ", " + Ring + "] }")]
    public void APartOfTooManyPoints_IsRefusedByName(string part)
    {
        var error = Assert.Throws<ModelLimitExceededException>(() => Figures.Read(Figures.File(part)));

        Assert.StartsWith("parts[0]: ", error.Message, StringComparison.Ordinal);
        Assert.Contains("250000", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLimitsAreTheCallers()
    {
        string[] parts =
        [
            .. Enumerable
                .Range(0, 3)
                .Select(i =>
                    $$"""{ "name": "p{{i}}", "shape": "tube", "columns": 8, "steps": 1, "path": [[0, 0, 1, 1], [0, 0, 5, 1]] }"""
                ),
        ];
        string file = Figures.File(parts);

        Assert.Equal(3, Figures.Read(file).PartNames.Count);
        Refused("parts", new BuildLimits { MaxParts = 2 });
        Refused("parts[2]", new BuildLimits { MaxPoints = 40 });
        Refused("parts[0]", new BuildLimits { MaxPartPoints = 10 });
        Refused("the file", new BuildLimits { MaxFileBytes = 100 });

        void Refused(string place, BuildLimits limits) =>
            Assert.StartsWith(
                place,
                Assert.Throws<ModelLimitExceededException>(() => Figures.Read(file, limits)).Message,
                StringComparison.Ordinal
            );
    }

    [Fact]
    public void ASheetPastTheLimit_IsRefused_AlsoTheUsualOne()
    {
        const string Part = """{ "name": "a", "shape": "tube", "path": [[0, 0, 1, 1], [0, 0, 5, 1]] }""";
        var limits = new BuildLimits { MaxSheet = 1024 };

        Assert.True(Figures.Read(File("{ \"sheet\": 1024 }"), limits).IsPainted);
        Refused("{ \"sheet\": 1028 }", "paint: the sheet has 1028 texels a side, allowed are 1024");
        Refused("{}", "paint: the sheet has 2048 texels a side, allowed are 1024");

        void Refused(string paint, string says) =>
            Assert.StartsWith(
                says,
                Assert.Throws<ModelLimitExceededException>(() => Figures.Read(File(paint), limits)).Message,
                StringComparison.Ordinal
            );

        static string File(string paint) =>
            $$"""{ "dlender": 1, {{Figures.Views}}, "paint": {{paint}}, "parts": [ {{Part}} ] }""";
    }

    [Fact]
    public void AMirroredPartCountsTwice()
    {
        string file = Figures.File(
            """
            { "name": "a.L", "shape": "tube", "columns": 8, "steps": 1, "path": [[0, 0, 1, 1], [0, 0, 5, 1]],
              "modifiers": [{ "kind": "mirror" }] }
            """
        );

        Assert.Equal(["a.L", "a.R"], Figures.Read(file, new BuildLimits { MaxPoints = 40 }).PartNames);
        Assert.Throws<ModelLimitExceededException>(() => Figures.Read(file, new BuildLimits { MaxPoints = 30 }));
    }
}
