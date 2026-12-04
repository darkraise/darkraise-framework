using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Controls.Scrolling;

namespace Darkraise.Win32UI.Controls;

public partial class ListBox : IAutomationFragmentSource
{
    private string[] _automationSnapshot = [];
    private int _automationGeneration;

    internal override ControlElementProvider CreateAutomationProvider() =>
        new FragmentListElementProvider(this, selectionRequired: false);

    /// <summary>
    /// One ListItem per visible row, as the data grid reports its rows: a list of thousands stays cheap to walk, and a
    /// client reaches the rest by scrolling. <see cref="Items"/> is a live list, so a change is noticed here by
    /// comparing it with the rows last reported; a changed set takes a new generation in every key.
    /// </summary>
    IReadOnlyList<AutomationFragment> IAutomationFragmentSource.GetAutomationFragments()
    {
        if (_isBusy)
            return [];
        if (!_items.SequenceEqual(_automationSnapshot))
        {
            _automationGeneration++;
            _automationSnapshot = [.. _items];
        }

        var box = LocalContentBox();
        int stride = ItemStride;
        int itemHeight = ItemHeight;
        var (first, last) = RowWindow.Compute(_scroller.Offset, box.Height, stride, _items.Count);
        var fragments = new List<AutomationFragment>();
        for (int i = first; i <= last && i < _items.Count; i++)
        {
            int index = i;
            int rowY = box.Y + 2 + i * stride - _scroller.Offset;
            int top = Math.Max(rowY, box.Y);
            int height = Math.Min(rowY + itemHeight, box.Y + box.Height) - top;
            if (height <= 0)
                continue;
            fragments.Add(
                new AutomationFragment(
                    ((_automationGeneration & 0x7FF) << 20) | (index & 0xFFFFF),
                    UiaProviderIds.ListItemControlType,
                    _items[index],
                    new Layout.Rectangle(box.X, top, box.Width, height),
                    AutomationPatterns.SelectionItem | AutomationPatterns.ScrollItem,
                    Invoke: null,
                    IsSelected: () => _selectedIndices.Contains(index),
                    Select: () => SelectFromAutomation(index),
                    ScrollIntoView: () => EnsureVisible(index)
                )
            );
        }
        return fragments;
    }

    private void SelectFromAutomation(int index)
    {
        if (index >= _items.Count)
            return;
        if (SelectionMode == ListSelectionMode.Multiple)
            ClearMultiSelection();
        SelectedIndex = index;
        if (SelectionMode == ListSelectionMode.Multiple)
            _selectedIndices.Add(index);
        EnsureVisible(index);
    }
}
