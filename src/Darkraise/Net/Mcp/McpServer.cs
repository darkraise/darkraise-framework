using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Net.Mcp;

/// <summary>
/// A Model Context Protocol server that offers tools over the stdio transport: one JSON-RPC message per line, UTF-8
/// without a byte order mark, flushed per message.
/// </summary>
/// <remarks>
/// <para>
/// The server is dual-era, as the 2026-07-28 revision names it. A client that opens with the <c>initialize</c> handshake
/// is served by a handshake-based revision (2025-11-25, 2025-06-18, 2025-03-26 or 2024-11-05; the answer is the client's
/// revision when it is one of these, 2025-11-25 otherwise), including <c>ping</c> and <c>logging/setLevel</c>. A request
/// that carries <c>_meta["io.modelcontextprotocol/protocolVersion"]</c> is served statelessly by revision 2026-07-28:
/// <c>server/discover</c>, <c>resultType</c>, the caching hints and <c>-32022</c> for another revision.
/// </para>
/// <para>
/// Only the tools capability is advertised. <c>resources/list</c>, <c>resources/templates/list</c> and
/// <c>prompts/list</c> answer with empty lists; the server sends no log messages.
/// </para>
/// </remarks>
public sealed class McpServer
{
    internal const string ModernProtocolVersion = "2026-07-28";
    internal const string LatestHandshakeProtocolVersion = "2025-11-25";
    internal const int UnsupportedProtocolVersionCode = -32022;

    private const string ProtocolVersionKey = "io.modelcontextprotocol/protocolVersion";
    private const string ClientCapabilitiesKey = "io.modelcontextprotocol/clientCapabilities";
    private const string ServerInfoKey = "io.modelcontextprotocol/serverInfo";
    private const int MaxToolNameLength = 64;

    private static readonly string[] HandshakeProtocolVersions =
    [
        LatestHandshakeProtocolVersion,
        "2025-06-18",
        "2025-03-26",
        "2024-11-05",
    ];

    private readonly McpServerInfo _info;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, McpTool> _byName = new(StringComparer.Ordinal);
    private McpTool[] _tools = [];

    /// <summary>Creates a server with no tools.</summary>
    /// <param name="info">How the server identifies itself.</param>
    public McpServer(McpServerInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        _info = info;
    }

    /// <summary>The tools in the order they were added, which is the order <c>tools/list</c> returns.</summary>
    public IReadOnlyList<McpTool> Tools
    {
        get
        {
            lock (_gate)
                return _tools;
        }
    }

    /// <summary>Adds a tool.</summary>
    /// <param name="tool">The tool.</param>
    /// <exception cref="ArgumentException">
    /// The name is not 1 to 64 ASCII letters, digits, underscores or hyphens, or another tool already has it.
    /// </exception>
    public void AddTool(McpTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(tool.InputSchema, nameof(tool));
        ArgumentNullException.ThrowIfNull(tool.Handler, nameof(tool));
        if (!IsValidToolName(tool.Name))
            throw new ArgumentException($"The tool name '{tool.Name}' does not match ^[a-zA-Z0-9_-]{{1,64}}$.", nameof(tool));
        lock (_gate)
        {
            if (!_byName.TryAdd(tool.Name, tool))
                throw new ArgumentException($"A tool named '{tool.Name}' is already added.", nameof(tool));
            _tools = [.. _tools, tool];
        }
    }

