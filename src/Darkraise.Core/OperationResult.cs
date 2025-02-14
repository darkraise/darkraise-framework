namespace Darkraise;

public class OperationResult<T> : OperationResult
{
    public T? Data { get; set; }
}

public class OperationResult
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public int? ErrorCode { get; set; }

    public static OperationResult Succeeded()
    {
        return new() { Success = true };
    }

    public static ActionResult Failed(string reason)
    {
        return new() { IsSuccess = false, Reason = reason };
    }

    public static ActionResult<T> Succeeded<T>(T data)
    {
        return new() { Data = data, IsSuccess = true };
    }

    public static ActionResult<T> Failed<T>(string reason, T? data = default, string? message = null)
    {
        return new()
        {
            IsSuccess = false,
            Reason = reason,
            Data = data,
            Message = message
        };
    }
}
