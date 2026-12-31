namespace Darkraise.Tests.Remote.Ssh.Channels;

// What happens to one channel of SshChannelScheduleTests, by its seed. The client sends the seed with its open, so both sides
// know the plan.
internal sealed class SchedulePlan
{
    // Each write marks its bytes with its number, for which there are four bits, and one value of them is for memory that the
    // caller has taken back.
    private const int MostWrites = 15;

    public SchedulePlan(int seed)
    {
        var random = new Random(seed);
        Seed = seed;
        IsRefused = random.Next(12) == 0;
        End = (ScheduledEnd)random.Next(3);
        ServerBytes = random.Next(4) == 0 ? random.Next(50) : random.Next(100_000);
        Writes =
        [
            .. Enumerable
                .Range(0, random.Next(MostWrites + 1))
                .Select(_ => random.Next(4) == 0 ? random.Next(60_000) : random.Next(3_000)),
        ];
        EndsWrites = random.Next(2) == 0;
        DisposesEarly = random.Next(4) == 0;
    }

    public int Seed { get; }

    public bool IsRefused { get; }

    // What the server does behind its data.
    public ScheduledEnd End { get; }

    public int ServerBytes { get; }

    // The lengths of the client's writes.
    public int[] Writes { get; }

    // The client ends its data behind the last write.
    public bool EndsWrites { get; }

    // The client closes the channel while it still reads and writes.
    public bool DisposesEarly { get; }
}

internal enum ScheduledEnd
{
    // Nothing: it waits until the client closes.
    None,

    // It says EOF, and closes once the client has ended its data too.
    Eof,

    // It closes at once.
    Close,
}
