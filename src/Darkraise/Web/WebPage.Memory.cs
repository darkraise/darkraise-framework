using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;

namespace Darkraise.Web;

// What the documents of the window and of its frames hold together (PageMemory): each tells it of its layout, its display list and the
// text of its style sheets here, and of the rest where that is counted.
public sealed partial class WebPage
{
    /// <summary>Gets the memory of the document that is shown.</summary>
    internal PageMemory? Memory => _current?.Memory;

    internal PageDisk? Disk => _current?.Disk;

    private DisplayList PaintList(Load page, DocumentLayout layout, bool whole) =>
        layout.Paint(LayoutBudget.DisplayBytes(page.RoomForLayout(_place is null)), whole);

    // Another page of the window took the room of what this one shows, which no event of its own tells the host.
    private bool _owesFrame;

    private void TakeLess(Load page, bool layout)
    {
        if (!ReferenceEquals(_current, page))
            return;
        _owesFrame = _paintDirty = true;
        _layoutDirty |= layout;
    }

    // When the page is to be updated for its memory: others took some of it, or what was left out has room again.
    private TimeSpan? MemoryDue =>
        _current is not { } page ? null
        : _owesFrame ? _host.Now
        : CouldBeWhole(page) || page.Images.CouldReturn ? page.Memory.ReturnsAt
        : null;

    private void TakeBack(Load page)
    {
        _owesFrame = false;
        bool couldBeWhole = CouldBeWhole(page);
        bool couldReturn = page.Images.CouldReturn;
        if (!couldBeWhole && !couldReturn || !page.Memory.MayReturn)
            return;
        if (couldBeWhole)
        {
            page.Memory.Returned();
            page.CutRoom = page.RoomForLayout(_place is null);
            _layoutDirty = true;
        }
        if (couldReturn)
            page.Images.Return();
    }

    private bool CouldBeWhole(Load page) =>
        page.CutRoom is { } room && page.RoomForLayout(_place is null) >= room + page.Memory.Slack;

    // The layout or its display list is there, whole or cut short.
    private void NoteCut(Load page, bool isCut)
    {
        long room = page.RoomForLayout(_place is null);
        if (!isCut || room >= LayoutBudget.WholeRoom)
        {
            page.CutRoom = null;
            return;
        }
        if (!(page.CutRoom <= room))
            page.Memory.Gone();
        page.CutRoom = room;
    }

    // The frame a script looked for elements in, and the page painted whole.
    private void HoldLists() => _current?.HoldLists((_sought?.Frame.HeldBytes ?? 0) + (_whole?.Whole.HeldBytes ?? 0));

    private sealed partial class Load
    {
        private long _layoutBytes;
        private long _displayBytes;
        private long _listBytes;

        internal required PageMemory Memory { get; init; }

        internal required PageDisk Disk { get; init; }

        internal required bool IsFrame { get; init; }

        internal required Action<Load, bool> TakeLess { get; init; }

        // What there was for the layout when it was cut short for that.
        internal long? CutRoom { get; set; }

        internal long RoomForLayout(bool isWindow) => Memory.RoomForLayout(_layoutBytes + _displayBytes + _listBytes, isWindow);

        internal void HoldLayout(long bytes)
        {
            long by = bytes - _layoutBytes;
            _layoutBytes = bytes;
            Memory.ChangeLayout(this, by);
        }

        internal void HoldDisplay(long bytes)
        {
            long by = bytes - _displayBytes;
            _displayBytes = bytes;
            Memory.ChangeLayout(this, by);
        }

        internal void HoldLists(long bytes)
        {
            long by = bytes - _listBytes;
            _listBytes = bytes;
            if (by != 0)
                Memory.ChangeLayout(this, by);
        }

        private void HoldSheets(long characters)
        {
            _sheetText += characters;
            Memory.Change(characters * sizeof(char), IsFrame);
        }

        private void LeaveMemory()
        {
            HoldLayout(0);
            HoldDisplay(0);
            HoldLists(0);
            HoldSheets(-_sheetText);
            Memory.Leave(this);
        }

        long IPageMemoryHolder.Spare => Files.HeldBytes + Images.SpareBytes;

        void IPageMemoryHolder.LetGo(MemoryStep step, long bytes)
        {
            if (step == MemoryStep.Files)
                Files.LetGo(bytes);
            else if (Images.LetGo(bytes, drawn: step == MemoryStep.Drawn))
            {
                Memory.Gone();
                TakeLess(this, false);
            }
        }

        void IPageMemoryHolder.LayAgain() => TakeLess(this, true);

        bool IPageMemoryHolder.LetGoOfFonts() => Fonts.LetGo();
    }
}
