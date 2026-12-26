using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// The certificate that comes with a key file: the one in the file beside it, and the one that a PuTTY file stores. Whatever is
// wrong with it, the key loads, for a stale certificate must not lock anybody out who has a good key.
public sealed class CertificateFileTests : IDisposable
{
    private static readonly SshPublicKey UserKey = PeerKeys.Ed25519User.PublicKey;
    private static readonly SshPrivateKey Authority = PeerKeys.Ed25519Host;

    // A seed that belongs to nobody, and the key it makes.
    private static ReadOnlySpan<byte> PuttySeed => "the seed of a key in a PPK file."u8;

    private static SshPublicKey PuttyKey { get; } = SshPrivateKeyEd25519.Create(PuttySeed).PublicKey;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-certificates-");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string KeyPath => Path.Combine(_folder.FullName, "id_test");

    private string CertificatePath => KeyPath + "-cert.pub";

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task The_certificate_beside_a_key_comes_with_it()
    {
        // Its time is over. That is the server's to judge, whose clock counts.
        var builder = new CertificateBuilder(UserKey, Authority) { KeyId = "the user", ValidBefore = 1 };
        File.WriteAllText(CertificatePath, builder.Line("a comment") + "\r\n");

        SshPrivateKey key = await LoadAsync();
        SshCertificate certificate = Assert.Single(key.Certificates);
        Assert.Null(key.CertificateFailure);
        Assert.Equal("the user", certificate.KeyId);
        Assert.Equal(UserKey, certificate.Key);
        Assert.Equal(UserKey, key.PublicKey);

        key.Dispose();
        Assert.Same(certificate, Assert.Single(key.Certificates));
    }

    [Fact]
    public async Task A_key_without_a_certificate_beside_it_has_none_and_no_failure()
    {
        using SshPrivateKey loaded = await LoadAsync();
        Assert.Empty(loaded.Certificates);
        Assert.Null(loaded.CertificateFailure);

        // Bytes are in no folder, so nothing is beside them.
        File.WriteAllText(CertificatePath, new CertificateBuilder(UserKey, Authority).Line());
        using SshPrivateKey parsed = SshPrivateKey.Parse(OpenSshKeyFileTests.Bytes(PeerKeys.Ed25519UserFile));
        Assert.Empty(parsed.Certificates);
        Assert.Null(parsed.CertificateFailure);
    }

