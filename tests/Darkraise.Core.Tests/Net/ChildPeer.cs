using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Net;

// A second program at the other end of its standard streams: Darkraise.Tests.AskpassHost, started from beside the tests.
//
//   await using var peer = new ChildPeer("mcp");   an McpServer; "rpc" is a JsonRpcConnection with Content-Length
//   peer.Input, peer.Output                        its standard input, to write to, and its standard output, to read from
//   peer.ReadErrorLineAsync()                      the next line of its standard error; null at the end
//   peer.EndAsync()                                closes its input and returns its exit code, once it has ended by itself
//   peer.Kill()                                    ends it at once, as a crash does
//
// What still runs when the peer is disposed is killed. A file that uses this ends with ProcessTests.cs: the quick check has no helper.
internal sealed class ChildPeer : IAsyncDisposable
{
    private readonly Process _process;

    public ChildPeer(string mode)
    {
        var start = new ProcessStartInfo(
            Path.Combine(
                AppContext.BaseDirectory,
                OperatingSystem.IsWindows() ? "Darkraise.Tests.AskpassHost.exe" : "Darkraise.Tests.AskpassHost"
            ),
            [mode]
        )
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // Tests that run under Git's own helpers inherit these, and the program would take itself for one.
        start.Environment.Remove(GitEnvironment.AskpassPipeVariable);
        start.Environment.Remove(GitEnvironment.EditorPipeVariable);
        _process = Process.Start(start)!;
    }

    public Stream Input => _process.StandardInput.BaseStream;

    public Stream Output => _process.StandardOutput.BaseStream;

    public Task<string?> ReadErrorLineAsync() => _process.StandardError.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));

    public async Task<int> EndAsync()
    {
        Input.Dispose();
        await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        return _process.ExitCode;
    }

    public void Kill() => _process.Kill();

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
        _process.Dispose();
    }
}
