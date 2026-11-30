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

    private sealed class Custom
    {
        public override string ToString() => "custom";
    }
}
