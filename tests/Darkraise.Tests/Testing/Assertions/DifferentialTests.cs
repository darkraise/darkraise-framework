using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

public sealed class DifferentialTests
{
    [Theory]
    [InlineData("k", 1)]
    [InlineData("k", 2)]
    [InlineData("other", 1)]
    public void Pair_equality_compares_sequence_contents(string key, int value)
    {
        KeyValuePair<string, int[]> left = new("k", [1]);
        KeyValuePair<string, int[]> right = new(key, [value]);
        X.Equal(Differential.Outcome(() => X.Equal(left, right)), Differential.Outcome(() => D.Equal(left, right)));
        X.Equal(Differential.Outcome(() => X.NotEqual(left, right)), Differential.Outcome(() => D.NotEqual(left, right)));
    }

    public static TheoryData<int> Indexes()
    {
        TheoryData<int> indexes = [];
        for (int i = 0; i < DifferentialCases.All.Count; i++)
            indexes.Add(i);
        return indexes;
    }

    [Theory]
    [MemberData(nameof(Indexes))]
    public void Every_case_agrees_with_xunit(int index)
    {
        DifferentialCase @case = DifferentialCases.All[index];
        DifferentialOutcome xunit = Differential.Outcome(@case.Xunit);
        DifferentialOutcome expected =
            @case.ExpectPass ? DifferentialOutcome.Pass
            : xunit == DifferentialOutcome.Refused ? DifferentialOutcome.Refused
            : DifferentialOutcome.Fail;

        X.Equal((@case.Overload, @case.Name, "xunit", expected), (@case.Overload, @case.Name, "xunit", xunit));
        X.Equal(
            (@case.Overload, @case.Name, "framework", xunit),
            (@case.Overload, @case.Name, "framework", Differential.Outcome(@case.Framework))
        );
    }

    [Fact]
    public void Skip_assertions_skip_on_both_sides()
    {
        Action[] skipping =
        [
            () => X.Skip("r"),
            () => D.Skip("r"),
            () => X.SkipWhen(true, "r"),
            () => D.SkipWhen(true, "r"),
            () => X.SkipUnless(false, "r"),
            () => D.SkipUnless(false, "r"),
        ];
        X.All(skipping, action => X.Equal(DifferentialOutcome.Skip, Differential.Outcome(action)));

        Darkraise.Testing.SkipException skip = X.Throws<Darkraise.Testing.SkipException>(() => D.Skip("r"));
        X.Equal("r", skip.Message);

        Action[] returning =
        [
            () => X.SkipWhen(false, "r"),
            () => D.SkipWhen(false, "r"),
            () => X.SkipUnless(true, "r"),
            () => D.SkipUnless(true, "r"),
        ];
        X.All(returning, action => X.Equal(DifferentialOutcome.Pass, Differential.Outcome(action)));
    }
}