    [Fact]
    public async Task A_certificate_that_does_not_count_is_left_out_with_the_reason()
    {
        string good = new CertificateBuilder(UserKey, Authority).Line();
        string ofHost = new CertificateBuilder(UserKey, Authority) { Role = 2 }.Line();
        string ofOther = new CertificateBuilder(PeerKeys.RsaUser.PublicKey, Authority).Line();
        string[] words = good.Split(' ');
        (string Name, string Text, SshKeyError Reason, string Says)[] rows =
        [
            ("a host's", ofHost, SshKeyError.Malformed, "host"),
            ("one over another key", ofOther, SshKeyError.Malformed, "another key"),
            ("an empty file", "", SshKeyError.Malformed, ""),
            ("a file cut short", good[..^40], SshKeyError.Malformed, ""),
            ("one with a changed character", $"{words[0]} {words[1][..200]}~{words[1][201..]}", SshKeyError.Malformed, ""),
            ("the plain key", UserKey.ToString(), SshKeyError.Unsupported, "ssh-ed25519"),
            ("a file that is too long", good + new string('\n', 4_096), SshKeyError.TooLarge, "MaxKeyFileLength"),
        ];

        var limits = new RemoteLimits { MaxKeyFileLength = 4_096 };
        List<string> wrong = [];
        foreach ((string name, string text, SshKeyError reason, string says) in rows)
        {
            File.WriteAllText(CertificatePath, text);
            using SshPrivateKey key = await LoadAsync(limits);
            if (
                key.Certificates.Count != 0
                || key.CertificateFailure is not SshKeyException failure
                || failure.Reason != reason
                || !failure.Message.Contains(says, StringComparison.Ordinal)
            )
            {
                wrong.Add($"{name}: {key.Certificates.Count} certificates, {key.CertificateFailure?.ToString() ?? "no failure"}");
            }

            // The key is as good as without it.
            Assert.True(
                UserKey.Verify(SshSignatureAlgorithm.Ed25519, "x"u8, key.Sign(SshSignatureAlgorithm.Ed25519, "x"u8)),
                name
            );
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_certificate_with_more_entries_than_the_limit_is_left_out()
    {
        var builder = new CertificateBuilder(UserKey, Authority) { Principals = ["a", "b", "c"] };
        File.WriteAllText(CertificatePath, builder.Line());
        using SshPrivateKey key = await LoadAsync(new RemoteLimits { MaxCertificateEntries = 2 });
        Assert.Equal(UserKey, key.PublicKey);
        Assert.Empty(key.Certificates);
        SshKeyException failure = Assert.IsType<SshKeyException>(key.CertificateFailure);
        Assert.Equal(SshKeyError.TooLarge, failure.Reason);
        Assert.Contains(nameof(RemoteLimits.MaxCertificateEntries), failure.Message, StringComparison.Ordinal);

        using SshPrivateKey within = await LoadAsync(new RemoteLimits { MaxCertificateEntries = 3 });
        Assert.Equal(["a", "b", "c"], Assert.Single(within.Certificates).Principals);
    }

    // Only the server judges a user's certificate, and it may know the authority that this module does not.
    [Fact]
    public async Task A_certificate_that_cannot_be_verified_here_comes_with_its_key()
    {
        foreach (CertificateBuilder builder in Unverified(UserKey))
        {
            File.WriteAllText(CertificatePath, builder.Line());
            using SshPrivateKey key = await LoadAsync();
            Assert.Null(key.CertificateFailure);
            SshCertificate certificate = Assert.Single(key.Certificates);
            Assert.Equal((builder.KeyId, false), (certificate.KeyId, certificate.IsSignatureVerified));
        }

        foreach (CertificateBuilder builder in Unverified(PuttyKey))
        {
            byte[] file = PuttyFile("ssh-ed25519-cert-v01@openssh.com", builder.Blob());
            using SshPrivateKey key = SshPrivateKey.Parse(file);
            Assert.Null(key.CertificateFailure);
            SshCertificate certificate = Assert.Single(key.Certificates);
            Assert.Equal((builder.KeyId, false), (certificate.KeyId, certificate.IsSignatureVerified));
        }
    }

    [Theory]
    [InlineData(PemKeyFileTests.P256Sec1, OpenSshKeyFileTests.P256Public)]
    [InlineData(PemKeyFileTests.P256Sec1Locked, OpenSshKeyFileTests.P256Public)]
    [InlineData(PemKeyFileTests.RsaPkcs1, OpenSshKeyFileTests.Rsa1024Public)]
    [InlineData(PemKeyFileTests.Ed25519Pkcs8, OpenSshKeyFileTests.Ed25519Public)]
    [InlineData(PemKeyFileTests.Ed25519Pkcs8Locked, OpenSshKeyFileTests.Ed25519Public)]
    public async Task The_certificate_beside_a_PEM_or_PKCS8_file_comes_with_its_key(string file, string publicLine)
    {
        SshPublicKey certified = SshPublicKey.Parse(publicLine);
        File.WriteAllText(KeyPath, file);
        File.WriteAllText(CertificatePath, new CertificateBuilder(certified, Authority) { KeyId = "beside" }.Line());
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(
            KeyPath,
            (_, _) => ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase)),
            cancellationToken: Token
        );
        Assert.Equal(certified, key.PublicKey);
        Assert.Equal("beside", Assert.Single(key.Certificates).KeyId);
        Assert.Null(key.CertificateFailure);
    }

    [Fact]
    public async Task What_the_file_system_says_of_the_certificate_is_kept()
    {
        Directory.CreateDirectory(CertificatePath);
        using SshPrivateKey key = await LoadAsync();
        Assert.Empty(key.Certificates);
        Assert.IsType<UnauthorizedAccessException>(key.CertificateFailure);
        Assert.Equal(UserKey, key.PublicKey);
    }

