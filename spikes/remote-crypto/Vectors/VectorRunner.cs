namespace RemoteCryptoSpike.Vectors;

/// <summary>One vector group's run: its checks, its case count and its first failure.</summary>
internal sealed class VectorGroup(bool corrupt)
{
    private bool _corrupt = corrupt;

    public int Passed { get; private set; }

    public int NotRun { get; private set; }

    public string? Failure { get; private set; }

    public string? SkipReason { get; private set; }

    /// <summary>
    /// True once in the group <c>--corrupt</c> names. <see cref="Equal"/> takes it for the group's first expected
    /// value; a group whose expectation is not a byte string takes it itself.
    /// </summary>
    public bool TakeCorruption()
    {
        bool taken = _corrupt;
        _corrupt = false;
        return taken;
    }

    public bool Equal(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        if (TakeCorruption() && expected.Length > 0)
        {
            byte[] altered = expected.ToArray();
            altered[0] ^= 1;
            return altered.AsSpan().SequenceEqual(actual);
        }

        return expected.SequenceEqual(actual);
    }

    /// <summary>Ends a case: counts it when every check held, and keeps the first case that did not.</summary>
    public void End(string caseName, bool held)
    {
        if (held)
        {
            Passed++;
        }
        else
        {
            Failure ??= caseName;
        }
    }

    public void Skip(string reason) => SkipReason = reason;

    public void CountNotRun(int cases) => NotRun += cases;
}

/// <summary>Runs the registered vector groups in a fixed order and prints one line per group.</summary>
internal static class VectorRunner
{
    private static readonly string[] Order =
    [
        "x25519-51",
        "x25519-26",
        "ed25519",
        "ed25519-reject",
        "chacha20-scalar",
        "chacha20-v128",
        "chacha20-v256",
        "chacha20-paths",
        "poly1305-64",
        "poly1305-26",
        "poly1305-agree",
        "poly1305-vec",
        "aead",
        "aead-platform",
        "openssh-reject",
        "mlkem768-keygen",
        "mlkem768-encap",
        "mlkem768-decap",
    ];

    private static readonly Dictionary<string, Action<VectorGroup>> Groups = [];

    public static void Register(string name, Action<VectorGroup> run)
    {
        if (Array.IndexOf(Order, name) < 0)
        {
            throw new ArgumentException($"'{name}' is not a vector group.", nameof(name));
        }

        Groups.Add(name, run);
    }

    public static int Run(ReadOnlySpan<string> args)
    {
        string? corrupt = null;
        if (args.Length == 2 && args[0] == "--corrupt")
        {
            corrupt = args[1];
        }
        else if (args.Length != 0)
        {
            Console.Error.WriteLine("usage: vectors [--corrupt <group>]");
            return 2;
        }

        if (corrupt is not null && !Groups.ContainsKey(corrupt))
        {
            Console.Error.WriteLine($"unknown group: {corrupt}");
            return 2;
        }

        bool failed = false;
        foreach (string name in Order)
        {
            if (!Groups.TryGetValue(name, out Action<VectorGroup>? run))
            {
                continue;
            }

            var group = new VectorGroup(name == corrupt);
            run(group);

            if (group.SkipReason is not null)
            {
                Console.WriteLine($"{name}: skipped {group.SkipReason}");
            }
            else if (group.Failure is not null)
            {
                Console.WriteLine($"{name}: FAIL {group.Failure}");
                failed = true;
            }
            else
            {
                Console.WriteLine($"{name}: {group.Passed} ok");
            }

            if (group.NotRun > 0)
            {
                Console.WriteLine($"{name}: {group.NotRun} not run");
            }
        }

        if (failed)
        {
            Console.WriteLine("vectors: FAIL");
            return 1;
        }

        Console.WriteLine("vectors: ok");
        return 0;
    }
}
