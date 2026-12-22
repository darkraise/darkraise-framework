using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// Finite-field Diffie-Hellman in three of the MODP groups of RFC 3526, whose generator is 2. Every number is big-endian. A
// public key and a shared secret fill the modulus's size whatever their value, so their length tells nothing.
internal sealed class DiffieHellmanGroup
{
    private const int Generator = 2;

    private readonly byte[] _modulus;

    // p - 1, the first number too large for a public key.
    private readonly byte[] _limit;

    private DiffieHellmanGroup(string modulus, int privateKeySize)
    {
        _modulus = Convert.FromHexString(modulus);
        _limit = [.. _modulus];
        _limit[^1]--;
        PrivateKeySize = privateKeySize;
    }

    public static DiffieHellmanGroup Group14 { get; } =
        new(
            "FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74020BBEA63B139B22514A08798E3404DD"
                + "EF9519B3CD3A431B302B0A6DF25F14374FE1356D6D51C245E485B576625E7EC6F44C42E9A637ED6B0BFF5CB6F406B7ED"
                + "EE386BFB5A899FA5AE9F24117C4B1FE649286651ECE45B3DC2007CB8A163BF0598DA48361C55D39A69163FA8FD24CF5F"
                + "83655D23DCA3AD961C62F356208552BB9ED529077096966D670C354E4ABC9804F1746C08CA18217C32905E462E36CE3B"
                + "E39E772C180E86039B2783A2EC07A28FB5C55DF06F4C52C9DE2BCBF6955817183995497CEA956AE515D2261898FA0510"
                + "15728E5A8AACAA68FFFFFFFFFFFFFFFF",
            privateKeySize: 32
        );

    public static DiffieHellmanGroup Group16 { get; } =
        new(
            "FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74020BBEA63B139B22514A08798E3404DD"
                + "EF9519B3CD3A431B302B0A6DF25F14374FE1356D6D51C245E485B576625E7EC6F44C42E9A637ED6B0BFF5CB6F406B7ED"
                + "EE386BFB5A899FA5AE9F24117C4B1FE649286651ECE45B3DC2007CB8A163BF0598DA48361C55D39A69163FA8FD24CF5F"
                + "83655D23DCA3AD961C62F356208552BB9ED529077096966D670C354E4ABC9804F1746C08CA18217C32905E462E36CE3B"
                + "E39E772C180E86039B2783A2EC07A28FB5C55DF06F4C52C9DE2BCBF6955817183995497CEA956AE515D2261898FA0510"
                + "15728E5A8AAAC42DAD33170D04507A33A85521ABDF1CBA64ECFB850458DBEF0A8AEA71575D060C7DB3970F85A6E1E4C7"
                + "ABF5AE8CDB0933D71E8C94E04A25619DCEE3D2261AD2EE6BF12FFA06D98A0864D87602733EC86A64521F2B18177B200C"
                + "BBE117577A615D6C770988C0BAD946E208E24FA074E5AB3143DB5BFCE0FD108E4B82D120A92108011A723C12A787E6D7"
                + "88719A10BDBA5B2699C327186AF4E23C1A946834B6150BDA2583E9CA2AD44CE8DBBBC2DB04DE8EF92E8EFC141FBECAA6"
                + "287C59474E6BC05D99B2964FA090C3A2233BA186515BE7ED1F612970CEE2D7AFB81BDD762170481CD0069127D5B05AA9"
                + "93B4EA988D8FDDC186FFB7DC90A6C08F4DF435C934063199FFFFFFFFFFFFFFFF",
            privateKeySize: 48
        );

