namespace Darkraise.Tests.Remote.Behaviour;

// Parts of the scripts that a HostFolder runs. Whatever they start ends by itself after a minute at the latest.
internal static class HostScripts
{
    // `hop ALIAS PORT` is a login with the container's own `ssh`. `known` names the server itself `here`, and the way in asks
    // nobody anything.
    public const string Here = """
        echo "here $(cut -d' ' -f1,2 /opt/openssh/etc/ssh_host_ed25519_key.pub)" > known
        hop() {
          local alias=$1 port=$2; shift 2
          timeout 20 ssh -F none -n -p $port -o HostKeyAlias=$alias -o HostKeyAlgorithms=${KIND:-ssh-ed25519} -o IdentityFile=none \
            -o UserKnownHostsFile=$PWD/known -o GlobalKnownHostsFile=/dev/null -o StrictHostKeyChecking=yes -o BatchMode=yes \
            -o ConnectTimeout=10 "$@"
        }

        """;

    // An agent of the test's own on the socket `agent`, which takes the authenticator in software.
    public const string Agent = """
        export SSH_AUTH_SOCK=$PWD/agent
        timeout 60 ssh-agent -D -a "$SSH_AUTH_SOCK" -P '/usr/local/lib/*' >agent.log 2>&1 &
        await test -S "$SSH_AUTH_SOCK"

        """;

    // `serve PORT KEY [LINE]...` is another server, of the user's own, whose host key is the file KEY. It lets in whom the file
    // `authorized` names. The lines go into its sshd_config.
    public const string Serve = """
        serve() {
          local port=$1 key=$2; shift 2
          printf '%s\n' "ListenAddress 127.0.0.1" "Port $port" "HostKey $PWD/$key" "AuthorizedKeysFile $PWD/authorized" "PidFile none" \
            "UsePAM no" "StrictModes no" "SecurityKeyProvider $PROVIDER" "PasswordAuthentication no" "$@" > sshd_config.$port
          timeout 60 /opt/openssh/sbin/sshd -D -e -f "$PWD/sshd_config.$port" >sshd.$port.log 2>&1 &
          await grep -q 'Server listening' sshd.$port.log
        }

        """;

    // `certify NAME AUTHORITY KEY [OPTION]...` signs the public half of KEY as `ssh-keygen -s` does, into NAME-cert.pub.
    public const string Certify = """
        certify() {
          local name=$1 authority=$2 key=$3; shift 3
          cp $key.pub $name.pub
          ssh-keygen -q -s $authority -I $name "$@" $name.pub
        }

        """;
}
