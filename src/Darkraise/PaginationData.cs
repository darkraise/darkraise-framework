namespace Darkraise;

public record PaginationData(int TotalItems, int CurrentPage, int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalItems / (double)PageSize);
}
