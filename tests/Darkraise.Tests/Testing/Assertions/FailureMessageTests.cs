using System.Globalization;
using Darkraise.Testing.Internal;
using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

public sealed class FailureMessageTests
{
    [Fact]
    public void Equal_names_the_expected_and_the_actual_value()
    {
        var failure = X.Throws<Darkraise.Testing.AssertionFailedException>(() => D.Equal(1, 2));

        X.Equal("Assert.Equal() Failure: Values differ\nExpected: 1\nActual:   2", failure.Message);
    }

    [Fact]
    public void Equal_over_strings_names_the_first_differing_index()
    {
        var failure = X.Throws<Darkraise.Testing.AssertionFailedException>(() => D.Equal("abcd", "abXd"));

        X.Equal("Assert.Equal() Failure: Strings differ at index 2\nExpected: \"abcd\"\nActual:   \"abXd\"", failure.Message);
    }

    [Fact]
    public void Equal_over_sequences_names_the_first_differing_index()
    {
        var failure = X.Throws<Darkraise.Testing.AssertionFailedException>(() =>
            D.Equal(new[] { 1, 2, 3, 4 }, new[] { 1, 2, 9, 4 })
        );

        X.Equal(
            "Assert.Equal() Failure: Sequences differ at index 2\nExpected: [1, 2, 3, ...]\nActual:   [1, 2, 9, ...]",
            failure.Message
        );
    }

    public static TheoryData<string?[], string?[], int> SequencePairs() =>
        new()
        {
            { ["a", "b", "c"], ["a", "b", "c"], -1 },
            { [], [], -1 },
            { ["a", null], ["a", null], -1 },
            { ["a", "b", "c"], ["a", "X", "c"], 1 },
            { ["a", "b"], ["a", "b", "c"], 2 },
            { ["a", "b", "c"], ["a", "b"], 2 },
            { [], ["a"], 0 },
            { ["a"], [], 0 },
            { ["a", null], ["a", "b"], 1 },
        };

