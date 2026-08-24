using System.Collections.ObjectModel;
using Darkraise.Dialogs;
using Darkraise.Logging;
using Darkraise.Mvvm;

namespace Darkraise.WpfEx.ViewModels;

/// <summary>
/// Base ViewModel for list views with optional pagination and caching.
/// </summary>
/// <typeparam name="TModel">The type of items in the list.</typeparam>
public abstract class ListViewModelBase<TModel> : DarkraiseScreen
    where TModel : class, new()
{
    /// <summary>
    /// Default page size.
    /// </summary>
    protected const int PageSizeDefault = 50;

    /// <summary>
    /// Page cache.
    /// </summary>
    protected IDictionary<int, ObservableCollection<TModel>?>? _cache;

    private readonly bool _useCache;
    private ObservableCollection<TModel>? _data;

    /// <summary>
    /// Gets or sets the data collection.
    /// </summary>
    public ObservableCollection<TModel>? Data
    {
        get => _data;
        protected set => Set(ref _data, value, nameof(Data));
    }

    private TModel? _selectedItem;

    /// <summary>
    /// Gets or sets the selected item.
    /// </summary>
    public TModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (Set(ref _selectedItem, value, nameof(SelectedItem)))
            {
                OnSelectedItemChanged(value);
            }
        }
    }

    private PaginationViewModel? _pagination;

    /// <summary>
    /// Gets or sets the pagination ViewModel.
    /// </summary>
    public PaginationViewModel? Pagination
    {
        get => _pagination;
        protected set => Set(ref _pagination, value, nameof(Pagination));
    }

    /// <summary>
    /// Creates a new ListViewModelBase.
    /// </summary>
    public ListViewModelBase()
        : this(null) { }

    /// <summary>
    /// Creates a new ListViewModelBase with initial data.
    /// </summary>
    public ListViewModelBase(IEnumerable<TModel>? initialData = null, int totalPage = -1, bool useCache = false)
    {
        _useCache = useCache;
        Init(initialData, totalPage);
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        await RunBlockUITask(async () =>
        {
            if (Data == null)
            {
                var result = await GetDataSourceAsync(1);
                if (result?.Data == null)
                    return;
                Init(result.Data, result.TotalPage);
            }
        });
    }

    /// <summary>
    /// Initializes the data and pagination.
    /// </summary>
    protected void Init(IEnumerable<TModel>? data, int totalPage)
    {
        if (data != null)
        {
            Data = new ObservableCollection<TModel>(data);
            if (_useCache)
            {
                _cache = new Dictionary<int, ObservableCollection<TModel>?> { { 1, Data } };
            }
        }
        UpdatePagination(totalPage);
    }

    /// <summary>
    /// Updates the pagination ViewModel, preserving the selected page.
    /// </summary>
    protected void UpdatePagination(int totalPage)
    {
        if (Pagination is null)
        {
            Pagination = new PaginationViewModel(totalPage);
            Pagination.CurrentPageChanged += OnCurrentPageChanged;
            return;
        }

        Pagination.UpdateTotalPage(totalPage);
    }

    /// <summary>
    /// Handles page changes.
    /// </summary>
    protected Task OnCurrentPageChanged(int page)
    {
        return RefreshData(page);
    }

    /// <inheritdoc />
    protected override Task OnDeactivatedAsync(bool close, CancellationToken cancellationToken)
    {
        if (close && Pagination is not null)
            Pagination.CurrentPageChanged -= OnCurrentPageChanged;
        return base.OnDeactivatedAsync(close, cancellationToken);
    }

    /// <summary>
    /// Drops all cached pages so the next read refetches from the source.
    /// </summary>
    protected void InvalidateCache() => _cache?.Clear();

    /// <summary>
    /// Refreshes data for the specified page.
    /// </summary>
    public virtual async Task RefreshData(int page)
    {
        if (_useCache && _cache?.TryGetValue(page, out var value) == true)
        {
            Data = value;
            return;
        }

        var result = await RunBlockUITask(GetDataSourceAsync(page));

        if (result?.Data == null)
        {
            Data = null;
        }
        else
        {
            Data = new ObservableCollection<TModel>(result.Data);
            if (_useCache && _cache is not null)
            {
                _cache[page] = Data;
            }
        }

        UpdatePagination(result?.TotalPage ?? 1);

        if (Pagination is { } pagination && pagination.CurrentPage != page)
        {
            await RefreshData(pagination.CurrentPage);
        }
    }

    /// <summary>
    /// Gets data for the specified page.
    /// </summary>
    /// <param name="currentPage">The page number (1-based).</param>
    protected abstract Task<DataSourceResult<TModel>?> GetDataSourceAsync(int currentPage);

    /// <summary>
    /// Called when the selected item changes.
    /// </summary>
    protected virtual Task OnSelectedItemChanged(TModel? selectedItem)
    {
        return Task.CompletedTask;
    }
}

/// <summary>
/// List ViewModel with editor support.
/// </summary>
/// <typeparam name="TModel">The model type.</typeparam>
/// <typeparam name="TEditor">The editor ViewModel type.</typeparam>
public abstract class ListViewModelBase<TModel, TEditor> : ListViewModelBase<TModel>
    where TModel : class, new()
    where TEditor : EditorViewModelBase<TModel>
{
    /// <summary>
    /// Gets the entity display name.
    /// </summary>
    protected abstract string EntityName { get; }

    /// <summary>
    /// Deletes an item.
    /// </summary>
    protected abstract Task<bool> DeleteItem(TModel item);

    /// <summary>
    /// Confirms deletion with the user.
    /// </summary>
    protected virtual Task<bool> DeleteConfirmation()
    {
        return Resolve<IDialogService>().ShowConfirmationAsync($"Are you sure you want to delete this {EntityName}?");
    }

    /// <summary>
    /// Shows the editor. Default uses <see cref="IWpfDialogService"/>.
    /// </summary>
    protected virtual Task ShowEditor(TEditor editor)
    {
        return Resolve<IWpfDialogService>().ShowEditorAsync(editor);
    }

    /// <summary>
    /// Adds a new item.
    /// </summary>
    public async Task Add()
    {
        var editor = Resolve<TEditor>();
        editor.InitializeEditingItem(EntityName);
        editor.SaveSuccess += OnSaveSuccess;
        try
        {
            await ShowEditor(editor);
        }
        finally
        {
            editor.SaveSuccess -= OnSaveSuccess;
        }
    }

    /// <summary>
    /// Edits an existing item.
    /// </summary>
    public async Task Edit(TModel item)
    {
        var editor = Resolve<TEditor>();
        editor.InitializeEditingItem(EntityName, item);
        editor.SaveSuccess += OnSaveSuccess;
        try
        {
            await ShowEditor(editor);
        }
        finally
        {
            editor.SaveSuccess -= OnSaveSuccess;
        }
    }

    private async void OnSaveSuccess(object? s, TModel e)
    {
        try
        {
            InvalidateCache();
            await RefreshData(Pagination?.CurrentPage ?? 1);
        }
        catch (Exception ex)
        {
            Logger.Error(ex.Message, ex);
        }
        finally
        {
            if (s is EditorViewModelBase<TModel> ed)
                ed.SaveSuccess -= OnSaveSuccess;
        }
    }

    /// <summary>
    /// Deletes an item with confirmation.
    /// </summary>
    public async Task Delete(TModel item)
    {
        var confirmed = await DeleteConfirmation();
        if (confirmed)
        {
            if (await DeleteItem(item))
            {
                InvalidateCache();
                await RefreshData(Pagination?.CurrentPage ?? 1);
            }
        }
    }
}
