namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="AppBar"/>.</summary>
public class AppBarBuilder : ViewBuilder<AppBar, AppBarBuilder>
{
    public AppBarBuilder(string title = "")
        : base(new AppBar { Title = title }) { }

    /// <summary>Sets the secondary muted line under the title.</summary>
    public AppBarBuilder Subtitle(string subtitle)
    {
        Control.Subtitle = subtitle;
        return this;
    }

    /// <summary>Sets the left-aligned slot.</summary>
    public AppBarBuilder Leading(Control leading)
    {
        Control.Leading = leading;
        return this;
    }

    /// <summary>Sets the centered slot.</summary>
    public AppBarBuilder Center(Control center)
    {
        Control.Center = center;
        return this;
    }

    /// <summary>Sets the right-aligned slot.</summary>
    public AppBarBuilder Trailing(Control trailing)
    {
        Control.Trailing = trailing;
        return this;
    }
}
