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
    // `authorized` names. The lines go into its sshd_config. One that does not start fails the script with what it said. LIMIT is
    // for a server that shall end sooner than the others.
    public const string Serve = """
        serve() {
          local port=$1 key=$2; shift 2
          local log=sshd.$port.log server
          printf '%s\n' "ListenAddress 127.0.0.1" "Port $port" "HostKey $PWD/$key" "AuthorizedKeysFile $PWD/authorized" "PidFile none" \
            "UsePAM no" "StrictModes no" "SecurityKeyProvider $PROVIDER" "PasswordAuthentication no" "$@" > sshd_config.$port
          timeout ${LIMIT:-60} /opt/openssh/sbin/sshd -D -e -f "$PWD/sshd_config.$port" >$log 2>&1 &
          server=$!
          settled() { grep -q 'Server listening' $log || ! kill -0 $server; }
          (await settled) || true
          grep -q 'Server listening' $log || { echo "the server on port $port did not start: $(cat $log)" >&2; exit 1; }
        }

        """;

    // Servers of today that are set up as old ones, for what no release of the time shows. Each takes its port and writes its
    // host key to the file of its own name. `old_login` takes a user's key with SHA-1 alone, `old_cipher` has nothing but a cipher
    // in CBC mode, and `short_key` has a host key of 1,024 bits, with which it signs as a server of today does.
    public const string ServeOld =
        Serve
        + """
            old_login() {
              ssh-keygen -q -t ecdsa -N '' -C "" -f old_login
              serve $1 old_login "PubkeyAcceptedAlgorithms ssh-rsa"
            }
            old_cipher() {
              ssh-keygen -q -t ed25519 -N '' -C "" -f old_cipher
              serve $1 old_cipher "Ciphers aes256-cbc"
            }
            short_key() {
              ssh-keygen -q -t rsa -b 1024 -N '' -C "" -f short_key
              serve $1 short_key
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
