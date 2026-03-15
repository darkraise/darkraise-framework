namespace Darkraise;

/// <summary>
/// Represents the result of an operation with optional data payload.
/// </summary>
/// <typeparam name="T">The type of the data payload.</typeparam>
public record OperationResult<T>(bool Success, T? Data, int? ErrorCode = null, string? Message = null)
    : OperationResult(Success, ErrorCode, Message);

/// <summary>
/// Represents the result of an operation.
/// </summary>
public record OperationResult(bool Success, int? ErrorCode = null, string? Message = null)
{
    /// <summary>
    /// Creates a successful result.
    /// </summary>
    public static OperationResult Ok() => new(true);

    /// <summary>
    /// Creates a failed result with the specified message.
    /// </summary>
    public static OperationResult Fail(string message, int? errorCode = null)
        => new(false, errorCode, message);

    /// <summary>
    /// Creates a successful result with data.
    /// </summary>
    public static OperationResult<T> Ok<T>(T data) => new(true, data);

    /// <summary>
    /// Creates a failed result with optional data.
    /// </summary>
    public static OperationResult<T> Fail<T>(string message, T? data = default, int? errorCode = null)
        => new(false, data, errorCode, message);
}
