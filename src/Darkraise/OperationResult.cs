namespace Darkraise;

public record OperationResult<T>(bool Success, T Data, int? ErrorCode = null, string? Message = null)
    : OperationResult(Success, ErrorCode, Message) { }

public record OperationResult(bool Success, int? ErrorCode = null, string? Message = null) { }
