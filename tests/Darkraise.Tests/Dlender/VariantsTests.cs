using Darkraise.Dlender;

namespace Darkraise.Tests.Dlender;

/// <summary>What <c>--variant</c> and <c>--seeds</c> say, and what the files of a variant are called.</summary>
public sealed class VariantsTests
{
    [Fact]
    public void A_variant_has_the_values_of_all_and_its_own_in_their_place()
    {
        IReadOnlyList<Variant> variants = Of(
            "--set",
            "wide=1",
            "--set",
            "tint=#112233",
            "--variant",
            "tall:high=2,wide=0.3",
            "--variant=red.1:tint=#AA5533,high==any(1,(2+3)*2),deep=4"
        );

        Assert.Equal(["tall", "red.1"], variants.Select(one => one.Name));
        Assert.Equal([("wide", "0.3"), ("tint", "#112233"), ("high", "2")], Set(variants[0]));
        Assert.Equal([("wide", "1"), ("tint", "#AA5533"), ("high", "=any(1,(2+3)*2)"), ("deep", "4")], Set(variants[1]));
        Assert.Empty(Of("--set", "wide=1"));
    }

    [Fact]
    public void Seeds_make_a_variant_each()
    {
        IReadOnlyList<Variant> variants = Of("--seeds", "7-9", "--set", "wide=1");

        Assert.Equal(["seed7", "seed8", "seed9"], variants.Select(one => one.Name));
        Assert.Equal([("wide", "1"), ("seed", "8")], Set(variants[1]));
        Assert.Equal("seed4", Assert.Single(Of("--seeds", "4")).Name);
    }

    [Theory]
    [InlineData("'high=2'", "--variant", "high=2")]
    [InlineData("'tall'", "--variant", "tall")]
    [InlineData("':high=2'", "--variant", ":high=2")]
    [InlineData("tall: '2' is no value", "--variant", "tall:high=1,2")]
    [InlineData("tall: '' is no value", "--variant", "tall:")]
    [InlineData("tall: 'high=' is no value", "--variant", "tall:high=")]
    [InlineData("gives 'high' twice", "--variant", "tall:high=1,high=2")]
    [InlineData("called 'a/b'", "--variant", "a/b:high=1")]
    [InlineData("called 'con'", "--variant", "con:high=1")]
    [InlineData("two are called 'tall'", "--variant", "tall:high=1", "--variant", "Tall:high=2")]
    [InlineData("'8-1'", "--seeds", "8-1")]
    [InlineData("'-3'", "--seeds", "-3")]
    [InlineData("'1-2-3'", "--seeds", "1-2-3")]
    [InlineData("'a'", "--seeds", "a")]
    [InlineData("--set gives it too", "--seeds", "1-2", "--set", "seed=3")]
    [InlineData("do not go together", "--seeds", "1-2", "--variant", "a:b=1")]
    [InlineData("6 variants are asked for, and one call makes 5", "--seeds", "1-6")]
    [InlineData("2147483648 variants", "--seeds", "0-2147483647")]
    public void What_is_no_variant_is_refused(string part, params string[] typed) =>
        Assert.Contains(part, Assert.Throws<ArgumentsException>(() => Of(typed)).Message, StringComparison.Ordinal);

    [Fact]
    public void As_many_as_a_command_makes_are_taken_and_no_more()
    {
        string[] five = [.. Enumerable.Range(1, 5).SelectMany(i => new[] { "--variant", $"v{i}:a=1" })];

        Assert.Equal(5, Of(five).Count);
        Assert.Contains(
            "6 variants",
            Assert.Throws<ArgumentsException>(() => Of([.. five, "--variant", "v6:a=1"])).Message,
            StringComparison.Ordinal
        );
        Assert.Equal(5, Of("--seeds", "1-5").Count);
    }

    [Fact]
    public void Seeds_need_a_file_that_uses_one()
    {
        Arguments seeds = Arguments.Parse(["--seeds", "1-3"]);

        Assert.Throws<ArgumentsException>(() => Variants.CheckSeeds(seeds, usesSeed: false));
        Variants.CheckSeeds(seeds, usesSeed: true);
        Variants.CheckSeeds(Arguments.Parse(["--variant", "a:b=1"]), usesSeed: false);
    }

    [Theory]
    [InlineData("pot.fbx", "tall", "pot-tall.fbx")]
    [InlineData("deep/pot.v2.glb", "red.1", "deep/pot.v2-red.1.glb")]
    [InlineData("pot", "tall", "pot-tall")]
    public void The_name_of_a_variant_stands_behind_that_of_the_file(string path, string name, string expected) =>
        Assert.Equal(expected, OutputFiles.PathOf(path, name).Replace('\\', '/'));

    [Fact]
    public void Each_that_is_done_is_told_in_a_line()
    {
        using var progress = new StringWriter { NewLine = "\n" };

        Variants.Tell(progress, 2, 6, "tall", 3.14);

        Assert.Equal("2 of 6: tall, 3.1 s\n", progress.ToString());
    }

    private static IReadOnlyList<Variant> Of(params string[] typed) => Variants.Of(Arguments.Parse(typed), 5);

    private static IEnumerable<(string, string)> Set(Variant variant) => variant.Set.Select(one => (one.Key, one.Value));
}
