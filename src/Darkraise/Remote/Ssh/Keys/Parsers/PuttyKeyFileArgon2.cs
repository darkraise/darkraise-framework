using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// How an encrypted file of version 3 makes its keys from the passphrase: its five header lines, whose numbers were held against
// the limits, so that deriving with them takes no more memory and time than those allow.
[Experimental("DRREMOTE001")]
internal sealed class PuttyKeyFileArgon2
{
    private const int MaxSaltSize = 64;
    private const int MinMemoryPerLane = 8;

    private readonly Argon2Kind _kind;
    private readonly int _memoryKiB;
    private readonly int _passes;
    private readonly int _parallelism;
    private readonly byte[] _salt;

    private PuttyKeyFileArgon2(Argon2Kind kind, int memoryKiB, int passes, int parallelism, byte[] salt)
    {
        _kind = kind;
        _memoryKiB = memoryKiB;
        _passes = passes;
        _parallelism = parallelism;
        _salt = salt;
    }

    public static PuttyKeyFileArgon2 Read(ref PuttyKeyFileReader reader, RemoteLimits limits)
    {
        ReadOnlySpan<byte> name = reader.ReadHeader("Key-Derivation");
        Argon2Kind kind =
            name.SequenceEqual("Argon2id"u8) ? Argon2Kind.Id
            : name.SequenceEqual("Argon2i"u8) ? Argon2Kind.I
            : name.SequenceEqual("Argon2d"u8) ? Argon2Kind.D
            : throw KeyFileErrors.Malformed("The Key-Derivation of the PuTTY key file is none that its version 3 has.");
        uint memoryKiB = reader.ReadNumber("Argon2-Memory");
        uint passes = reader.ReadNumber("Argon2-Passes");
        uint parallelism = reader.ReadNumber("Argon2-Parallelism");
        Span<byte> salt = stackalloc byte[MaxSaltSize];
        int saltSize = reader.ReadHex("Argon2-Salt", salt);
        if (passes == 0 || parallelism == 0 || memoryKiB < (long)MinMemoryPerLane * parallelism || saltSize < Argon2.MinSaltSize)
        {
            throw KeyFileErrors.Malformed("The PuTTY key file derives its key with numbers that Argon2 does not take.");
        }

        CheckLimits(memoryKiB, passes, parallelism, limits);
        return new PuttyKeyFileArgon2(kind, (int)memoryKiB, (int)passes, (int)parallelism, salt[..saltSize].ToArray());
    }

    public void Derive(ReadOnlySpan<byte> passphrase, Span<byte> keys, CancellationToken cancellationToken) =>
        Argon2.Derive(_kind, passphrase, _salt, [], [], _parallelism, _memoryKiB, _passes, keys, cancellationToken);

    // The memory is at most 1 GiB once it has passed, so its product with a number of 32 bits fits a long. The limits together
    // keep each of the numbers within an int: a lane takes 8 KiB, and the work is at most 1 TiB.
    private static void CheckLimits(uint memoryKiB, uint passes, uint parallelism, RemoteLimits limits)
    {
        long memory = memoryKiB * 1024L;
        if (memory > limits.MaxKeyDerivationMemory)
        {
            throw KeyFileErrors.TooLarge(
                nameof(RemoteLimits.MaxKeyDerivationMemory),
                limits.MaxKeyDerivationMemory,
                string.Create(CultureInfo.InvariantCulture, $"the key file asks for {memory} bytes of memory")
            );
        }

        if (memory * passes > limits.MaxKeyDerivationWork)
        {
            throw KeyFileErrors.TooLarge(
                nameof(RemoteLimits.MaxKeyDerivationWork),
                limits.MaxKeyDerivationWork,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the key file asks for {passes} passes over {memory} bytes of memory"
                )
            );
        }

        if (parallelism > limits.MaxKeyDerivationParallelism)
        {
            throw KeyFileErrors.TooLarge(
                nameof(RemoteLimits.MaxKeyDerivationParallelism),
                limits.MaxKeyDerivationParallelism,
                string.Create(CultureInfo.InvariantCulture, $"the key file asks for {parallelism} lanes")
            );
        }
    }
}
