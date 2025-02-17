namespace Darkraise;

public record PaginationData(int TotalItems, int CurrentPage, int PageSize)
{
    //public int TotalItems => totalItems;
    //public int PageSize => pageSize;
    public int TotalPages => PageSize == 0 ? CurrentPage : (int)Math.Ceiling(TotalItems / (double)PageSize);
    //public int CurrentPage => currentPage;
}
