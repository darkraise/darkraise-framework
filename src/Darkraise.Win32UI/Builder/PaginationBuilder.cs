namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>Fluent builder for <see cref="Pagination"/>.</summary>
public class PaginationBuilder : ViewBuilder<Pagination, PaginationBuilder>
{
    public PaginationBuilder()
        : base(new Pagination()) { }

    /// <summary>Sets the total number of pages.</summary>
    public PaginationBuilder TotalPages(int total)
    {
        Control.TotalPages = total;
        return this;
    }

    /// <summary>Sets the current page (1-based).</summary>
    public PaginationBuilder CurrentPage(int page)
    {
        Control.CurrentPage = page;
        return this;
    }

    /// <summary>Sets how many page buttons are shown before ellipses appear.</summary>
    public PaginationBuilder VisiblePageCount(int count)
    {
        Control.VisiblePageCount = count;
        return this;
    }

    /// <summary>Uses the filled variant for the active page button.</summary>
    public PaginationBuilder Filled()
    {
        Control.Variant = PaginationVariant.Filled;
        return this;
    }

    /// <summary>Uses the outlined variant for the active page button.</summary>
    public PaginationBuilder Outlined()
    {
        Control.Variant = PaginationVariant.Outlined;
        return this;
    }

    /// <summary>Sets the size preset.</summary>
    public PaginationBuilder Size(FontSize size)
    {
        Control.SizeVariant = size;
        return this;
    }

    /// <summary>Toggles the first/last jump buttons.</summary>
    public PaginationBuilder FirstLast(bool show = true)
    {
        Control.ShowFirstLast = show;
        return this;
    }

    /// <summary>Invokes the handler with the new page number when the page changes.</summary>
    public PaginationBuilder OnPageChanged(Action<int> handler)
    {
        Control.PageChanged += handler;
        return this;
    }
}
