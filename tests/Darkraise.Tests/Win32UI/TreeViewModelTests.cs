namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class TreeViewModelTests
{
    [Fact]
    public void ShowsExpander_FalseForLeaf()
    {
        Assert.False(new TreeNode { Text = "leaf" }.ShowsExpander);
    }

    [Fact]
    public void ShowsExpander_TrueWithChildren()
    {
        var n = new TreeNode { Text = "parent" };
        n.Children.Add(new TreeNode { Text = "c" });
        Assert.True(n.ShowsExpander);
    }

    [Fact]
    public void ShowsExpander_TrueWithHasExpander_NoChildren()
    {
        Assert.True(new TreeNode { Text = "lazy", HasExpander = true }.ShowsExpander);
    }

    [Fact]
    public void Badge_Factory_SetsFields()
    {
        var d = TreeDecoration.Badge("M", SemanticVariant.Warning);
        Assert.Equal(TreeDecorationKind.Badge, d.Kind);
        Assert.Equal("M", d.Text);
        Assert.Equal(SemanticVariant.Warning, d.Variant);
    }

    [Fact]
    public void Glyph_Factory_SetsFields()
    {
        var d = TreeDecoration.GlyphIcon(IconKind.GitBranch);
        Assert.Equal(TreeDecorationKind.Glyph, d.Kind);
        Assert.Equal(IconKind.GitBranch, d.Glyph);
    }

    [Fact]
    public void Muted_Factory_SetsFields()
    {
        var d = TreeDecoration.Muted("3");
        Assert.Equal(TreeDecorationKind.Text, d.Kind);
        Assert.Equal("3", d.Text);
    }

    [Fact]
    public void NewMembers_DefaultToNullOrEmpty()
    {
        var n = new TreeNode();
        Assert.Null(n.Icon);
        Assert.Null(n.HostedContent);
        Assert.Empty(n.TrailingDecorations);
        Assert.Empty(n.Actions);
        Assert.False(n.IsLoading);
    }
}
