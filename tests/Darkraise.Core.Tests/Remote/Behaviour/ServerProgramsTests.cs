using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// What the tests against OpenSSH's own programs stand on, each thing by itself: that the servers' image has the programs, and that
// they do there what the other tests need of them. The client is the container's own `ssh` wherever a login is needed, so what is
// red here is the image's fault or the program's and not the module's.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class ServerProgramsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task Puttygen_writes_key_files_and_certificates_in_them(string server)
    {
        await using SshConnection connection = await ConnectAsync(server);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);

        string written = await folder.RunAsync(
            """
            ssh-keygen -q -t ed25519 -N '' -f authority
            ssh-keygen -q -t ed25519 -N '' -f key
            ssh-keygen -q -s authority -I putty -n darkraise key.pub
            printf 'a passphrase' > passphrase
            puttygen key -O private -o plain.ppk
            puttygen key -O private --new-passphrase passphrase -o locked.ppk
            puttygen key -O private --ppk-param version=2 -o old.ppk
            puttygen plain.ppk -O private --certificate key-cert.pub -o certified.ppk
            for file in plain locked old certified; do head -2 $file.ppk | tr -d '\r' | paste -sd' '; done
            """
        );

        Assert.Equal(
            [
                "PuTTY-User-Key-File-3: ssh-ed25519 Encryption: none",
                "PuTTY-User-Key-File-3: ssh-ed25519 Encryption: aes256-cbc",
                "PuTTY-User-Key-File-2: ssh-ed25519 Encryption: none",
                "PuTTY-User-Key-File-3: ssh-ed25519-cert-v01@openssh.com Encryption: none",
            ],
            written.Split('\n')
        );
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task Ssh_keygen_signs_a_certificate(string server)
    {
        await using SshConnection connection = await ConnectAsync(server);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);

        string line = await folder.RunAsync(
            """
            ssh-keygen -q -t ed25519 -N '' -f authority
            ssh-keygen -q -t ecdsa -N '' -f key
            ssh-keygen -q -s authority -I 'signed here' -z 7 -n darkraise -V always:forever -O no-touch-required key.pub
            cat key-cert.pub
            """
        );

        SshCertificate certificate = SshCertificate.Parse(line);
        Assert.True(certificate.IsSignatureVerified);
        Assert.Equal("signed here", certificate.KeyId);
        Assert.Equal(7ul, certificate.Serial);
        Assert.Equal(["darkraise"], certificate.Principals);
    }

    // The keys are made over the authenticator in software, held by an agent, and the server lets them in.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task An_agent_signs_with_security_keys_made_in_software(string server)
    {
        await using SshConnection connection = await ConnectAsync(server);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);
        string lines = await folder.RunAsync(
            """
            for type in ed25519-sk ecdsa-sk; do ssh-keygen -q -t $type -w "$PROVIDER" -N '' -C "" -f $type >&2; done
            cat ed25519-sk.pub ecdsa-sk.pub
            """
        );
        string[] keys = [.. lines.Split('\n').Select(static line => line.TrimEnd())];
        Assert.Equal(
            ["sk-ssh-ed25519@openssh.com", "sk-ecdsa-sha2-nistp256@openssh.com"],
            keys.Select(static key => key.Split(' ')[0])
        );
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(connection, keys);

        string answers = await folder.RunAsync(
            HostScripts.Here
                + HostScripts.Agent
                + """
                for type in ed25519-sk ecdsa-sk; do
                  ssh-add -q -S "$PROVIDER" $type
                  hop here 22 127.0.0.1 echo "in with $type"
                  ssh-add -q -D
                done
                ! hop here 22 127.0.0.1 echo "in with nothing" 2>refused
                grep -o 'Permission denied' refused
                """
        );

        Assert.Equal("in with ed25519-sk\nin with ecdsa-sk\nPermission denied", answers);
    }

    // `ssh-add -h`: the key logs in here, and from here through the forwarded agent to the next host, and not to that one at once.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task An_agent_holds_a_key_to_the_hosts_it_was_added_for(string server)
    {
        await using SshConnection connection = await ConnectAsync(server);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);
        string key = await folder.RunAsync(
            """
            for name in key next; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
            cp key.pub authorized
            cat key.pub
            """
        );
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(connection, key.TrimEnd());

        string answers = await folder.RunAsync(
            HostScripts.Here
                + HostScripts.Agent
                + HostScripts.Serve
                + """
                serve 2201 next
                echo "next $(cut -d' ' -f1,2 next.pub)" >> known
                ssh-add -q -H known -h here key
                hop here 22 127.0.0.1 echo "here"
                ! hop here 22 -A 127.0.0.1 "$(declare -f hop); cd $PWD; PATH=$PATH; hop next 2201 127.0.0.1 echo beyond" 2>beyond
                grep -o 'Permission denied' beyond
                ssh-add -q -D
                ssh-add -q -H known -h here -h 'here>next' key
                hop here 22 -A 127.0.0.1 "$(declare -f hop); cd $PWD; PATH=$PATH; hop next 2201 127.0.0.1 echo beyond"
                ! hop next 2201 127.0.0.1 echo "at once" 2>direct
                grep -o 'Permission denied' direct
                """
        );

        Assert.Equal("here\nPermission denied\nbeyond\nPermission denied", answers);
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_server_of_the_users_own_answers_with_a_host_key_on_a_security_key(string server)
    {
        await using SshConnection connection = await ConnectAsync(server);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);

        string answer = await folder.RunAsync(
            HostScripts.Here
                + HostScripts.Serve
                + """
                ssh-keygen -q -t ed25519-sk -w "$PROVIDER" -N '' -f next >&2
                ssh-keygen -q -t ed25519 -N '' -f key
                cp key.pub authorized
                serve 2201 next
                echo "next $(cut -d' ' -f1,2 next.pub)" >> known
                KIND=sk-ssh-ed25519@openssh.com hop next 2201 -o IdentityFile=$PWD/key 127.0.0.1 echo "beyond"
                """
        );

        Assert.Equal("beyond", answer);
    }

    // The log tells one refusal of a certificate from another, which the protocol does not.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task The_log_says_why_a_certificate_was_refused(string server)
    {
        await using SshConnection connection = await ConnectAsync(server);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);
        string authority = await folder.RunAsync(
            """
            for name in authority key; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
            cat authority.pub
            """
        );
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(
            connection,
            $"cert-authority {authority.TrimEnd()}"
        );

        string reasons = await folder.RunAsync(
            HostScripts.Here
                + """
                log=/var/log/darkraise/sshd.log
                enter() {
                  ssh-keygen -q -s authority -I "$1" "${@:2}" key.pub
                  hop here 22 -o IdentityFile=$PWD/key -o CertificateFile=$PWD/key-cert.pub 127.0.0.1 echo "in with $1"
                }
                enter good -n darkraise
                from=$(($(wc -l < $log) + 1))
                ! enter late -n darkraise -V 20200101:20200102 2>/dev/null
                said() { tail -n +$from $log | grep -o "$1" | sort -u; }
                await said 'Certificate invalid: expired'
                from=$(($(wc -l < $log) + 1))
                ! enter other -n somebody 2>/dev/null
                await said 'Certificate .*principal.*'
                """
        );

        Assert.Equal(
            ["in with good", "Certificate invalid: expired", "Certificate invalid: name is not a listed principal"],
            reasons.Split('\n').Select(static line => line.TrimEnd('\r'))
        );
    }

    // What the tests of the Legacy profile need of a server's own words when one of the set-ups below does not start.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_server_of_the_users_own_ends_by_itself_and_says_why_it_did_not_start(string server)
    {
        await using SshConnection connection = await ConnectAsync(server);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);

        string answers = await folder.RunAsync(
            HostScripts.Serve
                + """
                ssh-keygen -q -t ed25519 -N '' -f key
                LIMIT=3 serve 2201 key
                code=0; wait $! || code=$?
                echo "ended with $code"
                ! (serve 2202 key "Ciphers no-such-cipher") 2>refused
                grep -o 'the server on port 2202 did not start' refused
                grep -o 'Bad SSH2 cipher spec' refused
                """
        );

        // 124 is what `timeout` ends with when the time was up.
        Assert.Equal("ended with 124\nthe server on port 2202 did not start\nBad SSH2 cipher spec", answers);
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.SettledOpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_server_that_takes_a_login_with_SHA1_alone_starts(string server)
    {
        string answers = await AskOldAsync(
            server,
            """
            old_login 2201
            echo "old $(cut -d' ' -f1,2 old_login.pub)" >> known
            export KIND=ecdsa-sha2-nistp256
            enter -o PubkeyAcceptedAlgorithms=ssh-rsa 127.0.0.1 echo "in with SHA-1"
            ! enter 127.0.0.1 echo "in with SHA-2" 2>refused
            grep -o 'Permission denied' refused
            """
        );

        Assert.Equal("in with SHA-1\nPermission denied", answers);
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_server_with_nothing_but_a_cipher_in_CBC_mode_starts(string server)
    {
        string answers = await AskOldAsync(
            server,
            """
            old_cipher 2201
            echo "old $(cut -d' ' -f1,2 old_cipher.pub)" >> known
            enter -c aes256-cbc 127.0.0.1 echo "in with CBC"
            ! enter 127.0.0.1 echo "in without" 2>refused
            grep -o 'no matching cipher found. Their offer: aes256-cbc' refused
            """
        );

        Assert.Equal("in with CBC\nno matching cipher found. Their offer: aes256-cbc", answers);
    }

    // It signs with SHA-2 and is not asked for more: only the size of its key is old.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_server_with_a_host_key_of_1024_bits_starts(string server)
    {
        string answers = await AskOldAsync(
            server,
            """
            short_key 2201
            echo "old $(cut -d' ' -f1,2 short_key.pub)" >> known
            ssh-keygen -l -f short_key.pub | cut -d' ' -f1
            KIND=rsa-sha2-512 enter 127.0.0.1 echo "in with SHA-2"
            ! KIND=ssh-rsa enter 127.0.0.1 echo "in with SHA-1" 2>refused
            grep -o 'no matching host key type found' refused
            """
        );

        Assert.Equal("1024\nin with SHA-2\nno matching host key type found", answers);
    }

    // Runs a script that starts one of the set-ups on port 2201 and names it `old` in `known`. `enter` logs in to it with an RSA
    // key that it takes.
    private static async Task<string> AskOldAsync(string server, string script)
    {
        await using SshConnection connection = await ConnectAsync(server);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);
        return await folder.RunAsync(
            HostScripts.Here
                + HostScripts.ServeOld
                + """
                ssh-keygen -q -t rsa -b 2048 -N '' -C "" -f key
                cp key.pub authorized
                enter() { hop old 2201 -o IdentityFile=$PWD/key "$@"; }

                """
                + script
        );
    }

    private static Task<SshConnection> ConnectAsync(string server) =>
        SshConnection.ConnectAsync(AnnouncedServers.Get(server).ConnectOptions(), Token);
}
