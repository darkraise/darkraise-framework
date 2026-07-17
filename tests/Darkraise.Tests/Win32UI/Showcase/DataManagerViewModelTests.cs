namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UIShowcase.DataManager;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;

/// <summary>
/// The Northwind admin screen logic (spec §5/§6): filtering, sorting, paging, the checked set,
/// bulk actions, and the edit/add write-backs — all HWND-free against the pure ViewModel.
/// </summary>
public class DataManagerViewModelTests
{
    private static DataManagerViewModel Vm() => new();

    private static int StatusIndex(UserStatus status) => (int)status + 1; // 0 = "All statuses"

    [Fact]
    public void Boot_ShowsFirstPageOfEight_SortedByNameAscending_BadgeFortyTwo()
    {
        var vm = Vm();

        Assert.Equal(8, vm.PagedUsers.Count);
        Assert.Equal(42, vm.FilteredCount);
        Assert.Equal("42", vm.CountBadgeText);
        Assert.Equal("Showing 1–8 of 42 users", vm.ShowingText);
        Assert.Equal(1, vm.CurrentPage);
        var names = vm.PagedUsers.Select(u => u.Name).ToList();
        Assert.Equal(names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase), names);
    }

    [Fact]
    public void Boot_RangeLabelIsTheDefaultWindow_ButFilterIsInactive()
    {
        var vm = Vm();
        Assert.Equal("Apr 6 – Jul 6, 2026", vm.RangeLabel);
        Assert.False(vm.RangeActive);
        Assert.Equal(42, vm.FilteredCount); // invited (undated) rows still visible
    }

    // ── Search ──

    [Fact]
    public void Search_MatchesNameSubstring_CaseInsensitive()
    {
        var vm = Vm();
        vm.SetSearch("diallo");
        Assert.Contains(vm.PagedUsers, u => u.Name == "Amara Diallo");
        Assert.All(vm.PagedUsers, u => Assert.True(u.Name.Contains("diallo", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Search_MatchesEmailSubstring()
    {
        var vm = Vm();
        vm.SetSearch("jonas.weber@northwind");
        var only = Assert.Single(vm.PagedUsers);
        Assert.Equal("Jonas Weber", only.Name);
    }

    [Fact]
    public void Search_ResetsToPageOne_AndUpdatesCounts()
    {
        var vm = Vm();
        vm.SetPage(3);
        vm.SetSearch("a");
        Assert.Equal(1, vm.CurrentPage);
        Assert.StartsWith("Showing 1–", vm.ShowingText);
    }

    [Fact]
    public void Search_NoMatch_ShowsEmptyState()
    {
        var vm = Vm();
        vm.SetSearch("zzzzz-nobody");
        Assert.Empty(vm.PagedUsers);
        Assert.Equal(0, vm.FilteredCount);
        Assert.Equal("No users match your filters.", vm.ShowingText);
    }

    // ── Status filter ──

    [Fact]
    public void StatusFilter_NarrowsToOneStatus_AndAllRestores()
    {
        var vm = Vm();
        vm.SetStatusFilter(StatusIndex(UserStatus.Suspended));
        Assert.Equal(4, vm.FilteredCount);
        Assert.All(vm.PagedUsers, u => Assert.Equal(UserStatus.Suspended, u.Status));

        vm.SetStatusFilter(0);
        Assert.Equal(42, vm.FilteredCount);
    }

    // ── Date range ──

    [Fact]
    public void DateRange_Active_ExcludesUndatedInvitedRows()
    {
        var vm = Vm();
        vm.SetStatusFilter(StatusIndex(UserStatus.Invited));
        Assert.Equal(4, vm.FilteredCount); // invited visible with no range

        vm.SetStatusFilter(0);
        vm.SetRange(new DateTime(2026, 4, 6), new DateTime(2026, 7, 6));
        Assert.True(vm.RangeActive);
        // Assert on the FULL filtered set, not the page-1 slice: a leaked invited/undated row can sort
        // past page 1 under the default Name-ascending order and slip a page-only assertion.
        Assert.DoesNotContain(vm.FilteredForTest, u => u.Status == UserStatus.Invited);
        Assert.All(vm.FilteredForTest, u => Assert.NotNull(u.LastActiveUtc));
    }

    [Fact]
    public void DateRange_NarrowsToTheWindow_ThenClearRestores()
    {
        var vm = Vm();
        vm.SetRange(new DateTime(2026, 7, 1), new DateTime(2026, 7, 6));
        int windowed = vm.FilteredCount;
        Assert.All(
            vm.PagedUsers,
            u => Assert.InRange(u.LastActiveUtc!.Value.Date, new DateTime(2026, 7, 1), new DateTime(2026, 7, 6))
        );
        Assert.True(windowed < 42);

        vm.ClearRange();
        Assert.False(vm.RangeActive);
        Assert.Equal(42, vm.FilteredCount);
    }

    [Fact]
    public void SetRange_SwapsReversedEndpoints_AndUpdatesLabel()
    {
        var vm = Vm();
        vm.SetRange(new DateTime(2026, 6, 30), new DateTime(2026, 5, 1));
        Assert.Equal("May 1 – Jun 30, 2026", vm.RangeLabel);
    }

    // ── Sorting ──

    [Theory]
    [InlineData(UserSortField.Name)]
    [InlineData(UserSortField.Email)]
    [InlineData(UserSortField.Role)]
    [InlineData(UserSortField.Status)]
    [InlineData(UserSortField.LastActive)]
    public void Sort_AscendingThenDescending_ReversesOrder(UserSortField field)
    {
        var vm = Vm();

        vm.SetSort(field, SortOrder.Ascending);
        var asc = vm.FilteredForTest.Select(u => u.Email).ToList();
        vm.SetSort(field, SortOrder.Descending);
        var desc = vm.FilteredForTest.Select(u => u.Email).ToList();

        Assert.Equal(42, asc.Count);
        Assert.Equal(asc, ((IEnumerable<string>)desc).Reverse());
    }

    [Fact]
    public void Sort_NullOrder_RevertsToNameAscending()
    {
        var vm = Vm();
        vm.SetSort(UserSortField.Role, SortOrder.Descending);
        vm.SetSort(UserSortField.Role, null);
        Assert.Equal(UserSortField.Name, vm.SortField);
        Assert.Equal(SortOrder.Ascending, vm.SortOrderValue);
    }

    [Fact]
    public void Sort_IsDeterministic_TieBrokenByName()
    {
        var vm1 = Vm();
        var vm2 = Vm();
        vm1.SetPageSize(32);
        vm2.SetPageSize(32);
        vm1.SetSort(UserSortField.Role, SortOrder.Ascending);
        vm2.SetSort(UserSortField.Role, SortOrder.Ascending);
        Assert.Equal(vm1.PagedUsers.Select(u => u.Email), vm2.PagedUsers.Select(u => u.Email));
    }

    // ── Pagination ──

    [Fact]
    public void Paging_MovesTheWindow_AndCountString()
    {
        var vm = Vm();
        vm.SetPage(2);
        Assert.Equal(2, vm.CurrentPage);
        Assert.Equal("Showing 9–16 of 42 users", vm.ShowingText);
    }

    [Fact]
    public void PageCount_ReflectsPageSize()
    {
        var vm = Vm();
        Assert.Equal(6, vm.PageCount); // 42 / 8 -> 6
        vm.SetPageSize(16);
        Assert.Equal(3, vm.PageCount); // 42 / 16 -> 3
        vm.SetPageSize(32);
        Assert.Equal(2, vm.PageCount);
    }

    [Fact]
    public void PageSize_ResetsToPageOne()
    {
        var vm = Vm();
        vm.SetPage(4);
        vm.SetPageSize(16);
        Assert.Equal(1, vm.CurrentPage);
    }

    [Fact]
    public void LastPage_ShowsThePartialTail()
    {
        var vm = Vm();
        vm.SetPage(6);
        Assert.Equal("Showing 41–42 of 42 users", vm.ShowingText);
        Assert.Equal(2, vm.PagedUsers.Count);
    }

    // ── Checked set / selection bar ──

    [Fact]
    public void SetChecked_DrivesSelectionBarVisibilityAndCounts()
    {
        var vm = Vm();
        Assert.False(vm.HasChecked);

        vm.SetChecked([.. vm.PagedUsers.Take(2)]);
        Assert.True(vm.HasChecked);
        Assert.Equal("2 users selected", vm.CheckedCountText);
        Assert.Equal("2 selected", vm.SelectedStatusText);

        vm.SetChecked([vm.PagedUsers[0]]);
        Assert.Equal("1 user selected", vm.CheckedCountText);
    }

    [Fact]
    public void Recompute_ClearsTheCheckedSet()
    {
        var vm = Vm();
        vm.SetChecked([.. vm.PagedUsers]);
        Assert.True(vm.HasChecked);
        vm.SetPage(2);
        Assert.False(vm.HasChecked);
    }

    // ── Bulk actions ──

    [Fact]
    public void BulkAssignRole_SetsRoleOnCheckedRows_AndClearsSelection()
    {
        var vm = Vm();
        var targets = vm.PagedUsers.Take(3).ToList();
        vm.SetChecked(targets);

        vm.BulkAssignRole(UserRole.Admin);

        Assert.All(targets, u => Assert.Equal(UserRole.Admin, u.Role));
        Assert.False(vm.HasChecked);
    }

    [Fact]
    public void BulkDeactivate_SetsStatusOnCheckedRows()
    {
        var vm = Vm();
        var targets = vm.PagedUsers.Take(2).ToList();
        vm.SetChecked(targets);

        vm.BulkDeactivate();

        Assert.All(targets, u => Assert.Equal(UserStatus.Deactivated, u.Status));
    }

    [Fact]
    public void DeleteUsers_RemovesFromDirectory_AndUpdatesCount()
    {
        var vm = Vm();
        var doomed = vm.PagedUsers.Take(2).ToList();
        vm.SetChecked(doomed);

        vm.DeleteUsers(doomed);

        Assert.Equal(40, vm.FilteredCount);
        Assert.False(vm.HasChecked);
        Assert.DoesNotContain(vm.PagedUsers, doomed.Contains);
    }

    [Fact]
    public void DescribeUsers_NamesTheFirstTwoAndCountsTheRest()
    {
        var users = DataManagerSeed.CreateUsers();
        Assert.Equal("no users", DataManagerViewModel.DescribeUsers([]));
        Assert.Equal(users[0].Name, DataManagerViewModel.DescribeUsers([users[0]]));
        Assert.Equal($"{users[0].Name} and {users[1].Name}", DataManagerViewModel.DescribeUsers([users[0], users[1]]));
        Assert.Equal(
            $"{users[0].Name}, {users[1].Name}, and 1 other",
            DataManagerViewModel.DescribeUsers([users[0], users[1], users[2]])
        );
        Assert.Equal(
            $"{users[0].Name}, {users[1].Name}, and 2 others",
            DataManagerViewModel.DescribeUsers([users[0], users[1], users[2], users[3]])
        );
    }

    // ── Per-cell edit write-back ──

    [Fact]
    public void NotifyCellEdited_RepublishesAfterAModelMutation()
    {
        var vm = Vm();
        vm.SetStatusFilter(StatusIndex(UserStatus.Active));
        int activeBefore = vm.FilteredCount;
        var first = vm.PagedUsers[0];

        first.Status = UserStatus.Suspended; // as a Role/inline edit would write
        vm.NotifyCellEdited();

        Assert.Equal(activeBefore - 1, vm.FilteredCount);
    }

    // ── Editor dialog ──

    [Fact]
    public void SaveUser_WritesBackAllFields()
    {
        var vm = Vm();
        var target = vm.PagedUsers[0];

        vm.SaveUser(target, "Renamed Person", "renamed@northwind.dev", UserRole.Viewer, UserStatus.Suspended);

        Assert.Equal("Renamed Person", target.Name);
        Assert.Equal("renamed@northwind.dev", target.Email);
        Assert.Equal(UserRole.Viewer, target.Role);
        Assert.Equal(UserStatus.Suspended, target.Status);
    }

    [Fact]
    public void SaveUser_InvitedClearsLastActive()
    {
        var vm = Vm();
        var target = vm.PagedUsers.First(u => u.LastActiveUtc is not null);
        vm.SaveUser(target, target.Name, target.Email, target.Role, UserStatus.Invited);
        Assert.Null(target.LastActiveUtc);
    }

    [Fact]
    public void AddUser_AppendsToTheDirectory_AndGrowsTheCount()
    {
        var vm = Vm();
        var added = vm.AddUser("Zzz Newcomer", "zzz.newcomer@northwind.dev", UserRole.Editor, UserStatus.Active);

        Assert.Equal(43, vm.FilteredCount);
        Assert.Equal("Zzz Newcomer", added.Name);
        vm.SetPage(vm.PageCount);
        Assert.Contains(vm.PagedUsers, u => u.Name == "Zzz Newcomer"); // sorts to the end (Name asc)
    }

    [Fact]
    public void ExportSummary_ReflectsTheFilteredCount()
    {
        var vm = Vm();
        Assert.Equal("Exported 42 users to CSV", vm.ExportSummary());
        vm.SetStatusFilter(StatusIndex(UserStatus.Suspended));
        Assert.Equal("Exported 4 users to CSV", vm.ExportSummary());
    }
}