    /// <summary>Serves one client over a pair of streams until the input ends. The streams are not disposed.</summary>
    /// <param name="input">The stream the client's messages are read from.</param>
    /// <param name="output">The stream the server's messages are written to. Nothing else may write to it.</param>
    /// <param name="cancellationToken">Stops the server; running tool calls are cancelled.</param>
    /// <returns>A task that completes when the input has ended and every running tool call has finished.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task RunAsync(Stream input, Stream output, CancellationToken cancellationToken = default)
    {
        using var connection = new JsonRpcConnection(input, output);

        connection.OnRequest("initialize", (parameters, _) => Reply(Initialize(parameters)));
        connection.OnRequest("server/discover", (parameters, _) => Reply(Discover(parameters)));
        connection.OnRequest("ping", (parameters, _) => Reply(Finish(new JsonObject(), IsModern(parameters), cacheable: false)));
        connection.OnRequest(
            "logging/setLevel",
            (parameters, _) => Reply(Finish(new JsonObject(), IsModern(parameters), cacheable: false))
        );
        connection.OnRequest("tools/list", (parameters, _) => Reply(ListTools(parameters)));
        connection.OnRequest("tools/call", context => CallToolAsync(connection, context));
        connection.OnRequest("resources/list", (parameters, _) => Reply(EmptyList("resources", parameters)));
        connection.OnRequest("resources/templates/list", (parameters, _) => Reply(EmptyList("resourceTemplates", parameters)));
        connection.OnRequest("prompts/list", (parameters, _) => Reply(EmptyList("prompts", parameters)));

        connection.OnNotification("notifications/initialized", static (_, _) => Task.CompletedTask);
        connection.OnNotification(
            "notifications/cancelled",
            (parameters, _) =>
            {
                connection.CancelIncomingRequest((parameters as JsonObject)?["requestId"]);
                return Task.CompletedTask;
            }
        );

        await connection.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Serves the process's standard input and output as raw byte streams until standard input closes. While it runs,
    /// <see cref="Console.Out"/> is pointed at standard error, so a stray <c>Console.WriteLine</c> cannot corrupt the
    /// protocol stream; nothing else may write to standard output.
    /// </summary>
    /// <remarks>
    /// On Linux and macOS .NET lets one write to the console go on at a time, standard output and standard error together.
    /// While the client does not read a message, what a tool writes to the console waits there with it, until the client
    /// reads. Requests and cancellations are taken meanwhile.
    /// </remarks>
    /// <param name="cancellationToken">Stops the server; running tool calls are cancelled.</param>
    /// <returns>A task that completes when standard input has closed and every running tool call has finished.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task RunStdioAsync(CancellationToken cancellationToken = default)
    {
        var previousOut = Console.Out;
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        Console.SetOut(Console.Error);
        try
        {
            await RunAsync(input, output, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Console.SetOut(previousOut);
        }
    }

    private static Task<JsonNode?> Reply(JsonNode? result) => Task.FromResult(result);

    private JsonObject Initialize(JsonNode? parameters)
    {
        if (parameters is not JsonObject request || StringOf(request["protocolVersion"]) is not { } requested)
            throw new JsonRpcException(JsonRpcErrorCodes.InvalidParams, "initialize needs a protocolVersion.");

        var result = new JsonObject
        {
            ["protocolVersion"] =
                Array.IndexOf(HandshakeProtocolVersions, requested) >= 0 ? requested : LatestHandshakeProtocolVersion,
            ["capabilities"] = Capabilities(),
            ["serverInfo"] = ServerInfo(),
        };
        if (_info.Instructions is not null)
            result["instructions"] = _info.Instructions;
        return result;
    }

    private JsonObject Discover(JsonNode? parameters)
    {
        if (!IsModern(parameters))
            throw new JsonRpcException(
                JsonRpcErrorCodes.InvalidParams,
                $"server/discover needs _meta[\"{ProtocolVersionKey}\"]."
            );

        var result = new JsonObject { ["supportedVersions"] = SupportedVersions(), ["capabilities"] = Capabilities() };
        if (_info.Instructions is not null)
            result["instructions"] = _info.Instructions;
        return Finish(result, modern: true, cacheable: true);
    }

    private JsonObject ListTools(JsonNode? parameters)
    {
        var tools = new JsonArray();
        foreach (var tool in Tools)
        {
            var entry = new JsonObject { ["name"] = tool.Name };
            if (tool.Title is not null)
                entry["title"] = tool.Title;
            entry["description"] = tool.Description;
            entry["inputSchema"] = tool.InputSchema.DeepClone();
            if (tool.ReadOnly)
                entry["annotations"] = new JsonObject { ["readOnlyHint"] = true };
            tools.Add((JsonNode)entry);
        }
        return Finish(new JsonObject { ["tools"] = tools }, IsModern(parameters), cacheable: true);
    }

    private JsonObject EmptyList(string member, JsonNode? parameters) =>
        Finish(new JsonObject { [member] = new JsonArray() }, IsModern(parameters), cacheable: true);

    private async Task<JsonNode?> CallToolAsync(JsonRpcConnection connection, JsonRpcRequestContext request)
    {
        var modern = IsModern(request.Params);
        if (request.Params is not JsonObject parameters || StringOf(parameters["name"]) is not { } name)
            throw new JsonRpcException(JsonRpcErrorCodes.InvalidParams, "tools/call needs a tool name.");

        McpTool? tool;
        lock (_gate)
            _byName.TryGetValue(name, out tool);
        if (tool is null)
            throw new JsonRpcException(JsonRpcErrorCodes.InvalidParams, $"Unknown tool: {name}");

        var arguments = parameters["arguments"] switch
        {
            null => new JsonObject(),
            JsonObject given => (JsonObject)given.DeepClone(),
            _ => throw new JsonRpcException(JsonRpcErrorCodes.InvalidParams, "Tool arguments must be an object."),
        };

        var progressToken = (parameters["_meta"] as JsonObject)?["progressToken"];
        if (progressToken?.GetValueKind() is not (JsonValueKind.String or JsonValueKind.Number))
            progressToken = null;

        var context = new McpToolContext(connection, progressToken, request.CancellationToken);
        McpToolResult result;
        try
        {
            result =
                await tool.Handler(arguments, context).ConfigureAwait(false)
                ?? McpToolResult.FromText("The tool returned no result.", isError: true);
        }
        catch (OperationCanceledException) when (request.CancellationToken.IsCancellationRequested)
        {
            throw; // Cancelled by the client or by shutdown: the connection sends no response.
        }
        catch (Exception exception)
        {
            result = McpToolResult.FromText(exception.Message, isError: true);
        }
        finally
        {
            context.Complete();
        }

        var content = new JsonArray();
        foreach (var block in result.Content)
            content.Add((JsonNode)block.ToJson());
        var response = new JsonObject { ["content"] = content, ["isError"] = result.IsError };
        if (result.StructuredContent is not null)
            response["structuredContent"] = result.StructuredContent.DeepClone();
        return Finish(response, modern, cacheable: false);
    }

    /// <summary>
    /// Whether the request carries the per-request metadata of the stateless revision. Throws the protocol error when it
    /// names a revision the server does not serve statelessly or lacks the required client capabilities.
    /// </summary>
    private static bool IsModern(JsonNode? parameters)
    {
        if (
            (parameters as JsonObject)?["_meta"] is not JsonObject meta
            || !meta.TryGetPropertyValue(ProtocolVersionKey, out var version)
        )
            return false;

        if (StringOf(version) != ModernProtocolVersion)
        {
            var data = new JsonObject { ["supported"] = SupportedVersions(), ["requested"] = version?.DeepClone() };
            throw new JsonRpcException(UnsupportedProtocolVersionCode, "Unsupported protocol version", data);
        }
        if (meta[ClientCapabilitiesKey] is not JsonObject)
            throw new JsonRpcException(JsonRpcErrorCodes.InvalidParams, $"The request needs _meta[\"{ClientCapabilitiesKey}\"].");
        return true;
    }

    /// <summary>Adds what the stateless revision requires on every result; a handshake-era result is left as it is.</summary>
    private JsonObject Finish(JsonObject result, bool modern, bool cacheable)
    {
        if (!modern)
            return result;
        result["resultType"] = "complete";
        if (cacheable)
        {
            result["ttlMs"] = 0;
            result["cacheScope"] = "public";
        }
        result["_meta"] = new JsonObject { [ServerInfoKey] = ServerInfo() };
        return result;
    }

    private JsonObject ServerInfo()
    {
        var info = new JsonObject { ["name"] = _info.Name };
        if (_info.Title is not null)
            info["title"] = _info.Title;
        info["version"] = _info.Version;
        return info;
    }

    private static JsonObject Capabilities() => new() { ["tools"] = new JsonObject() };

    private static JsonArray SupportedVersions()
    {
        var versions = new JsonArray { (JsonNode)ModernProtocolVersion };
        foreach (var version in HandshakeProtocolVersions)
            versions.Add((JsonNode)version);
        return versions;
    }

    private static string? StringOf(JsonNode? node) =>
        node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;

    private static bool IsValidToolName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxToolNameLength)
            return false;
        foreach (var character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-'))
                return false;
        }
        return true;
    }
}
