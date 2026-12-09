namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.ThumbnailGridTestSupport;

/// <summary>
/// Pointer and keyboard selection. Unless a test says otherwise the grid is 400 by 300 with 64 pixel thumbnails:
/// 5 columns, so 12 items are rows 0 to 4, 5 to 9 and 10 to 11.
/// </summary>
[Collection("ThemeManager")]
public class ThumbnailGridSelectionTests
{
    public ThumbnailGridSelectionTests() => ThemeManager.Initialize();

    private static void RightClick(ThumbnailGrid grid, int index)
    {
        Rectangle rect = grid.ItemRectForTest(index);
        grid.OnMouseDown(MouseButton.Right, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
    }

    [Fact]
    public void AClick_SelectsTheItemAlone_AndMakesItCurrent()
    {
        var grid = MakeGrid(10, mode: ListSelectionMode.Multiple);
        int raised = 0;
        grid.SelectionChanged += () => raised++;

        Click(grid, 3);
        Click(grid, 6);

        Assert.Equal([6], grid.SelectedIndices);
        Assert.Equal(1, grid.SelectedCount);
        Assert.True(grid.IsSelected(6));
        Assert.False(grid.IsSelected(3));
        Assert.Equal(6, grid.CurrentIndex);
        Assert.Equal(2, raised);
    }

    [Fact]
    public void AClickOnEmptySpace_ChangesNothing()
    {
        var grid = MakeGrid(10);
        Click(grid, 3);
        int raised = 0;
        grid.SelectionChanged += () => raised++;

        grid.OnMouseMove(80, 10); // the gap between item 0 and item 1
        grid.ClickItem(ctrl: false, shift: false);
        grid.OnMouseMove(10, 250); // below the last row
        grid.ClickItem(ctrl: false, shift: false);

        Assert.Equal([3], grid.SelectedIndices);
        Assert.Equal(3, grid.CurrentIndex);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void CtrlAndAClick_ToggleTheItem_InMultipleMode()
    {
        var grid = MakeGrid(10, mode: ListSelectionMode.Multiple);

        Click(grid, 2);
        Click(grid, 5, ctrl: true);
        Assert.Equal([2, 5], grid.SelectedIndices);
        Assert.Equal(5, grid.CurrentIndex);

        Click(grid, 2, ctrl: true);
        Assert.Equal([5], grid.SelectedIndices);
        Assert.Equal(2, grid.CurrentIndex);
    }

    [Fact]
    public void ShiftAndAClick_SelectTheRangeFromTheAnchor_WhichALaterShiftClickKeeps()
    {
        var grid = MakeGrid(10, mode: ListSelectionMode.Multiple);

        Click(grid, 2);
        Click(grid, 7, shift: true);
        Assert.Equal([2, 3, 4, 5, 6, 7], grid.SelectedIndices);

        Click(grid, 0, shift: true);
        Assert.Equal([0, 1, 2], grid.SelectedIndices);
        Assert.Equal(0, grid.CurrentIndex);

        Click(grid, 9, ctrl: true); // a Ctrl click moves the anchor
        Click(grid, 7, shift: true);
        Assert.Equal([7, 8, 9], grid.SelectedIndices);
    }

    [Fact]
    public void OneMode_IgnoresCtrlAndShift()
    {
        var grid = MakeGrid(10);

        Click(grid, 2);
        Click(grid, 5, ctrl: true);
        Assert.Equal([5], grid.SelectedIndices);

        Click(grid, 7, shift: true);
        Assert.Equal([7], grid.SelectedIndices);
    }

    [Fact]
    public void ADoubleClick_ActivatesTheItemOnce()
    {
        var grid = MakeGrid(10);
        var activated = new List<int>();
        grid.ItemActivated += activated.Add;

        Click(grid, 3);
        Assert.Empty(activated);
        Click(grid, 3);
        Assert.Equal([3], activated);

        Click(grid, 3); // the third click opens a new pair
        Assert.Equal([3], activated);
        Click(grid, 4); // and a click on another item never closes one
        Assert.Equal([3], activated);
    }

    [Fact]
    public void ARightClick_TargetsWhatItLandsOn_ThenAsksForTheMenu()
    {
        var grid = MakeGrid(10, mode: ListSelectionMode.Multiple);
        var asked = new List<int>();
        var raised = new List<int>();
        grid.ItemContextMenu = index =>
        {
            asked.Add(index);
            return null;
        };
        grid.ItemRightClicked += raised.Add;
        Click(grid, 2);
        Click(grid, 4, shift: true);

        RightClick(grid, 3); // inside the selected group: the group stays
        Assert.Equal([2, 3, 4], grid.SelectedIndices);

        RightClick(grid, 7); // outside it: the item becomes the selection
        Assert.Equal([7], grid.SelectedIndices);
        Assert.Equal(7, grid.CurrentIndex);

        grid.OnMouseDown(MouseButton.Right, 10, 250); // below the last row: nothing changes
        Assert.Equal([7], grid.SelectedIndices);

        Assert.Equal([3, 7, -1], asked);
        Assert.Equal([3, 7, -1], raised);
    }

    [Fact]
    public void ARightClick_OnTheScrollbar_IsNotARightClickOnAnItem()
    {
        var grid = MakeGrid(100); // the strip is x 386 to 400
        var raised = new List<int>();
        grid.ItemRightClicked += raised.Add;

        grid.OnMouseDown(MouseButton.Right, 393, 50);

        Assert.Empty(raised);
        Assert.Equal(0, grid.SelectedCount);
    }

    [Theory]
    [InlineData(12, 0, VkRight, 1)]
    [InlineData(12, 6, VkLeft, 5)]
    [InlineData(12, 0, VkDown, 5)]
    [InlineData(12, 6, VkUp, 1)]
    [InlineData(12, 7, VkHome, 0)]
    [InlineData(12, 3, VkEnd, 11)]
    [InlineData(12, 8, VkDown, 11)] // no item below it, but a lower row exists: its last item
    [InlineData(12, 11, VkDown, 11)]
    [InlineData(12, 0, VkLeft, 0)]
    [InlineData(12, 2, VkUp, 2)]
    [InlineData(12, 4, VkRight, 5)] // the end of a row wraps to the next
    [InlineData(12, 0, VkPageDown, 11)]
    [InlineData(12, 11, VkPageUp, 0)]
    [InlineData(150_000, 0, VkPageDown, 15)] // a 300 high view pages by its 3 whole rows of 98
    [InlineData(150_000, 100, VkPageUp, 85)]
    [InlineData(150_000, 3, VkEnd, 149_999)]
    [InlineData(150_000, 149_999, VkHome, 0)]
    public void ANavigationKey_MovesTheSelectionAlongTheGrid(int count, int from, int key, int want)
    {
        var grid = MakeGrid(count);
        grid.Select(from);

        Assert.True(Key(grid, key));

        Assert.Equal(want, grid.CurrentIndex);
        Assert.Equal([want], grid.SelectedIndices);
    }

    [Theory]
    [InlineData(VkRight, 0)]
    [InlineData(VkLeft, 0)]
    [InlineData(VkDown, 0)]
    [InlineData(VkUp, 0)]
    [InlineData(VkPageDown, 0)]
    [InlineData(VkPageUp, 0)]
    [InlineData(VkHome, 0)]
    [InlineData(VkEnd, 9)]
    public void WithNoCurrentItem_ANavigationKey_StartsAtTheFirstItem_AndEndAtTheLast(int key, int want)
    {
        var grid = MakeGrid(10);

        Assert.True(Key(grid, key));

        Assert.Equal([want], grid.SelectedIndices);
    }

    [Theory]
    [InlineData(VkRight)]
    [InlineData(VkDown)]
    [InlineData(VkEnd)]
    [InlineData(VkReturn)]
    [InlineData(VkSpace)]
    public void AGridWithoutItems_ConsumesNoKey(int key)
    {
        var grid = MakeGrid(0, mode: ListSelectionMode.Multiple);

        Assert.False(Key(grid, key));
        Assert.Equal(-1, grid.CurrentIndex);
    }

    // A click focuses the grid without the keyboard cue; a key that moves or uses the current item must show it.
    [Theory]
    [InlineData(VkDown, true)]
    [InlineData(VkReturn, true)]
    [InlineData(VkSpace, false)] // one mode leaves Space to the host
    public void AKeyTheGridHandles_MakesFocusKeyboardVisible(int key, bool want)
    {
        var grid = MakeGrid(12);
        Click(grid, 3);
        Assert.False(grid.IsFocusVisible);

        Key(grid, key);

        Assert.Equal(want, grid.IsFocusVisible);
    }

    [Fact]
    public void ShiftAndANavigationKey_ExtendTheRangeFromTheAnchor()
    {
        var grid = MakeGrid(12, mode: ListSelectionMode.Multiple);
        grid.Select(2);

        Key(grid, VkRight, shift: true);
        Key(grid, VkRight, shift: true);
        Assert.Equal([2, 3, 4], grid.SelectedIndices);
        Assert.Equal(4, grid.CurrentIndex);

        Key(grid, VkLeft, shift: true);
        Assert.Equal([2, 3], grid.SelectedIndices);

        Key(grid, VkDown, shift: true);
        Assert.Equal([2, 3, 4, 5, 6, 7, 8], grid.SelectedIndices);
        Assert.Equal(8, grid.CurrentIndex);
    }

    [Fact]
    public void CtrlAndANavigationKey_MoveTheCurrentItemOnly_AndSpaceTogglesIt()
    {
        var grid = MakeGrid(12, mode: ListSelectionMode.Multiple);
        grid.Select(2);

        Key(grid, VkRight, ctrl: true);
        Assert.Equal(3, grid.CurrentIndex);
        Assert.Equal([2], grid.SelectedIndices);

        Assert.True(Key(grid, VkSpace));
        Assert.Equal([2, 3], grid.SelectedIndices);

        Assert.True(Key(grid, VkSpace));
        Assert.Equal([2], grid.SelectedIndices);
        Assert.Equal(3, grid.CurrentIndex);
    }

    [Fact]
    public void OneMode_MovesTheSelectionWhateverIsHeld_AndLeavesSpaceAlone()
    {
        var grid = MakeGrid(12);
        grid.Select(2);

        Key(grid, VkRight, ctrl: true);
        Assert.Equal([3], grid.SelectedIndices);

        Key(grid, VkRight, shift: true);
        Assert.Equal([4], grid.SelectedIndices);

        Assert.False(Key(grid, VkSpace));
        Assert.Equal([4], grid.SelectedIndices);
    }

    [Fact]
    public void CtrlAndA_SelectEveryItem_InMultipleModeOnly()
    {
        var many = MakeGrid(150_000, mode: ListSelectionMode.Multiple);
        Assert.False(Key(many, VkA));
        Assert.Equal(0, many.SelectedCount);

        Assert.True(Key(many, VkA, ctrl: true));
        Assert.Equal(150_000, many.SelectedCount);
        Assert.True(many.IsSelected(149_999));

        var one = MakeGrid(10);
        Assert.False(Key(one, VkA, ctrl: true));
        Assert.Equal(0, one.SelectedCount);
    }

    [Fact]
    public void Enter_ActivatesTheCurrentItem()
    {
        var grid = MakeGrid(10);
        var activated = new List<int>();
        grid.ItemActivated += activated.Add;

        Assert.False(Key(grid, VkReturn));
        Assert.Empty(activated);

        grid.Select(4);
        Assert.True(Key(grid, VkReturn));
        Assert.Equal([4], activated);
    }

    [Fact]
    public void TheCurrentItem_IsScrolledIntoView_AsTheKeysMoveIt()
    {
        // Rows are 94 high every 98 from y 4, in a 300 high view.
        var grid = MakeGrid(100);
        grid.Select(0);

        Key(grid, VkDown);
        Key(grid, VkDown);
        Assert.Equal(0, grid.ScrollOffsetForTest); // row 2 ends at 294: still in view

        Key(grid, VkDown);
        Assert.Equal(96, grid.ScrollOffsetForTest); // row 3 ends at 392: 392 + 4 - 300

        Key(grid, VkDown);
        Assert.Equal(194, grid.ScrollOffsetForTest);

        Key(grid, VkUp);
        Key(grid, VkUp);
        Assert.Equal(194, grid.ScrollOffsetForTest); // row 2 starts at 200: still in view

        Key(grid, VkUp);
        Assert.Equal(98, grid.ScrollOffsetForTest); // row 1 starts at 102: 102 - 4

        Key(grid, VkEnd);
        Assert.Equal(1664, grid.ScrollOffsetForTest);
    }

    [Fact]
    public void End_Over150000Items_ScrollsToTheBottom()
    {
        var grid = MakeGrid(150_000);
        grid.Select(0);

        Key(grid, VkEnd);

        Assert.Equal(2_939_704, grid.ScrollOffsetForTest);
    }

    [Fact]
    public void AnItemTallerThanTheView_IsScrolledToItsTop()
    {
        // At 512 in a 400 wide view a tile is 400 high every 404 from y 4: taller than the 300 high view.
        var grid = MakeGrid(4, size: 512);
        grid.Select(0);

        Key(grid, VkDown);

        Assert.Equal(404, grid.ScrollOffsetForTest); // tile 1 starts at 408: 408 - 4
        Key(grid, VkDown);
        Assert.Equal(808, grid.ScrollOffsetForTest);
    }

    [Fact]
    public void TheListView_MovesByOneRow_AndLeavesLeftAndRightToTheHost()
    {
        var grid = MakeGrid(10, view: ThumbnailGridView.List);
        grid.Select(3);

        Assert.False(Key(grid, VkLeft));
        Assert.False(Key(grid, VkRight));
        Assert.Equal(3, grid.CurrentIndex);

        Assert.True(Key(grid, VkDown));
        Assert.Equal([4], grid.SelectedIndices);

        Key(grid, VkUp);
        Key(grid, VkUp);
        Assert.Equal([2], grid.SelectedIndices);
    }

    [Fact]
    public void ABusyGrid_IgnoresKeysClicksAndRightClicks()
    {
        var grid = MakeGrid(10);
        grid.Select(2);
        var activated = new List<int>();
        var rightClicked = new List<int>();
        grid.ItemActivated += activated.Add;
        grid.ItemRightClicked += rightClicked.Add;

        grid.IsBusy = true;

        Assert.False(Key(grid, VkDown));
        Assert.False(Key(grid, VkReturn));
        Click(grid, 5);
        Click(grid, 5);
        RightClick(grid, 6);
        Assert.Equal([2], grid.SelectedIndices);
        Assert.Empty(activated);
        Assert.Empty(rightClicked);
    }

    [Fact]
    public void LoweringTheItemCount_DropsTheSelectionPastTheNewEnd()
    {
        var grid = MakeGrid(10, mode: ListSelectionMode.Multiple);
        Click(grid, 2);
        Click(grid, 7, shift: true);
        int raised = 0;
        grid.SelectionChanged += () => raised++;

        grid.ItemCount = 5;

        Assert.Equal([2, 3, 4], grid.SelectedIndices);
        Assert.Equal(-1, grid.CurrentIndex); // it was item 7
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Select_ReplacesTheSelection_AndAnIndexOutsideTheItemsClearsIt()
    {
        var grid = MakeGrid(10, mode: ListSelectionMode.Multiple);
        int raised = 0;
        grid.SelectionChanged += () => raised++;

        grid.Select(4);
        grid.Select(4);
        Assert.Equal([4], grid.SelectedIndices);
        Assert.Equal(4, grid.CurrentIndex);
        Assert.Equal(1, raised);

        grid.Select(10);
        Assert.Equal(0, grid.SelectedCount);
        Assert.Equal(-1, grid.CurrentIndex);
        Assert.Equal(2, raised);
    }

    [Fact]
    public void SelectAll_AndClearSelection_WorkOnTheWholeSet()
    {
        var one = MakeGrid(10);
        one.SelectAll();
        Assert.Equal(0, one.SelectedCount);

        var grid = MakeGrid(10, mode: ListSelectionMode.Multiple);
        grid.Select(3);
        grid.SelectAll();
        Assert.Equal(Enumerable.Range(0, 10), grid.SelectedIndices);
        Assert.Equal(3, grid.CurrentIndex);

        grid.ClearSelection();
        Assert.Equal(0, grid.SelectedCount);
        Assert.Equal(-1, grid.CurrentIndex);
    }

    [Fact]
    public void SelectRange_SelectsTheRange_AnchorsItsStart_AndMakesItsEndCurrent()
    {
        var grid = MakeGrid(12, mode: ListSelectionMode.Multiple);
        int raised = 0;
        grid.SelectionChanged += () => raised++;

        grid.SelectRange(2, 5);
        grid.SelectRange(2, 5);

        Assert.Equal([2, 3, 4, 5], grid.SelectedIndices);
        Assert.Equal(5, grid.CurrentIndex);
        Assert.Equal(1, raised);

        Click(grid, 0, shift: true); // the range's start is the anchor
        Assert.Equal([0, 1, 2], grid.SelectedIndices);
    }

    [Fact]
    public void SelectRange_Backwards_KeepsItsStartAsTheAnchor()
    {
        var grid = MakeGrid(12, mode: ListSelectionMode.Multiple);

        grid.SelectRange(7, 3);

        Assert.Equal([3, 4, 5, 6, 7], grid.SelectedIndices);
        Assert.Equal(3, grid.CurrentIndex);

        Click(grid, 9, shift: true);
        Assert.Equal([7, 8, 9], grid.SelectedIndices);
    }

    [Fact]
    public void SelectRange_KeepsThePartInsideTheItems_AndClearsWhenThereIsNone()
    {
        var grid = MakeGrid(12, mode: ListSelectionMode.Multiple);

        grid.SelectRange(9, 40);
        Assert.Equal([9, 10, 11], grid.SelectedIndices);
        Assert.Equal(11, grid.CurrentIndex);

        grid.SelectRange(-5, 1);
        Assert.Equal([0, 1], grid.SelectedIndices);
        Assert.Equal(1, grid.CurrentIndex);

        grid.SelectRange(20, 30);
        Assert.Equal(0, grid.SelectedCount);
        Assert.Equal(-1, grid.CurrentIndex);
    }

    [Fact]
    public void SelectRange_InOneMode_SelectsItsEndAlone()
    {
        var grid = MakeGrid(12);

        grid.SelectRange(2, 5);

        Assert.Equal([5], grid.SelectedIndices);
        Assert.Equal(5, grid.CurrentIndex);
    }

    [Fact]
    public void SelectRange_ScrollsItsEndIntoView()
    {
        var grid = MakeGrid(150_000, mode: ListSelectionMode.Multiple);

        grid.SelectRange(0, 149_999);

        Assert.Equal(150_000, grid.SelectedCount);
        Assert.Equal(grid.MaxScrollForTest, grid.ScrollOffsetForTest);
    }

    [Fact]
    public void SelectItems_SelectsExactlyTheGivenItems_MakesTheGivenOneCurrent_AndRaisesOnce()
    {
        var grid = MakeGrid(12, mode: ListSelectionMode.Multiple);
        grid.Select(1);
        int raised = 0;
        grid.SelectionChanged += () => raised++;

        grid.SelectItems([7, 2, 3, 9], 3);
        grid.SelectItems([2, 3, 7, 9], 3);

        Assert.Equal([2, 3, 7, 9], grid.SelectedIndices);
        Assert.Equal(3, grid.CurrentIndex);
        Assert.Equal(1, raised);

        Click(grid, 5, shift: true); // the current item is the anchor
        Assert.Equal([3, 4, 5], grid.SelectedIndices);
    }

    [Fact]
    public void SelectItems_WithTheSameItemsAndAnotherCurrentOne_RaisesForTheCurrentItem()
    {
        var grid = MakeGrid(12, mode: ListSelectionMode.Multiple);
        grid.SelectItems([2, 3], 3);
        int raised = 0;
        grid.SelectionChanged += () => raised++;

        grid.SelectItems([2, 3], 2);

        Assert.Equal([2, 3], grid.SelectedIndices);
        Assert.Equal(2, grid.CurrentIndex);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void SelectItems_DropsWhatIsOutsideTheItems()
    {
        var grid = MakeGrid(12, mode: ListSelectionMode.Multiple);

        grid.SelectItems([-1, 4, 40], 40);
        Assert.Equal([4], grid.SelectedIndices);
        Assert.Equal(-1, grid.CurrentIndex);

        grid.SelectItems([4], 6); // as after Ctrl and a click that took item 6 out of the selection
        Assert.Equal([4], grid.SelectedIndices);
        Assert.Equal(6, grid.CurrentIndex);

        grid.SelectItems([], -1);
        Assert.Equal(0, grid.SelectedCount);
        Assert.Equal(-1, grid.CurrentIndex);
    }

    [Fact]
    public void SelectItems_InOneMode_SelectsTheCurrentItemAlone_WhenItIsAmongThem()
    {
        var grid = MakeGrid(12);

        grid.SelectItems([2, 5], 5);
        Assert.Equal([5], grid.SelectedIndices);
        Assert.Equal(5, grid.CurrentIndex);

        grid.SelectItems([2, 5], 3);
        Assert.Equal(0, grid.SelectedCount);
        Assert.Equal(-1, grid.CurrentIndex);
    }

    [Fact]
    public void SelectItems_LeavesTheScrollWhereItIs()
    {
        // A host restores a selection after its items changed behind the view, which must not move under the user;
        // it calls EnsureVisible when it wants the current item shown.
        var grid = MakeGrid(150_000, mode: ListSelectionMode.Multiple);

        grid.SelectItems([0, 149_999], 149_999);

        Assert.Equal(149_999, grid.CurrentIndex);
        Assert.Equal(0, grid.ScrollOffsetForTest);
    }
}
