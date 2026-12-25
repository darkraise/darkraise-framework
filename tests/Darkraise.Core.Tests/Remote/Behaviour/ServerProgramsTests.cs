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
    // `known` names the server itself `here`, and the way in asks nobody anything.
    private const string Here = """
        echo "here $(cut -d' ' -f1,2 /opt/openssh/etc/ssh_host_ed25519_key.pub)" > known
        hop() {
          local alias=$1 port=$2; shift 2
          timeout 20 ssh -F none -n -p $port -o HostKeyAlias=$alias -o HostKeyAlgorithms=${KIND:-ssh-ed25519} -o IdentityFile=none \
            -o UserKnownHostsFile=$PWD/known -o GlobalKnownHostsFile=/dev/null -o StrictHostKeyChecking=yes -o BatchMode=yes \
            -o ConnectTimeout=10 "$@"
        }

        """;

    // An agent of the test's own, which takes the authenticator in software.
    private const string Agent = """
        export SSH_AUTH_SOCK=$PWD/agent
        timeout 60 ssh-agent -D -a "$SSH_AUTH_SOCK" -P '/usr/local/lib/*' >agent.log 2>&1 &
        await test -S "$SSH_AUTH_SOCK"

        """;

    // Another server, of the user's own: `next` on port 2201, whose host key is the file `$1`.
    private const string Next = """
        serve() {
          printf '%s\n' "ListenAddress 127.0.0.1" "Port 2201" "HostKey $PWD/$1" "AuthorizedKeysFile $PWD/authorized" "PidFile none" \
            "UsePAM no" "StrictModes no" "SecurityKeyProvider $PROVIDER" "PasswordAuthentication no" > sshd_config
          timeout 60 /opt/openssh/sbin/sshd -D -e -f "$PWD/sshd_config" >sshd.log 2>&1 &
          await grep -q 'Server listening' sshd.log
        }

        """;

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
        Assert.True(certificate.IsVerified);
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
            Here
                + Agent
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
            Here
                + Agent
                + Next
                + """
                serve next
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
            Here
                + Next
                + """
                ssh-keygen -q -t ed25519-sk -w "$PROVIDER" -N '' -f next >&2
                ssh-keygen -q -t ed25519 -N '' -f key
                cp key.pub authorized
                serve next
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
            Here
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

    private static Task<SshConnection> ConnectAsync(string server) =>
        SshConnection.ConnectAsync(AnnouncedServers.Get(server).ConnectOptions(), Token);
}