    public static DiffieHellmanGroup Group18 { get; } =
        new(
            "FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74020BBEA63B139B22514A08798E3404DD"
                + "EF9519B3CD3A431B302B0A6DF25F14374FE1356D6D51C245E485B576625E7EC6F44C42E9A637ED6B0BFF5CB6F406B7ED"
                + "EE386BFB5A899FA5AE9F24117C4B1FE649286651ECE45B3DC2007CB8A163BF0598DA48361C55D39A69163FA8FD24CF5F"
                + "83655D23DCA3AD961C62F356208552BB9ED529077096966D670C354E4ABC9804F1746C08CA18217C32905E462E36CE3B"
                + "E39E772C180E86039B2783A2EC07A28FB5C55DF06F4C52C9DE2BCBF6955817183995497CEA956AE515D2261898FA0510"
                + "15728E5A8AAAC42DAD33170D04507A33A85521ABDF1CBA64ECFB850458DBEF0A8AEA71575D060C7DB3970F85A6E1E4C7"
                + "ABF5AE8CDB0933D71E8C94E04A25619DCEE3D2261AD2EE6BF12FFA06D98A0864D87602733EC86A64521F2B18177B200C"
                + "BBE117577A615D6C770988C0BAD946E208E24FA074E5AB3143DB5BFCE0FD108E4B82D120A92108011A723C12A787E6D7"
                + "88719A10BDBA5B2699C327186AF4E23C1A946834B6150BDA2583E9CA2AD44CE8DBBBC2DB04DE8EF92E8EFC141FBECAA6"
                + "287C59474E6BC05D99B2964FA090C3A2233BA186515BE7ED1F612970CEE2D7AFB81BDD762170481CD0069127D5B05AA9"
                + "93B4EA988D8FDDC186FFB7DC90A6C08F4DF435C93402849236C3FAB4D27C7026C1D4DCB2602646DEC9751E763DBA37BD"
                + "F8FF9406AD9E530EE5DB382F413001AEB06A53ED9027D831179727B0865A8918DA3EDBEBCF9B14ED44CE6CBACED4BB1B"
                + "DB7F1447E6CC254B332051512BD7AF426FB8F401378CD2BF5983CA01C64B92ECF032EA15D1721D03F482D7CE6E74FEF6"
                + "D55E702F46980C82B5A84031900B1C9E59E7C97FBEC7E8F323A97A7E36CC88BE0F1D45B7FF585AC54BD407B22B4154AA"
                + "CC8F6D7EBF48E1D814CC5ED20F8037E0A79715EEF29BE32806A1D58BB7C5DA76F550AA3D8A1FBFF0EB19CCB1A313D55C"
                + "DA56C9EC2EF29632387FE8D76E3C0468043E8F663F4860EE12BF2D5B0B7474D6E694F91E6DBE115974A3926F12FEE5E4"
                + "38777CB6A932DF8CD8BEC4D073B931BA3BC832B68D9DD300741FA7BF8AFC47ED2576F6936BA424663AAB639C5AE4F568"
                + "3423B4742BF1C978238F16CBE39D652DE3FDB8BEFC848AD922222E04A4037C0713EB57A81A23F0C73473FC646CEA306B"
                + "4BCBC8862F8385DDFA9D4B7FA2C087E879683303ED5BDD3A062B3CF5B3A278A66D2A13F83F44F82DDF310EE074AB6A36"
                + "4597E899A0255DC164F31CC50846851DF9AB48195DED7EA1B1D510BD7EE74D73FAF36BC31ECFA268359046F4EB879F92"
                + "4009438B481C6CD7889A002ED5EE382BC9190DA6FC026E479558E4475677E9AA9E3050E2765694DFC81F56E880B96E71"
                + "60C980DD98EDD3DFFFFFFFFFFFFFFFFF",
            privateKeySize: 64
        );

    public ReadOnlySpan<byte> Modulus => _modulus;

    public int ModulusSize => _modulus.Length;

    // More than twice the bits of strength NIST SP 800-56A gives the groups (112, 152 and 200), because an exponent is found
    // in the square root of the number of exponents. A longer one would cost time and add nothing.
    public int PrivateKeySize { get; }

    public void GeneratePrivateKey(Span<byte> privateKey)
    {
        RequireSize(privateKey, PrivateKeySize, nameof(privateKey));
        RandomNumberGenerator.Fill(privateKey);
    }

    public void PublicKey(ReadOnlySpan<byte> privateKey, Span<byte> publicKey)
    {
        RequireSize(privateKey, PrivateKeySize, nameof(privateKey));
        RequireSize(publicKey, ModulusSize, nameof(publicKey));
        ModularExponentiation.Compute([Generator], privateKey, _modulus, publicKey);
    }

    // Returns false and clears the secret unless the peer's key y is in 1 < y < p - 1, as RFC 8268 section 4 demands: for 0,
    // 1 and p - 1 the secret is known in advance. No other check is needed, because (p - 1) / 2 is prime and so no other
    // number has a small order. The key is a number of any length, since an SSH mpint drops leading zero bytes or adds one.
    // It is public, so comparing it may take any time.
    public bool TryAgree(ReadOnlySpan<byte> privateKey, ReadOnlySpan<byte> peerPublicKey, Span<byte> sharedSecret)
    {
        RequireSize(privateKey, PrivateKeySize, nameof(privateKey));
        RequireSize(sharedSecret, ModulusSize, nameof(sharedSecret));
        ReadOnlySpan<byte> key = peerPublicKey.TrimStart((byte)0);
        bool aboveOne = key.Length > 1 || (key.Length == 1 && key[0] > 1);
        bool belowLimit = key.Length < _limit.Length || (key.Length == _limit.Length && key.SequenceCompareTo(_limit) < 0);
        if (!aboveOne || !belowLimit)
        {
            sharedSecret.Clear();
            return false;
        }

        ModularExponentiation.Compute(key, privateKey, _modulus, sharedSecret);
        return true;
    }

    private static void RequireSize(ReadOnlySpan<byte> buffer, int size, string name)
    {
        if (buffer.Length != size)
        {
            throw new ArgumentException($"The buffer must hold {size} bytes.", name);
        }
    }
}
