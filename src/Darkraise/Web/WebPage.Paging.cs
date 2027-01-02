using Darkraise.Layout;
using Darkraise.Layout.Paging;
using Darkraise.Layout.Painting;

namespace Darkraise.Web;

public sealed partial class WebPage
{
    /// <summary>
    /// Lays the page out and parts it into pages: the display list of the whole document, and which strip of it each page is.
    /// Null when nothing is loaded, or when that took longer than the limits allow.
    /// </summary>
    internal (DisplayList Items, PageStack Pages, DocumentLayout Layout)? Paginate(PageStack pages)
    {
        CheckAccess();
        if (_current is not { } page)
            return null;
        _layoutDirty = true;
        LayOut(page);
        if (_layout is not { } layout)
            return null;
        DisplayList? items = null;
        bool inTime = Bounded(
            page,
            _host.Now,
            () =>
            {
                layout.Paginate(pages);
                items = WithViews(page, PaintList(page, layout, whole: true));
            }
        );
        return inTime ? (items!, pages, layout) : null;
    }

    /// <summary>
    /// Paints pages again, for the backgrounds whose pictures had no size before; null when that took too long.
    /// </summary>
    internal DisplayList? PaintPages(DocumentLayout layout)
    {
        CheckAccess();
        if (_current is not { } page)
            return null;
        DisplayList? items = null;
        return Bounded(page, _host.Now, () => items = WithViews(page, PaintList(page, layout, whole: true))) ? items : null;
    }
}
