using System.Windows.Input;
using Darkraise.Mvvm;
using Darkraise.WpfEx;
using Darkraise.WpfEx.Controls;
using Darkraise.WpfEx.ViewModels;
using RelayCommand = Darkraise.Mvvm.RelayCommand;

namespace Darkraise.ThemeDemo.ViewModels;

public class IconsDemoViewModel : DarkraiseScreen
{
    private const int PageSize = 120;

    private string _searchText = "";
    private IconKind[] _filteredIcons = [];
    private IReadOnlyList<IconKind> _pagedIcons = [];

    private readonly IconKind[] _allIcons = Enum.GetValues<IconKind>()
        .Where(k => k != IconKind.None)
        .OrderBy(k => k.ToString())
        .ToArray();

    public IconsDemoViewModel()
    {
        DisplayName = "Icons";
        _filteredIcons = _allIcons;
        ClearSearchCommand = new RelayCommand(() => SearchText = "");
        Pagination = new PaginationViewModel.WithoutControl();
        Pagination.CurrentPageChanged += _ =>
        {
            UpdatePagedIcons();
            return Task.CompletedTask;
        };
        UpdatePagination();
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
                ApplyFilter();
        }
    }

    public IReadOnlyList<IconKind> PagedIcons
    {
        get => _pagedIcons;
        private set => Set(ref _pagedIcons, value);
    }

    public int TotalCount => _allIcons.Length;
    public int FilteredCount => _filteredIcons.Length;

    public PaginationViewModel.WithoutControl Pagination { get; }
    public ICommand ClearSearchCommand { get; }

    private void ApplyFilter()
    {
        _filteredIcons = string.IsNullOrWhiteSpace(_searchText)
            ? _allIcons
            : _allIcons
                .Where(k => k.ToString().Contains(_searchText, StringComparison.OrdinalIgnoreCase))
                .ToArray();
        OnPropertyChanged(nameof(FilteredCount));
        UpdatePagination();
    }

    private void UpdatePagination()
    {
        var totalPages = Math.Max(1, (int)Math.Ceiling((double)_filteredIcons.Length / PageSize));
        Pagination.TotalPage = totalPages;
        Pagination.CurrentPage = 1;
        UpdatePagedIcons();
    }

    private void UpdatePagedIcons()
    {
        PagedIcons = _filteredIcons
            .Skip((Pagination.CurrentPage - 1) * PageSize)
            .Take(PageSize)
            .ToArray();
    }
}
