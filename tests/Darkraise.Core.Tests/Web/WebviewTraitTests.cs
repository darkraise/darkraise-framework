using Darkraise.Testing.Running;

namespace Darkraise.Tests.Web;

// The push run's framework jobs leave Category=Webview out and the webview job runs only it, so a renderer test
// without the trait would run in the wrong job and one with it elsewhere would leave the framework jobs.
[Trait("Category", "Webview")]
public sealed class WebviewTraitTests
{
    private static readonly string[] Namespaces =
    [
        "Darkraise.Tests.Browser.",
        "Darkraise.Tests.Css.",
        "Darkraise.Tests.Layout.",
        "Darkraise.Tests.Scripting.",
        "Darkraise.Tests.Web.",
    ];

    [Fact]
    public void Exactly_the_renderer_tests_carry_the_trait()
    {
        IReadOnlyList<string> violations = Violations(DarkraiseTestRegistry.Build());

        Assert.True(violations.Count == 0, string.Join("\n", violations));
    }

    [Fact]
    public void The_rule_reports_a_renderer_test_without_the_trait_and_another_test_with_it()
    {
        TestCase[] cases =
        [
            Case("Darkraise.Tests.Css.ParserTests.Marked", webview: true),
            Case("Darkraise.Tests.Layout.FlexTests.Unmarked", webview: false),
            Case("Darkraise.Tests.Git.LogTests.Marked", webview: true),
            Case("Darkraise.Tests.Git.LogTests.Unmarked", webview: false),
            Case("Darkraise.Tests.WebSockets.ClientTests.Unmarked", webview: false),
        ];

        Assert.Equal(
            [
                "Darkraise.Tests.Layout.FlexTests.Unmarked: missing Category=Webview",
                "Darkraise.Tests.Git.LogTests.Marked: Category=Webview outside the renderer's namespaces",
            ],
            Violations(cases)
        );
    }

    internal static IReadOnlyList<string> Violations(IEnumerable<TestCase> cases)
    {
        List<string> violations = [];
        foreach (TestCase test in cases)
        {
            bool renderer = Namespaces.Any(prefix => test.Id.StartsWith(prefix, StringComparison.Ordinal));
            bool marked = test.Traits.Any(t => t.Key == "Category" && t.Value == "Webview");
            if (renderer && !marked)
                violations.Add($"{test.Id}: missing Category=Webview");
            else if (!renderer && marked)
                violations.Add($"{test.Id}: Category=Webview outside the renderer's namespaces");
        }
        return violations;
    }

    private static TestCase Case(string id, bool webview) =>
        new()
        {
            Id = id,
            Traits = webview ? [new("Category", "Webview")] : [],
            Body = _ => ValueTask.CompletedTask,
        };
}
