using System.Windows.Input;

namespace Darkraise.WpfEx.ViewModels;

/// <summary>
/// Delegate for page change events.
/// </summary>
public delegate Task CurrentPageChangedHandler(int currentPage);

/// <summary>
/// ViewModel for pagination functionality.
/// </summary>
public partial class PaginationViewModel : DarkraisePropertyChangedBase
{
    private int _totalPage = 1;
    private int _currentPage = 1;

    /// <summary>
    /// Event raised when the current page changes.
    /// </summary>
    public event CurrentPageChangedHandler? CurrentPageChanged;

    /// <summary>
    /// Gets or sets the total number of pages.
    /// </summary>
    public int TotalPage
    {
        get => _totalPage;
        set
        {
            if (Set(ref _totalPage, value, nameof(TotalPage)))
            {
                OnAfterTotalPageChanged();
            }
        }
    }

    /// <summary>
    /// Gets or sets the current page number.
    /// </summary>
    public int CurrentPage
    {
        get => _currentPage;
        set
        {
            if (!IsCurrentPageValid(value))
            {
                return;
            }

            if (Set(ref _currentPage, value, nameof(CurrentPage)))
            {
                CurrentPageChanged?.Invoke(value);
                OnAfterCurrentPageChanged();
            }
        }
    }

    /// <summary>
    /// Creates a new PaginationViewModel.
    /// </summary>
    /// <param name="totalPage">The total number of pages.</param>
    public PaginationViewModel(int totalPage = 0)
    {
        if (totalPage > 1)
        {
            TotalPage = totalPage;
        }
    }

    /// <summary>
    /// Command to navigate to the first page.
    /// </summary>
    public ICommand FirstPageCommand => new RelayCommand(FirstPage);

    /// <summary>
    /// Command to navigate to the previous page.
    /// </summary>
    public ICommand PreviousPageCommand => new RelayCommand(PreviousPage);

    /// <summary>
    /// Command to navigate to the next page.
    /// </summary>
    public ICommand NextPageCommand => new RelayCommand(NextPage);

    /// <summary>
    /// Command to navigate to the last page.
    /// </summary>
    public ICommand LastPageCommand => new RelayCommand(LastPage);

    /// <summary>
    /// Command to navigate to a specific page (parameter: page number).
    /// </summary>
    public ICommand GoToPageCommand =>
        new RelayCommand<object>(p =>
        {
            if (p is int page)
                GoToPage(page);
        });

    /// <summary>
    /// Updates the total page count and clamps the current page into the valid
    /// range without raising <see cref="CurrentPageChanged"/>.
    /// </summary>
    /// <param name="totalPage">The new total number of pages.</param>
    public void UpdateTotalPage(int totalPage)
    {
        var normalized = Math.Max(1, totalPage);
        if (normalized != _totalPage)
        {
            _totalPage = normalized;
            OnPropertyChanged(nameof(TotalPage));
            OnAfterTotalPageChanged();
        }

        var clamped = Math.Clamp(_currentPage, 1, _totalPage);
        if (clamped != _currentPage)
        {
            Set(ref _currentPage, clamped, nameof(CurrentPage));
        }
    }

    /// <summary>
    /// Navigates to the next page.
    /// </summary>
    public void NextPage()
    {
        CurrentPage++;
    }

    /// <summary>
    /// Navigates to the previous page.
    /// </summary>
    public void PreviousPage()
    {
        CurrentPage--;
    }

    /// <summary>
    /// Navigates to the first page.
    /// </summary>
    public void FirstPage()
    {
        CurrentPage = 1;
    }

    /// <summary>
    /// Navigates to the last page.
    /// </summary>
    public void LastPage()
    {
        CurrentPage = TotalPage;
    }

    /// <summary>
    /// Navigates to a specific page.
    /// </summary>
    /// <param name="pageNumber">The page number to navigate to.</param>
    public void GoToPage(int pageNumber)
    {
        CurrentPage = pageNumber;
    }

    /// <summary>
    /// Called after the total page count changes.
    /// </summary>
    protected virtual void OnAfterTotalPageChanged() { }

    /// <summary>
    /// Called after the current page changes.
    /// </summary>
    protected virtual void OnAfterCurrentPageChanged() { }

    /// <summary>
    /// Validates whether a page number is valid.
    /// </summary>
    protected virtual bool IsCurrentPageValid(int newValue)
    {
        return newValue > 0 && newValue <= TotalPage;
    }
}
