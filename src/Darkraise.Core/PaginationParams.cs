namespace Darkraise;
public class PaginationParams(int currentPage = 0, int pageSize = 20)
{
    public int PageSize { get; set; } = pageSize;
    public int CurrentPage { get; set; } = currentPage;
}
