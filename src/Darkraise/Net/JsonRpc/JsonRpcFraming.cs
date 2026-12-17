using System.Text.Json.Nodes;

namespace Darkraise.Net.JsonRpc;

/// <summary>How messages are delimited on the byte streams of a <see cref="JsonRpcConnection"/>.</summary>
public enum JsonRpcFraming
{
    /// <summary>One JSON value per line, ended by a line feed (the Model Context Protocol stdio transport).</summary>
    NewlineDelimited,

    /// <summary>A <c>Content-Length</c> header block before each JSON value (the Language Server Protocol).</summary>
    ContentLength,
}

/// <summary>What a request handler is given about the request it answers.</summary>
public sealed class JsonRpcRequestContext
{
    internal JsonRpcRequestContext(JsonNode id, JsonNode? parameters, CancellationToken cancellationToken)
    {
        Id = id;
        Params = parameters;
        CancellationToken = cancellationToken;
    }

    /// <summary>The request id: a string or a number.</summary>
    public JsonNode Id { get; }

    /// <summary>The <c>params</c> member, or <see langword="null"/> when the request has none.</summary>
    public JsonNode? Params { get; }

    /// <summary>
    /// Cancelled when the connection stops or when <see cref="JsonRpcConnection.CancelIncomingRequest"/> names this request.
    /// </summary>
    public CancellationToken CancellationToken { get; }
}
