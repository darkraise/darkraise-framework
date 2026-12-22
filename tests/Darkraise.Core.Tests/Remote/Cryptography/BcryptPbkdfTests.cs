using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class BcryptPbkdfTests
{
    private const string LongPassword =
        "Lorem ipsum dolor sit amet, consectetur adipisicing elit, sed do eiusmod tempor incididunt ut labore et dolore "
        + "magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo "
        + "consequat. Duis aute irure dolor in reprehenderit in voluptate velit esse cillum dolore eu fugiat nulla "
        + "pariatur. Excepteur sint occaecat cupidatat non proident, sunt in culpa qui officia deserunt mollit anim id est "
        + "laborum.";

    // "password" and "salt" after eight rounds.
    private const string Key64 =
        "e1367ec5151a33faac4cc1c144cd23fa15d5548493ecc99b9b5d9c0d3b27bec7"
        + "6227ea66088b849b20ab7aa478010246e74bba51723fefa9f9474d6508845e8d";

    // The vectors of OpenBSD's regress/lib/libutil/bcrypt_pbkdf: rounds, password, salt and key. Where a length there
    // counts the zero byte that ends a C string, the zero is written out here. Its vector of 42 rounds is left out: more
    // rounds take more time and prove nothing that four and eight do not.
    public static TheoryData<int, byte[], byte[], string> Vectors =>
        new()
        {
            { 4, "password"u8.ToArray(), "salt"u8.ToArray(), "5bbf0cc293587f1c3635555c27796598d47e579071bf427e9d8fbe842aba34d9" },
            { 4, "password"u8.ToArray(), "\0"u8.ToArray(), "c12b566235eee04c212598970a579a67" },
            { 4, "\0"u8.ToArray(), "salt"u8.ToArray(), "6051be18c2f4f82cbf0efee5471b4bb9" },
            {
                4,
                "password\0"u8.ToArray(),
                "salt\0"u8.ToArray(),
                "7410e44cf4fa07bfaac8a928b1727fac001375e7bf7384370f48efd121743050"
            },
            { 4, "pass\0wor"u8.ToArray(), "sa\0l"u8.ToArray(), "c2bffd9db38f6569efef4372f4de83c0" },
            { 4, "pass\0word"u8.ToArray(), "sa\0lt"u8.ToArray(), "4ba4ac3925c0e8d7f0cdb6bb1684a56f" },
            { 8, "password"u8.ToArray(), "salt"u8.ToArray(), Key64 },
            { 8, Encoding.ASCII.GetBytes(LongPassword), "salis\0"u8.ToArray(), "10978b07253df57f71a162eb0e8ad30a" },
            {
                8,
                Convert.FromHexString("0db3ac94b3ee53284f4a22893b3c24ae"),
                Convert.FromHexString("3a62f0f0dbcef823cfcc854856ea1028"),
                "204438175eee7ce136c91b49a67923ff"
            },
            {
                8,
                Convert.FromHexString("0db3ac94b3ee53284f4a22893b3c24ae"),
                Convert.FromHexString("3a62f0f0dbcef823cfcc854856ea1028"),
                "2054b9fff34e3721440334746828e9ed38de4b72e0a69adc170a13b5e8d64638"
                    + "5ea4034ae6d26600ee2332c5ed40ad557c86e3403fbb30e4e1dc1ae06b99a071"
                    + "368f518d2c426651c9e7e437fd6c915b1bbfc3a4cea71491490ea7afb7dd0290"
                    + "a678a4f441128db1792eab2776b21eb4238e0715add4127dff44e4b3e4cc4c4f"
                    + "9970083f3f74bd698873fdf648844f75c9bf7f9e0c4d9e5d89a7783997492966"
                    + "616707611cb901de31a19726b6e08c3a8001661f2d5c9dcc33b4aa072f90dd0b"
                    + "3f548d5eeba4211397e2fb062e526e1d68f46a4ce256185b4badc2685fbe78e1"
                    + "c7657b59f83ab9ab80cf9318d6add1f5933f12d6f36182c8e8115f68030a1244"
            },
        };

    [Theory]
    [MemberData(nameof(Vectors))]
    public void Derive_gives_the_keys_of_OpenBSDs_suite(int rounds, byte[] password, byte[] salt, string expected)
    {
        byte[] key = new byte[expected.Length / 2];
        BcryptPbkdf.Derive(password, salt, rounds, key, CancellationToken.None);
        Assert.Equal(expected, Convert.ToHexStringLower(key));
    }

    // 33 to 64 bytes take two output blocks, whose bytes alternate, so a shorter key begins the longest one. In 47 bytes the
    // second block has one byte less than the first.
    [Fact]
    public void The_bytes_of_two_blocks_alternate()
    {
        byte[] key = new byte[47];
        BcryptPbkdf.Derive("password"u8, "salt"u8, rounds: 8, key, CancellationToken.None);
        Assert.Equal(Key64[..(2 * key.Length)], Convert.ToHexStringLower(key));
    }

    // The limits of OpenBSD's function: nothing empty, no key above 1,024 bytes, at least one round.
    [Theory]
    [InlineData("password", 0, 4, 1, 32)]
    [InlineData("salt", 8, 0, 1, 32)]
    [InlineData("rounds", 8, 4, 0, 32)]
    [InlineData("rounds", 8, 4, -1, 32)]
    [InlineData("output", 8, 4, 1, 0)]
    [InlineData("output", 8, 4, 1, 1025)]
    public void Parameters_outside_the_limits_are_refused(
        string refused,
        int passwordLength,
        int saltLength,
        int rounds,
        int keyLength
    )
    {
        ArgumentException error = Assert.ThrowsAny<ArgumentException>(() =>
            BcryptPbkdf.Derive(
                new byte[passwordLength],
                new byte[saltLength],
                rounds,
                new byte[keyLength],
                CancellationToken.None
            )
        );
        Assert.Equal(refused, error.ParamName);
    }

    [Fact]
    public void A_cancelled_token_stops_the_derivation_before_it_starts()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        AssertCancelled(source, rounds: 1);
    }

    // At this many rounds the derivation ends within the test's limit only if the token is read between them.
    [Fact(Timeout = 10_000)]
    public void Cancelling_stops_a_derivation_that_runs()
    {
        using var source = new CancellationTokenSource(TimeSpan.FromMilliseconds(10));
        AssertCancelled(source, rounds: int.MaxValue);
    }

    // The first and the last word of each of Blowfish's five tables, as Schneier published them, and the digest of all 1,042
    // words, big-endian, that a program in another language computed as binary places of pi.
    [Fact]
    public void Blowfish_starts_from_the_digits_of_pi()
    {
        ReadOnlySpan<uint> state = Blowfish.InitialState;
        Assert.Equal(Blowfish.StateWords, state.Length);
        Assert.Equal((0x243F6A88u, 0x8979FB1Bu), (state[0], state[17]));
        Assert.Equal((0xD1310BA6u, 0x6E85076Au), (state[18], state[273]));
        Assert.Equal((0x4B7A70E9u, 0xDB83ADF7u), (state[274], state[529]));
        Assert.Equal((0xE93D5A68u, 0x406000E0u), (state[530], state[785]));
        Assert.Equal((0x3A39CE37u, 0x3AC372E6u), (state[786], state[1041]));

        byte[] bytes = new byte[state.Length * sizeof(uint)];
        for (int i = 0; i < state.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(i * sizeof(uint)), state[i]);
        }

        Assert.Equal(
            "b5643208907b11b20e499a42187dc921f9579d28dadfccbe69a5ce232a55952f",
            Convert.ToHexStringLower(SHA256.HashData(bytes))
        );
    }

    [Fact(Timeout = 30_000)]
    public async Task The_key_opens_a_file_that_ssh_keygen_encrypted()
    {
        const string passphrase = "correct horse battery staple";
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-kdf-");
        try
        {
            string path = Path.Combine(folder.FullName, "id_ed25519");
            await RunSshKeygenAsync("-q", "-t", "ed25519", "-a", "2", "-C", "a test key", "-N", passphrase, "-f", path);
            string file = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            AssertOpens(file, Encoding.UTF8.GetBytes(passphrase));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // OpenSSH's PROTOCOL.key: the magic, the cipher, the key derivation with its salt and rounds, the number of keys, the
    // public key, and the private section that the derived key and counter encrypt.
    private static void AssertOpens(string file, byte[] passphrase)
    {
        ReadOnlySpan<byte> rest = Convert.FromBase64String(file[PemEncoding.Find(file).Base64Data]);
        ReadOnlySpan<byte> magic = "openssh-key-v1\0"u8;
        Assert.Equal(magic, rest[..magic.Length]);
        rest = rest[magic.Length..];
        Assert.Equal("aes256-ctr"u8, NextString(ref rest));
        Assert.Equal("bcrypt"u8, NextString(ref rest));
        ReadOnlySpan<byte> options = NextString(ref rest);
        ReadOnlySpan<byte> salt = NextString(ref options);
        int rounds = BinaryPrimitives.ReadInt32BigEndian(options);
        Assert.Equal(2, rounds);
        Assert.Equal(1, BinaryPrimitives.ReadInt32BigEndian(rest));
        rest = rest[4..];
        ReadOnlySpan<byte> publicKey = NextString(ref rest);
        ReadOnlySpan<byte> encrypted = NextString(ref rest);

        byte[] keyAndCounter = new byte[48];
        BcryptPbkdf.Derive(passphrase, salt, rounds, keyAndCounter, TestContext.Current.CancellationToken);
        ReadOnlySpan<byte> opened = InCounterMode(keyAndCounter.AsSpan(0, 32), keyAndCounter.AsSpan(32), encrypted);

        // Two equal check numbers come first, then the fields of the private key, which begin as the public key does.
        Assert.Equal(opened[..4], opened[4..8]);
        Assert.Equal(publicKey, opened.Slice(8, publicKey.Length));
    }

    private static ReadOnlySpan<byte> NextString(ref ReadOnlySpan<byte> rest)
    {
        int length = BinaryPrimitives.ReadInt32BigEndian(rest);
        ReadOnlySpan<byte> value = rest.Slice(4, length);
        rest = rest[(4 + length)..];
        return value;
    }

    private static byte[] InCounterMode(ReadOnlySpan<byte> key, ReadOnlySpan<byte> counter, ReadOnlySpan<byte> data)
    {
        using Aes aes = Aes.Create();
        aes.SetKey(key);
        byte[] blocks = new byte[data.Length];
        UInt128 block = BinaryPrimitives.ReadUInt128BigEndian(counter);
        for (int at = 0; at < blocks.Length; at += 16)
        {
            BinaryPrimitives.WriteUInt128BigEndian(blocks.AsSpan(at), block++);
        }

        byte[] result = aes.EncryptEcb(blocks, PaddingMode.None);
        for (int i = 0; i < result.Length; i++)
        {
            result[i] ^= data[i];
        }

        return result;
    }

    private static async Task RunSshKeygenAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("ssh-keygen", arguments)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process? process = TryStart(start);
        Assert.SkipUnless(process is not null, "ssh-keygen is not on the PATH.");

        CancellationToken cancellation = TestContext.Current.CancellationToken;
        try
        {
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync(cancellation);
            string error = await process.StandardError.ReadToEndAsync(cancellation);
            await process.WaitForExitAsync(cancellation);
            Assert.True(process.ExitCode == 0, $"ssh-keygen ended with {process.ExitCode}: {await output}{error}");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    private static Process? TryStart(ProcessStartInfo start)
    {
        try
        {
            return Process.Start(start);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private static void AssertCancelled(CancellationTokenSource source, int rounds)
    {
        byte[] untouched = new byte[48];
        Array.Fill(untouched, (byte)0xA5);
        byte[] key = [.. untouched];
        OperationCanceledException cancelled = Assert.Throws<OperationCanceledException>(() =>
            BcryptPbkdf.Derive("password"u8, "salt"u8, rounds, key, source.Token)
        );
        Assert.Equal(source.Token, cancelled.CancellationToken);
        Assert.Equal(untouched, key);
    }
}
