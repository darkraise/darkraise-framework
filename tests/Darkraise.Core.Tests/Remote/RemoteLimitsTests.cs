using System.Reflection;
using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public sealed class RemoteLimitsTests
{
    private const int KiB = 1024;
    private const int MiB = 1024 * KiB;
    private const long GiB = 1024 * MiB;
    private const long TiB = 1024 * GiB;

    private static readonly Limit[] Table =
    [
        new(
            nameof(RemoteLimits.MaxIdentificationLength),
            255,
            l => l.MaxIdentificationLength,
            v => new() { MaxIdentificationLength = v }
        ),
        new(
            nameof(RemoteLimits.MaxLinesBeforeIdentification),
            1_024,
            l => l.MaxLinesBeforeIdentification,
            v => new() { MaxLinesBeforeIdentification = v }
        ),
        new(
            nameof(RemoteLimits.MaxLineLengthBeforeIdentification),
            8_192,
            l => l.MaxLineLengthBeforeIdentification,
            v => new() { MaxLineLengthBeforeIdentification = v }
        ),
        new(nameof(RemoteLimits.MaxPacketLength), 256 * KiB, l => l.MaxPacketLength, v => new() { MaxPacketLength = v }, 35_000),
        new(nameof(RemoteLimits.MaxNameListLength), 32 * KiB, l => l.MaxNameListLength, v => new() { MaxNameListLength = v }),
        new(nameof(RemoteLimits.MaxPendingReplies), 1_024, l => l.MaxPendingReplies, v => new() { MaxPendingReplies = v }),
        new(
            nameof(RemoteLimits.MaxProxyResponseLength),
            16 * KiB,
            l => l.MaxProxyResponseLength,
            v => new() { MaxProxyResponseLength = v }
        ),
        new(
            nameof(RemoteLimits.MaxSubnegotiationLength),
            4_096,
            l => l.MaxSubnegotiationLength,
            v => new() { MaxSubnegotiationLength = v },
            64
        ),
        new(
            nameof(RemoteLimits.MaxKnownHostsLineLength),
            64 * KiB,
            l => l.MaxKnownHostsLineLength,
            v => new() { MaxKnownHostsLineLength = v }
        ),
        new(
            nameof(RemoteLimits.MaxKnownHostsFileLength),
            64 * MiB,
            l => l.MaxKnownHostsFileLength,
            v => new() { MaxKnownHostsFileLength = v }
        ),
        new(nameof(RemoteLimits.MaxKeyFileLength), MiB, l => l.MaxKeyFileLength, v => new() { MaxKeyFileLength = v }),
        new(
            nameof(RemoteLimits.MaxKeyDerivationRounds),
            2_048,
            l => l.MaxKeyDerivationRounds,
            v => new() { MaxKeyDerivationRounds = v }
        ),
        new(
            nameof(RemoteLimits.MaxKeyDerivationIterations),
            10_000_000,
            l => l.MaxKeyDerivationIterations,
            v => new() { MaxKeyDerivationIterations = v }
        ),
        new(
            nameof(RemoteLimits.MaxKeyDerivationMemory),
            256 * MiB,
            l => l.MaxKeyDerivationMemory,
            v => new() { MaxKeyDerivationMemory = v }
        ),
        new(
            nameof(RemoteLimits.MaxKeyDerivationParallelism),
            64,
            l => l.MaxKeyDerivationParallelism,
            v => new() { MaxKeyDerivationParallelism = v }
        ),
        new(
            nameof(RemoteLimits.MaxCertificateEntries),
            256,
            l => l.MaxCertificateEntries,
            v => new() { MaxCertificateEntries = v }
        ),
        new(
            nameof(RemoteLimits.MaxAgentMessageLength),
            256 * KiB,
            l => l.MaxAgentMessageLength,
            v => new() { MaxAgentMessageLength = v }
        ),
        new(nameof(RemoteLimits.MaxAgentIdentities), 2_048, l => l.MaxAgentIdentities, v => new() { MaxAgentIdentities = v }),
        new(
            nameof(RemoteLimits.MaxAuthenticationPrompts),
            64,
            l => l.MaxAuthenticationPrompts,
            v => new() { MaxAuthenticationPrompts = v }
        ),
        new(
            nameof(RemoteLimits.MaxAuthenticationRequests),
            64,
            l => l.MaxAuthenticationRequests,
            v => new() { MaxAuthenticationRequests = v }
        ),
        new(nameof(RemoteLimits.MaxBannerLength), 64 * KiB, l => l.MaxBannerLength, v => new() { MaxBannerLength = v }),
        new(
            nameof(RemoteLimits.MaxConfigurationLength),
            4 * MiB,
            l => l.MaxConfigurationLength,
            v => new() { MaxConfigurationLength = v }
        ),
        new(
            nameof(RemoteLimits.MaxConfigurationFiles),
            1_024,
            l => l.MaxConfigurationFiles,
            v => new() { MaxConfigurationFiles = v }
        ),
        new(
            nameof(RemoteLimits.MaxConfigurationLineLength),
            64 * KiB,
            l => l.MaxConfigurationLineLength,
            v => new() { MaxConfigurationLineLength = v }
        ),
        new(
            nameof(RemoteLimits.MaxConfigurationDepth),
            16,
            l => l.MaxConfigurationDepth,
            v => new() { MaxConfigurationDepth = v }
        ),
        new(nameof(RemoteLimits.MaxJumpHosts), 16, l => l.MaxJumpHosts, v => new() { MaxJumpHosts = v }),
        new(nameof(RemoteLimits.MaxChannels), 1_024, l => l.MaxChannels, v => new() { MaxChannels = v }),
        new(
            nameof(RemoteLimits.InitialChannelWindow),
            2 * MiB,
            l => l.InitialChannelWindow,
            v => new() { InitialChannelWindow = v }
        ),
        new(nameof(RemoteLimits.MaxChannelWindow), 32 * MiB, l => l.MaxChannelWindow, v => new() { MaxChannelWindow = v }),
        new(
            nameof(RemoteLimits.MaxChannelPacketLength),
            32 * KiB,
            l => l.MaxChannelPacketLength,
            v => new() { MaxChannelPacketLength = v }
        ),
        new(
            nameof(RemoteLimits.MaxSftpMessageLength),
            256 * KiB,
            l => l.MaxSftpMessageLength,
            v => new() { MaxSftpMessageLength = v },
            34_000
        ),
        new(nameof(RemoteLimits.MaxSftpRequests), 2_048, l => l.MaxSftpRequests, v => new() { MaxSftpRequests = v }),
        new(nameof(RemoteLimits.MaxTransferWindow), 32 * MiB, l => l.MaxTransferWindow, v => new() { MaxTransferWindow = v }),
        new(
            nameof(RemoteLimits.MaxDirectoryEntries),
            1_000_000,
            l => l.MaxDirectoryEntries,
            v => new() { MaxDirectoryEntries = v }
        ),
        new(nameof(RemoteLimits.MaxDirectoryBytes), 256 * MiB, l => l.MaxDirectoryBytes, v => new() { MaxDirectoryBytes = v }),
        new(nameof(RemoteLimits.MaxDirectoryDepth), 64, l => l.MaxDirectoryDepth, v => new() { MaxDirectoryDepth = v }),
    ];

    // Those that count further than an int.
    private static readonly LongLimit[] LongTable =
    [
        new(
            nameof(RemoteLimits.MaxKeyDerivationWork),
            4 * GiB,
            l => l.MaxKeyDerivationWork,
            v => new() { MaxKeyDerivationWork = v }
        ),
        new(nameof(RemoteLimits.MaxTotalWindow), 256 * MiB, l => l.MaxTotalWindow, v => new() { MaxTotalWindow = v }),
    ];

    private static readonly LongLimit[] All = [.. Table.Select(limit => limit.Widened()), .. LongTable];

    [Fact]
    public void Each_member_has_its_default()
    {
        var wrong = new List<string>();
        foreach (LongLimit limit in All)
        {
            if (limit.Read(RemoteLimits.Default) != limit.Default)
            {
                wrong.Add($"{limit.Name} is {limit.Read(RemoteLimits.Default)} and not {limit.Default}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        Assert.Equal(new RemoteLimits(), RemoteLimits.Default);
        Assert.Same(RemoteLimits.Default, RemoteLimits.Default);
    }

    [Fact]
    public void Each_member_takes_its_bounds_and_changes_no_other()
    {
        var wrong = new List<string>();
        foreach (LongLimit limit in All)
        {
            foreach (long value in new[] { limit.Smallest, limit.Default + 1, limit.Largest })
            {
                RemoteLimits limits = limit.With(value);
                foreach (LongLimit other in All)
                {
                    long expected = other.Name == limit.Name ? value : other.Default;
                    if (other.Read(limits) != expected)
                    {
                        wrong.Add($"{limit.Name} = {value} leaves {other.Name} at {other.Read(limits)}");
                    }
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public void Each_member_refuses_what_is_out_of_its_bounds_and_is_named()
    {
        var wrong = new List<string>();
        foreach (LongLimit limit in All)
        {
            foreach (long value in new[] { limit.Smallest - 1, 0, -1, int.MinValue, limit.Largest + 1, limit.LargestOfItsType })
            {
                Exception? thrown = Record.Exception(() => limit.With(value));
                if (thrown is not ArgumentOutOfRangeException refused || refused.ParamName != limit.Name)
                {
                    wrong.Add($"{limit.Name} = {value}: {thrown?.Message ?? "accepted"}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteLimits.Default with { MaxChannels = 0 });
    }

    [Fact]
    public void The_table_above_holds_every_member()
    {
        string[] tested = [.. All.Select(limit => limit.Name)];
        string[] members =
        [
            .. typeof(RemoteLimits).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(member => member.Name),
        ];

        Array.Sort(tested, StringComparer.Ordinal);
        Array.Sort(members, StringComparer.Ordinal);
        Assert.Equal(tested, members);
    }

    private sealed record Limit(
        string Name,
        int Default,
        Func<RemoteLimits, int> Read,
        Func<int, RemoteLimits> With,
        int Smallest = 1
    )
    {
        // The same limit for a test that counts in longs. It gives such a limit no value that is no int.
        public LongLimit Widened() =>
            new(Name, Default, limits => Read(limits), value => With((int)value), Smallest, GiB, int.MaxValue);
    }

    private sealed record LongLimit(
        string Name,
        long Default,
        Func<RemoteLimits, long> Read,
        Func<long, RemoteLimits> With,
        long Smallest = 1,
        long Largest = TiB,
        long LargestOfItsType = long.MaxValue
    );
}
