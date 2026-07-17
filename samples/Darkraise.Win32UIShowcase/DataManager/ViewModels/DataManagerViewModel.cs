namespace Darkraise.Win32UIShowcase.DataManager.ViewModels;

using System.Globalization;
using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

/// <summary>Which column the directory is sorted by (spec §5).</summary>
public enum UserSortField
{
    Name,
    Email,
    Role,
    Status,
    LastActive,
}

/// <summary>Ascending or descending — mirrors the grid's own two-state arrow.</summary>
public enum SortOrder
{
    Ascending,
    Descending,
}

/// <summary>
/// The Northwind admin screen (spec §6). Owns the seeded 42-user directory and all of the
/// filter, sort, page, and checked-row state; every derived list and count string flows from a
/// single <see cref="Recompute"/> funnel. No UI types leak in — the view owns the grid, dialogs,
/// menus, and the date-range popover, and calls these methods on confirm. Singleton so re-opening
/// the window keeps the directory's edits.
/// </summary>
[ViewModel(ServiceLifetime.Transient)]
public sealed class DataManagerViewModel : DarkraiseScreen
{
    private readonly List<User> _users;

    private string _searchText = "";
    private UserStatus? _statusFilter;
    private bool _rangeActive;
    private DateTime _rangeStart = DataManagerSeed.RangeDefaultStart;
    private DateTime _rangeEnd = DataManagerSeed.RangeDefaultEnd;

    private UserSortField _sortField = UserSortField.Name;
    private SortOrder _sortOrder = SortOrder.Ascending;

    private int _pageIndex;
    private int _pageSize = DataManagerSeed.PageSizes[0];

    private IReadOnlyList<User> _filtered = [];
    private IReadOnlyList<User> _pagedUsers = [];
    private IReadOnlyList<User> _checked = [];

    public DataManagerViewModel()
    {
        DisplayName = "Northwind admin";
        _users = DataManagerSeed.CreateUsers();
        Recompute();
    }

    // ── Derived, published state (all refreshed by Recompute) ──

    /// <summary>The current page's rows — filtered, sorted, and sliced. The view binds the grid to this.</summary>
    public IReadOnlyList<User> PagedUsers
    {
        get => _pagedUsers;
        private set => Set(ref _pagedUsers, value);
    }

    /// <summary>Count of the filtered directory (drives the "42" Badge, footer N, and status bar).</summary>
    public int FilteredCount => _filtered.Count;

    public string CountBadgeText => _filtered.Count.ToString(CultureInfo.InvariantCulture);

    /// <summary>1-based page count, never below one.</summary>
    public int PageCount => Math.Max(1, (int)Math.Ceiling(_filtered.Count / (double)_pageSize));

    /// <summary>1-based current page, for the <c>Pagination</c> control.</summary>
    public int CurrentPage => _pageIndex + 1;

    public int PageSize => _pageSize;

    /// <summary>"Showing 1–8 of 42 users" (spec §2). Reads "No users match your filters." when empty.</summary>
    public string ShowingText
    {
        get
        {
            if (_filtered.Count == 0)
                return "No users match your filters.";
            int first = _pageIndex * _pageSize + 1;
            int last = Math.Min(_filtered.Count, first + _pageSize - 1);
            return $"Showing {first}–{last} of {_filtered.Count} users";
        }
    }

    /// <summary>The date-range trigger label (spec §2/§5) — always the current window's dates.</summary>
    public string RangeLabel => DataManagerSeed.RangeLabel(_rangeStart, _rangeEnd);

    public bool RangeActive => _rangeActive;

    /// <summary>Status-bar user total, e.g. "42 users".</summary>
    public string UsersCountText => $"{_filtered.Count} user{(_filtered.Count == 1 ? "" : "s")}";

    // ── Checked-row state (drives the selection bar; independent of filter/sort/page) ──

    public IReadOnlyList<User> CheckedUsers => _checked;
    public bool HasChecked => _checked.Count > 0;
    public string CheckedCountText => $"{_checked.Count} user{(_checked.Count == 1 ? "" : "s")} selected";
    public string SelectedStatusText => _checked.Count == 0 ? "" : $"{_checked.Count} selected";

    // ── Filter inputs ──

