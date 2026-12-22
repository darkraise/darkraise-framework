using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// One key pair of an ML-KEM-768 key exchange, used once and disposed of. The platform's ML-KEM makes it where the platform has
// one and MlKem768 does elsewhere. It serves one call at a time, and Dispose counts as one: it clears the key, and a
// TryDecapsulate that it overtook could give a secret that an eavesdropper can compute. The overloads that take the choice
// are for tests.
internal sealed class MlKem768KeyPair : IDisposable
{
    private readonly byte[] _encapsulationKey = new byte[MlKem768.EncapsulationKeySize];

    // One of the two holds the private half. The array is pinned, because a garbage collection that moved it would leave a
    // copy that Dispose cannot clear.
    private readonly byte[]? _decapsulationKey;
    private MLKem? _platform;
    private bool _disposed;

    private MlKem768KeyPair(bool managed)
    {
        if (!managed)
        {
            _platform = MLKem.GenerateKey(MLKemAlgorithm.MLKem768);
            _platform.ExportEncapsulationKey(_encapsulationKey);
            return;
        }

        _decapsulationKey = GC.AllocateUninitializedArray<byte>(MlKem768.DecapsulationKeySize, pinned: true);
        Span<byte> seeds = stackalloc byte[2 * MlKem768.SeedSize];
        RandomNumberGenerator.Fill(seeds);
        MlKem768.KeyGen(seeds[..MlKem768.SeedSize], seeds[MlKem768.SeedSize..], _encapsulationKey, _decapsulationKey);
        CryptographicOperations.ZeroMemory(seeds);
    }

    // The public half, which stays readable after Dispose.
    public ReadOnlySpan<byte> EncapsulationKey => _encapsulationKey;

    public static MlKem768KeyPair Generate() => Generate(managed: !MLKem.IsSupported);

    internal static MlKem768KeyPair Generate(bool managed) => new(managed);

    // False, with nothing written, for a key that fails the checks of FIPS 203 7.2.
    public static bool TryEncapsulate(ReadOnlySpan<byte> encapsulationKey, Span<byte> ciphertext, Span<byte> sharedSecret) =>
        TryEncapsulate(encapsulationKey, ciphertext, sharedSecret, managed: !MLKem.IsSupported);

    internal static bool TryEncapsulate(
        ReadOnlySpan<byte> encapsulationKey,
        Span<byte> ciphertext,
        Span<byte> sharedSecret,
        bool managed
    )
    {
        if (!MlKem768.IsValidEncapsulationKey(encapsulationKey))
        {
            return false;
        }

        if (!managed)
        {
            using MLKem platform = MLKem.ImportEncapsulationKey(MLKemAlgorithm.MLKem768, encapsulationKey);
            platform.Encapsulate(ciphertext, sharedSecret);
            return true;
        }

        Span<byte> m = stackalloc byte[MlKem768.SeedSize];
        RandomNumberGenerator.Fill(m);
        MlKem768.Encaps(encapsulationKey, m, ciphertext, sharedSecret);
        CryptographicOperations.ZeroMemory(m);
        return true;
    }

    // False, with nothing written, only for a ciphertext of the wrong length. An altered one gives a secret the peer does not
    // have, and the exchange fails where the two are first compared.
    public bool TryDecapsulate(ReadOnlySpan<byte> ciphertext, Span<byte> sharedSecret)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ciphertext.Length != MlKem768.CiphertextSize)
        {
            return false;
        }

        if (_platform is not null)
        {
            _platform.Decapsulate(ciphertext, sharedSecret);
        }
        else
        {
            MlKem768.Decaps(_decapsulationKey, ciphertext, sharedSecret);
        }

        return true;
    }

    public void Dispose()
    {
        _disposed = true;
        CryptographicOperations.ZeroMemory(_decapsulationKey);

        // On Windows the runtime leaves the native key to the finalizer, so the reference goes too.
        _platform?.Dispose();
        _platform = null;
    }
}
