using Darkraise.Imaging.Editor.Testing;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Architecture;

// A33: no string literal the editor shows carries a requirement id (FR-, NFR-, FX-) or a decision id (D + digits).
public sealed class UserFacingIdTests
{
    [Fact]
    public void TheScan_ReadsLiteralTextOnly()
    {
        const string source = """
            // FR-UI-13 in a comment
            /* D75 in a block */
            var a = "Hide All isn't available (D75).";
            var b = $"tab-{i:D2}.jpg";
            var c = @"verbatim ""NFR-12"" text";
            var d = "white points D50 and D65";
            var e = $"{(flag ? "FX-3 nested" : "plain")} tail";
            var f = '"';
            var g = "after a char literal FR-AI-02";
            """;

        var ids = UiStringScan.Hits(source).Select(h => h.Id).ToArray();

        Assert.Equal(["D75", "NFR-12", "FX-3", "FR-AI-02"], ids);
    }

    [Fact]
    public void NoEditorStringLiteral_CarriesAnId()
    {
        var hits = UiStringScan.FindIn(Path.Combine(RepositoryRoot(), "src", "Darkraise.Imaging.Editor"));

        Assert.True(hits.Count == 0, "ids in user-facing strings:\n" + string.Join("\n", hits));
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("the framework repository root was not found");
    }
}
