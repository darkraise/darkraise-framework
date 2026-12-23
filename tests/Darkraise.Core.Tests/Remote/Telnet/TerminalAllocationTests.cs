using System.Runtime.CompilerServices;
using Darkraise.Remote;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Telnet;

// A keystroke costs no memory, although its echo is waited for each time. The counter is that of the whole process, so nothing
// else may run beside this: the tests of the SSH shell define the collection, which runs alone.
[Collection("RemoteAllocations")]
public sealed class TerminalAllocationTests(ITestOutputHelper output)
{
    private const int Keystrokes = 10_000;
    private const int Runs = 5;

    // All in one method with its buffers, because one that is awaited in each run would allocate by itself. The first run warms
    // up. The JIT allocates for its own purposes, so there the number is only written down.
    [Theory(Timeout = 120_000)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_keystroke_and_its_echo_allocate_nothing(string protocol)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        bool isNative = !RuntimeFeature.IsDynamicCodeSupported;
        var peer = new TelnetServerPeer();
        Task echoing = peer.EchoAsync(token);
        ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        byte[] key = [(byte)'k'];
        byte[] echo = new byte[16];
        long best = long.MaxValue;
        for (int run = 0; run <= (isNative ? Runs : 1) && best > 0; run++)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            for (int i = 0; i < Keystrokes; i++)
            {
                await terminal.WriteAsync(key, token);
                if (await terminal.ReadAsync(echo, token) != 1 || echo[0] != key[0])
                {
                    Assert.Fail("The echo is not the keystroke.");
                }
            }

            long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            best = run == 0 ? best : Math.Min(best, allocated);
        }

        output.WriteLine($"{protocol}: the best run allocated {best} bytes for {Keystrokes} keystrokes.");
        if (isNative)
        {
            Assert.Equal(0, best);
        }

        await terminal.DisposeAsync();
        await echoing;
    }
}
