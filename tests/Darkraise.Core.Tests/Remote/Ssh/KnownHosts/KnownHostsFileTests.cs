using System.Net;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Testing;
using static Darkraise.Tests.Remote.Ssh.KnownHosts.KnownHostsKeys;

namespace Darkraise.Tests.Remote.Ssh.KnownHosts;

// What a file says about a host. The format is that of sshd(8), "SSH_KNOWN_HOSTS FILE FORMAT".
public sealed class KnownHostsFileTests : IDisposable
{
    private const string Host = "host.example.org";

    private readonly KnownHostsFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_line_is_a_hosts_own_when_its_list_covers_the_name()
    {
        (string Hosts, string Host, int Port, bool IsOwn)[] rows =
        [
            (Host, Host, 22, true),
            (Host, "other.example.org", 22, false),
            (Host, "a.host.example.org", 22, false),
            ("HOST.Example.org", Host, 22, true),
            (Host, "HOST.Example.org", 22, true),
            ("a.example.org,host.example.org,192.0.2.1", Host, 22, true),
            ("a.example.org,host.example.org,192.0.2.1", "192.0.2.1", 22, true),
            (",,host.example.org,", Host, 22, true),
            // A port that is not 22 is a part of the name.
            (Host, Host, 2222, false),
            ("[host.example.org]:2222", Host, 2222, true),
            ("[HOST.example.org]:2222", Host, 2222, true),
            ("[host.example.org]:2222", Host, 22, false),
            ("[host.example.org]:2222", Host, 2223, false),
            ("[host.example.org]:22", Host, 22, false),
            // Wildcards.
            ("*", Host, 22, true),
            ("*", Host, 2222, true),
            ("*.example.org", Host, 22, true),
            ("*.EXAMPLE.org", Host, 22, true),
            ("*.example.org", "a.b.example.org", 22, true),
            ("*.example.org", "example.org", 22, false),
            ("*.example.org", Host, 2222, false),
            ("[*.example.org]:2222", Host, 2222, true),
            ("[*.example.org]:22??", Host, 2222, true),
            ("hos?.example.org", Host, 22, true),
            ("hos?.example.org", "hos.example.org", 22, false),
            ("host?.example.org", Host, 22, false),
            // A negated pattern that matches decides, wherever it stands.
            ("*.example.org,!host.example.org", Host, 22, false),
            ("!host.example.org,*.example.org", Host, 22, false),
            ("*.example.org,!HOST.example.org", Host, 22, false),
            ("*.example.org,!h*", Host, 22, false),
            ("host.example.org,!host.example.org", Host, 22, false),
            ("*.example.org,!host.example.org", "other.example.org", 22, true),
            ("*,!host.example.org", Host, 2222, true),
            ("!other.example.org", Host, 22, false),
            ("*.example.org,!", Host, 22, true),
            ("*.example.org,!!host.example.org", Host, 22, true),
            // An address is looked up as it is written shortest.
            ("192.0.2.1", "192.0.2.1", 22, true),
            ("2001:db8::1", "2001:DB8:0:0::1", 22, true),
            ("2001:DB8::1", "2001:db8::1", 22, true),
            ("2001:db8::1", "[2001:db8::1]", 22, true),
            ("[2001:db8::1]:2222", "2001:db8::1", 2222, true),
            ("[2001:db8::1]:2222", "[2001:db8:0::1]", 2222, true),
            ("2001:db8::1", "2001:db8::1", 2222, false),
            // The zone of an address is a part of it, by the name it was given and not by the number that name has today.
            ("fe80::1%eth0", "fe80::1%eth0", 22, true),
            ("[fe80::1%eth0]:2222", "[FE80:0::1%ETH0]", 2222, true),
            ("fe80::1%no-such-interface", "fe80::1", 22, false),
            ("fe80::1", "fe80::1%no-such-interface", 22, false),
            ("fe80::1%7", "fe80::1%7", 22, true),
            ("fe80::1%7", "fe80::1%8", 22, false),
            // A hashed name is the only one in its list.
            (HashedHost, Host, 22, true),
            (HashedHost, "HOST.example.ORG", 22, true),
            (HashedHost, "other.example.org", 22, false),
            (HashedHost, Host, 2222, false),
            (HashedHostOn2222, Host, 2222, true),
            (HashedHostOn2222, Host, 22, false),
            ("|1|AAECAwQFBgcICQoLDA0ODxAREhM=|iZxN572sIIZjEzKLS6Xy7UOFRYQ=", "2001:DB8:0:0::1", 22, true),
            (HashedHost + ",host.example.org", Host, 22, false),
            ("*," + HashedHost, Host, 22, true),
            (HashedHost.Replace("|1|", "|2|", StringComparison.Ordinal), Host, 22, false),
            // The right hash under a salt of 19 bytes.
            ("|1|AAECAwQFBgcICQoLDA0ODxAREg==|oZb1eXg6DD0iRZHttvrIuH3iuXE=", Host, 22, false),
            ("|1|AAECAwQFBgcICQoLDA0ODxAREhM=", Host, 22, false),
            ("|1|", Host, 22, false),
            ("|", Host, 22, false),
            // Beyond US-ASCII the bytes have to be the same.
            (Utf8("b\u00FCcher.example"), "b\u00FCcher.example", 22, true),
            (Utf8("b\u00DCcher.example"), "b\u00FCcher.example", 22, false),
            ("|1|AAECAwQFBgcICQoLDA0ODxAREhM=|8+dQKc/HgKbOBuI9kLlgJofSQM0=", "B\u00FCcher.example", 22, true),
        ];

        List<string> wrong = [];
        foreach ((string hosts, string host, int port, bool isOwn) in rows)
        {
            KnownHostsFile file = _folder.Write($"{hosts} {Old}\n");
            IReadOnlyList<SshPublicKey> keys = await file.GetKeysAsync(new RemoteEndpoint(host, port), Token);
            if (keys.Count != (isOwn ? 1 : 0))
            {
                wrong.Add($"{hosts} for {host}, port {port}: {keys.Count} keys");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // A person types an address bare and a Uri has it in brackets. Neither may make a known host a new one.
    [Theory]
    [InlineData(22, false)]
    [InlineData(22, true)]
    [InlineData(2222, false)]
    [InlineData(2222, true)]
    public async Task An_address_in_brackets_is_the_same_host_as_one_without(int port, bool hashHost)
    {
        foreach ((string stored, string asked) in new[] { ("::1", "[::1]"), ("[::1]", "::1") })
        {
            KnownHostsFile file = _folder.Write("");
            await file.AddAsync(new RemoteEndpoint(stored, port), Key(Old), hashHost, Token);

            Assert.Equal([Key(Old)], await file.GetKeysAsync(new RemoteEndpoint(asked, port), Token));
            Assert.Equal(new RemoteEndpoint(stored, port), new RemoteEndpoint(asked, port));
            if (!hashHost)
            {
                Assert.Equal((port == 22 ? "::1" : "[::1]:2222") + $" {Old}\n", _folder.Read());
            }
        }

        foreach (string refused in new[] { "[::1", "::1]", "[[::1]]", "[name]" })
        {
            Assert.Throws<ArgumentException>(() => new RemoteEndpoint(refused, port));
        }
    }

    // What the inet_ntop of Windows and that of glibc write for them.
    [Theory]
    [InlineData("192.0.2.1", "192.0.2.1", "192.0.2.1")]
    [InlineData("2001:DB8:0:0::1", "2001:db8::1", "2001:db8::1")]
    [InlineData("::1", "::1", "::1")]
    [InlineData("::c000:201", "::192.0.2.1", "::192.0.2.1")]
    [InlineData("::ffff:c000:201", "::ffff:192.0.2.1", "::ffff:192.0.2.1")]
    [InlineData("::ffff:0:c000:201", "::ffff:0:192.0.2.1", "::ffff:0:c000:201")]
    [InlineData("fe80::5efe:192.0.2.1", "fe80::5efe:192.0.2.1", "fe80::5efe:c000:201")]
    [InlineData("2001:db8:1:2:0:5efe:a01:203", "2001:db8:1:2:0:5efe:10.1.2.3", "2001:db8:1:2:0:5efe:a01:203")]
    [InlineData("64:ff9b::192.0.2.1", "64:ff9b::c000:201", "64:ff9b::c000:201")]
    public void An_address_is_written_as_the_system_writes_it(string address, string onWindows, string elsewhere)
    {
        Assert.Equal(onWindows, KnownHostsFileName.TextOf(IPAddress.Parse(address), isWindows: true));
        Assert.Equal(elsewhere, KnownHostsFileName.TextOf(IPAddress.Parse(address), isWindows: false));
    }

    [Fact]
    public async Task Blanks_and_the_comment_are_no_part_of_the_fields()
    {
        string[] lines =
        [
            $"{Host} {Old}",
            $"{Host} {Old}\r\n",
            $"{Host} {Old} a comment, of any kind\n",
            $"  \t{Host}\t \t{Old.Replace(" ", "\t  ", StringComparison.Ordinal)}\t\n",
        ];
        foreach (string line in lines)
        {
            Assert.Equal([Key(Old)], await _folder.Write(line).GetKeysAsync(new RemoteEndpoint(Host, 22), Token));
        }
    }

    [Fact]
    public async Task A_line_that_cannot_be_read_never_matches()
    {
        string blob = Old["ssh-ed25519 ".Length..];
        string[] lines =
        [
            "",
            " \t",
            $"#{Host} {Old}",
            $" # {Host} {Old}",
            Host,
            $"{Host} ssh-ed25519",
            $"{Host} {blob}",
            $"{Host} ssh-ed25519 !!!!",
            $"{Host} {Old[..^1]}",
            $"{Host} {Old[..^4]}",
            // The type in the text is not the one in the blob.
            $"{Host} ssh-rsa {blob}",
            $"{Host} ssh-ed25519@openssh.com {blob}",
            // Markers: an authority's, one nobody knows, one in capitals, two at once.
            $"@cert-authority {Host} {Old}",
            $"@other {Host} {Old}",
            $"@REVOKED {Host} {Old}",
            $"@revoked @cert-authority {Host} {Old}",
            $"@cert-authority @revoked {Host} {Old}",
            $"@revoked {Host}",
        ];

        List<string> wrong = [];
        var host = new RemoteEndpoint(Host, 22);
        foreach (string line in lines)
        {
            KnownHostsFile file = _folder.Write(line + "\n");
            HostKeyStatus status = await file.LookupAsync(host, Key(Old), Token);
            if (status != HostKeyStatus.Unknown || (await file.GetKeysAsync(host, Token)).Count != 0)
            {
                wrong.Add($"{line}: {status}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task The_status_of_a_key_is_what_all_lines_say_about_it()
    {
        // The key that is looked up is always Old.
        (string Content, int Port, HostKeyStatus Status)[] rows =
        [
            ("", 22, HostKeyStatus.Unknown),
            ($"other.example.org {Old}", 22, HostKeyStatus.Unknown),
            ($"{Host} {Old}", 22, HostKeyStatus.Trusted),
            ($"{Host} {New}\n{Host} {Rsa}\n*.example.org {Old}", 22, HostKeyStatus.Trusted),
            ($"{Host} {New}", 22, HostKeyStatus.Changed),
            // The host was asked for the types that are known, so the type of the key makes no difference.
            ($"{Host} {Rsa}", 22, HostKeyStatus.Changed),
            ($"{Host} {Dss}", 22, HostKeyStatus.Changed),
            // A revocation counts wherever it stands, before or behind a line that trusts the key.
            ($"@revoked {Host} {Old}", 22, HostKeyStatus.Revoked),
            ($"{Host} {Old}\n@revoked {Host} {Old}", 22, HostKeyStatus.Revoked),
            ($"@revoked\t*\t{Old}\n{Host} {Old}", 22, HostKeyStatus.Revoked),
            ($"{Host} {New}\n@revoked {Host} {Old}", 22, HostKeyStatus.Revoked),
            // A '#' behind the marker makes no comment of the line.
            ($"@revoked #a,{Host} {Old}", 22, HostKeyStatus.Revoked),
            ($"{Host} {Old}\n@revoked #a,{Host} {Old}", 22, HostKeyStatus.Revoked),
            ($"#@revoked {Host} {Old}", 22, HostKeyStatus.Unknown),
            ($"#a,{Host} {Old}", 22, HostKeyStatus.Unknown),
            // It is about its hosts and its key alone.
            ($"{Host} {Old}\n@revoked {Host} {New}", 22, HostKeyStatus.Trusted),
            ($"{Host} {Old}\n@revoked other.example.org {Old}", 22, HostKeyStatus.Trusted),
            ($"@revoked *,!{Host} {Old}", 22, HostKeyStatus.Unknown),
            ($"@revoked {Host} {New}", 22, HostKeyStatus.Unknown),
            // Without a port it counts on every port, with one on that port.
            ($"[{Host}]:2222 {Old}\n@revoked {Host} {Old}", 2222, HostKeyStatus.Revoked),
            ($"@revoked *.example.org {Old}", 2222, HostKeyStatus.Revoked),
            ($"@revoked {HashedHost} {Old}", 2222, HostKeyStatus.Revoked),
            ($"@revoked [{Host}]:2222 {Old}", 2222, HostKeyStatus.Revoked),
            ($"@revoked [{Host}]:2222 {Old}", 22, HostKeyStatus.Unknown),
            ($"{Host} {Old}", 2222, HostKeyStatus.Unknown),
            // An authority vouches for certificates, not for the key it is asked about.
            ($"@cert-authority * {Old}", 22, HostKeyStatus.Unknown),
            ($"@cert-authority * {Old}\n{Host} {New}", 22, HostKeyStatus.Changed),
        ];

        List<string> wrong = [];
        foreach ((string content, int port, HostKeyStatus expected) in rows)
        {
            HostKeyStatus status = await _folder.Write(content).LookupAsync(new RemoteEndpoint(Host, port), Key(Old), Token);
            if (status != expected)
            {
                wrong.Add($"{content}, port {port}: {status}, not {expected}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task The_keys_of_a_host_come_in_the_order_of_the_file_and_once()
    {
        KnownHostsFile file = _folder.Write(
            $"{Host} {Rsa}\nother.example.org {Third}\n* {Old}\n{HashedHost} {Rsa}\n{Host} {Dss}\n@revoked {Host} {New}\n"
        );

        IReadOnlyList<SshPublicKey> keys = await file.GetKeysAsync(new RemoteEndpoint(Host, 22), Token);

        Assert.Equal([Key(Rsa), Key(Old), Key(Dss)], keys);
        Assert.False(keys[2].IsSupported);
    }

    // Its application is a part of the key, and so is that it is a security key: the plain key with the same numbers is another.
    [Fact]
    public async Task A_host_is_known_by_a_security_key_as_by_any_other()
    {
        foreach (
            SshSignatureAlgorithm algorithm in new[]
            {
                SshSignatureAlgorithm.SecurityKeyEd25519,
                SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
            }
        )
        {
            SshPublicKey key = SoftwareSecurityKey.Create(algorithm).PublicKey;
            SshPublicKey other = SoftwareSecurityKey.Create(algorithm, application: "ssh:other").PublicKey;
            var host = new RemoteEndpoint(Host, 22);
            foreach (bool hashHost in new[] { false, true })
            {
                KnownHostsFile file = _folder.Write($"other.example.org {Old}\n");

                await file.AddAsync(host, key, hashHost, Token);

                string line = _folder.Read().Split('\n')[1];
                Assert.EndsWith($" {key.KeyType} {Convert.ToBase64String(key.Blob.Span)}", line, StringComparison.Ordinal);
                Assert.Equal([key], await file.GetKeysAsync(host, Token));
                Assert.Equal(HostKeyStatus.Trusted, await file.LookupAsync(host, key, Token));
                Assert.Equal(HostKeyStatus.Changed, await file.LookupAsync(host, other, Token));
                Assert.Equal(HostKeyStatus.Changed, await file.LookupAsync(host, PlainKeyOf(key), Token));

                var verifier = new KnownHostsVerifier(file) { ReadOnlyFiles = [] };
                Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(new HostKeyContext(host, key), Token));
                Assert.Equal([key.KeyType], await verifier.GetKnownKeyTypesAsync(host, Token));

                // The other one takes its place, because it is of the same type.
                await file.AddAsync(host, other, hashHost, Token);
                Assert.Equal([other], await file.GetKeysAsync(host, Token));
            }

            KnownHostsFile revokes = _folder.Write($"{Host} {key}\n@revoked * {key}\n");
            Assert.Equal(HostKeyStatus.Revoked, await revokes.LookupAsync(host, key, Token));
        }

        // The type without its "sk-", the fields that the plain type has too, and no application.
        static SshPublicKey PlainKeyOf(SshPublicKey key)
        {
            var reader = new WireReader(key.Blob.Span, "The security key");
            string type = reader.ReadText();
            using var plain = new WireBuffer();
            plain.WriteText(type["sk-".Length..^"@openssh.com".Length]);
            for (int fields = type.StartsWith("sk-ecdsa", StringComparison.Ordinal) ? 2 : 1; fields > 0; fields--)
            {
                plain.WriteString(reader.ReadString());
            }

            return SshPublicKey.FromBlob(plain.Span);
        }
    }

    // Behind the line that decides, in a comment and at the end of the file: a file is read whole, or it is not read.
    [Fact]
    public async Task A_line_past_the_limit_fails_whatever_the_line_holds()
    {
        const int limit = 200;
        var limits = new RemoteLimits { MaxKnownHostsLineLength = limit };
        var host = new RemoteEndpoint(Host, 22);
        string longest = "#" + new string('x', limit - 1);

        foreach (string end in new[] { "", "\n", "\r\n" })
        {
            KnownHostsFile file = _folder.Write($"{Host} {Old}\n{longest}{end}", limits);
            Assert.Equal(HostKeyStatus.Trusted, await file.LookupAsync(host, Key(Old), Token));

            file = _folder.Write($"{Host} {Old}\n{longest}x{end}", limits);
            string content = _folder.Read();
            Func<Task>[] calls =
            [
                () => file.LookupAsync(host, Key(Old), Token),
                () => file.GetKeysAsync(host, Token),
                () => file.AddAsync(host, Key(New), hashHost: false, Token),
                () => file.RemoveAsync(host, Token),
            ];
            foreach (Func<Task> call in calls)
            {
                RemoteException error = await Assert.ThrowsAsync<RemoteException>(call);
                Assert.False(error.IsTransient);
                Assert.Equal($"MaxKnownHostsLineLength is 200; line 2 of {file.Path} is longer.", error.Message);
            }

            Assert.Equal(content, _folder.Read());
        }
    }

    [Fact]
    public async Task A_file_past_the_limit_fails()
    {
        string content = $"{Host} {Old}\n";
        var host = new RemoteEndpoint(Host, 22);

        KnownHostsFile file = _folder.Write(content, new RemoteLimits { MaxKnownHostsFileLength = content.Length });
        Assert.Equal(HostKeyStatus.Trusted, await file.LookupAsync(host, Key(Old), Token));

        file = _folder.Write(content, new RemoteLimits { MaxKnownHostsFileLength = content.Length - 1 });
        RemoteException error = await Assert.ThrowsAsync<RemoteException>(() => file.LookupAsync(host, Key(Old), Token));
        Assert.False(error.IsTransient);
        Assert.StartsWith("MaxKnownHostsFileLength is ", error.Message, StringComparison.Ordinal);
        Assert.Contains(file.Path, error.Message, StringComparison.Ordinal);
    }

    // What tells no length, a pipe say, is read until it has passed the limit, and no buffer runs ahead of what was read.
    [Fact]
    public async Task A_stream_without_an_end_is_read_to_the_limit()
    {
        const int limit = 64 * 1024;
        var file = new KnownHostsFile(_folder.FilePath, new RemoteLimits { MaxKnownHostsFileLength = limit });
        using var endless = new Endless();
        List<long> requested = [];
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            RemoteException error = await Assert.ThrowsAsync<RemoteException>(() =>
                KnownHostsFileStorage.ReadAsync(endless, file, Token)
            );
            Assert.StartsWith("MaxKnownHostsFileLength is 65536;", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Assert.InRange(endless.Given, limit, 2 * limit);
        Assert.NotEmpty(requested);
        Assert.True(requested.Max() <= 2 * limit, $"a request for {requested.Max()} bytes");
    }

    // The length a file states is held against the limit before a buffer is made for it.
    [Fact]
    public async Task A_file_that_states_a_length_past_the_limit_is_not_read()
    {
        var file = new KnownHostsFile(_folder.FilePath);
        List<long> requested = [];
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            foreach (long length in new[] { RemoteLimits.Default.MaxKnownHostsFileLength + 1L, 1L << 32, long.MaxValue })
            {
                using var endless = new Endless(length);
                RemoteException error = await Assert.ThrowsAsync<RemoteException>(() =>
                    KnownHostsFileStorage.ReadAsync(endless, file, Token)
                );
                Assert.StartsWith("MaxKnownHostsFileLength is 67108864;", error.Message, StringComparison.Ordinal);
                Assert.Equal(0, endless.Given);
            }
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Assert.Empty(requested);
    }

    // What was read of it so far may lack the line that decides.
    [Fact]
    public async Task A_file_that_breaks_off_fails_as_it_did()
    {
        var failure = new IOException("The disk is gone.");
        using var broken = new Broken(Encoding.Latin1.GetBytes($"{Host} {Old}\n"), failure);

        Assert.Same(
            failure,
            await Record.ExceptionAsync(() =>
                KnownHostsFileStorage.ReadAsync(broken, new KnownHostsFile(_folder.FilePath), Token)
            )
        );
    }

    [Fact]
    public async Task A_file_that_comes_byte_by_byte_reads_the_same()
    {
        string content = $"# mine\r\n{Host} {Old}\n@revoked * {New}\n{HashedHost} {Rsa}";
        KnownHostsFile file = _folder.Write(content);
        var host = new RemoteEndpoint(Host, 22);

        using var trickle = new Trickle(Encoding.Latin1.GetBytes(content));
        using WireBuffer read = await KnownHostsFileStorage.ReadAsync(trickle, file, Token);
        Assert.Equal(content, Encoding.Latin1.GetString(read.Span));

        var finding = new KnownHostsFileFinding(host, Key(New));
        finding.Read(read.Span, file, Token);
        Assert.Equal(await file.GetKeysAsync(host, Token), finding.Keys);
        Assert.Equal(await file.LookupAsync(host, Key(New), Token), finding.Status);
        Assert.Equal($"{file.Path}:3", finding.RevokedAt);
    }

    [Fact]
    public async Task A_file_that_does_not_exist_holds_nothing_and_is_not_made()
    {
        var host = new RemoteEndpoint(Host, 22);
        foreach (string path in new[] { _folder.FilePath, Path.Combine(_folder.PathOf("missing"), "known_hosts") })
        {
            var file = new KnownHostsFile(path);
            Assert.Equal(HostKeyStatus.Unknown, await file.LookupAsync(host, Key(Old), Token));
            Assert.Empty(await file.GetKeysAsync(host, Token));
            Assert.Equal(0, await file.RemoveAsync(host, Token));
        }

        Assert.Empty(_folder.Names);
    }

    // A directory in the file's place is there and cannot be read, for an administrator too.
    [Fact]
    public async Task A_file_that_cannot_be_read_is_not_taken_for_an_empty_one()
    {
        Directory.CreateDirectory(_folder.FilePath);
        var file = new KnownHostsFile(_folder.FilePath);
        var host = new RemoteEndpoint(Host, 22);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => file.LookupAsync(host, Key(Old), Token));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => file.GetKeysAsync(host, Token));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => file.AddAsync(host, Key(Old), hashHost: false, Token));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => file.RemoveAsync(host, Token));
        Assert.Equal(["known_hosts"], _folder.Names);
    }

    [Fact]
    public async Task A_cancelled_call_reads_and_writes_nothing()
    {
        string content = $"{Host} {Old}\n";
        KnownHostsFile file = _folder.Write(content);
        var host = new RemoteEndpoint(Host, 22);
        var cancelled = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => file.LookupAsync(host, Key(Old), cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => file.GetKeysAsync(host, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => file.AddAsync(host, Key(New), hashHost: false, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => file.RemoveAsync(host, cancelled));
        Assert.Equal(content, _folder.Read());
        Assert.Equal(["known_hosts"], _folder.Names);
    }

    [Fact]
    public async Task Missing_arguments_are_named()
    {
        var file = new KnownHostsFile(_folder.FilePath);
        var host = new RemoteEndpoint(Host, 22);

        Assert.Equal("path", Assert.Throws<ArgumentNullException>(() => new KnownHostsFile(null!)).ParamName);
        Assert.Equal("path", Assert.Throws<ArgumentException>(() => new KnownHostsFile("")).ParamName);
        (string Name, Func<Task> Call)[] calls =
        [
            ("endpoint", () => file.LookupAsync(null!, Key(Old), Token)),
            ("key", () => file.LookupAsync(host, null!, Token)),
            ("endpoint", () => file.GetKeysAsync(null!, Token)),
            ("endpoint", () => file.AddAsync(null!, Key(Old), hashHost: false, Token)),
            ("key", () => file.AddAsync(host, null!, hashHost: false, Token)),
            ("endpoint", () => file.RemoveAsync(null!, Token)),
        ];
        foreach ((string name, Func<Task> call) in calls)
        {
            Assert.Equal(name, (await Assert.ThrowsAsync<ArgumentNullException>(call)).ParamName);
        }
    }

    [Fact]
    public void The_default_file_is_in_the_home_directory_or_nowhere()
    {
        string file = Path.Combine(".ssh", "known_hosts");
        Assert.True(Path.IsPathFullyQualified(KnownHostsFile.DefaultPath), KnownHostsFile.DefaultPath);
        Assert.EndsWith(file, KnownHostsFile.DefaultPath, StringComparison.Ordinal);

        string home = _folder.PathOf("home");
        Assert.Equal(Path.Combine(home, file), KnownHostsFile.PathIn(home));
        foreach (string nowhere in new[] { "", "home", Path.Combine(".", "home") })
        {
            Assert.Throws<InvalidOperationException>(() => KnownHostsFile.PathIn(nowhere));
        }
    }

    [Fact]
    public void A_path_is_absolute_from_the_start() =>
        Assert.Equal(Path.GetFullPath("known_hosts"), new KnownHostsFile("known_hosts").Path);

    // One character for each byte that the text has in UTF-8.
    private static string Utf8(string text) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text));

    private sealed class Trickle(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..1], cancellationToken);
    }

    // Ends in a failure where another stream ends.
    private sealed class Broken(byte[] content, Exception failure) : MemoryStream(content)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            await base.ReadAsync(buffer, cancellationToken) is > 0 and int read ? read : throw failure;
    }

    private sealed class Endless(long? length = null) : MemoryStream
    {
        public long Given { get; private set; }

        public override bool CanSeek => length is not null;

        public override long Length => length ?? throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            buffer.Span.Fill((byte)'\n');
            Given += buffer.Length;
            return ValueTask.FromResult(buffer.Length);
        }
    }
}