    [Theory]
    [MemberData(nameof(SequencePairs))]
    public void Equal_over_sequences_finds_the_same_index_in_every_container(string?[] expected, string?[] actual, int index)
    {
        string[] containers = ["array", "list", "iterator"];
        foreach (string expectedIn in containers)
        {
            foreach (string actualIn in containers)
            {
                IEnumerable<string?> x = Contain(expectedIn, expected);
                IEnumerable<string?> y = Contain(actualIn, actual);

                X.Equal(
                    (expectedIn, actualIn, "items", index),
                    (expectedIn, actualIn, "items", DifferingIndex(() => D.Equal(x, y)))
                );
                X.Equal(
                    (expectedIn, actualIn, "values", index),
                    (expectedIn, actualIn, "values", DifferingIndex(() => D.Equal((object)x, (object)y)))
                );
            }
        }
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3 }, new[] { 1, 2, 3 }, -1)]
    [InlineData(new int[0], new int[0], -1)]
    [InlineData(new[] { 1, 2, 3 }, new[] { 1, 9, 3 }, 1)]
    [InlineData(new[] { 1, 2 }, new[] { 1, 2, 3 }, 2)]
    [InlineData(new[] { 1, 2, 3 }, new[] { 1, 2 }, 2)]
    [InlineData(new int[0], new[] { 1 }, 0)]
    public void Equal_over_two_lists_of_values_finds_the_differing_index(int[] expected, int[] actual, int index)
    {
        X.Equal(index, DifferingIndex(() => D.Equal(new List<int>(expected), new List<int>(actual))));
        X.Equal(index, DifferingIndex(() => D.Equal(Longs(expected), Longs(actual))));
        X.Equal(
            index < 0 ? -1 : 1,
            DifferingIndex(() =>
                D.Equal(new List<List<int>> { new(), new(expected) }, new List<List<int>> { new(), new(actual) })
            )
        );
    }

    private static List<long> Longs(int[] items) => [.. items.Select(item => (long)item)];

    private static IEnumerable<string?> Contain(string container, string?[] items) =>
        container switch
        {
            "array" => items,
            "list" => new List<string?>(items),
            _ => items.Select(item => item),
        };

    private static int DifferingIndex(Action assertion)
    {
        Exception? failure = Record.Exception(assertion);
        if (failure is null)
            return -1;

        const string prefix = "Assert.Equal() Failure: Sequences differ at index ";
        string firstLine = X.IsType<Darkraise.Testing.AssertionFailedException>(failure).Message.Split('\n')[0];
        X.StartsWith(prefix, firstLine);
        return int.Parse(firstLine[prefix.Length..], CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Single_and_NotNull_return_what_they_checked()
    {
        X.Equal(7, D.Single(new[] { 7 }));
        X.Equal(2, D.Single(new[] { 1, 2, 3 }, x => x == 2));
        X.Equal(3, D.NotNull((int?)3));

        var two = X.Throws<Darkraise.Testing.AssertionFailedException>(() => D.Single(new[] { 1, 2 }));
        var none = X.Throws<Darkraise.Testing.AssertionFailedException>(() => D.Single(Array.Empty<int>()));

        X.StartsWith("Assert.Single() Failure:", two.Message.Split('\n')[0]);
        X.StartsWith("Assert.Single() Failure:", none.Message.Split('\n')[0]);
    }

    [Theory]
    [InlineData(new[] { 1, 2 }, new[] { 1, 2, 3 }, true)]
    [InlineData(new[] { 1, 2 }, new[] { 2, 1 }, true)]
    [InlineData(new[] { 1, 4 }, new[] { 1, 2, 3 }, false)]
    [InlineData(new int[0], new int[0], true)]
    public void Superset_agrees_with_xunit(int[] subset, int[] superset, bool passes)
    {
        DifferentialOutcome expected = passes ? DifferentialOutcome.Pass : DifferentialOutcome.Fail;

        X.Equal(expected, Differential.Outcome(() => X.Superset(new HashSet<int>(subset), new HashSet<int>(superset))));
        X.Equal(expected, Differential.Outcome(() => D.Superset(new HashSet<int>(subset), new HashSet<int>(superset))));
        X.Equal(DifferentialOutcome.Fail, Differential.Outcome(() => X.Superset(new HashSet<int>(subset), null)));
        X.Equal(DifferentialOutcome.Fail, Differential.Outcome(() => D.Superset(new HashSet<int>(subset), null)));
    }

    [Fact]
    public void IsNotType_agrees_with_xunit()
    {
        object derived = new ArgumentNullException("p");
        Action[] passing =
        [
            () => X.IsNotType<ArgumentException>(derived),
            () => D.IsNotType<ArgumentException>(derived),
            () => X.IsNotType<ArgumentException>(null),
            () => D.IsNotType<ArgumentException>(null),
        ];
        Action[] failing =
        [
            () => X.IsNotType<ArgumentNullException>(derived),
            () => D.IsNotType<ArgumentNullException>(derived),
            () => X.IsNotType<int>(5),
            () => D.IsNotType<int>(5),
        ];

        X.All(passing, action => X.Equal(DifferentialOutcome.Pass, Differential.Outcome(action)));
        X.All(failing, action => X.Equal(DifferentialOutcome.Fail, Differential.Outcome(action)));
    }

    [Theory]
    [InlineData("null", "null")]
    [InlineData("string", "\"a\\\"b\\n\"")]
    [InlineData("char", "'c'")]
    [InlineData("double", "1.5")]
    [InlineData("sequence", "[1, 2, 3, 4, 5, ...]")]
    [InlineData("custom", "custom")]
    public void Values_are_formatted_without_reflection(string input, string expected)
    {
        object? value = input switch
        {
            "null" => null,
            "string" => "a\"b\n",
            "char" => 'c',
            "double" => 1.5,
            "sequence" => new[] { 1, 2, 3, 4, 5, 6 },
            _ => new Custom(),
        };
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            X.Equal(expected, ValueFormatter.Format(value));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Values_escape_the_characters_xml_cannot_carry()
    {
        X.Equal("\"a\\0b\"", ValueFormatter.Format("a\0b"));
        X.Equal("\"\\a\\b\\f\\v\"", ValueFormatter.Format("\a\b\f\v"));
        X.Equal("\"\\x01\"", ValueFormatter.Format("\u0001"));
        X.Equal("\"\\x1f\"", ValueFormatter.Format("\u001f"));
        X.Equal("\"\\xd800\"", ValueFormatter.Format("\ud800"));
        X.Equal("\"x\\xdc00\"", ValueFormatter.Format("x\udc00"));
        X.Equal("\"\\xfffe\"", ValueFormatter.Format("\ufffe"));
        X.Equal("\"\\xffff\"", ValueFormatter.Format("\uffff"));
        X.Equal("\"\ud83d\ude00\"", ValueFormatter.Format("\ud83d\ude00"));
        X.Equal("'\\0'", ValueFormatter.Format('\0'));
        X.Equal("m(\"a\\0b\")", Darkraise.Testing.Running.TestCaseNames.WithArguments("m", ["a\0b"]));
    }

    private sealed class Custom
    {
        public override string ToString() => "custom";
    }
}
