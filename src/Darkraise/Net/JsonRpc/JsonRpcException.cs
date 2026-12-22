using System.Text.Json.Nodes;

namespace Darkraise.Net.JsonRpc;

/// <summary>The error codes JSON-RPC 2.0 defines.</summary>
public static class JsonRpcErrorCodes
{
    /// <summary>The message is not valid JSON.</summary>
    public const int ParseError = -32700;

    /// <summary>The JSON is not a valid request object.</summary>
    public const int InvalidRequest = -32600;

    /// <summary>The method does not exist.</summary>
    public const int MethodNotFound = -32601;

    /// <summary>The method parameters are invalid.</summary>
    public const int InvalidParams = -32602;

    /// <summary>The handler failed.</summary>
    public const int InternalError = -32603;

    /// <summary>The request was cancelled (the Language Server Protocol's <c>RequestCancelled</c>).</summary>
    public const int RequestCancelled = -32800;
}

/// <summary>
/// A JSON-RPC error. A request handler throws it to answer with that error object, and
/// <see cref="JsonRpcConnection.SendRequestAsync"/> throws it when the peer answers with one.
/// </summary>
public sealed class JsonRpcException : Exception
{
    /// <summary>Creates the error.</summary>
    /// <param name="code">The error code; see <see cref="JsonRpcErrorCodes"/>.</param>
    /// <param name="message">The short error message.</param>
    /// <param name="data">The optional <c>data</c> member.</param>
    public JsonRpcException(int code, string message, JsonNode? data = null)
        : base(message)
    {
        Code = code;
        ErrorData = data;
    }

    /// <summary>The error code.</summary>
    public int Code { get; }

    /// <summary>The <c>data</c> member of the error object, when there is one.</summary>
    public JsonNode? ErrorData { get; }
}
