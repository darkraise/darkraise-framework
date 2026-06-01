namespace Darkraise;

/// <summary>
/// Represents the result of an action with optional data.
/// </summary>
/// <typeparam name="T">The type of data in the result.</typeparam>
public class ActionResult<T> : ActionResult
{
    /// <summary>
    /// Gets or sets the data associated with the result.
    /// </summary>
    public T? Data { get; set; }
}

/// <summary>
/// Represents the result of an action.
/// </summary>
public class ActionResult
{
    /// <summary>
    /// Gets or sets whether the action was successful.
    /// </summary>
    public bool IsSuccess { get; init; }

    /// <summary>
    /// Gets or sets the reason for failure.
    /// </summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional message.
    /// </summary>
    public string? Message { get; set; }

    /// <summary>
    /// Creates a successful result.
    /// </summary>
    public static ActionResult Success()
    {
        return new() { IsSuccess = true };
    }

    /// <summary>
    /// Creates a failed result with the specified reason.
    /// </summary>
    public static ActionResult Failed(string reason)
    {
        return new() { IsSuccess = false, Reason = reason };
    }

    /// <summary>
    /// Creates a successful result with data.
    /// </summary>
    public static ActionResult<T> Success<T>(T data)
    {
        return new() { Data = data, IsSuccess = true };
    }

    /// <summary>
    /// Creates a failed result with optional data.
    /// </summary>
    public static ActionResult<T> Failed<T>(string reason, T? data = default, string? message = null)
    {
        return new()
        {
            IsSuccess = false,
            Reason = reason,
            Data = data,
            Message = message,
        };
    }
}
