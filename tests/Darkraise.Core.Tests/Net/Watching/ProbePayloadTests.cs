using System.Net;
using System.Net.NetworkInformation;
using Darkraise.Net.Watching;

namespace Darkraise.Tests.Net.Watching;

public sealed class ProbePayloadTests
{
    private static readonly byte[] Payload = [1, 2, 3];

    private static readonly PingProbe Answer = new(IPStatus.Success, IPAddress.Loopback, 1);

    [Fact]
    public async Task A_payload_that_the_system_takes_goes_with_every_probe()
    {
        var sent = new List<byte[]?>();
        var payload = new ProbePayload(Payload);

        for (var probe = 0; probe < 2; probe++)
        {
            var answer = await payload.SendAsync(data =>
            {
                sent.Add(data);
                return Task.FromResult(Answer);
            });
            Assert.Equal(Answer, answer);
        }

        Assert.Equal(2, sent.Count);
        Assert.All(sent, data => Assert.Same(Payload, data));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_payload_is_left_out_of_that_probe_and_of_all_later_ones(bool synchronous)
    {
        var sent = new List<byte[]?>();
        var payload = new ProbePayload(Payload);

        for (var probe = 0; probe < 2; probe++)
        {
            Assert.Equal(Answer, await payload.SendAsync(SendAsync));
        }

        Assert.Equal(3, sent.Count);
        Assert.Same(Payload, sent[0]);
        Assert.Null(sent[1]);
        Assert.Null(sent[2]);

        Task<PingProbe> SendAsync(byte[]? data)
        {
            sent.Add(data);
            if (data is null)
                return Task.FromResult(Answer);

            var refusal = new PlatformNotSupportedException("No payload of yours.");
            return synchronous ? throw refusal : Task.FromException<PingProbe>(refusal);
        }
    }

    [Fact]
    public async Task A_probe_that_is_refused_without_a_payload_too_fails()
    {
        var sent = new List<byte[]?>();
        var payload = new ProbePayload(Payload);

        for (var probe = 0; probe < 2; probe++)
        {
            await Assert.ThrowsAsync<PlatformNotSupportedException>(() =>
                payload.SendAsync(data =>
                {
                    sent.Add(data);
                    throw new PlatformNotSupportedException("No ping here.");
                })
            );
        }

        Assert.Equal([true, false, false], sent.Select(data => data is not null));
    }

    [Fact]
    public async Task A_ping_that_failed_is_not_repeated_and_the_payload_stays()
    {
        var sent = new List<byte[]?>();
        var payload = new ProbePayload(Payload);

        await Assert.ThrowsAsync<PingException>(() =>
            payload.SendAsync(data =>
            {
                sent.Add(data);
                throw new PingException("The network is down.");
            })
        );
        await payload.SendAsync(data =>
        {
            sent.Add(data);
            return Task.FromResult(Answer);
        });

        Assert.Equal(2, sent.Count);
        Assert.All(sent, data => Assert.Same(Payload, data));
    }
}
