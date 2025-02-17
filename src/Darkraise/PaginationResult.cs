namespace Darkraise;

public record PaginationResult<T>(IEnumerable<T> Data, PaginationData Pagination)
{
    //public IEnumerable<T>? Data { get; set; } = data;
    //public PaginationData Pagination { get; set; } = new(totalRecords, currentPage, pageSize);
}
