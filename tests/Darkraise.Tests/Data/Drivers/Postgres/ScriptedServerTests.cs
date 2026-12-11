using System.Net;
using System.Net.Sockets;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class ScriptedServerTests
{
    public static TheoryData<string> Endings => new() { "failure", "cancelled", "io", "socket", "disposed" };

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task Dispose_rethrows_a_script_failure_only(string ending)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellationToken) =>
            {
                started.SetResult();
                switch (ending)
                {
                    case "failure":
                        throw new InvalidOperationException("The script failed.");
                    case "io":
                        throw new IOException("The client went away.");
                    case "socket":
                        throw new SocketException((int)SocketError.ConnectionReset);
                    case "disposed":
                        throw new ObjectDisposedException("stream");
                    default:
                        await Task.Delay(Timeout.Infinite, cancellationToken);
                        break;
                }
            }
        );
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Exception? failure = await Record.ExceptionAsync(async () => await server.DisposeAsync());

        if (ending == "failure")
        {
            Assert.IsType<InvalidOperationException>(failure);
            Assert.Equal("The script failed.", failure.Message);
        }
        else
        {
            Assert.Null(failure);
        }
    }
}
