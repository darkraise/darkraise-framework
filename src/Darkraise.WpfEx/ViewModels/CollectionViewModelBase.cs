using System.Collections.ObjectModel;
using System.Windows;
using Darkraise.Dialogs;
using Darkraise.Logging;
using Darkraise.Mvvm;
using Darkraise.WpfEx.Extensions;

namespace Darkraise.WpfEx.ViewModels;

/// <summary>
/// Base ViewModel for collection views.
/// </summary>
/// <typeparam name="TModel">The type of items in the collection.</typeparam>
public abstract class CollectionViewModelBase<TModel> : DarkraiseScreen
{
    private ObservableCollection<TModel> _data = [];

    /// <summary>
    /// Gets or sets the data source collection.
    /// </summary>
    public ObservableCollection<TModel> DataSource
    {
        get => _data;
        set => Set(ref _data, value);
    }

    /// <summary>
    /// Gets the data source for the collection.
    /// </summary>
    public abstract Task<IEnumerable<TModel>?> GetDataSource();

    /// <summary>
    /// Collection ViewModel with pagination support.
    /// </summary>
    public abstract class WithPagination : CollectionViewModelBase<TModel>
    {
        private int _currentPage;
        private int _totalPages;

        /// <summary>
        /// Gets or sets the current page.
        /// </summary>
        public int CurrentPage
        {
            get => _currentPage;
            set => Set(ref _currentPage, value);
        }

        /// <summary>
        /// Gets or sets the total pages.
        /// </summary>
        public int TotalPages
        {
            get => _totalPages;
            set => Set(ref _totalPages, value);
        }

        /// <inheritdoc />
        public override async Task<IEnumerable<TModel>?> GetDataSource()
        {
            return await RunBlockUITask(async () =>
            {
                var args = new PaginationParams(CurrentPage, 50);
                var result = await GetPaginationDataSource(args);
                if (result is not null)
                    TotalPages = result.Pagination.TotalPages;
                return result?.Data;
            });
        }

        /// <summary>
        /// Gets paginated data source.
        /// </summary>
        protected abstract Task<PaginationResult<TModel>> GetPaginationDataSource(PaginationParams args);
    }
}

/// <summary>
/// Base ViewModel for collection views with an editor.
/// </summary>
/// <typeparam name="TModel">The type of items in the collection.</typeparam>
/// <typeparam name="TEditor">The editor ViewModel type.</typeparam>
public abstract class CollectionViewModelBase<TModel, TEditor> : CollectionViewModelBase<TModel>
    where TModel : class, new()
    where TEditor : EditorViewModelBase<TModel>
{
    /// <summary>
    /// Gets the display name for the model.
    /// </summary>
    protected static readonly string ModelDisplayName = typeof(TEditor).GetModelDisplayName();

    /// <summary>
    /// Deletes an item.
    /// </summary>
    protected abstract Task<ActionResult> DeleteItem(TModel item);

    /// <summary>
    /// Confirms deletion with the user.
    /// </summary>
    protected virtual Task<bool> DeleteConfirmation()
    {
        return Resolve<IDialogService>().ShowConfirmationAsync(
            $"Are you sure you want to delete this {ModelDisplayName}?");
    }

    /// <summary>
    /// Called when deletion fails.
    /// </summary>
    protected virtual void OnDeleteFailed(string reason) { }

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
        editor.InitializeEditingItem(ModelDisplayName);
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
        editor.InitializeEditingItem(ModelDisplayName, item);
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
            await RefreshData();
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
            var result = await DeleteItem(item);
            if (result.IsSuccess)
            {
                await RefreshData();
            }
            else
            {
                OnDeleteFailed(result.Reason ?? "Unknown reason");
            }
        }
    }

    /// <summary>
    /// Refreshes the data source.
    /// </summary>
    public async Task RefreshData()
    {
        var result = await GetDataSource();
        DataSource = new ObservableCollection<TModel>(result ?? []);
    }

    /// <summary>
    /// Handles page changes.
    /// </summary>
    public async Task OnCurrentPageChanged(RoutedPropertyChangedEventArgs<int> args)
    {
        await RefreshData();
    }

    /// <summary>
    /// Collection ViewModel with pagination support.
    /// </summary>
    public new abstract class WithPagination : CollectionViewModelBase<TModel, TEditor>
    {
        private int _currentPage;
        private int _totalPages;

        /// <summary>
        /// Gets or sets the current page.
        /// </summary>
        public int CurrentPage
        {
            get => _currentPage;
            set => Set(ref _currentPage, value);
        }

        /// <summary>
        /// Gets or sets the total pages.
        /// </summary>
        public int TotalPages
        {
            get => _totalPages;
            set => Set(ref _totalPages, value);
        }

        /// <inheritdoc />
        public override async Task<IEnumerable<TModel>?> GetDataSource()
        {
            var args = new PaginationParams(CurrentPage, 50);
            var result = await GetPaginationDataSource(args);
            if (result is not null)
                TotalPages = result.Pagination.TotalPages;
            return result?.Data;
        }

        /// <summary>
        /// Gets paginated data source.
        /// </summary>
        protected abstract Task<PaginationResult<TModel>> GetPaginationDataSource(PaginationParams args);
    }
}
