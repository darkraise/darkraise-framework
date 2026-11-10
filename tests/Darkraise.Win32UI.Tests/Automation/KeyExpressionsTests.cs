using Darkraise.Win32UI.Automation.Input;

namespace Darkraise.Win32UI.Tests.Automation;

public sealed class KeyExpressionsTests
{
    [Theory]
    [InlineData("Ctrl+A")]
    [InlineData("Enter Tab")]
    [InlineData("\"typed text\"")]
    public void ValidExpressions_HaveNoBadToken(string expression) => Assert.Null(KeyExpressions.Validate(expression));

    [Theory]
    [InlineData("Ctrl+Nope", "Nope")]
    [InlineData("Enter Bogus", "Bogus")]
    public void InvalidExpressions_NameTheBadToken(string expression, string token) =>
        Assert.Equal(token, KeyExpressions.Validate(expression));
}
