using Darkraise.Tests.Web.Bindings;

namespace Darkraise.Tests.Css.Motion;

// The transition property as Chrome 150 reads and writes it: the declaration, the computed shorthand and the names.
[Trait("Category", "Webview")]
public sealed class TransitionShorthandTests
{
    [Theory]
    [InlineData("all .2s", "0.2s", "0.2s", "all")]
    [InlineData("opacity .3s", "opacity 0.3s", "opacity 0.3s", "opacity")]
    [InlineData(
        "opacity 0.3s ease-in 100ms, transform 1s",
        "opacity 0.3s ease-in 100ms, transform 1s",
        "opacity 0.3s ease-in 0.1s, transform 1s",
        "opacity, transform"
    )]
    [InlineData("none", "none", "none", "none")]
    [InlineData("none, all 1s", "", "all", "all")]
    [InlineData("color", "color", "color", "color")]
    [InlineData("width 1s allow-discrete", "width 1s allow-discrete", "width 1s allow-discrete", "width")]
    [InlineData("1s 2s left linear", "left 1s linear 2s", "left 1s linear 2s", "left")]
    [InlineData("--x 1s", "--x 1s", "--x 1s", "--x")]
    [InlineData("left 1s steps(3,start)", "left 1s steps(3, start)", "left 1s steps(3, start)", "left")]
    [InlineData("bogus-name 1s", "bogus-name 1s", "bogus-name 1s", "bogus-name")]
    [InlineData("left 1s -1s", "left 1s -1s", "left 1s -1s", "left")]
    [InlineData(
        "left 1s linear(0, 0.5 20% 40%, 1)",
        "left 1s linear(0 0%, 0.5 20%, 0.5 40%, 1 100%)",
        "left 1s linear(0 0%, 0.5 20%, 0.5 40%, 1 100%)",
        "left"
    )]
    [InlineData("left -1s 2s linear", "left 2s linear -1s", "left 2s linear -1s", "left")]
    [InlineData("left 1s linear(0)", "", "all", "all")]
    [InlineData("left 1s 2s 3s", "", "all", "all")]
    public void Transition_reads_as_in_Chrome(string value, string declared, string computed, string names)
    {
        using Scripted.Page page = Scripted.Open("<div id=t></div>");
        page.Eval($"t.style.transition = '{value}'");
        Assert.Equal(
            $"{declared} | {computed} | {names}",
            page.Eval("[t.style.transition, getComputedStyle(t).transition, getComputedStyle(t).transitionProperty].join(' | ')")
        );
    }
}
