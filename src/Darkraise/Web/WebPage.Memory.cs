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

    private DisplayList PaintList(Load page, DocumentLayout layout, bool whole) =>
        layout.Paint(LayoutBudget.DisplayBytes(page.RoomForLayout(_place is null)), whole);

    private void LayAgain(Load page)
    {
        if (ReferenceEquals(_current, page))
            _layoutDirty = true;
    }

    private sealed partial class Load
    {
        private long _layoutBytes;
        private long _displayBytes;

        internal required PageMemory Memory { get; init; }

        internal required Action<Load> Relay { get; init; }

        internal long RoomForLayout(bool isWindow) => Memory.RoomForLayout(_layoutBytes + _displayBytes, isWindow);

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

        private void HoldSheets(long characters)
        {
            _sheetText += characters;
            Memory.Change(characters * sizeof(char));
        }

        private void LeaveMemory()
        {
            HoldLayout(0);
            HoldDisplay(0);
            HoldSheets(-_sheetText);
            Memory.Leave(this);
        }

        long IPageMemoryHolder.Spare => Files.HeldBytes + Images.SpareBytes;

        void IPageMemoryHolder.LetGo(MemoryStep step, long bytes)
        {
            if (step == MemoryStep.Files)
                Files.LetGo(bytes);
            else
                Images.LetGo(bytes, drawn: step == MemoryStep.Drawn);
        }

        void IPageMemoryHolder.LayAgain() => Relay(this);
    }
}
