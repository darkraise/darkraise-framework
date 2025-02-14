namespace Darkraise;

public class PaginationResult<T>
{
    public IEnumerable<T>? Data { get; set; }
    public int TotoItems { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
    public int CurrentPage { get; set; }

    public PaginationResult(IEnumerable<T>? data, int totalRecords, int currentPage, int pageSize)
    {
        Data = data;
        TotoItems = totalRecords;
        CurrentPage = currentPage;
        PageSize = pageSize;
        TotalPages = pageSize == 0 ? currentPage : (int)Math.Ceiling(TotoItems / (double)PageSize);
    }
}
