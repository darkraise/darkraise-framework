namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

public class PaginationBuilder : ViewBuilder<Pagination, PaginationBuilder>
{
    public PaginationBuilder()
        : base(new Pagination()) { }

    public PaginationBuilder TotalPages(int total)
    {
        Control.TotalPages = total;
        return this;
    }

    public PaginationBuilder CurrentPage(int page)
    {
        Control.CurrentPage = page;
        return this;
    }

    public PaginationBuilder VisiblePageCount(int count)
    {
        Control.VisiblePageCount = count;
        return this;
    }

    public PaginationBuilder Filled()
    {
        Control.Variant = PaginationVariant.Filled;
        return this;
    }

    public PaginationBuilder Outlined()
    {
        Control.Variant = PaginationVariant.Outlined;
        return this;
    }

    public PaginationBuilder Size(FontSize size)
    {
        Control.SizeVariant = size;
        return this;
    }

    public PaginationBuilder FirstLast(bool show = true)
    {
        Control.ShowFirstLast = show;
        return this;
    }

    public PaginationBuilder OnPageChanged(Action<int> handler)
    {
        Control.PageChanged += handler;
        return this;
    }
}