    public void SetSearch(string text)
    {
        text ??= "";
        if (_searchText == text)
            return;
        _searchText = text;
        _pageIndex = 0;
        Recompute();
    }

    /// <summary>Sets the status filter from the combo index (0 = "All statuses").</summary>
    public void SetStatusFilter(int index)
    {
        var next = index <= 0 ? (UserStatus?)null : (UserStatus)(index - 1);
        if (_statusFilter == next)
            return;
        _statusFilter = next;
        _pageIndex = 0;
        Recompute();
    }

    /// <summary>Commits a date range and activates the range filter (spec §5).</summary>
    public void SetRange(DateTime start, DateTime end)
    {
        if (end < start)
            (start, end) = (end, start);
        _rangeStart = start.Date;
        _rangeEnd = end.Date;
        _rangeActive = true;
        _pageIndex = 0;
        OnPropertyChanged(nameof(RangeLabel));
        OnPropertyChanged(nameof(RangeActive));
        Recompute();
    }

    /// <summary>Clears the range filter back to "all time" (the default window stays as the label).</summary>
    public void ClearRange()
    {
        if (!_rangeActive)
            return;
        _rangeActive = false;
        _pageIndex = 0;
        OnPropertyChanged(nameof(RangeActive));
        Recompute();
    }

    // ── Sort ──

    /// <summary>
    /// Applies the grid header's sort intent. A null order (the grid's third cycle step) reverts
    /// to the default Name-ascending order.
    /// </summary>
    public void SetSort(UserSortField field, SortOrder? order)
    {
        if (order is null)
        {
            _sortField = UserSortField.Name;
            _sortOrder = SortOrder.Ascending;
        }
        else
        {
            _sortField = field;
            _sortOrder = order.Value;
        }
        Recompute();
    }

    public UserSortField SortField => _sortField;
    public SortOrder SortOrderValue => _sortOrder;

    /// <summary>The full filtered + sorted directory (test seam; the view only ever sees a page).</summary>
    internal IReadOnlyList<User> FilteredForTest => _filtered;

    // ── Paging ──

    public void SetPageSize(int size)
    {
        if (size <= 0 || _pageSize == size)
            return;
        _pageSize = size;
        _pageIndex = 0; // spec §5: rows-per-page resets to page 1
        Recompute();
    }

    /// <summary>Moves to a 1-based page (from the <c>Pagination</c> control).</summary>
    public void SetPage(int oneBasedPage)
    {
        int next = Math.Clamp(oneBasedPage - 1, 0, PageCount - 1);
        if (_pageIndex == next)
            return;
        _pageIndex = next;
        Recompute();
    }

    // ── Checked set ──

    /// <summary>The grid's checked set changed (a checkbox toggle or select-all).</summary>
    public void SetChecked(IReadOnlyList<User> users)
    {
        _checked = users ?? [];
        OnPropertyChanged(nameof(CheckedUsers));
        OnPropertyChanged(nameof(HasChecked));
        OnPropertyChanged(nameof(CheckedCountText));
        OnPropertyChanged(nameof(SelectedStatusText));
    }

    // ── Bulk actions ──

    /// <summary>Assigns a role to every checked row, then clears the selection (spec §5).</summary>
    public void BulkAssignRole(UserRole role)
    {
        var targets = _checked;
        foreach (var user in targets)
            user.Role = role;
        Recompute();
    }

    /// <summary>Deactivates every checked row (spec §5).</summary>
    public void BulkDeactivate()
    {
        foreach (var user in _checked)
            user.Status = UserStatus.Deactivated;
        Recompute();
    }

    /// <summary>Removes the given users from the directory (bulk or single delete, spec §5).</summary>
    public void DeleteUsers(IReadOnlyList<User> users)
    {
        foreach (var user in users)
            _users.Remove(user);
        Recompute();
    }

    // ── Single-row actions (kebab menu) ──

    public void DeactivateUser(User user)
    {
        user.Status = UserStatus.Deactivated;
        Recompute();
    }

    /// <summary>Names for a destructive delete confirmation, e.g. "Amara Diallo, Jonas Weber, and 3 others".</summary>
    public static string DescribeUsers(IReadOnlyList<User> users)
    {
        if (users.Count == 0)
            return "no users";
        if (users.Count == 1)
            return users[0].Name;
        if (users.Count == 2)
            return $"{users[0].Name} and {users[1].Name}";
        return $"{users[0].Name}, {users[1].Name}, and {users.Count - 2} other{(users.Count - 2 == 1 ? "" : "s")}";
    }