    // The passphrase is asked for the key. The certificate stands in the clear.
    [Fact]
    public async Task A_key_that_is_encrypted_has_its_certificate_too()
    {
        SshPublicKey encrypted = SshPublicKey.Parse(OpenSshKeyFileTests.Ed25519Public);
        File.WriteAllText(KeyPath, OpenSshKeyFileTests.Aes256Ctr);
        File.WriteAllText(CertificatePath, new CertificateBuilder(encrypted, Authority).Line());
        int asked = 0;
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(
            KeyPath,
            (_, _) =>
            {
                asked++;
                return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase));
            },
            cancellationToken: Token
        );
        Assert.Equal(1, asked);
        Assert.Equal(encrypted, Assert.Single(key.Certificates).Key);
    }

    // A login reads the file without the key, and so does whoever resolves ssh_config.
    [Fact]
    public async Task A_file_is_read_apart_from_a_key()
    {
        File.WriteAllText(CertificatePath, new CertificateBuilder(UserKey, Authority) { Role = 2 }.Line());
        (SshCertificate? certificate, Exception? failure) = await ReadAsync(CertificatePath);
        Assert.Equal(SshCertificateRole.Host, certificate?.Role);
        Assert.Null(failure);

        string missing = Path.Combine(_folder.FullName, "missing");
        Assert.Equal((null, null), await ReadAsync(missing));
        Assert.Equal((null, null), await ReadAsync(Path.Combine(missing, "below")));

        File.WriteAllText(CertificatePath, "no certificate");
        (certificate, failure) = await ReadAsync(CertificatePath);
        Assert.Null(certificate);
        Assert.Equal(SshKeyError.Malformed, Assert.IsType<SshKeyException>(failure).Reason);

        // Whoever gave up waits for no answer, a failure that is about the file included.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SshCertificate.ReadFileAsync(CertificatePath, RemoteLimits.Default, new CancellationToken(canceled: true))
        );
    }

    // Whoever opens a named pipe that nobody writes to waits for ever, and a file on a server that is gone holds up as long. That
    // goes for the key file and for the one beside it, which nobody has named.
    [Theory(Timeout = 60_000)]
    [InlineData("id_test")]
    [InlineData("id_test-cert.pub")]
    public async Task A_cancelled_load_ends_although_a_file_does_not_open(string name)
    {
        CancellationToken token = Token;
        File.WriteAllText(KeyPath, PeerKeys.Ed25519UserFile);
        File.WriteAllText(CertificatePath, new CertificateBuilder(UserKey, Authority).Line());
        var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var abandoned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        List<byte[]> buffers = [];
        SecretBuffer.CreatedInFlowForTests.Value = buffers.Add;
        SshPrivateKey.AbandonedForTests.Value = _ => abandoned.SetResult();
        SshPrivateKey.OpeningForTests.Value = path =>
        {
            if (Path.GetFileName(path) == name)
            {
                opening.SetResult();
                opened.Task.Wait(token);
            }
        };

        using var source = new CancellationTokenSource();
        Task<SshPrivateKey> load = SshPrivateKey.LoadAsync(KeyPath, cancellationToken: source.Token);
        try
        {
            await opening.Task.WaitAsync(token);
            Assert.False(load.IsCompleted);

            await source.CancelAsync();
            OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
            Assert.Equal(source.Token, error.CancellationToken);
        }
        finally
        {
            opened.TrySetResult();
        }

        // The file opens after all. Nothing of it stays behind, nor of a key that was waiting for its certificate.
        await abandoned.Task.WaitAsync(token);
        Assert.NotEmpty(buffers);
        Assert.All(buffers, buffer => Assert.False(buffer.AsSpan().ContainsAnyExcept((byte)0)));
    }

    // PuTTYgen stores a certificate in the place of the public half, which leaves the file no other one.
    [Fact]
    public async Task A_certificate_that_a_PuTTY_file_stores_comes_before_the_one_beside_it()
    {
        byte[] stored = new CertificateBuilder(PuttyKey, Authority) { KeyId = "stored" }.Blob();
        byte[] file = PuttyFile("ssh-ed25519-cert-v01@openssh.com", stored);
        using (SshPrivateKey parsed = SshPrivateKey.Parse(file))
        {
            Assert.Equal(PuttyKey, parsed.PublicKey);
            Assert.Equal("stored", Assert.Single(parsed.Certificates).KeyId);
            Assert.Null(parsed.CertificateFailure);
        }

        Assert.Equal("stored", SshPrivateKey.ReadCertificate(file, RemoteLimits.Default)?.KeyId);
        Assert.Equal(PuttyKey, SshPrivateKey.ReadPublicHalf(file, RemoteLimits.Default));

        File.WriteAllBytes(KeyPath, file);
        File.WriteAllText(CertificatePath, new CertificateBuilder(PuttyKey, Authority) { KeyId = "beside" }.Line());
        using (SshPrivateKey both = await SshPrivateKey.LoadAsync(KeyPath, cancellationToken: Token))
        {
            Assert.Equal(["stored", "beside"], both.Certificates.Select(certificate => certificate.KeyId));
            Assert.Null(both.CertificateFailure);
        }

        // Of the two the first reason is kept, and the one that counts is not lost for it.
        File.WriteAllText(CertificatePath, "no certificate");
        using SshPrivateKey one = await SshPrivateKey.LoadAsync(KeyPath, cancellationToken: Token);
        Assert.Equal("stored", Assert.Single(one.Certificates).KeyId);
        Assert.IsType<SshKeyException>(one.CertificateFailure);
    }

    [Fact]
    public void Only_a_PuTTY_file_stores_a_certificate()
    {
        byte[] plain = PuttyFile("ssh-ed25519", PuttyKey.Blob.ToArray());
        byte[] withCertificate = PuttyFile(
            "ssh-ed25519-cert-v01@openssh.com",
            new CertificateBuilder(PuttyKey, Authority).Blob()
        );
        byte[][] files =
        [
            [],
            plain,
            withCertificate[..200],
            OpenSshKeyFileTests.Bytes(PeerKeys.Ed25519UserFile),
            OpenSshKeyFileTests.Bytes(PemKeyFileTests.Ed25519Pkcs8),
            OpenSshKeyFileTests.Bytes(new CertificateBuilder(PuttyKey, Authority).Line()),
        ];
        foreach (byte[] file in files)
        {
            Assert.Null(SshPrivateKey.ReadCertificate(file, RemoteLimits.Default));
        }

        var tooShort = new RemoteLimits { MaxKeyFileLength = withCertificate.Length - 1 };
        Assert.Null(SshPrivateKey.ReadCertificate(withCertificate, tooShort));
        using SshPrivateKey key = SshPrivateKey.Parse(plain);
        Assert.Empty(key.Certificates);
        Assert.Null(key.CertificateFailure);
    }

    private static byte[] PuttyFile(string algorithm, byte[] publicHalf) =>
        new PuttyKeyFileTests.Parts
        {
            Algorithm = algorithm,
            PublicBlob = publicHalf,
            PrivatePart = KeyWire.Field(PuttySeed),
        }.Write();

    // Certificates over this key whose authority nobody here can check: one signed with SHA-1, the other is of a newer type.
    internal static CertificateBuilder[] Unverified(SshPublicKey key) =>
        [
            new(key, PeerKeys.RsaHost)
            {
                KeyId = "SHA-1",
                Field = (name, value) =>
                    name == "signature" ? [.. KeyWire.Text("ssh-rsa"), .. KeyWire.Field(new byte[256])] : value,
            },
            new(key, Authority)
            {
                KeyId = "a newer type",
                Field = (name, value) => name == "authority key" ? KeyWire.Text("ssh-mldsa44-ed25519") : value,
            },
        ];

    private static Task<(SshCertificate? Certificate, Exception? Failure)> ReadAsync(string path) =>
        SshCertificate.ReadFileAsync(path, RemoteLimits.Default, Token);

    private async Task<SshPrivateKey> LoadAsync(RemoteLimits? limits = null)
    {
        File.WriteAllText(KeyPath, PeerKeys.Ed25519UserFile);
        return await SshPrivateKey.LoadAsync(KeyPath, limits: limits, cancellationToken: Token);
    }
}
