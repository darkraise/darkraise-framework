using System.Runtime.CompilerServices;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Channels;

[CollectionDefinition("SshChannelAllocations", DisableParallelization = true)]
public sealed class SshChannelAllocationsDefinition;

// The counter is that of the whole process, so nothing else may run meanwhile. Under the JIT it counts the compiler too and
// proves nothing; the test runs there all the same.
[Collection("SshChannelAllocations")]
public sealed class SshChannelAllocationTests(ITestOutputHelper output)
{
    // The shell's own test counts the 10,000 of the requirement. These are enough to see an allocation in every run.
    private const int Keys = 2_000;

    // A key goes out and its echo comes back, each through a wait of its own. The loop stands in the test itself, because a
    // helper that is awaited allocates.
    [Fact(Timeout = 60_000)]
    public async Task A_keystroke_and_its_echo_allocate_nothing()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await using var link = new MemoryPacketLink { Echoes = true };
        var client = new SshChannelMultiplexer(link);
        link.Attach(client);
        SshChannel channel = await client.OpenAsync(
            "session",
            ReadOnlyMemory<byte>.Empty,
            SshErrorOutput.Merge,
            null,
            cancel.Token
        );
        byte[] key = [1];
        byte[] echo = new byte[16];
        long best = long.MaxValue;
        for (int run = 0; run < 6; run++)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            for (int i = 0; i < Keys; i++)
            {
                await channel.WriteAsync(key, cancel.Token);
                int read = await channel.ReadAsync(echo, cancel.Token);
                if (read != 1)
                {
                    Assert.Fail($"The echo of one key is {read} bytes long.");
                }
            }

            // The first run is the warm-up.
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            best = run == 0 ? best : Math.Min(best, allocated);
        }

        output.WriteLine($"best of five: {best} bytes for {Keys} keys");
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            Assert.Equal(0, best);
        }
    }
}