    // ── Editor dialog write-back ──

    /// <summary>Writes an edit-dialog result back onto an existing user (spec §5).</summary>
    public void SaveUser(User target, string name, string email, UserRole role, UserStatus status)
    {
        target.Name = name;
        target.Email = email;
        target.Role = role;
        target.Status = status;
        if (status == UserStatus.Invited)
            target.LastActiveUtc = null;
        Recompute();
    }

    /// <summary>Appends a new user from the add-dialog result (spec §5).</summary>
    public User AddUser(string name, string email, UserRole role, UserStatus status)
    {
        var user = new User
        {
            Name = name,
            Email = email,
            Role = role,
            Status = status,
            LastActiveUtc = status == UserStatus.Invited ? null : DataManagerSeed.Anchor,
        };
        _users.Add(user);
        Recompute();
        return user;
    }

    /// <summary>A per-cell inline edit committed to the model; re-derives so filters/sort stay honest.</summary>
    public void NotifyCellEdited() => Recompute();

    /// <summary>Export toast copy (dressing, spec §5) — reflects the filtered count.</summary>
    public string ExportSummary() => $"Exported {_filtered.Count} user{(_filtered.Count == 1 ? "" : "s")} to CSV";

    // ── The single derivation funnel ──

    private void Recompute()
    {
        var filtered = _users.Where(Matches).ToList();
        filtered.Sort(Compare);
        _filtered = filtered;

        int pageCount = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)_pageSize));
        if (_pageIndex >= pageCount)
            _pageIndex = pageCount - 1;

        _checked = [];
        PagedUsers = filtered.Skip(_pageIndex * _pageSize).Take(_pageSize).ToList();

        OnPropertyChanged(nameof(FilteredCount));
        OnPropertyChanged(nameof(CountBadgeText));
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(CurrentPage));
        OnPropertyChanged(nameof(ShowingText));
        OnPropertyChanged(nameof(UsersCountText));
        OnPropertyChanged(nameof(CheckedUsers));
        OnPropertyChanged(nameof(HasChecked));
        OnPropertyChanged(nameof(CheckedCountText));
        OnPropertyChanged(nameof(SelectedStatusText));
    }

    private bool Matches(User user)
    {
        if (_searchText.Length > 0)
        {
            bool hit =
                user.Name.Contains(_searchText, StringComparison.OrdinalIgnoreCase)
                || user.Email.Contains(_searchText, StringComparison.OrdinalIgnoreCase);
            if (!hit)
                return false;
        }
        if (_statusFilter is { } status && user.Status != status)
            return false;
        if (_rangeActive)
        {
            // Undated (invited) rows drop out once a range is active (spec §5).
            if (user.LastActiveUtc is not { } when)
                return false;
            if (when.Date < _rangeStart || when.Date > _rangeEnd)
                return false;
        }
        return true;
    }

    private int Compare(User a, User b)
    {
        int cmp = _sortField switch
        {
            UserSortField.Name => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            UserSortField.Email => string.Compare(a.Email, b.Email, StringComparison.OrdinalIgnoreCase),
            UserSortField.Role => a.Role.CompareTo(b.Role),
            UserSortField.Status => a.Status.CompareTo(b.Status),
            UserSortField.LastActive => CompareLastActive(a, b),
            _ => 0,
        };
        if (cmp == 0)
            cmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        if (cmp == 0)
            cmp = string.Compare(a.Email, b.Email, StringComparison.Ordinal);
        return _sortOrder == SortOrder.Descending ? -cmp : cmp;
    }

    // Undated (invited) rows sort after dated rows on ascending, before them on descending
    // (the descending flip in Compare inverts this), keeping "—" clustered at one end.
    private static int CompareLastActive(User a, User b)
    {
        if (a.LastActiveUtc is null && b.LastActiveUtc is null)
            return 0;
        if (a.LastActiveUtc is null)
            return 1;
        if (b.LastActiveUtc is null)
            return -1;
        return a.LastActiveUtc.Value.CompareTo(b.LastActiveUtc.Value);
    }
}
