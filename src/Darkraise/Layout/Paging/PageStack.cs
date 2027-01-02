namespace Darkraise.Layout.Paging;

/// <summary>
/// The pages of a document as strips of one tall sheet, each right below the one before it: a page's height is asked for when
/// something first reaches it. For vertical lines the sheet is a wide one, and everything here goes along <see cref="Axis"/>.
/// </summary>
/// <param name="heightOf">How high a page is, or how wide where its lines are vertical.</param>
/// <param name="startsVerso">Whether the first page is the back of a leaf.</param>
/// <param name="isRightToLeft">
/// Whether the pages follow each other from right to left, so that the front of a leaf lies at the left.
/// </param>
internal sealed class PageStack(Func<int, float> heightOf, bool startsVerso = false, bool isRightToLeft = false)
{
    // A document that asks for more, as by a break before each of its elements, stays whole from there on.
    internal const int MaxPages = 20_000;

    private readonly List<float> _tops = [0];

    /// <summary>Which way the pages follow each other, set before the first one is asked for.</summary>
    internal PageAxis Axis { get; set; }

    internal int Count { get; private set; } = 1;

    /// <summary>Whether a page is a left one, as of a book that lies open.</summary>
    internal bool IsLeft(int page) => page % 2 == 0 == (startsVerso != isRightToLeft);

    internal bool IsRightToLeft => isRightToLeft;

    internal bool IsFull { get; private set; }

    internal float TopOf(int page)
    {
        while (_tops.Count <= page)
            _tops.Add(_tops[^1] + Math.Max(1, heightOf(_tops.Count - 1)));
        return _tops[page];
    }

    internal float HeightOf(int page) => TopOf(page + 1) - TopOf(page);

    /// <summary>The page a place lies on; the line between two pages belongs to the lower one.</summary>
    internal int PageAt(float y)
    {
        if (y < _tops[^1])
        {
            int found = _tops.BinarySearch(y);
            return Math.Max(0, found >= 0 ? found : ~found - 1);
        }

        int page = _tops.Count - 1;
        while (page < MaxPages && TopOf(page + 1) <= y)
            page++;
        IsFull |= page == MaxPages;
        return page;
    }

    /// <summary>Makes the pages up to a place part of the document.</summary>
    internal void Reach(float bottom)
    {
        int page = PageAt(bottom);
        Count = Math.Max(Count, Math.Min(MaxPages, bottom > TopOf(page) + Paginator.Slack ? page + 1 : page));
    }
}
