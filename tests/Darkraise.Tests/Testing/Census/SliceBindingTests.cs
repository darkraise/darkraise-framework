using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace Darkraise.Tests.Testing.Census;

public sealed partial class SliceBindingTests
{
    private static readonly Lazy<(IReadOnlyList<CallSite> Xunit, IReadOnlyList<CallSite> Framework)> Slice = new(() =>
    {
        IReadOnlyList<(string Path, string Text)> sources = SliceSources.Read();
        CSharpCompilation xunit = CallSiteCensus.Compile("darkraise-core-tests", sources, ["Xunit"]);
        CSharpCompilation framework = CallSiteCensus.Compile(
            "darkraise-core-tests",
            [.. sources.Select(source => (source.Path, XunitUsing().Replace(source.Text, "")))],
            ["Darkraise.Testing"]
        );
        return (CallSiteCensus.Sites(xunit, "Xunit"), CallSiteCensus.Sites(framework, "Darkraise.Testing"));
    });

    [Fact]
    public void Every_call_site_binds_the_same_overload_under_both_frameworks()
    {
        IReadOnlyList<string> differences = BindingComparison.Differences(Slice.Value.Xunit, Slice.Value.Framework);

        Assert.True(differences.Count == 0, string.Join('\n', differences));
    }

    [Fact]
    public void The_slice_has_its_call_sites()
    {
        Assert.True(Slice.Value.Xunit.Count >= 1000, $"the slice has {Slice.Value.Xunit.Count} call sites");
        Assert.Equal(Slice.Value.Xunit.Count, Slice.Value.Framework.Count);
    }

    [Fact]
    public void A_changed_binding_is_reported()
    {
        CallSite[] xunit =
        [
            new("a.cs", 0, "Assert.True(bool)"),
            new("a.cs", 1, "Assert.Equal<T>(T, T)"),
            new("b.cs", 0, "Assert.True(bool)"),
        ];
        CallSite[] framework =
        [
            new("a.cs", 0, "Assert.True(bool)"),
            new("a.cs", 1, "Assert.Equal(string, string)"),
            new("b.cs", 0, "Assert.True(bool)"),
            new("b.cs", 1, "Assert.False(bool)"),
        ];

        Assert.Equal(
            [
                "a.cs call 1: Assert.Equal<T>(T, T) became Assert.Equal(string, string)",
                "b.cs: 1 call sites under xunit, 2 under the framework",
            ],
            BindingComparison.Differences(xunit, framework)
        );
        Assert.Empty(BindingComparison.Differences(xunit, xunit));
    }

    [GeneratedRegex(@"^[ \t]*using Xunit;[ \t]*\r?$", RegexOptions.Multiline)]
    private static partial Regex XunitUsing();
}
