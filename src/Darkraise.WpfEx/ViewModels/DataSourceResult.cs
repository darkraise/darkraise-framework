namespace Darkraise.WpfEx.ViewModels;

/// <summary>
/// Represents a paged data result.
/// </summary>
/// <typeparam name="TModel">The type of items in the result.</typeparam>
public class DataSourceResult<TModel>(IEnumerable<TModel> data, int totalPage = -1)
{
    /// <summary>
    /// Gets the data items for the current page.
    /// </summary>
    public IEnumerable<TModel> Data { get; } = data;

    /// <summary>
    /// Gets the total number of pages.
    /// </summary>
    public int TotalPage { get; } = totalPage;
}
