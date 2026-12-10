using Darkraise.Tests.Net;

namespace Darkraise.Tests.Mailing;

internal sealed class ScriptedSmtpServer : IAsyncDisposable
{
    private readonly LoopbackServer _server;
    private readonly TaskCompletionSource<string> _transcript = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ScriptedSmtpServer(Func<LoopbackConnection, Task> script)
    {
        _server = new LoopbackServer(async connection =>
        {
            if (connection.Index != 0)
            {
                connection.Close();
                return;
            }

            try
            {
                await script(connection).ConfigureAwait(false);
                while (await connection.ReadLineAsync().ConfigureAwait(false) is not null) { }
            }
            catch (Exception)
            {
                // The connection ended while the script was reading or answering.
            }
            finally
            {
                _transcript.TrySetResult(connection.Received);
            }
        });
    }

    public int Port => _server.Port;

    public Task<string> Transcript => _transcript.Task;

    public static async Task AcceptMessageAsync(
        LoopbackConnection connection,
        Func<string, string?>? reply = null,
        Func<string, bool>? closeAfter = null
    )
    {
        await connection.SendAsync("220 test ESMTP\r\n").ConfigureAwait(false);

        var inData = false;
        while (await connection.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (inData && line != ".")
                continue;

            var answer = reply?.Invoke(line) ?? DefaultReply(line, inData);
            inData = !inData && line == "DATA" && answer.StartsWith("354", StringComparison.Ordinal);

            await connection.SendAsync(answer + "\r\n").ConfigureAwait(false);
            if (closeAfter?.Invoke(line) == true)
            {
                connection.Close();
                return;
            }
        }
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    private static string DefaultReply(string line, bool endOfData)
    {
        if (endOfData)
            return "250 queued";
        if (line.StartsWith("EHLO", StringComparison.Ordinal))
            return "250 test";
        if (line.StartsWith("MAIL FROM", StringComparison.Ordinal) || line.StartsWith("RCPT TO", StringComparison.Ordinal))
            return "250 OK";
        if (line == "DATA")
            return "354 go";
        if (line == "QUIT")
            return "221 bye";
        return "500 unrecognised";
    }
}
