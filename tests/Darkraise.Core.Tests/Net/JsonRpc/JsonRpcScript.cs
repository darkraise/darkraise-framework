using System.Globalization;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Tests.Net.JsonRpc;

/// <summary>A connection whose other side is the test, which writes and reads one message at a time.</summary>
internal sealed class JsonRpcScript : IDisposable
{
    private readonly Pipe _input = new();
    private readonly Pipe _output = new();
    private readonly StreamReader _lines;
    private readonly JsonRpcFraming _framing;

    /// <summary>Creates the connection. Nothing can be received from an <paramref name="output"/> of the test's own.</summary>
    public JsonRpcScript(
        Stream? output = null,
        JsonRpcFraming framing = JsonRpcFraming.NewlineDelimited,
        TimeProvider? clock = null
    )
    {
        _framing = framing;
        _lines = new StreamReader(_output.Reader.AsStream());
        Connection = new JsonRpcConnection(
            _input.Reader.AsStream(),
            output ?? _output.Writer.AsStream(),
            framing,
            JsonRpcConnection.DefaultMaxMessageBytes,
            clock ?? TimeProvider.System
        );
    }

    public JsonRpcConnection Connection { get; }

    public Task SendAsync(string message) => SendAsync(Encoding.UTF8.GetBytes(message));

    public Task SendAsync(byte[] message) =>
        SendRawAsync(
            _framing == JsonRpcFraming.ContentLength
                ? [.. Encoding.ASCII.GetBytes($"Content-Length: {message.Length}\r\n\r\n"), .. message]
                : [.. message, (byte)'\n']
        );

    public async Task SendRawAsync(byte[] bytes) => await _input.Writer.WriteAsync(bytes, TestTimeout.Token);

    public async Task<JsonNode> ReceiveAsync()
    {
        var line = await _lines.ReadLineAsync(TestTimeout.Token) ?? throw new EndOfStreamException("The output has ended.");
        if (_framing == JsonRpcFraming.ContentLength)
        {
            await _lines.ReadLineAsync(TestTimeout.Token);
            // The tests receive ASCII alone, so a byte is a character.
            var body = new char[int.Parse(line["Content-Length: ".Length..], CultureInfo.InvariantCulture)];
            await _lines.ReadBlockAsync(body, TestTimeout.Token);
            line = new string(body);
        }
        return JsonNode.Parse(line)!;
    }

    /// <summary>Receives a request of the connection, which has to be this one, and answers it.</summary>
    /// <param name="method">The method that is expected.</param>
    /// <param name="answer">The <c>result</c> or <c>error</c> member.</param>
    public async Task AnswerAsync(string method, string answer)
    {
        var request = await ReceiveAsync();
        Assert.Equal(method, request["method"]!.GetValue<string>());
        await SendAsync($$"""{"jsonrpc":"2.0","id":{{request["id"]!.ToJsonString()}},{{answer}}}""");
    }

    /// <summary>Ends the input of the connection, as a side that goes away does.</summary>
    public void Close() => _input.Writer.Complete();

    public void Dispose()
    {
        Connection.Dispose();
        _lines.Dispose();
    }
}

/// <summary>
/// The handler of the notification <c>hold</c>. It runs until the test lets it go, so everything behind it waits, and it
/// can show meanwhile what has been read.
/// </summary>
internal sealed class HeldNotification
{
    private readonly JsonRpcScript _script;
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _look = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _looked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="script">The connection that gets the handler.</param>
    /// <param name="ending">Runs as the last thing of the handler.</param>
    public HeldNotification(JsonRpcScript script, Action? ending = null)
    {
        _script = script;
        script.Connection.OnNotification(
            "hold",
            async (_, _) =>
            {
                _started.TrySetResult();
                if (await Task.WhenAny(_look.Task, _release.Task) == _look.Task)
                {
                    await script.Connection.SendRequestAsync("look", null, TestTimeout.Token);
                    _looked.TrySetResult();
                }
                await _release.Task;
                ending?.Invoke();
            }
        );
    }

    public Task Started => _started.Task.WaitAsync(TestTimeout.Token);

    /// <summary>
    /// Returns when the connection has read all that was sent to it: the handler asks, and the answer to that, which is not
    /// held back, comes behind the rest.
    /// </summary>
    public async Task EverythingReadAsync()
    {
        _look.TrySetResult();
        await _script.AnswerAsync("look", "\"result\":null");
        await _looked.Task.WaitAsync(TestTimeout.Token);
    }

    public void Release() => _release.TrySetResult();
}

/// <summary>
/// An output that lets some messages pass and then takes half of one and waits, until it is released or its token is
/// cancelled.
/// </summary>
/// <param name="passing">How many messages pass first.</param>
/// <param name="deaf">Whether the wait ignores the token, as the write of a console or a pipe may.</param>
/// <param name="blocks">Whether the wait keeps the thread that writes, instead of giving it back.</param>
internal sealed class HeldOutputStream(int passing = 0, bool deaf = false, bool blocks = false) : MemoryStream
{
    private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _cut = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _writes;

    /// <summary>Completes when half of a message is written and the rest waits.</summary>
    public Task Held => _held.Task.WaitAsync(TestTimeout.Token);

    /// <summary>Completes when the token has ended that wait, so the rest of the message never comes.</summary>
    public Task Cut => _cut.Task.WaitAsync(TestTimeout.Token);

    public void Release() => _released.TrySetResult();

    /// <summary>The messages written so far. A cut or glued one is no JSON and throws.</summary>
    public JsonNode[] Messages() =>
        Encoding
            .UTF8.GetString(ToArray())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonNode.Parse(line)!)
            .ToArray();

    public string?[] Methods() => Messages().Select(message => message["method"]?.GetValue<string>()).ToArray();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_writes++ < passing)
        {
            await base.WriteAsync(buffer, cancellationToken);
            return;
        }

        var half = buffer.Length / 2;
        await base.WriteAsync(buffer[..half], cancellationToken);
        _held.TrySetResult();
        if (blocks)
            _released.Task.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
        try
        {
            await _released.Task.WaitAsync(deaf ? CancellationToken.None : cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _cut.TrySetResult();
            throw;
        }
        await base.WriteAsync(buffer[half..], CancellationToken.None);
    }
}

/// <summary>
/// A bound for a wait that no token of the test ends, or that must end by a cancellation: it fails with a
/// <see cref="TimeoutException"/>, which no test takes for one.
/// </summary>
internal static class TestLimit
{
    public static Task Limited(this Task task) => task.WaitAsync(TimeSpan.FromSeconds(30));

    public static Task<T> Limited<T>(this Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(30));
}
