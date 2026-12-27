# Darkraise.Remote

The Remote module is a client for remote hosts over SSH 2: shells, commands, files over SFTP, subsystems, tunnels and
port forwards, with host keys, logins and proxies. It also opens terminals over Telnet and over a bare TCP
connection, which nothing encrypts. It is written against .NET alone, without a package or a native import, runs on
Windows, Linux and macOS, and can be published with NativeAOT.

It is a client and no server. It has no type for SCP or FTP. It registers nothing in a container and draws nothing: an
application makes the objects below and shows what they give it.

It is a part of the package `Darkraise`, from version 2.0.0 on. Serial ports, PuTTY's agent and a store for secrets on
Windows are in `Darkraise.Win32UI`. [INTERNALS.md](INTERNALS.md) is for whoever changes the module.

## Contents

- [Getting started](#getting-started)
- [Namespaces](#namespaces)
- [Connecting](#connecting)
- [Host keys](#host-keys)
- [Logging in](#logging-in)
- [Keeping secrets](#keeping-secrets)
- [Reading a terminal channel](#reading-a-terminal-channel)
- [Shells](#shells)
- [Commands](#commands)
- [Tunnels](#tunnels)
- [SFTP](#sftp)
- [Forwarding ports](#forwarding-ports)
- [Connecting through a jump host](#connecting-through-a-jump-host)
- [Forwarding the agent](#forwarding-the-agent)
- [Reconnecting](#reconnecting)
- [Reading ssh_config](#reading-ssh_config)
- [Telnet and raw TCP](#telnet-and-raw-tcp)
- [On Windows](#on-windows)
- [Certificates](#certificates)
- [Security keys](#security-keys)
- [PuTTY key files](#putty-key-files)
- [Algorithm policy](#algorithm-policy)
- [Bounded input](#bounded-input)
- [Failure model](#failure-model)
- [Lifetimes and concurrency](#lifetimes-and-concurrency)
- [Untrusted text, secrets and diagnostics](#untrusted-text-secrets-and-diagnostics)
- [Compatibility](#compatibility)
- [Performance](#performance)
- [What it was tested against](#what-it-was-tested-against)

## Getting started

```csharp
// One verifier for all connections. It keeps the keys that the user accepts in a file of the application.
var verifier = new KnownHostsVerifier(new KnownHostsFile(knownHosts), AskAboutKeyAsync) { ReadOnlyFiles = [] };

var options = new SshConnectionOptions(host, "deploy", verifier)
{
    Port = port,
    Authentication = [new SshPasswordAuthentication(AskForPasswordAsync)],
};
await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);

SshCommandResult result = await connection.RunCommandAsync("uname -a", cancellationToken: cancellationToken);
string text = Encoding.UTF8.GetString(result.StandardOutput.Span);
```

`host`, `port` and `knownHosts`, the path of a file, are the application's. `AskAboutKeyAsync` and `AskForPasswordAsync`
are its callbacks: Host keys shows the first one, and Logging in says what holds for the second.

`ConnectAsync` returns a connection whose host key was accepted and whose user is logged in, or throws and leaves
nothing open. The verifier is an argument of the constructor, because there is no safe default for it.

### A first program

This one is whole. It runs a command on a host and asks on the console about the key of a host that is new:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.KnownHosts;

if (args is not [string host, string port, string user, string keyFile, string knownHosts])
{
    Console.WriteLine("Arguments: host port user key-file known-hosts-file");
    return 2;
}

var verifier = new KnownHostsVerifier(new KnownHostsFile(knownHosts), AskAboutKeyAsync) { ReadOnlyFiles = [] };
var options = new SshConnectionOptions(host, user, verifier)
{
    Port = int.Parse(port, CultureInfo.InvariantCulture),
    Authentication = [new SshPublicKeyAuthentication([keyFile])],
};
try
{
    await using SshConnection connection = await SshConnection.ConnectAsync(options);
    SshCommandResult result = await connection.RunCommandAsync("uname -a");
    Console.Write(Encoding.UTF8.GetString(result.StandardOutput.Span));
    return result.Exit.ExitCode ?? 1;
}
catch (RemoteException failure)
{
    // Whatever the host, the way to it, the key or the login did wrong. The message can be shown as it is.
    Console.WriteLine(failure.Message);
    return 255;
}

ValueTask<HostKeyAnswer> AskAboutKeyAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
{
    Console.Write($"{prompt.Context.Endpoint} is new. Is {prompt.Context.Fingerprint} its key? (yes/no) ");
    bool isRight = Console.ReadLine() == "yes";
    return ValueTask.FromResult(isRight ? HostKeyAnswer.AcceptAndRemember : HostKeyAnswer.Reject);
}
```

A login by password needs a prompt without echo, which .NET's `Console` has not: Logging in has the callbacks, and the
sample below a prompt.

`samples/Darkraise.Remote.Sample` is a complete program over the public types: `connect` opens a shell as `ssh` does, with
every question to its user, and `check` runs thirteen scenarios, each of which checks itself against a server.
`samples/Darkraise.Remote.WindowsSample` adds Pageant, remembered passwords and serial ports.

## Namespaces

| Namespace | Public types |
|---|---|
| `Darkraise.Remote` | `RemoteEndpoint` (a host and a port), `RemoteLimits`, `RemoteSecret`, `IRemoteSecretStore`, `RemoteText`, `RemotePhase`, `RemoteProgress`; `ITerminalChannel`, `TerminalSize`, `TerminalExit`; `RemoteException`, `RemoteConnectionException`, `RemoteProtocolException`, `RemoteHostKeyException`, `RemoteAuthenticationException`, `RemoteTimeoutException` |
| `Darkraise.Remote.Connections` | `ConnectionRoute` and `ConnectionRequest`; `DirectRoute`, `Socks5Route`, `HttpConnectRoute`; `ProxyCredentialsRequest`, `ProxyCredentials` |
| `Darkraise.Remote.Ssh` | `SshConnection`, `SshConnectionOptions`, `SshConnectionInfo`; `SshShell`, `SshShellOptions`, `SshTerminalOptions`, `SshTerminalMode`; `SshCommand`, `SshCommandOptions`, `SshCommandResult`; `SshSubsystem`; `SshJumpRoute`; `SshReconnectingConnection`, `SshReconnectPolicy`, `SshReconnectState`, `SshReconnectEventArgs`; `SshHostResolver`, `SshResolvedHost` |
| `Darkraise.Remote.Ssh.Keys` | `SshPublicKey`, `SshPrivateKey`, `SshPassphraseRequest`, `SshSignatureAlgorithm`; `SshCertificate`, `SshCertificateRole`; `IHostKeyVerifier`, `HostKeyContext`, `HostKeyDecision`, `HostKeyStatus`, `HostCertificateProblem`; `SshKeyException`, `SshKeyError`, `SshHostKeyException` |
| `Darkraise.Remote.Ssh.KnownHosts` | `KnownHostsFile`, `KnownHostsVerifier`, `HostKeyPrompt`, `HostKeyAnswer`, `KnownHostsWriteFailure` |
| `Darkraise.Remote.Ssh.Authentication` | `SshAuthenticationMethod`; `SshPasswordAuthentication`, `SshPasswordRequest`, `SshPasswordChangeRequest`; `SshPublicKeyAuthentication`; `SshAgentAuthentication`, `SshSecurityKeyWait`; `SshKeyboardInteractiveAuthentication`, `SshInteractiveRequest`, `SshInteractivePrompt`; `SshAuthenticationException`, `SshAuthenticationAttempt`, `SshAuthenticationOutcome` |
| `Darkraise.Remote.Ssh.Agent` | `SshAgentConnector`, `SshAgentClient`, `SshAgentIdentity`, `SshAgentException`, `SshAgentError` |
| `Darkraise.Remote.Ssh.Transport` | `SshAlgorithms`, `SshKeyExchangeAlgorithm`, `SshCipherAlgorithm`, `SshMacAlgorithm`; `SshAlgorithmException`, `SshAlgorithmKind` |
| `Darkraise.Remote.Ssh.Channels` | `SshChannelException`, `SshChannelError` |
| `Darkraise.Remote.Ssh.Forwarding` | `SshForward`, `SshForwardRequest`, `SshForwardKind`, `SshForwardAddress`, `SshForwardState`, `SshForwardConnection`; `SshForwardStateEventArgs`, `SshForwardConnectionFailedEventArgs`; `SshForwardException`, `SshForwardError` |
| `Darkraise.Remote.Ssh.Configuration` | `SshConfiguration`, `SshConfigurationQuery`, `SshSessionType`, `SshHostConfiguration`, `SshDirective`, `SshUnappliedDirective`, `SshConfigurationException` |
| `Darkraise.Remote.Sftp` | `SftpClient`, `SftpExtensions`; `SftpEntry`, `SftpAttributes`, `SftpFileType`, `SftpOwnerNames`, `SftpVolume`, `SftpPath`; `SftpFileStream`; `SftpTransferOptions`, `SftpTransferResult`, `SftpProgress`; `SftpTreeResult`, `SftpTransferProblem`, `SftpProblemKind`; `SftpException`, `SftpError`, `SftpReplaceException` |
| `Darkraise.Remote.Telnet` | `TelnetTerminal`, `TelnetTerminalOptions`, `TelnetMode`, `TelnetModeEventArgs`, `TelnetCommand`; `TcpTerminal`, `TcpTerminalOptions` |

## Connecting

`SshConnectionOptions` holds where to connect to, as whom, and how. `ConnectAsync` copies the options and checks the
copy before it does anything else: a value that is not allowed is an `ArgumentException` whose message starts with the
name of the property. One object serves any number of connects, also at the same time.

| Option | Default | What it limits |
|---|---|---|
| `ConnectTimeout` | 30 seconds | reaching the host, agreeing on keys and checking the host's key, all together |
| `AuthenticationTimeout` | 120 seconds | each answer of the server during the login, because one may wait until the user has approved the login on another device |
| `RekeyTimeout` | 60 seconds | replacing the keys of the open connection |
| `RekeyAfter`, `RekeyAfterBytes` | 1 hour, 1 GiB | how long, and for how many bytes in one direction, the same keys are used |
| `KeepAliveInterval`, `KeepAliveMaxUnanswered` | 30 seconds, 3 | how long the server may be silent before it is asked whether it is there, and how many of these questions in a row may stay unanswered |

A time is above zero and at most 4,294,967,294 milliseconds, or `Timeout.InfiniteTimeSpan` for no limit. A
`KeepAliveInterval` of zero, or `Timeout.InfiniteTimeSpan`, turns the questions off. With the defaults a host that is gone is noticed after two minutes;
without the questions a call that waits for it ends only when its token is cancelled. A few old servers ignore the
request for new keys, which ends the connection after `RekeyTimeout`: they need `RekeyAfter = Timeout.InfiniteTimeSpan`.

The time that a callback of the application takes counts against none of these, but for a question that a route of the
application's own asks: all the time of such a route counts. The server has a limit of its own, two
minutes for the whole login with OpenSSH, and closes the connection then. Callbacks run on the flow of the connect, one
at a time and on whatever thread that is, so an application with a user interface moves to its own thread first. Their
token is cancelled when the connect ends before they have answered, and the connect does not wait for them. What a
callback throws ends the connect and comes out of it unchanged.

`Progress` is told of each phase as the connect enters it: `Resolving`, `Connecting`, `ProxyHandshake`,
`Identification`, `KeyExchange`, `HostKeyVerification`, `Authentication`. So an application can say where a slow connect
stands. `Banner` is given the text that a server wants shown before the login. `Info` of the connection says afterwards
which key the host has and which certificate vouched for it, which algorithms were agreed on, and how the user got in:
`AuthenticationAttempts` has every attempt in order, the accepted one last, and `AuthenticationMethod` is the last
method that the server wanted, or `none` when it asked for nothing. No method proves that the server has checked who the
user is.

A `ConnectionRoute` makes the way to the host. `DirectRoute`, the default, resolves the name and tries the addresses,
IPv6 and IPv4 in turn, another one every 250 milliseconds; it can be held to one address family or to a local address.
`SshJumpRoute` leads through another SSH server (Connecting through a jump host). An application's own route derives
from `ConnectionRoute` and returns a stream that carries bytes both ways, or throws: a `RemoteConnectionException` when
the way is not there, a `RemoteAuthenticationException` with the proxy as its endpoint when that did not take the login.

### Through a proxy

```csharp
var options = new SshConnectionOptions("build.internal", "deploy", verifier)
{
    Authentication = [new SshPasswordAuthentication(AskForPasswordAsync)],
    Route = new Socks5Route(proxy) { Credentials = AskForProxyLoginAsync },
};
await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
```

`proxy` is the `RemoteEndpoint` of a SOCKS5 proxy. `HttpConnectRoute` goes through an HTTP proxy in the same way, and
`Via` of either is the route to the proxy itself, which may lead through another proxy.

The proxy looks up the host's name, so a name of its private network works, and `localhost` is the proxy's own machine.
Host keys are checked for the host and never for the proxy. Nothing on the way to the proxy is encrypted: whoever can
read that traffic reads the host's name and the proxy's user name and password.

`Credentials` returns a new `ProxyCredentials` at each call, because the route disposes it, or null when there is none
to give. `Socks5Route` asks for it when the proxy wants a login, `HttpConnectRoute` before it connects. `Proxy` of the
`ProxyCredentialsRequest` that it is given says which proxy the login is for: show it, and look a stored login up by it,
because two proxies on one way may ask through the same callback.

## Host keys

The host proves with its key that it is the one the user means. `KnownHostsVerifier` judges the key by files in the
format of OpenSSH's `known_hosts`, and asks a prompt about the key of a host that they do not know:

```csharp
async ValueTask<HostKeyAnswer> AskAboutKeyAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
{
    // Only a host that is not known gets here. One that shows another key than before is refused without a question.
    string question = $"{prompt.Context.Endpoint} is new. Is this its key? {prompt.Context.Fingerprint}";
    bool isRight = await AskUserAsync(question, cancellationToken);
    return isRight ? HostKeyAnswer.AcceptAndRemember : HostKeyAnswer.Reject;
}
```

`AskUserAsync` stands for a dialog of the application, in which a person compares the fingerprint with one they have from
somewhere else.

- **A changed key is refused without a question.** The connect throws an `SshHostKeyException` whose `Status` is
  `Changed`, and nothing of the login was sent. It happens when a host is installed again, and it is also what somebody
  who sits between the two sides looks like. That holds too when the host has come to be known by another key while a
  question about it was open. `KnownKeys` has the keys that the host is known by, and the message names each of them
  with its files and lines.
- **`HostKeyAlgorithm` of the prompt's `Context` says how the host signed.** `RsaSha1`, which only an old server needs
  (Old servers), is broken: tell the person. An `AcceptOnce` to a host that signs well does not answer for one that signs
  so. A key that is stored is taken without a question however its host signs, so behind an `AcceptAndRemember` only the
  connection says it: `Info.HostKeyAlgorithm`.
- **`AsksAboutChangedKeys`** is for an application that wants to ask a person about such a key all the same: its prompt
  is then told `Changed` in place of `Unknown`, with the `KnownKeys` of the host. Never present that as a first contact.
  `AcceptAndRemember` replaces the old key of the same type alone. Old keys of other types stay trusted, and whoever has
  stolen one of them is still let in: when the host was installed again, answer `Reject` and take the two steps of
  *When a host has a new key*.
- **Make one verifier for all connections.** When several connects meet the same new key at once, one of them asks and
  the others take its answer. With a verifier for each connect, each would ask.
- **Without a prompt** the verifier rejects new hosts too, which is right for a program without a person at it.
- **To share OpenSSH's files,** give the verifier `new KnownHostsFile(KnownHostsFile.DefaultPath)`, the user's
  `~/.ssh/known_hosts`, and leave `ReadOnlyFiles` at its default: the system's `/etc/ssh/ssh_known_hosts` and
  `ssh_known_hosts2` on Linux and macOS, and none on Windows. Those are read and never written.
- `HashNewHosts` stores the names of new hosts as hashes. When a key cannot be stored, it is accepted once and
  `WriteFailed` is told.
- A key on a `@revoked` line is refused without a question, with `AsksAboutChangedKeys` too. A certificate on such a line stands for the key in it,
  whoever signed it. A `@cert-authority` line names an authority whose certificates are trusted (Certificates below). A
  file that cannot be read refuses every host, because it might have known the key. A `@revoked` line that cannot be
  read revokes nothing, and a warning in the log names it.
- A host is listed with its port, as OpenSSH does it: `host` for port 22 and `[host]:port` for any other. An IPv6
  address is looked up in the form in which the system's OpenSSH writes it. Unlike OpenSSH, the verifier does not look
  for a host on another port under its name alone, so the same key is asked about once more there. A `@revoked` line
  without a port holds on every port.

An application that keeps host keys elsewhere implements `IHostKeyVerifier`. It is asked once for each connection, after
the host has proved that it holds the key and before anything is sent to it under the new keys. When the keys of the
connection are replaced later, the host has to show the same key or the same certificate again.

### When a host has a new key

A host that was installed again shows a new key, and every connect to it is refused. When a person says that this is so,
the application replaces the old keys by the one that was refused:

```csharp
// After a connect that was refused. True when the new key is stored: the next connect goes through.
async Task<bool> TakeNewKeyAsync(KnownHostsFile file, SshHostKeyException refused, CancellationToken cancellationToken)
{
    // Nobody has installed the host again while this side was connected to it.
    if (refused.Status != HostKeyStatus.Changed || refused.IsDuringConnection)
    {
        return false;
    }

    // The message has the fingerprints of the old keys, with the files and lines that hold them.
    string question =
        $"{refused.Message} Was the host installed again, and is this its key now? {refused.Context.Fingerprint}";
    if (!await AskUserAsync(question, cancellationToken))
    {
        return false;
    }

    // First all old keys go, of the other types too, and at once the key that the person has seen takes their place.
    await file.RemoveAsync(refused.Context.Endpoint, cancellationToken);
    await file.AddAsync(refused.Context.Endpoint, refused.Context.Key, cancellationToken: CancellationToken.None);
    return true;
}
```

- **Both steps, one right after the other.** `AddAsync` alone replaces only the key of the same type: whoever has stolen
  an old key of another type is still let in. `RemoveAsync` alone makes the next connect a first contact, with whoever
  answers then.
- **A key that comes in the middle of a connection is never stored.** `IsDuringConnection` is true then, and the
  connection has ended: the host itself goes on with the key it began with.
- **What a read-only file holds stays,** and the host goes on being trusted by it. The message names the file and the
  line, for the person or the administrator to remove it.

## Logging in

`Authentication` lists the ways to log in, in the order in which they are tried. The login asks the server first which
ways it accepts, and tries only those.

```csharp
options.Authentication =
[
    new SshAgentAuthentication(agent),
    new SshPublicKeyAuthentication(keyFiles, AskForPassphraseAsync),
    new SshPasswordAuthentication(AskForPasswordAsync),
];
```

`agent` is an `SshAgentConnector`: `Default`, which is also meant when none is given, is the agent that OpenSSH's
programs would ask, by `SSH_AUTH_SOCK` or on Windows by its pipe. For PuTTY's agent there is a connector of its own (On
Windows). `keyFiles` are paths, in which `~` has no meaning. A relative one starts in the directory that is the current
one when the object is made, and names the same file at each reconnect.

- **An agent never ends a login.** Where none runs, or where it does not sign, the login goes on with the next way.
  OpenSSH closes the connection after six refused keys by default, and an agent may hold more: `OnlyKeys` names those to
  offer. An agent that takes the connection and never answers is passed over after `AuthenticationTimeout`: telling it
  which host it signs for, and the list of its keys, share that time. A program that uses `SshAgentClient` itself limits
  the time with its token, because the client has no limit.
- **A key file is read when its turn comes,** and its passphrase is asked for only when the server would take the key. A
  file that is missing or does not open is passed over, and `SshAuthenticationException` says so. The module reads what
  `ssh-keygen` writes, encrypted or not: OpenSSH's own format, PKCS#8, and the older PEM forms of RSA and ECDSA keys.
  It reads PuTTY's files too (PuTTY key files below). The keys are Ed25519, ECDSA over NIST P-256, P-384 and P-521, and
  RSA. A certificate beside the file is offered with its key (Certificates), and a security key is used through an agent
  (Security keys). `SshPrivateKey.LoadAsync` reads one for a login with keys that the application holds.
- **A password** comes from a callback or is a `RemoteSecret`. The callback is asked again after a refusal, three times
  by default. One that has only a stored password returns null when `Attempt` is above 1. `ChangePassword` is asked for
  a new one when the server says that the old one has expired. Without it, or when it returns null, the attempt is
  `NotTried` with `The password has expired, and no new one was given.`: nobody is asked for the old one again.
- **`SshKeyboardInteractiveAuthentication`** shows the questions of the server, a second factor say, and returns one
  answer for each. A prompt's `Echo` says whether the user may see what they type. Some servers take the password only
  as such an answer, so a program that asks a person for it lists both ways.
- **A callback that returns null** gives its way up, and the login goes on with the next one. A user who wants no login
  at all cancels the token of the connect, or the callback throws an `OperationCanceledException`.
- **Several ways together,** a key and then a password say, need no setting: after each way that the server has accepted
  without letting the user in, the login goes on with what the server still wants.

What an application puts into the options stays its own: it may dispose a key or a secret once the connect has returned
or thrown. With an `SshReconnectingConnection` it may do so only once `Closed` has ended, because every attempt uses them
again. What a callback returns belongs to the module, which disposes it.

## Keeping secrets

The module keeps no secret between two runs. `IRemoteSecretStore` is where an application can: `GetAsync`, `SetAsync`,
`RemoveAsync` and `GetNamesAsync`, each secret under a name that the application chooses. No part of the module calls
it. On Windows, `WindowsSecretStore` of `Darkraise.Win32UI` keeps them in the user's Credential Manager.

A stored password that is wrong is sent at each login, and servers lock accounts for that. This class of an application
sends it once. It is no type of the module: copy it and change it.

```csharp
// The passwords of a connection and of its jump hosts. It lives as long as the connection, for each reconnect asks again.
internal sealed class LoginSecrets(IRemoteSecretStore store, LoginDialogs user) : IDisposable
{
    private const int MaxAttempts = 3;
    private readonly ConcurrentDictionary<string, Held> _held = new();
    private readonly Lock _gate = new();
    private bool _isDisposed;

    public SshPasswordAuthentication Login => new(FindAsync) { ChangePassword = ChangeAsync, MaxAttempts = MaxAttempts };

    // After each login: offers what was typed for it, once, and only what is known to be right. Throws what the store throws.
    public async Task KeepAsync(SshConnectionOptions options, SshConnectionInfo info, CancellationToken cancellationToken)
    {
        SshAuthenticationAttempt? last = info.AuthenticationAttempts.LastOrDefault(attempt => attempt.Method == "password");
        bool isAccepted = last?.Outcome is SshAuthenticationOutcome.Accepted or SshAuthenticationOutcome.PartiallyAccepted;
        string target = EntryOf(options.UserName, new RemoteEndpoint(options.Host, options.Port));
        _ = last?.Outcome is SshAuthenticationOutcome.Refused && _held.ContainsKey(target) ? Refuse(target) : null;
        foreach ((string entry, Held held) in _held)
        {
            if (held is { IsTyped: true, Password: { } typed } && (entry != target || isAccepted))
            {
                _held[entry] = held with { IsTyped = false, IsLast = false };
                using var copy = new RemoteSecret(typed.Span);
                // Nobody reports what a jump host accepted. It would have asked again after a wrong password, but for the last.
                bool isRight = entry == target || !held.IsLast;
                bool isWanted = isRight && await user.AskWhetherToKeepAsync(entry, cancellationToken);
                if (isRight && held.IsStoredRefused)
                {
                    await store.RemoveAsync(entry, cancellationToken);
                }
                if (isWanted)
                {
                    await store.SetAsync(entry, copy, cancellationToken);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            _held.Values.ToList().ForEach(static held => held.Password?.Dispose());
        }
    }

    private static string EntryOf(string userName, RemoteEndpoint host) => $"{Uri.EscapeDataString(userName)}@{host}";

    private async ValueTask<RemoteSecret?> FindAsync(SshPasswordRequest request, CancellationToken token)
    {
        string entry = EntryOf(request.UserName, request.Endpoint);
        bool isRefused = _held.GetOrAdd(entry, new Held(null)).IsLast || request.Attempt > 1;
        Held held = isRefused ? Refuse(entry) : _held[entry];
        RemoteSecret? known = held.Password is { } password ? new RemoteSecret(password.Span) : null;
        if (known is null && !held.IsStoredRefused)
        {
            try
            {
                known = await store.GetAsync(entry, token);
            }
            catch (Exception e) when (e is RemoteException or ArgumentException)
            {
                // What leaves a callback ends the connect. A store that fails counts as one with nothing in it.
            }
        }

        return known ?? Hold(entry, await user.AskForPasswordAsync(request, token), request.Attempt == MaxAttempts, token);
    }

    private async ValueTask<RemoteSecret?> ChangeAsync(SshPasswordChangeRequest request, CancellationToken token)
    {
        string entry = EntryOf(request.UserName, request.Endpoint);
        bool isLast = Refuse(entry).IsLast || request.Attempt == MaxAttempts;
        return Hold(entry, await user.AskForNewPasswordAsync(request, token), isLast, token);
    }

    // The one before was refused or has expired. It never goes out again, the stored one neither.
    private Held Refuse(string entry)
    {
        _held[entry].Password?.Dispose();
        return _held[entry] = _held[entry] with { Password = null, IsStoredRefused = true };
    }

    // The module disposes what it gets, so it gets a copy. When the connect has ended, nobody waits for the answer any more, and
    // one that comes behind Dispose would be cleared by nobody else.
    private RemoteSecret? Hold(string entry, RemoteSecret? typed, bool isLast, CancellationToken token)
    {
        lock (_gate)
        {
            if (typed is null || token.IsCancellationRequested || _isDisposed)
            {
                typed?.Dispose();
                return null;
            }

            _held[entry] = _held[entry] with { Password = typed, IsTyped = true, IsLast = isLast };
            return new RemoteSecret(typed.Span);
        }
    }

    private sealed record Held(RemoteSecret? Password, bool IsTyped = false, bool IsLast = false, bool IsStoredRefused = false);
}

```

`LoginDialogs` is the application's own, with the three questions to its user: `AskForPasswordAsync`,
`AskForNewPasswordAsync` for a password that has expired, and `AskWhetherToKeepAsync`. The first two return null when
the user gives up or nobody is there. A question may be answered after its connect has ended; the class clears that
answer.

- **Each host and user has an entry of its own.** A jump host and its target ask through the same callback, and neither
  is sent the other's password. Two hosts with the same private address behind two jump hosts would share an entry: put
  the route into the name then. A store takes names that differ only in case for one, so the users `Deploy` and
  `deploy` of a host share what is stored.
- **A stored password that was refused** is not sent again by this object, not at a reconnect either, whose attempts
  begin at 1 anew. It leaves the store once another password has let the user in, whether that one is kept or not.
- **What the class cannot see** is a refusal behind which the server asks no second question, when the login then fails
  or when it was at a jump host. Each next connect sends that password again. So after an `SshAuthenticationException` do
  not connect again without the user, who may delete what is stored; and at a jump host that a key opens too, leave
  `secrets.Login` out.
- **What the user typed** is offered to be kept when the server has accepted it, also as one of two factors, and not when
  a key let the user in. Nobody reports the attempts at a jump host: a password typed there counts as right when the
  server could have asked again and did not, so one typed at the last attempt is never offered, only held for the next
  reconnect.
- **A new password** takes the place of the one that has expired, and is what is offered.

### A login that keeps its password

```csharp
using var secrets = new LoginSecrets(store, dialogs);
jumpHost.Authentication = [secrets.Login];
options.Authentication = [secrets.Login];
await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
try
{
    await secrets.KeepAsync(options, connection.Info, cancellationToken);
}
catch (Exception e) when (e is RemoteException or ArgumentException)
{
    // The store cannot be used, or does not take a name or a password this long. The session goes on without.
    ShowWarning(e.Message);
}

await RunSessionAsync(connection, cancellationToken);
```

`secrets` stands in front of the connection, so it goes after it, and clears every password it holds. Between the two it
answers each reconnect without the user. With an `SshReconnectingConnection`, call `KeepAsync` with `Info` of each new
connection, for the user may have typed another password meanwhile. When the store does not take one entry, a second
call goes on with the others.

A server that takes the password only by keyboard-interactive never gets the stored one here. An application that wants
that may give it to a prompt of the first request of a login, when that request has this one prompt and its `Echo` is
false. It must not answer a later request or a second prompt with it, for these may ask for a code.

The `Credentials` of a proxy are asked for without a number of the attempt, so a stored password that is wrong would
fail each connect. When a `RemoteAuthenticationException` has the proxy as its `Endpoint`, remember that the entry was
refused and ask the user at the next connect. Put `Proxy` of the request and the user name into the entry's name there
too.

### The passphrase of a key file

```csharp
RemoteSecret? typed = null;
string entry = Uri.EscapeDataString(keyFile);
try
{
    // It returns only with the right passphrase. A login with the key would prove nothing about it.
    using SshPrivateKey key = await SshPrivateKey.LoadAsync(
        keyFile,
        FindPassphraseAsync,
        cancellationToken: cancellationToken
    );
    if (typed is not null && await AskWhetherToKeepAsync(entry, cancellationToken))
    {
        try
        {
            await store.SetAsync(entry, typed, cancellationToken);
        }
        catch (Exception e) when (e is RemoteException or ArgumentException)
        {
            // The path is too long for a name, say.
            ShowWarning(e.Message);
        }
    }

    typed?.Dispose();
    await LogInAsync(key, cancellationToken);
}
finally
{
    typed?.Dispose();
}

async ValueTask<RemoteSecret?> FindPassphraseAsync(SshPassphraseRequest request, CancellationToken cancellationToken)
{
    try
    {
        if (request.Attempt == 1 && await store.GetAsync(entry, cancellationToken) is { } stored)
        {
            return stored;
        }
    }
    catch (Exception e) when (e is RemoteException or ArgumentException)
    {
        // A store that fails counts as one with nothing in it.
    }

    typed?.Dispose();
    typed = await AskForPassphraseAsync(request, cancellationToken);
    return typed is null ? null : new RemoteSecret(typed.Span);
}
```

A wrong passphrase locks nobody out, so a stored one that does not open the file is tried once at each load until
another takes its place. The name is escaped because a path can hold a character that a store refuses, such as the `?`
of `\\?\`.

## Reading a terminal channel

`ITerminalChannel` is what a terminal emulator drives. It names no protocol: `SshShell`, `TelnetTerminal` and
`TcpTerminal` are each one, and so is `SerialTerminal` of `Darkraise.Win32UI` (On Windows). Reading into the caller's
buffer costs those of this module no allocation per read. The rules every implementer keeps:

- `ReadAsync` returns 0 only at an orderly end of output. When the link fails, output already received is
  returned first; once it is drained `ReadAsync` throws the `RemoteException` that names the cause, on that call
  and every later one, and `Completion` faults with the same exception.
- Output received before the end stays readable after `Completion` has completed: a reader drains until 0 or an
  exception, and does not stop at `Completion`.
- One read at a time may run, and any number of writes, which go out in the order of the calls. The memory of a write must
  not change until it has ended. Everything else may be called from any thread, beside them.
- `Completion` ends once and stays as it ended: a disposal completes it with an empty `TerminalExit`, and changes nothing
  about a channel that had ended before.
- A break is a serial line condition, the Telnet break command and SSH's `break` channel request; a raw TCP session
  has none and `SendBreakAsync` returns false. `TimeSpan.Zero` is the usual length where the endpoint has one.

An application may implement the interface itself, for a terminal of its own or a test. A member that a later version
adds has a body.

A reader therefore drains the channel first and asks how the session ended afterwards:

```csharp
byte[] buffer = new byte[4096];
int read;
while ((read = await channel.ReadAsync(buffer, cancellationToken)) > 0)
    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
return await channel.Completion;
```

`channel` is the `ITerminalChannel`, `output` any `Stream`; the method returns the `TerminalExit`. When the link
fails, the loop has written everything that arrived before the failure and the `RemoteException` leaves through
`ReadAsync`. A serial port has no orderly end, so there the loop ends in no other way than by an exception.

What was written just before `DisposeAsync` is not certain to arrive. `TelnetTerminal` and `TcpTerminal` give it a
second to leave. A `SerialTerminal` cannot know when the line has it and gives it none, so wait for the device's answer
first.

## Shells

```csharp
var options = new SshShellOptions
{
    Terminal = new SshTerminalOptions { Size = new TerminalSize(120, 40) },
    Environment = new Dictionary<string, string> { ["LANG"] = "en_US.UTF-8" },
};
await using SshShell shell = await connection.OpenShellAsync(options, cancellationToken);

// What the user types, and a window that the user has made wider.
await shell.WriteAsync("ls\r"u8.ToArray(), cancellationToken);
await shell.ResizeAsync(new TerminalSize(132, 40), cancellationToken);
```

Without options the shell is the user's login shell in an `xterm-256color` terminal of 80 by 24. `Command` runs a
program in the terminal in place of the shell. A server may refuse variables without an error, and OpenSSH accepts only
those that its configuration names: the refusal is a Debug line of the log.

`TerminalExit` says how the shell ended: with an exit status, by a signal, or with neither when the server reported
none.

## Commands

`RunCommandAsync`, as in Getting started, runs a command without input to its end. A status other than 0 is a result and
no exception. Of each output it keeps the first 16 MiB (`MaxOutputLength`), drops the rest, and says so in
`IsTruncated`.

`StartCommandAsync` returns while the command runs:

```csharp
await using SshCommand command = await connection.StartCommandAsync("sort", cancellationToken: cancellationToken);

// Both outputs are read while the input is written: one that nobody reads would hold up the other.
Task output = command.StandardOutput.CopyToAsync(sorted, cancellationToken);
Task error = command.StandardError.CopyToAsync(complaints, cancellationToken);
try
{
    await lines.CopyToAsync(command.StandardInput, cancellationToken);
}
catch (SshChannelException e) when (e.Reason == SshChannelError.Closed)
{
    // The command has ended before it had read everything. Its error output and its status say why.
}

// This ends the input, which sort waits for.
await command.StandardInput.DisposeAsync();
await Task.WhenAll(output, error);
TerminalExit exit = await command.Completion;
```

`lines`, `sorted` and `complaints` are streams. A program that does not want one of the outputs disposes it, which drops
what is there and what still comes.

- A command may end before it has read its input, as one does that fails at once. Writing on is then an
  `SshChannelException` with the `Reason` `Closed`. Its outputs and its status are there all the same.
- The server hands the command line to the user's shell, which splits it into words. What comes from elsewhere has to be
  quoted for that shell.
- Cancelling the call, or disposing the command, closes its channel. The program on the host may go on until it writes
  the next time. `SendSignalAsync("TERM")` asks for its end, and the protocol has no answer to that.
- When the connection ends before the command does, the command may have run or may still run, whatever `IsTransient`
  says. Repeat only one that may run twice.
- `OpenSubsystemAsync` starts a program that the server knows by name, such as `sftp`, and gives its bytes as one
  stream.

## Tunnels

`OpenTcpAsync` has the server connect to a host as it sees it, as `ssh -W` does, and returns a stream that leads there.
It fits wherever a .NET client takes a stream, an HTTP client for one:

```csharp
using var handler = new SocketsHttpHandler
{
    UseProxy = false,
    ConnectCallback = async (context, token) =>
    {
        var target = new RemoteEndpoint(context.DnsEndPoint.Host, context.DnsEndPoint.Port);
        return await connection.OpenTcpAsync(target, token);
    },
};
using var client = new HttpClient(handler);
string page = await client.GetStringAsync(new Uri("http://wiki.internal/"), cancellationToken);
```

The way to the server is encrypted, the way from the server to the target is not. A tunnel that the server refuses is an
`SshChannelException` whose message names the target, `The server did not open a tunnel to db.internal:5432, because it
could not reach it.` say, and whose `Endpoint` is still the server. `Reason` tells the cases apart, `ConnectFailed` from
`AdministrativelyProhibited` for one.

Disposing the stream is the only way to end this side of it, and it ends the other side too: a protocol in which one
side closes its half and reads on cannot be spoken through it. The same holds for a subsystem. All streams on a
connection of the module are asynchronous only: a synchronous read or write is a `NotSupportedException`. What
`DirectRoute` and the proxy routes return to a route of the application's own is the system's `NetworkStream`.

## SFTP

`SftpClient` works on the files of a host over a connection that is open: it lists, reads, writes, copies and renames
them, one at a time or a whole tree. It speaks version 3 of the protocol, as nearly every server does, with the
extensions of OpenSSH. `Extensions` says which of them this server has, and the documentation of a member that needs one
says what it does without it.

- **A client is a session of its own** and counts where a server limits the sessions of a connection. The server answers
  one session in order, so a listing beside a transfer waits for all that the transfer has asked for. An application
  that shows directories while files move opens a second client on the same connection.
- **A refusal ends the one call.** It is an `SftpException`, whose `Reason` and `Path` say why and what. A server that
  breaks the protocol ends the client, whose `Completion` then faults, and leaves the connection and what else runs on
  it.
- **No call has a time limit,** because a server may work on a request for minutes. A connection that is dead ends by
  its keep-alive questions, and for a server that is only slow the token is the way out. A cancelled call ends at once,
  but its request is on the way by then, and the server may carry it out all the same.
- **A server that begins with other text** than SFTP runs, as a rule, a login script of the user that prints something.
  `OpenAsync` then throws a `RemoteProtocolException` that shows how that text begins.

### Browsing

```csharp
await using SftpClient files = await SftpClient.OpenAsync(connection, cancellationToken);

// The path is relative, so it starts in the home directory of the user.
await foreach (SftpEntry entry in files.EnumerateAsync("projects", cancellationToken))
{
    // The name is the server's and can hold anything.
    ShowRow(RemoteText.Escape(entry.Name), entry.Attributes);
}
```

`connection` is an open `SshConnection`, and `ShowRow` a method of the application.

- **A path** is separated by `/`, whatever system the server runs on. One that does not start with `/` starts in the
  directory that the server gives the user, the home directory as a rule. `~` names a home directory in
  `GetRealPathAsync` alone. `SftpPath` puts paths together and takes them apart; `Path` goes by the rules of the system
  that the application runs on.
- **A name is bytes** to a server. They are read and written as UTF-8, and a byte that is no UTF-8 becomes an unpaired
  surrogate from U+DC80 to U+DCFF, which is that byte again on the way back. So every name that is listed can be opened,
  renamed and deleted. One that no file can have, because it is empty, longer than 1,024 bytes or holds `/` or U+0000,
  is not listed, and a warning in the log counts them.
- **A name is also untrusted text.** It can drive a terminal or hide a part of itself, and on Windows `..\x`, `C:x` and
  `NUL` lead elsewhere. Escape it before it is shown, and never make a local path of it unchecked. The download of a
  tree checks each one.
- **A link** is listed as a link, with attributes of its own. `GetAttributesAsync` gives those of what it leads to,
  unless `followLinks` is false.
- **What is not there** is null from `TryGetAttributesAsync` and `TryOpenFileAsync`, and false from the two members that
  delete. Whoever asks first and opens then pays a round trip, and the file can go in between.
- **`DeleteDirectoryAsync` deletes an empty directory.** No member deletes one with all that is in it.
- **`OpenFileAsync` gives a stream** that reads, writes and seeks, asynchronously alone and one call at a time. It works
  on the file itself. `FileMode.Create` and `FileMode.Truncate` empty it at once, and when the connection ends half way
  it stays half written. `UploadFileAsync(Stream, …)` replaces a file only once the new one is whole.
- **A write to that stream** goes out behind the caller. What the server refuses, because its disk is full for example,
  is thrown by a later call, by `FlushAsync` or by `DisposeAsync` at the latest. `Dispose` waits for nothing, and after
  it only the log says what was lost: write `await using`.
- **Nobody looks at what a path leads to** before `OpenFileAsync` opens it: a named pipe holds up everything that the
  client does until another program opens its other end. A download looks first, and refuses what is no regular file.

### Transfers

```csharp
// A call that is cut off keeps what it has, and the next one goes on from there.
var options = new SftpTransferOptions { Resume = true, PreserveTimes = true };
var progress = new Progress<SftpProgress>(report => ShowProgress(report.FileBytes, report.FileLength));
SftpTransferResult result = await files.DownloadFileAsync(
    "backup.tar",
    localPath,
    options,
    progress,
    cancellationToken
);
```

`files` is the client of Browsing, `localPath` the path that the file is to have, and `ShowProgress` a method of the
application. The reports come at most ten times a second and at the end of each file, from the threads that move the
bytes, so an `IProgress<SftpProgress>` of the application's own must not block. When the transfer is cut off, the same
call goes on where it ended, over a new connection as well.

A file that is there already is replaced, also when it is the newer one, unless `Overwrite` is false.

**The target is never half a file.** The bytes go into a new file beside it, `<name>.<16 hex digits>.part`, which takes
the name of the target once it is whole. Whoever reads the target sees the old content or the new one. A call that fails
or is cancelled deletes its `.part` file. After an upload whose connection is gone nobody can, and the file stays on the
server. When only the last step fails, as it does on Windows while a program has the target open, the `.part` file is
whole and stays, and the message names it.

- The new file has the permissions of the one that it replaces, and where there is none those of the source less the
  umask. It is never open to more people while it is written. Its owner, its access lists and its other names are those
  of a new file. On Windows a downloaded file has the access list that its folder gives it.
- A link at the target is replaced by a download, and followed by an upload and a copy. A server that sends no
  permissions does not say that it is a link: there the new file takes its place, and what it led to stays as it was.
- `InPlace` has an upload write the target itself. That keeps the owner, the access lists and the other names, and it
  works in a directory that takes no new or no renamed files. But the old content is gone from the first moment on, and
  an upload that fails leaves the file cut short.
- With `Overwrite = false` a file that is there ends the call before the first byte, with an `SftpException` whose
  reason is `FileAlreadyExists`. That is so on either side, and `Path` is then the local path for a file here.
- `FlushToDisk` forces the content onto the disk before the file takes its name, so that not even a power cut leaves
  half a file under it. A server needs an extension for that, and `FlushedToDisk` of the result says whether it was
  done.
- On Unix an upload does not open a local file whose length is 0, because a named pipe says so too, and opening one
  could wait for good. The files of `/proc` and `/sys` arrive empty for that reason. The overload that takes a stream
  uploads what is in them.

**Replacing a file in steps.** A server with `posix-rename@openssh.com` replaces a file in one step. Another one may
refuse to give a file a name that is taken. Then an upload, a copy and `RenameAsync` with `overwrite` take three steps:
the old file is renamed to `<name>.<16 hex digits>.old`, the new one takes its place, and the old one is deleted. For a
moment nothing is at the target. From the first of these steps on the token no longer counts. A call that stops between
two of them throws an `SftpReplaceException`, with the cause inside. Its `OldContentPath` and `NewContentPath` name the
files that are left, the second null once the new content is in place; when a request was lost with its answer, a content
that is not under its name is still or already at `Path`. The same call may then be made again without a loss, and what
is at `OldContentPath` stays there until somebody moves or deletes it.

**Resume.** With `Resume` a transfer that is cut off keeps its `.part` file, and the next one goes on from there. The 16
digits stand for the server, both paths and the length and time of the source, so a call finds what an earlier one of
the same file has left, and never what belongs to another file or to another version of this one. A download goes on at
the end of what is there, an upload 4 MiB before it, because some servers do not write in order what they are sent. So
an upload of which 4 MiB or less are there starts from the beginning. The 256 KiB before the place where it goes on are
compared with the source first. What does not fit is deleted, and the transfer starts from the beginning. `ResumedFrom`
says where it went on. Four things it cannot see:

- a source that was rewritten within the same second, with the same length and the same bytes in those 256 KiB;
- a source that a program writes through a memory mapping, whose time Windows may leave as it was;
- a file of that name that somebody else has put there who may write to the directory;
- a crash or a power cut of the machine that keeps the `.part` file, which may then have its length without all its
  bytes.

Let one call at a time transfer a file to the same place. A second download finds the `.part` file in use and fails, but
a second upload cannot see the first, and one of the two fails in the end. A source without a time is always transferred
as a whole. When the source changes after a transfer was cut off, no later call looks for what that one has left, and it
stays until somebody deletes it.

**What the result says.** `SourceChanged` is true when the length or the time of the source changed while it was read. A
log that grew arrives up to the end that it had, but a file that was rewritten may be a mixture of both contents.
`AttributesRefused` is true when the file is whole and its times or permissions were refused.

### Trees

```csharp
var options = new SftpTransferOptions { Resume = true, PreserveTimes = true };
SftpTreeResult result = await files.DownloadTreeAsync(
    "site",
    localFolder,
    options,
    cancellationToken: cancellationToken
);
foreach (SftpTransferProblem problem in result.Problems)
{
    // As in "LinkSkipped: site/latest". The path is made of the server's names.
    ShowProblem($"{problem.Kind}: {RemoteText.Escape(problem.Path)}");
}
```

`localFolder` is a path of the application's, and `ShowProblem` a method of it. What `site` holds goes into that folder
itself, and not into a folder `site` in it. `UploadTreeAsync` goes the other way. Neither deletes anything, also not
what has no counterpart on the other side. A file that is there already is replaced, also when it is the newer one,
unless `Overwrite` is false. An upload follows a link that has the name of a file too, and the file that it leads to is
replaced, also when that lies outside the remote directory. With both options of the sample a second call brings the
copy up to date: it passes over each file whose target has the length and the time of its source, and counts it in
`UnchangedFileCount`. `MaxConcurrentFiles` files move at a time, 8 by default, which speeds up many small ones and does
nothing for large ones.

**What was left out is in `Problems`,** the first 1,000 of them, and `ProblemCount` has the number of all. An entry that
goes wrong does not stop the others. An exception ends the call when the connection ends, when the root cannot be read
or made, and when the directories pass a limit. The problems met until then are lost with the result. A replacement in
steps that stopped between two of them is also a warning in the log, so that the names of its files are not lost.

The message of a `Failure` that is a `RemoteException` can be shown as it is. That of the local system can hold a path
made of the server's names: escape it too.

| Kind | What it says |
|---|---|
| `LinkSkipped`, `LinkLoop` | It is a symbolic link. With `FollowLinks` a link counts as what it leads to, and only one that leads back to a directory it lies in is left out. A server that does not say what a link leads to has it reported as `Failed`. |
| `NameRefused` | The other side cannot hold the name, or reads it in another way. No name is ever changed. A download refuses control characters and bytes that are no text, and on Windows also a character that Windows keeps for itself, such as `:`, a dot or a space at the end, and the name of a device, such as `NUL` or `com1.txt`. |
| `NameCollision` | In a download: the name is the same here as that of an earlier entry of its directory, as `A` is after `a` on Windows and macOS, or the disk takes it for that of another file, as one without case does on Linux too, and Windows with the short name of a longer one. Whatever stands already in a folder that takes files but does not let itself be listed counts as such a file too. Nothing is replaced. An upload cannot know what the server's disk tells apart: where it is one file, the one that arrived last stays. |
| `LocalLink` | A directory is needed there, but the local folder has a link of that name. It could lead anywhere, so nothing goes through it. The folder that was given may itself be a link. |
| `NotRegular` | It is a device, a pipe or a socket. |
| `TooDeep` | The directory lies below the levels that `MaxDirectoryDepth` allows, or is a link inside eight others that were followed. |
| `Exists`, `Failed` | Something is there and `Overwrite` is false, or one of the two sides refused the entry: `Failure` has the reason. |
| `SourceChanged`, `AttributesRefused` | The file was transferred, with the flaw that the result of a single file has under this name. |

The entry can be a directory. With every kind but `AttributesRefused` nothing in it was transferred then, and what lies
in it has no problem of its own. Only with `SourceChanged` and `AttributesRefused` is the entry there, and in one case of
`Failed`: a `Failure` that is an `SftpReplaceException` is a replacement in steps that stopped between two of them, and
says which file is where.

## Forwarding ports

A forward listens on an address and passes every connection that it takes on through the SSH connection.
`AddForward` makes one, which does nothing until it is started, and `Forwards` of the connection lists them.

```csharp
// ssh -L 0:db.internal:5432. This machine listens and the server connects, so db.internal is a name of the server's
// network. The system chooses the port.
await using SshForward database = connection.AddForward(
    SshForwardRequest.Local(SshForwardAddress.Loopback(0), SshForwardAddress.Tcp("db.internal", 5432))
);

// One connection that cannot be passed on, such as when the database is down. The forward goes on. The handlers run on the
// thread pool.
database.ConnectionFailed += (_, failed) => statusBar.Show(failed.Failure.Message);

// The forward itself does not listen any more, such as when the SSH connection is lost.
database.StateChanged += (_, change) =>
{
    if (change.Failure is { } failure)
    {
        statusBar.Show(failure.Message);
    }
};
await database.StartAsync(cancellationToken);
string connectionString = $"Host=127.0.0.1;Port={database.BoundTo!.Port};Database=shop";

// ssh -R 8080:localhost:5000. The server listens and this machine connects, here to a program of its own.
await using SshForward preview = connection.AddForward(
    SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), SshForwardAddress.Loopback(5000))
);
try
{
    await preview.StartAsync(cancellationToken);
}
catch (SshForwardException e) when (e.Reason == SshForwardError.RefusedByServer)
{
    statusBar.Show("The server does not let you listen on port 8080.");
}

// ssh -D 0. A SOCKS5 proxy: each program names its own target, and the server looks the name up.
await using SshForward proxy = connection.AddForward(SshForwardRequest.Dynamic(SshForwardAddress.Loopback(0)));
await proxy.StartAsync(cancellationToken);
using var handler = new SocketsHttpHandler { Proxy = new WebProxy($"socks5://127.0.0.1:{proxy.BoundTo!.Port}") };
using var http = new HttpClient(handler);
string page = await http.GetStringAsync("http://wiki.internal/", cancellationToken);
```

`statusBar.Show` stands for the application's own way to show a text.

- **Whoever reaches the address that a forward listens on uses it, without a login.** `Loopback` is open to every
  program of every user of that machine, so listen on more only when others are meant to use the forward. A Unix
  socket (`SshForwardAddress.UnixSocket`) can be kept to one user: on Linux and macOS its file is made for the
  current user alone, and on Windows the rights of its folder decide.
- **The side that connects looks the target's name up.** That is the server for `Local` and `Dynamic`, and this
  machine for `Remote`, so `localhost` means another machine in each. Where a `Remote` forward listens is for the
  server to decide: OpenSSH listens on its loopback addresses, whatever it is asked, unless its `GatewayPorts`
  allows more. No server says so.
- **`StartAsync` returns when the forward listens.** When it cannot, it throws an `SshForwardException` with the
  reason `CannotListen` for this machine or `RefusedByServer` for the server, which never says why.
- **Two events tell what goes wrong later.** `ConnectionFailed` is one connection that could not be passed on, after
  which the forward goes on. `StateChanged` with the state `Failed` is the forward itself: it does not listen, and
  `Failure` says why. It is raised for a start that fails too, and again when a forward that has failed does so for
  another reason, but not for each try that fails like the last one. `State`, `Failure`, `BoundTo`, `Connections` and
  the counts of bytes say how the forward stands.
- **A TCP connection that is cut short is reset** and never ended in order, so no program takes a part of the data
  for all of it. A Unix socket knows no reset, and its program sees an end.
- **A `Dynamic` forward** serves the CONNECT of SOCKS5 and nothing else of it, and asks for no login. SSH has no way
  to forward UDP.
- **The file of a socket on the server may stay behind.** OpenSSH leaves it there when the forward stops, and does
  not listen on that path again until somebody has deleted it. So take a new path each time, or delete the file with
  a command. Dropbear goes on listening on a socket until the connection ends. On this machine `ReplaceSocketFile`
  deletes what stands in the way. Stop the forward that listens on a path before another one takes it, because its end
  deletes the file that stands there then.
- **`MaxChannels` connections** can go through a forward at a time, because each is a channel, and fewer while shells
  and commands hold some of the channels. Those beyond wait on this machine until a channel is free, and are refused
  on the server. One that comes while the link is being lost may be accepted and then reset.
- **On Windows the end of a Unix socket may go unnoticed.** When a program there ends its side of the connection, that
  may be seen only once the server closes the channel or the forward stops. A TCP connection has no such limit.

## Connecting through a jump host

`SshJumpRoute` reaches a host through another SSH server, as `ssh -J` does.

```csharp
// Each host is checked and logged in to from here, so the jump host sees neither the key nor what is said to the database
// host. The connection to it is made for this one and ends with it.
var jumpHost = new SshConnectionOptions(JumpHostName, "deploy", verifier)
{
    Port = jumpHostPort,
    Authentication = [new SshPublicKeyAuthentication(key)],
};
var options = new SshConnectionOptions("db.internal", "deploy", verifier)
{
    Authentication = [new SshPublicKeyAuthentication(key)],
    Route = new SshJumpRoute(jumpHost),
};
await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
```

`JumpHostName` and `jumpHostPort` say where the jump host is, `verifier` is an `IHostKeyVerifier` and `key` an
`SshPrivateKey`.

- **The jump host passes bytes on** and sees neither the login nor the content. It looks the target's name up, so a
  name of its own network works, and `localhost` is the jump host itself.
- **Each host has options of its own:** its verifier, its login, its limits and its `Progress`. While a jump host is
  connected its own `ConnectTimeout` runs, and that of the target stands.
- **A route is of one of two kinds.** One over `SshConnectionOptions`, as in the sample, connects to the jump host
  anew for each connection and closes that with it. One over an open `SshConnection` shares it with whatever else
  uses it and never closes it. A connection that has ended does not come back, so this kind is not for an
  `SshReconnectingConnection`.
- **Several jump hosts are nested:** the `Route` of a jump host's options may be another jump route, or lead through
  a proxy. `MaxJumpHosts` of the target's `Limits` is how many there may be.
- **When the jump host does not reach the target** or does not allow it, the connect fails with a
  `RemoteConnectionException` about the target, which has the `SshChannelException` inside. A failure of the jump
  host's own connect comes out as it is, and its `Endpoint` names that host. When the connection to a jump host is
  lost later, the one to the target ends with the same exception.

## Forwarding the agent

With `ForwardAgent` a program on the server, an `ssh` or a `git` say, logs in elsewhere with the keys of the agent
here, as `ssh -A` has it. `SshCommandOptions` and `SshShellOptions` have it both.

```csharp
// Whoever controls the server can sign with the keys of the agent for as long as the command runs, so forward it to hosts
// you trust that far. `agent` is SshAgentConnector.Default in most applications.
var options = new SshCommandOptions { ForwardAgent = agent };
SshCommandResult result = await connection.RunCommandAsync("git -C /srv/app pull", options, cancellationToken);
string output = Encoding.UTF8.GetString(result.StandardOutput.Span);
```

- **Whoever controls the server can sign with the keys** while a session that forwards the agent is open, though
  nobody can copy one. That is why it is off by default. To reach a host behind another one, a jump host is the
  safer way, because it has no part in the login.
- **Four requests reach the agent:** the list of its keys, a signature, `session-bind@openssh.com` and `query`.
  Everything else, such as adding a key or removing one, is answered with a failure here.
- **Each connection to the agent is bound to the SSH session first,** so an agent that knows OpenSSH's
  `session-bind` is told which host asks, and keys that were added for certain hosts alone (`ssh-add -h`) stay so.
- **Sessions of one connection that are open at the same time forward the same connector object,** because the
  server does not say which of them wants the agent. Another object is an `InvalidOperationException`. What still
  uses the agent when the last of these sessions closes is cut off.
- **A server that forwards no agent** opens the session all the same, and the refusal is a Debug line of the log. A
  connector that has not reached its agent after 30 seconds is given up, and the program on the server finds no
  agent.

## Reconnecting

`SshReconnectingConnection` connects again when its connection is lost.

```csharp
// Every attempt signs with the key. Its using stands in front of that of the connection, which therefore ends first.
using SshPrivateKey key = await SshPrivateKey.LoadAsync(keyFile, cancellationToken: cancellationToken);
var options = new SshConnectionOptions("server.example.org", "deploy", verifier)
{
    Authentication = [new SshPublicKeyAuthentication(key)],
    Route = route,
};
var policy = new SshReconnectPolicy { FirstDelay = TimeSpan.FromMilliseconds(250) };
await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
    options,
    policy,
    cancellationToken
);

// The handler runs on the thread pool, so an application with a user interface moves to its own thread.
connection.StateChanged += (_, change) => statusBar.Show($"{change.State}");

// The forward moves to each new connection by itself.
SshForward database = connection.AddForward(
    SshForwardRequest.Local(SshForwardAddress.Loopback(0), SshForwardAddress.Tcp("db.internal", 5432))
);
await database.StartAsync(cancellationToken);

// A shell does not. Whatever ran in it is lost with its connection, and the next one is a new program.
bool hasEnded = false;
while (!hasEnded)
{
    // Throws the reason once there will be no other connection.
    SshConnection current = await connection.WaitForConnectionAsync(cancellationToken);
    try
    {
        await using SshShell shell = await current.OpenShellAsync(cancellationToken: cancellationToken);
        await window.RunAsync(shell, cancellationToken);
        hasEnded = true;
    }
    catch (RemoteException) when (connection.Current != current)
    {
        // The link is gone, and not only this shell has failed: wait for the next one.
    }
}
```

`keyFile`, `verifier` and `route` are the application's, and so are `statusBar.Show` and `window.RunAsync`, which
shows a shell until it ends and throws what reading it throws.

- **What the options hold is used at every attempt:** the keys, the secrets, the agent connectors, the verifier and
  the route. So it may be disposed only once `Closed` has ended, and the `using` of the key stands in front of the
  `await using` of the connection. The callbacks are asked again too, whether somebody is there to answer or not.
- **Only a failure that is transient leads to another attempt.** A host key that is not accepted, a login that is
  refused or a broken protocol is the end, and `Closed` has the cause. The first connect is not repeated either:
  `ConnectAsync` throws as that of `SshConnection` does.
- **A jump host on the way is given to `SshJumpRoute` by its options.** A route over an open `SshConnection` cannot
  make that connection again: once it is lost, the next attempt fails for good and the object stops.
- **The options are those of the first connect,** the target's and those of every jump host, behind a proxy too. To
  change the objects afterwards changes nothing here. A route of the application's own is used as it is, with what is
  in it.
- **The wait before attempt n** is a random part, between a half and the whole, of `FirstDelay` times 2ⁿ⁻¹ and at
  most of `LongestDelay`: one second and 60 seconds by default. The count begins again only after a connection that
  has lasted `LongestDelay`. `MaxAttempts` ends it, and is null, for no limit, by default.
- **What was opened on the lost connection fails with it:** shells, commands, subsystems and tunnels. The
  application opens them anew on the connection that `WaitForConnectionAsync` returns.
- **A forward moves to the next connection.** One that had listened starts again by itself, asks for the port that
  it had, and is tried again after the delays of the policy when it cannot listen. Only a forward on a socket of the
  server is asked for once, because the file of the old one may be in its way.
- **`Current` belongs to this object,** and an application that disposes it stops the whole.

## Reading ssh_config

`SshHostResolver` reads the files that OpenSSH reads, so a host that the user reaches with `ssh web` is reached by
the same name here.

```csharp
// One resolver serves the whole application. Without a configuration it reads the files that OpenSSH reads.
var resolver = new SshHostResolver(configuration)
{
    ConfirmHostKey = window.ConfirmAsync,
    AskPassphrase = window.AskPassphraseAsync,
    AskPassword = window.AskPasswordAsync,
};

// Throws an SshConfigurationException at a line that must not be passed over, such as a ProxyCommand.
SshResolvedHost host = await resolver.ResolveAsync("web", cancellationToken);
foreach (SshUnappliedDirective line in host.NotApplied)
{
    // The texts are those of the file, control characters included.
    string place = $"{RemoteText.Escape(line.Directive.File)}, line {line.Directive.Line}";
    window.Show($"{place}: {RemoteText.Escape(line.Directive.Keyword)} is not applied.");
}

// The files know nothing of a proxy of the application's. It stands in front of the host that is dialled first.
(host.JumpHosts.Count > 0 ? host.JumpHosts[0] : host.Options).Route = proxy;
await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, cancellationToken);
foreach (SshForwardRequest request in host.Forwards)
{
    try
    {
        await connection.AddForward(request).StartAsync(cancellationToken);
    }
    catch (SshForwardException e)
    {
        // ssh goes on without a forward too.
        window.Show(e.Message);
    }
}

await using SshShell shell = await connection.OpenShellAsync(host.ShellOptions, cancellationToken);
await window.RunAsync(shell, cancellationToken);
```

`configuration` is an `SshConfiguration` over other files than OpenSSH's, `proxy` a `ConnectionRoute`, and `window`
the application's window, with its questions and its terminal. Beside the callbacks of the sample the resolver has
`AnswerPrompts`, which answers what a server asks at a keyboard-interactive login, `ChangePassword`, which gives a
new password in place of one that has expired, and `KnownHostsWriteFailed`, which is told of a host key that
could not be stored. `Progress`, `Banner` and `Limits` are set on each host, those of `JumpHosts` and `Options`.

- **The files** are `~/.ssh/config` and then `/etc/ssh/ssh_config`, on Windows `.ssh\config` in the user's profile
  and `%ProgramData%\ssh\ssh_config`. They are read again for each host. What they do not set keeps the module's
  default and not OpenSSH's.
- **A file that others can write to is refused,** also one that an `Include` names; `chmod go-w` puts it right. On
  Linux and macOS its permissions alone count, because .NET cannot read who owns a file. A file that the application
  names itself is not checked.
- **No command of a file is ever run.** A `ProxyCommand` or a `Match exec` stops the resolver.
- **A line stops the resolver** when leaving it out could send the connection elsewhere, offer an algorithm that the
  file excludes, or check the host's key less. The `SshConfigurationException` has all such lines in `NotApplied`.
  With `AllowUnapplied` each of them is a warning in the log, and the module's default takes its place: with a
  `ProxyCommand` the connection goes straight to the host. A `RefuseConnection` alone stops the resolver all the same.
  `NotApplied` has every line that is not applied and asks for something; `IsSecurityRelevant` marks the ones that
  `AllowUnapplied` let pass.
- **A key that has changed is refused,** whatever the files say, and `ConfirmHostKey` is not asked about it.
  `StrictHostKeyChecking no` is taken for `accept-new`: the key of a new host is stored without a question.
- **A `HostKeyAlias` stands for the host** where its key is looked up and stored. It is then the `Endpoint` of a
  prompt and of an `SshHostKeyException`, with port 22.
- **A `ProxyJump` belongs under a `Host` line.** One that holds for every host holds for the jump host too, and the
  way there is then a circle, which is refused.
- **One resolver serves the whole application.** The hosts that it resolves share what is asked about a host key, so
  a new jump host is asked about once.
- **The forwards and the command are for the application to start.** `ShellOptions.Command` has the `RemoteCommand` when
  the files ask for a terminal with `RequestTTY`. Without one it is run with
  `RunCommandAsync(host.RemoteCommand, host.CommandOptions)`, as `ssh` does it.
- **Nobody checks who owns the pipe of an `IdentityAgent` line** on Windows, nor that of the default agent, as Windows'
  own `ssh.exe` does not. When the agent is not running, another user of the computer can stand in for it and learn
  which hosts and users are logged in to; no key goes there. That holds for the line that Pageant writes too:
  `PageantConnector` of `Darkraise.Win32UI` is the way that checks the owner (On Windows). A pipe's name with a part
  that is `.` or `..`, which could lead to another computer, is refused.
- **The name that is resolved never works as a pattern.** Where it, or a user's, holds a `*`, `?` or `[`, an
  `Include` that would put it into a path is left out. The comparisons of names with patterns are bounded as well:
  files that need more than 2²⁸ steps, about a second, are refused.

**Certificates and security keys.** Certificates come from the `CertificateFile` lines or, without one, from
`<path>-cert.pub` beside each key file; `CertificateFile none` turns both off. The files of security keys
(`id_ecdsa_sk`, `id_ed25519_sk`, or an `IdentityFile` that holds one) pick keys of the agent, and when no agent has the
key, the login says to add it with `ssh-add`. `SecurityKeyWait` of the resolver is told when one is to sign. An
authority may have signed a host's certificate with any algorithm that certificates have, whatever `HostKeyAlgorithms`
says, unless a `CASignatureAlgorithms` line names fewer. With `StrictHostKeyChecking accept-new`, `no` or `off` the key
of a new host that a `@cert-authority` line covers is not stored unasked, which is stricter than `ssh`: the application
is asked, and without a callback or with `BatchMode yes` the key is rejected. That holds for a line of a revoked or an
unknown authority too, and a line `@cert-authority *` covers every host.

**A renewed certificate is found without resolving again.** The certificates and the public halves of the keys are read
at every login, so an `SshReconnectingConnection` comes back with a certificate that was renewed, or with a key that was
replaced together with its certificate. A file that cannot be read then is passed over, and only the log says so. Which
ways to log in there are is settled when the host is resolved: a key file that was missing then, or under
`IdentitiesOnly` the first certificate or public half where there was none, is found by resolving the host again.

**With a `CertificateFile` line an encrypted PEM file without its `.pub` is opened first,** and its passphrase asked
for, because nothing says which key it holds. Without such a line the certificate beside the file says it.

**Old algorithms** are allowed where a line of the user's file writes their names out, `HostKeyAlgorithms +ssh-rsa`
say, because there the user makes the exception for that host. A pattern never stands for one: `HostKeyAlgorithms *` and
`PubkeyAcceptedAlgorithms +ssh-*` bring none in. `RequiredRSASize` may go down to 1,024; a smaller number counts as
1,024 and is reported. In `CASignatureAlgorithms` the name `ssh-rsa` is one that the module does not have. Each line
that allows such a name or a size below 2,048 is a warning to the resolver's `Logger`, with the file, the line and the
names. Nothing more is read into the file: a host that also needs an algorithm that the file does not name ends in an
`SshAlgorithmException`, or, where the login needs `ssh-rsa`, in an `SshAuthenticationException` (Old servers).

**The system's file allows no old algorithm**, because nobody who uses the application made that exception; `ssh` makes
no such difference. A line of that file goes without the old names, a line that names nothing else leaves the module's
own list in force, and a `RequiredRSASize` below 2,048 counts as 2,048. The line is in `NotApplied`. It is a warning too
when somebody meant the exception: when the line adds the name with `+` or `^`, has nothing else to offer, or is a
`RequiredRSASize`. The warning says how to allow it for one server: the user writes that one name under a `Host` block of
the user's own file, or the application chooses `SshAlgorithms.Legacy`. The policies of RHEL and Fedora name some of these
algorithms in plain lists, for every host, and are no warning. An included file is the user's or the system's as the one
that includes it is, wherever it lies. Of two files that an application hands to `SshConfiguration` the first is the
user's.

### What it applies

These are the options of OpenSSH 10.6. A line of an option that is never applied is reported only when it asks for
something: `no`, `none` and `false` do not. For `ProxyCommand`, `KnownHostsCommand` and `RevokedHostKeys` that is
`none` alone, because `ssh` would run a command of the name `false`. Two options say something with each of these words:
`SessionType none` is reported, and `RefuseConnection no` refuses the connection with the text `no`.

- **Applied:** `BatchMode`, `ClearAllForwardings`, `ConnectTimeout`, `DynamicForward`, `ForwardAgent`,
  `GatewayPorts`, `HashKnownHosts`, `Host`, `IdentitiesOnly`, `IdentityAgent`, `IdentityFile`, `CertificateFile`,
  `IgnoreUnknown`, `KbdInteractiveAuthentication`, `LocalForward`, `Match`, `NumberOfPasswordPrompts`,
  `PasswordAuthentication`, `PreferredAuthentications`, `PubkeyAuthentication`, `RekeyLimit`, `RemoteCommand`,
  `RemoteForward`, `RequestTTY`, `SendEnv`, `ServerAliveCountMax`, `ServerAliveInterval`, `SetEnv`,
  `StreamLocalBindUnlink`, `Tag`.
- **Applied, and stops the resolver when that is impossible:** `AddressFamily`, `BindAddress`, `BindInterface`,
  `CanonicalDomains`, `CanonicalizeFallbackLocal`, `CanonicalizeHostname`, `CanonicalizeMaxDots`,
  `CanonicalizePermittedCNAMEs`, `Ciphers`, `GlobalKnownHostsFile`, `HostKeyAlgorithms`, `HostKeyAlias`, `Hostname`,
  `Include`, `KexAlgorithms`, `MACs`, `Port`, `ProxyJump`, `PubkeyAcceptedAlgorithms`, `CASignatureAlgorithms`,
  `RequiredRSASize`, `StrictHostKeyChecking`, `User`, `UserKnownHostsFile`.
- **Never applied, and stops the resolver:** `CheckHostIP`, `KnownHostsCommand`, `ProxyCommand`, `RefuseConnection`,
  `RevokedHostKeys`.
- **Never applied, and reported:** `AddKeysToAgent`, `AFSTokenPassing`, `ChannelTimeout`, `Cipher`, `Compression`,
  `CompressionLevel`, `ConnectionAttempts`, `ControlMaster`, `ControlPath`, `ControlPersist`,
  `EnableEscapeCommandline`, `EnableSSHKeysign`, `EscapeChar`, `ExitOnForwardFailure`, `FallBackToRsh`,
  `FingerprintHash`, `ForkAfterAuthentication`, `ForwardX11`, `ForwardX11Timeout`, `ForwardX11Trusted`,
  `GlobalKnownHostsFile2`, `GSSAPIAuthentication`, `GSSAPIDelegateCredentials`, `HostbasedAcceptedAlgorithms`,
  `HostbasedAuthentication`, `IPQoS`, `KbdInteractiveDevices`, `KerberosAuthentication`, `KerberosTGTPassing`,
  `LocalCommand`, `LogLevel`, `LogVerbose`, `NoHostAuthenticationForLocalhost`, `ObscureKeystrokeTiming`,
  `PermitLocalCommand`, `PermitRemoteOpen`, `PKCS11Provider`, `Protocol`, `ProxyUseFdpass`, `RhostsAuthentication`,
  `RhostsRSAAuthentication`, `RSAAuthentication`, `SecurityKeyProvider`, `SessionType`, `StdinNull`,
  `StreamLocalBindMask`, `SyslogFacility`, `TCPKeepAlive`, `Tunnel`, `TunnelDevice`, `UpdateHostKeys`,
  `UsePrivilegedPort`, `UserKnownHostsFile2`, `UseRoaming`, `UseRsh`, `VerifyHostKeyDNS`, `VersionAddendum`,
  `VisualHostKey`, `WarnWeakCrypto`, `XAuthLocation`.
- **Never applied, reported, and not OpenSSH's own:** `GSSAPIClientIdentity`, `GSSAPIKexAlgorithms`,
  `GSSAPIKeyExchange`, `GSSAPIRenewalForcesRekey`, `GSSAPIServerIdentity`, `GSSAPITrustDns`, `UseKeychain`.
- **Older names, which count as the present ones:** `ChallengeResponseAuthentication`, `DSAAuthentication`,
  `HostbasedKeyTypes`, `IdentityFile2`, `KeepAlive`, `PubkeyAcceptedKeyTypes`, `SkeyAuthentication`,
  `SmartcardDevice`, `TISAuthentication`.

A criterion of `Match` that nobody knows stops the resolver, and so does an option that is on none of these lists,
unless `IgnoreUnknown` names it.

## Telnet and raw TCP

Nothing in a Telnet or a raw TCP session is encrypted: whoever is on the way to the host reads all that is typed and
shown, a password included, and can change it. Nor does anything prove which host has answered. Where the host has SSH,
take that. These two are for what has nothing else: switches, console servers in front of serial lines, boards and
emulators that give their console on a port.

- **`TelnetTerminal`** is for a server that speaks Telnet. The two sides agree on who shows what is typed, a server
  that wants to know is told the kind and the size of the terminal, and it can be sent a break and the commands of
  `TelnetCommand`.
- **`TcpTerminal`** is for a port without a protocol. Every byte goes through as it is, both ways: a return goes out
  alone, a new size is told to nobody, and `SendBreakAsync` returns false. The commands of a Telnet server would show
  in it as characters.

Both are an `ITerminalChannel` and go by a `ConnectionRoute`, so also through a proxy. An `SshJumpRoute` leads
through an SSH connection, which encrypts the session as far as that server. `Limits`, `Logger` and `Progress` of
the options are what they are for SSH.

A connect is over when the TCP connection stands, for which it has `ConnectTimeout`, 30 seconds by default. There is
no handshake to wait for, so nothing says that a Telnet server is at the other end. Nor is there a login: a server
asks for the name and the password in the text of the session, and the user types them.

When the far end closes the connection, reads return what is left of the output and then 0, and `Completion` gives an
empty `TerminalExit`, because neither protocol says how a program ended. A write is then a `RemoteConnectionException`
that is not transient. Disposing a terminal gives what was written a second to leave, and takes at most two.

### A Telnet session

```csharp
var options = new TelnetTerminalOptions("switch.example.org") { Route = route, Size = new TerminalSize(120, 40) };
await using TelnetTerminal terminal = await TelnetTerminal.ConnectAsync(options, cancellationToken);

// The server may have changed the mode before the handler was there, so it is also read once.
terminal.ModeChanged += (_, _) => screen.Post(ShowMode);
screen.Post(ShowMode);
void ShowMode() => screen.ShowTyping(!terminal.Mode.ServerEchoes);

// The return goes out as a line end, CR LF.
await terminal.WriteAsync("show version\r"u8.ToArray(), cancellationToken);

// The user has made the window wider.
await terminal.ResizeAsync(new TerminalSize(132, 40), cancellationToken);
```

`route` is the `ConnectionRoute` to the server. `screen.Post` and `screen.ShowTyping` are methods of the application: the
first runs a call on its own thread, one after the other.

- **`Mode` says what the server expects of the application,** and `ModeChanged` tells of each new one. While
  `ServerEchoes` is false, the application shows what is typed. While it is true the application never does, not even
  when nothing comes back, as at a password prompt. While `CharacterAtATime` is true, each key is sent as it is typed;
  while it is false, the user edits a line and the application sends it whole.
- **`ModeChanged` is raised on the loop that receives,** so a handler must return at once, and an application with a user
  interface moves to its own thread. It is an event of the session, so two sessions with the same options do not hear
  each other's. What was agreed on before a handler was added is not told again: read `Mode` after adding it.
- **A return is a line end** and goes out as CR LF. Some console servers hand the line feed on to the serial line,
  where each return then counts twice. For them `LineFeedAfterReturn = false` sends CR NUL. A return and a line feed
  that belong together go into one write.
- **The session begins with what it can do,** because some servers wait for that. A service that does not speak Telnet
  takes these offers for input: `OfferOptions = false` sends none, and waits until the server asks. That is also the
  setting for a service that says its text and closes without reading: the offers it leaves unread reset the
  connection, and the session ends as a lost one, behind the text or even without it.
- **`Environment` is for every server that asks,** and crosses in clear like all else, so a password has no place in
  it. No other variable of the machine is sent. The variables are better few and short, because each answer that waits
  for a server which asks and does not read holds a copy of them.

### A raw TCP session

```csharp
var options = new TcpTerminalOptions("whois.example.org", 43) { Route = route };
await using TcpTerminal terminal = await TcpTerminal.ConnectAsync(options, cancellationToken);

// Every byte goes out as it is, so the line brings its own line end.
await terminal.WriteAsync("example.org\r\n"u8.ToArray(), cancellationToken);

byte[] buffer = new byte[4096];
int read;
while ((read = await terminal.ReadAsync(buffer, cancellationToken)) > 0)
{
    answer.Write(buffer, 0, read);
}
```

`route` is the `ConnectionRoute` to the host, and `answer` a stream. The loop ends when the host closes the
connection.

### When the other end is gone

`KeepAliveInterval`, 30 seconds by default, is TCP's own keep-alive: after so long a silence the system asks the other
end whether it is there. One that is gone shows after four intervals, two minutes by default, as a transient
`RemoteConnectionException`. When a key was typed into the dead connection, the system waits for its acknowledgement
and asks nothing meanwhile, and Linux gives up only after about 15 minutes.

The end that is asked is that of the TCP connection. With a proxy it is the proxy, whatever has become of the host. A
route that leads through an SSH connection has the keep-alive of that one.

A proxy or a jump host may also drop a session in which nothing is sent for a while. An application that wants to keep
a Telnet session there sends `SendCommandAsync(TelnetCommand.NoOperation)` on a timer of its own. The module does not
do it unasked, because not every console takes it well: that of QEMU loses the key that is typed next. A raw TCP
session has nothing that it could send.

## On Windows

What needs Windows is in `Darkraise.Win32UI`, in the namespace `Darkraise.Win32UI.Remote`. Its README has a section for
each:

- [Serial ports](../../Darkraise.Win32UI/README.md#serial-ports): `SerialTerminal`, a COM port as an `ITerminalChannel`.
- [Pageant](../../Darkraise.Win32UI/README.md#pageant): `PageantConnector`, the `SshAgentConnector` for PuTTY's agent.
  It asks only an agent that runs as the user of the program.
- [Secret storage](../../Darkraise.Win32UI/README.md#secret-storage): `WindowsSecretStore`, an `IRemoteSecretStore` over
  the user's Credential Manager.

## Certificates

A certificate is a public key together with what an authority says about it, whose key it is and how long that holds,
signed by the authority. A host that has one needs no entry of its own in a `known_hosts` file, and a user who has one
needs no line of their own on each host. The certificates are those of OpenSSH, which `ssh-keygen -s` makes, for every
type of key that the module knows.

```csharp
// One line of the file stands for all hosts that the authority has certified, also for those that come later:
// @cert-authority *.example.com ssh-ed25519 AAAA...
var verifier = new KnownHostsVerifier(new KnownHostsFile(knownHosts), AskAboutKeyAsync) { ReadOnlyFiles = [] };
options.HostKeyVerifier = verifier;

// The user's certificate stands beside the key file, in id_ed25519-cert.pub, and is offered in front of the key.
options.Authentication = [new SshPublicKeyAuthentication([keyFile])];
await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);

// Null when the user has accepted the key of the host instead.
SshCertificate? shown = connection.Info.HostCertificate;

async ValueTask<HostKeyAnswer> AskAboutKeyAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
{
    string question = $"{prompt.Context.Endpoint} is new. Is this its key? {prompt.Context.Fingerprint}";
    if (prompt.CertificateProblem is { } problem)
    {
        // An authority of the file covers this host, so a certificate should have answered the question. Somebody who
        // only pretends to be the host has none either.
        question = $"It has no valid certificate ({problem}), and it should have one. {question}";
    }

    bool isRight = await AskUserAsync(question, cancellationToken);
    return isRight ? HostKeyAnswer.AcceptOnce : HostKeyAnswer.Reject;
}
```

`knownHosts` and `keyFile` are the paths of two files, and `AskUserAsync` is a dialog of the application.

For hosts:

- **A `@cert-authority` line** names a key whose certificates are trusted for the hosts it covers, on every port where
  it names none, unless a `@revoked` line holds that key. A host with such a certificate is accepted without a
  question, whatever its key is, and nothing is stored. The certificate has to be over this very key, a host's, valid
  now and for this name, without a critical option, and signed with an algorithm that the connection allows. One that
  names no host at all is valid for none.
- **A certificate that does not count** leaves the key to be judged by itself, as though it had come alone.
  `HostKeyPrompt.CertificateProblem` says why it does not count, and is `Missing` when the host showed none. It is
  null only for a host that no authority covers. A callback that accepts new hosts by itself accepts only those: a
  host that an authority covers should have a certificate, and somebody who pretends to be that host has none.
- **An authority that is revoked,** or whose type the module does not know, vouches for nobody and still covers its
  hosts. So one of them is asked about all the same, with the problem `Missing` or `UntrustedAuthority`. When its
  certificate is one of a revoked authority, it is refused without a question.
- **A line `@cert-authority *`** covers every host. Each new one that has no certificate then comes with the problem
  `Missing`.
- **A verifier of the application's own** names `SshCertificate.KeyTypes` in `GetKnownKeyTypesAsync`, in front of the
  types of the keys it knows, for a host that one of its authorities covers: a host that has a key as well shows its
  certificate only then. In `VerifyAsync` it answers `AcceptCertificate` when `HostKeyContext.CheckCertificate` finds
  no problem, and `Accept` when it trusts the key itself. The connection checks the certificate once more, but not
  whether the authority is trusted for the host or whether the certificate names it: that look is the verifier's. One
  that leaves it out takes any host of the authority for any other. When a certificate that it has accepted names
  another host, a line of the log says so.
- **Whoever listens learns that an authority covers the host,** because the client then names the certificates first
  among the algorithms it offers, before anything is encrypted. The order can tell as much about a host whose key is
  known.
- **What was trusted** is in `Info.HostCertificate`: the certificate, or null when it was the key. A certificate that
  runs out while the connection is open does not end it.

For users:

- **A certificate is offered in front of its key,** and the key has its turn when the server refuses it. It comes from
  `<file>-cert.pub` beside the key file, where `ssh-keygen` puts it, from a PuTTY file, from the agent, or from the
  `Certificates` of `SshPublicKeyAuthentication` and `SshAgentAuthentication`. With a list of `Certificates`, an empty
  one too, `SshPublicKeyAuthentication` does not look beside the key files. `SshCertificate.Parse` reads the text of
  such a file. The attempt of a certificate has its name in `CertificateId`.
- **Only the server knows whether it is valid** for this user, now and from this address. One that names no user is good
  for every user at OpenSSH 8.9 and for none at 10.6. A certificate that is damaged, a host's, or over another key is
  passed over, and a line of the log says why. For a key that `SshPrivateKey.LoadAsync` has loaded, `CertificateFailure`
  says it.
- **An encrypted key file of an older format** does not show which key it holds. Without a `.pub` file beside it the
  certificate in `<file>-cert.pub` and the key in it are offered first, and the file is opened for its own key when
  the server takes neither. A certificate left over from an older key therefore costs up to two refused tries, and
  servers allow only a few: remove it.

What a certificate says is text of the other side: pass `KeyId`, `Principals` and `CriticalOptions` through
`RemoteText.Escape`. While `IsSignatureVerified` is false nobody vouches for any of it, the name of the authority included.
That is so where the module cannot check the authority's signature: of a type that it does not know, or made with
SHA-1, as before OpenSSH 8.2.

## Security keys

A security key is a small device that keeps its private key to itself and often signs only when somebody touches it.
The module uses one through the SSH agent, which speaks to the device and asks for its PIN. `ssh-keygen` makes such
keys as the types `ed25519-sk` and `ecdsa-sk`.

```csharp
// The agent holds the key. `agent` is SshAgentConnector.Default in most applications.
options.Authentication = [new SshAgentAuthentication(agent) { SecurityKeyWait = wait => _ = ShowAsync(wait) }];
await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);

// The login goes on when this waits for the first time. The wait is over in every case: the key was touched, its owner
// has declined, or the server has lost its patience.
async Task ShowAsync(SshSecurityKeyWait wait)
{
    ShowMessage($"Touch your security key to log in to {wait.Endpoint.Host}.");
    await wait.Completion;
    HideMessage();
}
```

`ShowMessage` and `HideMessage` stand for the application's own message.

- **The callback comes for every security key,** because nothing says beforehand whether this one wants a touch, a PIN
  or neither. The server has said by then that it takes the key, and the agent is asked when the callback has
  returned. The wait counts against none of the times of Connecting. The server's own limit ends it, two minutes for
  the whole login with OpenSSH.
- **Security keys come last** among the keys of an agent, so that nobody has to touch one while another key would do.
- **An agent that does not sign,** because its user declined or nobody touched the key in time, does not end the
  login. The attempt is `NotSigned`, and the next way has its turn. No agent is asked for that key again, by itself or
  by a certificate, unless the server accepts something else first and wants more. A key file that holds it still
  offers it.
- **The file of a security key** (`id_ed25519_sk` say) holds nothing to sign with. As a key file it is refused with
  the advice to add it to the agent with `ssh-add`. When an agent has offered that key already, the file is passed over.

## PuTTY key files

A `.ppk` file that PuTTYgen wrote is a key file like any other, for `SshPublicKeyAuthentication` and for
`SshPrivateKey`.

- **What is read:** the versions 2 and 3 of the format, encrypted or not, with an Ed25519, an ECDSA or an RSA key. A
  file that holds a certificate brings it along. A file of version 1, which only snapshots of PuTTY before 0.52 wrote,
  is refused: load it in PuTTYgen and save it again.
- **The passphrase** is asked for only when the server would take the key, because the public half stands in the
  clear. In a file that is not encrypted nothing but a checksum protects the key, so whoever can read the file has it.
- **How long opening takes** is for the file to say. Version 3 makes the keys of the passphrase with Argon2:
  `MaxKeyDerivationMemory`, `MaxKeyDerivationWork` and `MaxKeyDerivationParallelism` cap the memory, the memory times
  the passes over it, and the lanes. PuTTYgen's own files ask for 8 MiB, up to about 0.3 GiB of work and one lane, far
  below the defaults. A file that asks for more is an `SshKeyException` with the reason `TooLarge`, which names the
  member.

Decrypting a key file is not negotiation: a PuTTY file uses AES-256-CBC, and a version 2 file also SHA-1 and HMAC-SHA-1,
because its format says so; these uses are in the key file readers alone, and no connection reaches them.

## Algorithm policy

`SshAlgorithms` lists the algorithms that a connection may use, each kind in the order of preference. An algorithm is
named by a member, never by a string that the module might not know. `SshAlgorithms.NameOf` gives the name on the wire,
for display.

- **`Modern`** is the default. Key exchange: `mlkem768x25519-sha256`, `curve25519-sha256` and its older name
  `curve25519-sha256@libssh.org`, `ecdh-sha2-nistp256`, `-nistp384` and `-nistp521`. Host keys and login keys, alone
  or in a certificate, and the keys of authorities: `ssh-ed25519`, `ecdsa-sha2-nistp256`, `-nistp384` and
  `-nistp521`, `rsa-sha2-512`, `rsa-sha2-256`, `sk-ssh-ed25519@openssh.com` and `sk-ecdsa-sha2-nistp256@openssh.com`.
  Ciphers: `aes256-gcm@openssh.com`, `aes128-gcm@openssh.com`, `chacha20-poly1305@openssh.com`, `aes256-ctr` and
  `aes128-ctr`. The two in counter mode go with `hmac-sha2-512-etm@openssh.com` or `hmac-sha2-256-etm@openssh.com`.
  On a processor without AES instructions ChaCha20-Poly1305 is the first cipher. RSA keys have at least 2,048 bits
  (`MinimumRsaKeySize`).
- **`Legacy`** is for one old server that `Modern` does not reach, and nothing but the program's own choice brings it
  into play (Old servers below). It holds what `Modern` holds, in the same order, and behind that, for servers that have
  nothing better: `diffie-hellman-group16-sha512`, `diffie-hellman-group18-sha512`, `diffie-hellman-group14-sha256`,
  `diffie-hellman-group-exchange-sha256` and `diffie-hellman-group14-sha1` for the key exchange;
  `hmac-sha1-etm@openssh.com`, `hmac-sha2-512`, `hmac-sha2-256` and `hmac-sha1`; and `ssh-rsa`, which is RSA with SHA-1,
  for host keys and login keys, and never for a certificate. RSA keys have at least 1,024 bits. The ciphers are those of
  `Modern`.
- **A list of one's own** starts from `Modern`: `new SshAlgorithms { Ciphers = [SshCipherAlgorithm.Aes256Gcm] }` changes
  the ciphers and leaves the rest.
- **Certificates have lists of their own,** which follow the others while they are null. `HostCertificates` is then
  `HostKeys`, `UserCertificates` is `UserKeys`, and `AuthoritySignatures`, by which an authority may have signed the
  certificate of a host, is `HostKeys` as well, or every algorithm that certificates have when `HostKeys` names none of
  them. So whoever narrows the list of keys narrows what is taken in a certificate too. With an empty list of certificates none is taken, and with an empty list of keys nothing but
  certificates. The offer to a host has three groups: the certificates whose types the verifier has named, the keys,
  and the other certificates. This is why a host that has both shows its certificate only to a verifier that asks for
  one.
- **No algorithm in common** is an `SshAlgorithmException`, a `RemoteProtocolException` that names both lists. `Modern`
  is narrower than OpenSSH's lists: finite-field Diffie-Hellman, `ssh-rsa` with SHA-1, a MAC over the plain text and
  `hmac-sha1-etm@openssh.com` are in `Legacy` alone. No profile has `sntrup761x25519-sha512`, a second lattice method
  that OpenSSH ranks below ML-KEM; `aes192-ctr`, which every server that has it offers with 128 or 256 bits too; or the
  UMAC MACs. `ssh-mldsa44-ed25519` is left out as well: a login of today cannot be forged with a machine of tomorrow,
  so unlike a key exchange it needs no protection yet, and OpenSSH gives a host the older keys beside that one.
- **Strict key exchange** is always offered, and enforced whenever the server offers it. Without it
  `chacha20-poly1305@openssh.com` is not negotiated, because a connection under it could lose packets unnoticed (the
  Terrapin attack, CVE-2023-48795).
- **Never offered or negotiated, by `Legacy` either:** SSH protocol 1; the `none` cipher and MAC; CBC ciphers; RC4;
  3DES; DSA; `diffie-hellman-group1-sha1`, whose group has 1,024 bits; MACs with MD5; compression; GSSAPI; host-based
  authentication. Recent weaknesses of SSH clients cluster in exactly these, and OpenSSH has removed or disabled most
  of them. Decrypting a key file is not negotiation: a PuTTY file uses AES-256-CBC, and a version 2 file also SHA-1
  and HMAC-SHA-1, because its format says so; these uses are in the key file readers alone, and no connection reaches
  them. The older encrypted PEM files, whose key derivation is MD5, are read there too.

### Old servers

A router, a switch or a server that nobody updates may have nothing that `Modern` allows, or an RSA host key that is too
short for it. The connect then ends in an `SshAlgorithmException`: `Kind` says what was missing, `ClientAlgorithms` and
`ServerAlgorithms` are the two lists, and `LegacyWouldHelp` says whether `SshAlgorithms.Legacy` has an algorithm of
every kind in common with the server and `Modern` has not, or, for an RSA host key that is too short, whether it has the
1,024 to 2,047 bits that `Legacy` alone takes. It is no advice: whoever sits on the path can make it true.
The host key and the login can still fail then. The module never turns to that profile by itself.

```csharp
var host = new RemoteEndpoint(options.Host, options.Port);
SshConnection connection;
try
{
    connection = await SshConnection.ConnectAsync(options, cancellationToken);
}
catch (SshAlgorithmException refused) when (refused.LegacyWouldHelp && refused.Endpoint == host)
{
    // It may be an old device, or somebody on the path: a person decides, once for each host.
    if (!await askUser(refused, cancellationToken))
    {
        throw;
    }

    options.Algorithms = SshAlgorithms.Legacy;
    connection = await SshConnection.ConnectAsync(options, cancellationToken);
}
```

- **A person decides, once for each host.** When the exception comes, the server has proved nothing. Anybody on the path
  can send the lists of an old server and hope that the user gives in to weaker algorithms. So keep the answer with the
  host, and use `Legacy` for that host alone. A host that has connected with `Modern` before and seems to need `Legacy`
  now is to be treated like one that shows another key than before.
- **A jump host that is too old** is refused in the same call, and `Endpoint` names it. Change the options of that hop,
  never those of the target: a yes would weaken the wrong connection, and the connect would fail as before. This is why
  the sample compares `Endpoint`.
- **A connection that uses what is weak says so.** `Info.UsesLegacy` is the one thing to ask for a mark beside the
  connection: it is true when something in use is there by `Legacy` alone, an algorithm or an RSA key of fewer than 2,048
  bits: the host's, the user's, or that of the authority whose certificate the host was accepted by. `Info.LegacyAlgorithms` names the algorithms: those of the key exchange, and `ssh-rsa`
  when the login was signed with it. It does not name a short key, whose size is in a warning in the log. A connection
  under `Legacy` that uses nothing old says nothing. `Info` is that of the first key exchange: when a later one agrees on
  something old that the first had not, a warning names it. The `Info` of a jump host is not reachable from the connection
  behind it: the warning in the log names the jump host.
- **The login may need the profile too.** `LegacyMightHelp` of an `SshAuthenticationException` is true when the server
  refused an RSA key and may be one that takes it with SHA-1 only. It is a guess, and the same question to the same
  person. After a yes, set `options.Algorithms` to `options.Algorithms`
  `with { UserKeys = [.. options.Algorithms.UserKeys, SshSignatureAlgorithm.RsaSha1] }`: that allows this and nothing else.
- **Name the one RSA key, or put the password first.** A server that has no RSA host key and does not say which
  algorithms it takes from users shows nothing of its age. With `Legacy` each RSA key that it does not know then costs
  three of its tries, and many servers hang up at the sixth, some devices at the third.
- **`Legacy` replaces the whole policy.** What an `ssh_config` or the application had narrowed in `Algorithms` is gone
  after the sample's yes. Whoever wants to keep the rest adds to it what the message of the exception names.
- **A slow device** may take longer for one key exchange than `ConnectTimeout` allows, and longer for new keys than
  `RekeyTimeout` does: raise both. With a large group this side computes for seconds too, and that counts.
- **A server that cannot exchange keys twice** hangs, or hangs up, after an hour or after 1 GiB in one direction. Set
  `RekeyAfter` to `Timeout.InfiniteTimeSpan` and `RekeyAfterBytes` to 64 GiB, its largest value. That holds back the
  requests of this side alone. A server may ask by itself, as every Dropbear does after 8 hours or after 1 GiB of both
  directions together, and gets its new keys.
- **A server that is up to date can get less than with `Modern`.** One that has ChaCha20-Poly1305 and no AES-GCM, and
  whose first message of the key exchange takes longer than half a second, gets `aes256-ctr`, with `hmac-sha2-256` when
  it has nothing better, and the warning with it. A slow line does that, and so can somebody on the path. The connection
  is sound.
- **SHA-1 in the key exchange**, by `diffie-hellman-group14-sha1` or in the host's signature by `ssh-rsa`, is weak against
  somebody on the path who can find two texts with one hash while the connection is being made. Nobody is known to be
  able to do that today.
- **What `Legacy` does not reach:** a server that has CBC ciphers alone, such as Cisco IOS before 15.4(2)T and
  15.2(1)SY; one that has `diffie-hellman-group1-sha1` alone; and one whose RSA host key has fewer than 1,024 bits. A
  newer firmware or a new key is the way out.
- **A system may refuse SHA-1 itself.** RHEL 9 and Fedora do, for signatures. `ssh-rsa` does not work there: a connect
  that agreed on it fails, and a login passes the key over, both with a message that names the system's cryptographic
  policy. `hmac-sha1` and `diffie-hellman-group14-sha1` are not signatures and work.

**The block of an old device** in the user's own `ssh_config` does the same for that one host, without a question
(Reading ssh_config):

```sshconfig
Host old-switch
    HostName 192.0.2.7
    KexAlgorithms +diffie-hellman-group14-sha1
    HostKeyAlgorithms +ssh-rsa
    PubkeyAcceptedAlgorithms +ssh-rsa
    MACs +hmac-sha1
    RequiredRSASize 1024
```

`ssh` needs fewer of these lines: OpenSSH's own lists have the four old MACs, and of the five old key exchanges all but
`diffie-hellman-group14-sha1`. Some builds have less, that of Windows no `hmac-sha1`. Where the key exchange needs a name
that the file lacks, the message of the `SshAlgorithmException` has it. A missing `PubkeyAcceptedAlgorithms` line ends in
an `SshAuthenticationException` that does not name it: `LegacyMightHelp` is the hint there. Leave out what the device does
without: `PubkeyAcceptedAlgorithms` where the login is by password, and `RequiredRSASize` where its key has 2,048 bits.

## Bounded input

`RemoteLimits` caps every quantity that a server, a proxy, an agent or a file controls. `SshConnectionOptions.Limits`
takes a changed copy, as in `RemoteLimits.Default with { MaxChannels = 64 }`.

| Member | Default | Caps |
|---|---|---|
| `MaxIdentificationLength` | 255 bytes | the server's identification line |
| `MaxLinesBeforeIdentification` | 1,024 (OpenSSH's value) | the lines in front of it |
| `MaxLineLengthBeforeIdentification` | 8,192 bytes (OpenSSH's value) | each of these lines |
| `MaxPacketLength` | 256 KiB (OpenSSH's value), at least 35,000 | a packet, as its length field says |
| `MaxNameListLength` | 32 KiB | a list of names, such as the algorithms of a server |
| `MaxPendingReplies` | 1,024 | the replies that this side owes a server that does not read them; a Telnet session counts all the answers to one read of up to 16 KiB before the first can leave |
| `MaxProxyResponseLength` | 16 KiB | the answer of a proxy |
| `MaxSubnegotiationLength` | 4,096 bytes, at least 64 | what a Telnet server puts between `IAC SB` and `IAC SE` in one go |
| `MaxKnownHostsLineLength`, `MaxKnownHostsFileLength` | 64 KiB, 64 MiB | a line of a `known_hosts` file, and the file |
| `MaxKeyFileLength` | 1 MiB (OpenSSH's value) | a private key file |
| `MaxKeyDerivationRounds` | 2,048 | the bcrypt rounds that a key file asks for |
| `MaxKeyDerivationIterations` | 10,000,000 | the PBKDF2 iterations that a key file asks for |
| `MaxKeyDerivationMemory`, `MaxKeyDerivationWork`, `MaxKeyDerivationParallelism` | 256 MiB, 4 GiB, 64 | what a PuTTY key file asks of Argon2: the memory, the memory times the passes over it, and the lanes |
| `MaxCertificateEntries` | 256 (OpenSSH's value for the principals) | the principals, the critical options and the extensions of a certificate, each |
| `MaxAgentMessageLength`, `MaxAgentIdentities` | 256 KiB, 2,048 (OpenSSH's values) | a message of an agent, and the keys that it lists |
| `MaxAuthenticationPrompts`, `MaxAuthenticationRequests` | 64, 64 | the prompts of one request of a login, and the requests of one run of a method |
| `MaxBannerLength` | 64 KiB | all banners of one login together |
| `MaxConfigurationLength`, `MaxConfigurationFiles` | 4 MiB, 1,024 | what one pass over the `ssh_config` files reads for one host: the bytes of all of them, and how many they are. A file that is included twice counts twice |
| `MaxConfigurationLineLength`, `MaxConfigurationDepth` | 64 KiB, 16 (OpenSSH's value for the depth) | a line of such a file, and how deep `Include` lines are nested |
| `MaxJumpHosts` | 16 | the jump hosts on the way to a host |
| `MaxChannels` | 1,024 | the channels that are open at a time, each connection of a forward among them |
| `InitialChannelWindow` | 2 MiB (OpenSSH's value) | what the server may send on a new channel before anybody has read from it |
| `MaxChannelWindow` | 32 MiB | what the window of one channel grows to |
| `MaxTotalWindow` | 256 MiB | the sum of all windows, which is the most that a connection buffers of what its channels receive. Each connection to a forwarded agent holds one message beside it, of at most `MaxAgentMessageLength` |
| `MaxChannelPacketLength` | 32 KiB (OpenSSH's value) | the data in one packet of a channel, as this side announces and sends it |
| `MaxSftpMessageLength` | 256 KiB (OpenSSH's value), at least 34,000 | a message to or from an SFTP server |
| `MaxSftpRequests` | 2,048 | the requests that an SFTP client has open at a time; one more waits |
| `MaxTransferWindow` | 32 MiB | what a transfer over SFTP, a whole tree included, has asked for and not used yet, or sent and not seen acknowledged |
| `MaxDirectoryEntries`, `MaxDirectoryBytes` | 1,000,000, 256 MiB (OpenSSH's value) | the entries that one listing gives, and that the download of a tree holds at a time; the memory for the names that it holds |
| `MaxDirectoryDepth` | 64 (OpenSSH's value) | the levels of directories below the root of a tree |

A member holds 1 to 1 GiB, `MaxTotalWindow` and `MaxKeyDerivationWork` up to 1 TiB. Those about channels have to fit
together, which `ConnectAsync` checks: `MaxChannelPacketLength` is at most `InitialChannelWindow` and at most
`MaxPacketLength` less 1,024, `InitialChannelWindow` is at most `MaxChannelWindow`, and `MaxTotalWindow` is at least
`MaxChannels` times `MaxChannelPacketLength`.

- A server or a proxy that passes a limit ends the connection with a `RemoteProtocolException` that names the member. It
  never becomes a lack of memory or an index out of range. More data than a window allows ends it too, and there the
  message names the channel.
- A file or an agent that passes one fails the call that reads it, and a login passes the key over.
- One channel too many fails alone, with an `SshChannelException`. The connection goes on.
- SFTP is an exception: a server that passes `MaxSftpMessageLength` ends its SFTP client and not the connection. A
  directory that passes `MaxDirectoryEntries` or `MaxDirectoryBytes` ends the one call that met it, and one below
  `MaxDirectoryDepth` is left out of its tree.
- A write to a `known_hosts` file that would pass a limit leaves the file as it was.

No buffer is sized by a number from outside before that number is checked. A few bounds are fixed: an RSA key has 1,024
to 16,384 bits and an odd public exponent from 3 to one of 64 bits, the name of a key type has 1 to 64 printable
US-ASCII characters, and over SFTP a handle has at most 256 bytes and a listed name at most 1,024.

**A forward** has fixed bounds beside `MaxChannels`. The system keeps 128 connections waiting for it (OpenSSH's
value), and each connection has two buffers of 32 KiB. A program has 30 seconds for its SOCKS5 request, and two to
leave once it was refused. The target of a `Remote` forward has 30 seconds to take a connection, and a server 10
seconds to answer that it no longer listens. A port that has to be free on every loopback address, or on every
address of the machine, is looked for ten times. When the system has no socket left for a connection, the forward
tries again after a second.

A connection that comes to the server is a channel that the server opens. It counts against `MaxChannels`, and its
window against `MaxTotalWindow`, from the moment in which the server asks for it.

## Failure model

Every failure of a host, a proxy, an agent or a key file is a `RemoteException`, which is an `IOException`. The
streams on a connection of the module throw it as it is, so code that handles the failures of streams handles it too. `IsTransient` says that
the same call, unchanged, may succeed later. Once a connection has ended, every call on it throws the exception that
ended it, and `IsTransient` then speaks of a new connect. `Endpoint` is the host or proxy that it is about, when there
is one.

| Type | What it means for a user | `IsTransient` |
|---|---|---|
| `RemoteConnectionException` | The host or the proxy could not be reached, refused, or the connection was lost. `Phase` says what the connect was doing, and is null for a connection that had been open, and also when only an SFTP session on it has ended. `DisconnectCode` and `DisconnectMessage` are the server's own words for its end. A serial port that could not be opened or was lost is one too, without an `Endpoint`. | yes for the network and for a name that was not found, but no for a name that no host can have and for an address of the other family than the one that a `DirectRoute` is held to. For a server that ends the connection, by its code: no for 1, 2, 3, 5, 7, 8, 9, 13, 14 and 15. For a proxy's refusal, yes for the SOCKS5 replies 1 and 3 to 6 and for every HTTP status of 500 to 599, which say that the proxy could not reach the host or did not say why, and no for any other. |
| `RemoteTimeoutException` | One of the times of Connecting ran out. `Phase` says which part it was, and is null only when a route of the application's own did not say it. | yes |
| `RemoteProtocolException` | The other side does not speak the protocol, broke it, passed a limit or has no algorithm in common. The last is an `SshAlgorithmException`: `Kind` and the two lists say what was missing, and `LegacyWouldHelp` whether `SshAlgorithms.Legacy` has an algorithm of every kind in common with the server and `Modern` has not, or alone takes a host key that short (Old servers). Another try ends in the same way. | no |
| `RemoteHostKeyException` | The host may not be the one it says it is. It is always an `SshHostKeyException`, with the key in `Context`, in `KnownKeys` those the host is known by and in `Status` what was known about it, `Changed` also when it shows another key in the middle of a connection, which `IsDuringConnection` tells, or null when a `known_hosts` file could not be read, when the connection takes nothing but a certificate and the host showed none that counts, or when nothing says so. | no |
| `RemoteAuthenticationException` | The user was not let in. An `SshAuthenticationException` is about the host, and has the `Attempts` and the `AcceptedMethods`; `LegacyMightHelp` is true when the server may be an old one that takes an RSA key with SHA-1 only. Any other one is about a proxy, which is its `Endpoint`. | no |
| `SshChannelException` | One shell, command or tunnel was refused, or the server has closed it. The connection goes on. `Reason` says why: `AdministrativelyProhibited`, `ConnectFailed`, `UnknownChannelType` or `ResourceShortage` when it was not opened, `RequestRefused` when the server refused the terminal, the command or the subsystem, `Closed`, or `Other` for a code of the server's own, which is in the message. | for `ConnectFailed` and `ResourceShortage` |
| `SshForwardException` | A forward does not listen, on this machine (`CannotListen`) or on the server (`RefusedByServer`), or a program asked a dynamic one for what it does not do (`UnusableRequest`). `Reason` says which. The connection goes on. | for a port of this machine that is in use |
| `SftpException` | The SFTP server refused a request, or a request cannot be made of this server or this file. The client and the connection go on. `Reason` says what kind of refusal it is, `Path` what was refused, and `ServerMessage` what the server said about it. | no |
| `SftpReplaceException` | A file on the server was being replaced in steps, and the call stopped between two of them. `OldContentPath` and `NewContentPath` say where the two contents are (Transfers). | when the connection was lost before the server had said that the new content is in place |
| `SshKeyException` | A key or a certificate could not be read. `Reason` is `Malformed`, `Unsupported`, `PassphraseRequired`, `WrongPassphrase`, `TooLarge`, or `TooSmall` for an RSA key of fewer than 1,024 bits. Only a program that loads keys itself meets it. | no |
| `SshAgentException` | An agent could not be reached (`Unavailable`), said no (`Refused`) or made no sense (`Malformed`). Only a program that uses `SshAgentClient` itself meets it. | for `Unavailable` |
| `SshConfigurationException` | An `ssh_config` file could not be read, holds what no such file may hold, or has lines that are not applied and must not be passed over, which are in `NotApplied`. The message names the file and the line. | no |

**A proxy** has the same types, and `Endpoint` is the proxy where the failure is the proxy's own. A login that it does
not take, or wants and does not get, is a `RemoteAuthenticationException`, and so is a connection that ends in place of
the proxy's answer to the user name and the password. A refusal is a `RemoteConnectionException` with the proxy's
reason. It has the host as its `Endpoint` when it is transient, because the proxy did not reach the host then, and else
the proxy. An answer that is not of its protocol is a `RemoteProtocolException`.

**A login that ends with the connection** is an `SshAuthenticationException` when the server had refused something
before, or ended the connection for a reason that will not go away: OpenSSH hangs up after too many keys. It is one
too when the connection is lost in place of the answer to a password or to what the user has typed, because some
servers hang up on a wrong one without a word: so no reconnect sends it again. A server that has refused something and
then does not answer in time ends the login in the same way. A connection that is lost earlier, while
the user types the first password say, stays a `RemoteConnectionException` with the phase `Authentication`.

What is no `RemoteException`: `OperationCanceledException` for a cancelled call, `ArgumentException` for options that
cannot work, before anything is sent, `InvalidOperationException` for a call that the object cannot take now, for a
callback of keyboard-interactive that gives another number of answers than there are prompts, which ends the login, and
for a session that forwards another agent than one that is open on the same connection,
`ObjectDisposedException` for an object that the caller has disposed, what the file system throws when a program uses
`KnownHostsFile` or `SshPrivateKey` itself or a transfer over SFTP reads or writes a local file, and whatever a callback
of the application throws. An `ArgumentException` also ends a login whose user name, password or answer is longer than a
message, 32,768 bytes. What is no exception at all: a command that ends with another status than 0, and a login method
that is refused while another one is left.

### What to tell the user

```csharp
string text = failure switch
{
    SshHostKeyException { Status: HostKeyStatus.Changed } =>
        $"{failure.Endpoint} shows another key than before. Somebody may be in between.",
    SshHostKeyException => $"The key of {failure.Endpoint} was not accepted.",
    SshAlgorithmException { LegacyWouldHelp: true } =>
        $"{failure.Endpoint} is reached only with the settings for old servers. It may be an old device, or "
            + "somebody may be in between.",
    SshAlgorithmException => $"{failure.Endpoint} is not reached safely. {failure.Message}",
    SshAuthenticationException { LegacyMightHelp: true } =>
        $"{failure.Message} The server may be so old that it takes this key with the broken hash SHA-1 alone.",
    SshAuthenticationException => failure.Message,
    RemoteAuthenticationException => $"The proxy {failure.Endpoint} did not take the login.",
    RemoteTimeoutException { Phase: { } phase } => $"{failure.Endpoint} did not answer in time ({phase}).",
    _ => failure.Message,
};
bool mayTryAgain = failure.IsTransient;
```

`failure` is the `RemoteException` of a connect. A message is one or more English sentences and can be shown and logged
as it is: what it quotes of a server, a proxy or a file is escaped. That of an `SshAuthenticationException` says what
was tried and which key file did not open.

## Lifetimes and concurrency

- A connection belongs to whoever made it, and what is opened on it to whoever opened it. All of them are disposed with
  `await using`. Every member may be called from any thread, beside others.
- `Closed` of a connection completes when it was disposed and faults with the cause when it broke. Only an
  `SshReconnectingConnection` connects again by itself, and the module shares or keeps no connection behind the
  application's back. When the connection has forwards, `Closed` completes and `DisposeAsync` returns only once none
  of them listens on this machine, so their ports are free then.
- When a connection ends, everything on it ends: what had arrived is read first, and then the cause is thrown. After its
  disposal the connection's own calls throw `ObjectDisposedException`, and its shells, commands, streams and SFTP
  clients a `RemoteConnectionException` that is not transient.
- One reader and any number of writers may use a channel at the same time; the writes go out one after the other.
- An SFTP client belongs to whoever opened it, and disposing it leaves the connection open. Its streams are disposed
  before it: what one of them has not written yet is lost with the client.
- Servers limit the sessions of one connection, which are its shells, commands, subsystems and SFTP clients. OpenSSH
  allows ten, and one counts until shortly after it has closed. One too many is an `SshChannelException`. Whoever
  needs more makes another connection. Tunnels and the connections of a forward do not count.
- Disposing a connection says goodbye to the server and waits at most two seconds for that. It never throws.

## Untrusted text, secrets and diagnostics

- **Text from the other side is data.** A banner, a prompt, a server's identification, the comment of a key or a name
  in a certificate can forge a line of a log, drive a terminal or hide a part of itself. The members that give it as it
  came say so. Pass it through `RemoteText.Escape` before it is shown or logged. That keeps all of
  it: `RemoteText.Escape(banner, keepLineBreaks: true)` keeps a banner in its lines, and with a number, as in
  `RemoteText.Escape(name, 256)`, the text is cut there and says how much is missing.
- **A secret is a `RemoteSecret`,** never a `string`: a password, a passphrase or an answer to a prompt. It owns a
  buffer that it clears when it is disposed. A private key is an `SshPrivateKey`, which signs inside the module and
  never gives its private half away.
- **`Logger` takes the lines of a connection.** It is called from the threads that serve the connection, so it must not
  block. No line holds a secret, a byte of a session or a command line.

| Level | Lines |
|---|---|
| Information | connected, with the server's identification and the algorithms; a certificate that the verifier has accepted although it names another host, with the names in it; logged in, with the method; closed, with the cause; a Telnet or raw TCP session connected, with the words that it is not encrypted, and ended, with the cause; a forward that listens or was stopped, with its address and its target; a link that was lost, each attempt to connect again, and the connection that is there again |
| Warning | an unanswered keep-alive question; a limit that was passed; a host key that could not be stored; a handler of `ModeChanged`, of an event of a forward or of `StateChanged` of a reconnecting connection that threw; names of an SFTP listing, or of local files that an upload cannot send, that were left out, their number and the first of them; writes that failed after the `Dispose` of an SFTP stream; a replacement in steps that stopped between two of them inside a tree; a forward that failed; an address on which a server may go on listening; the first channel of each type that a server opens for no forward; a line of an `ssh_config` file that was let pass although it says how safe the connection has to be; what a connection to an old server uses, its algorithms and an RSA host key of fewer than 2,048 bits, or such a key of the authority that certified the host, once more when a later key exchange agrees on another such algorithm; a login signed with `ssh-rsa`, with the key's fingerprint; a login signed by an RSA key of fewer than 2,048 bits, with its fingerprint and its size; a line of the user's `ssh_config` that allows such an algorithm or such a size; a line of the system's file that was meant to allow one and does not |
| Debug | each step of the route, of the identification and of a key exchange with the lists of both sides; the wait for the verifier; each attempt of a login, with the key's fingerprint, the certificate's key id and the outcome; new keys; a message that the server did not know; a channel opened, closed or refused; a window that is used up, with the side that waits; a variable that the server refused; each option and each sub-negotiation of a Telnet session, sent or received, by name and length, each change of its mode and each new size; an option of the TCP connection that the system does not take; a Telnet or raw TCP connection that failed as it was closed; an SFTP session opened, with its lengths and extensions, and closed, with the cause; the end of each transfer, with both paths, the bytes and the time; a `.part` file that was of no use; a refusal that nobody waited for; each connection of a forward, with its end and its bytes; each connection to a forwarded agent, and each request of it, with whether the agent got it; each `ssh_config` file that is read; a channel of the server that is one too many; the certificate that a host showed, with the type and the fingerprint of its authority, its key id, serial number and validity; whether the agent knows which host it signs for; the wait for a security key, begun and ended; a certificate file that is passed over, or at a login any file of a host's lines, with the reason |
| Trace | the number and the size of each packet; the length of each read and each write of a Telnet or raw TCP session, and the Telnet commands without an option; the type, the id and the length of each SFTP message |

`KnownHostsVerifier` has a `Logger` of its own, for the host key that could not be stored and for the hosts that an
authority covers. At Debug it says which line of which file has trusted a certificate, or that the host showed none,
and that a connect waits for the answer to a question that another one has asked. At Warning it says that a certificate
does not count, and why, and which `@revoked` line for the host cannot be read. `SshConfiguration` has one for the
files that it reads, and `SshHostResolver` one for the lines that it lets pass, which its verifiers and its connections
get as well.

## Compatibility

The first release with the module is 2.0.0. Until its tag a name may still change. From then on the public types keep
what they have within a major version. What may come in any later version, and what a program does about it:

- **An enum may get members.** A `switch` over one has a default arm. That holds for a reason or a state above all, such
  as `SshChannelError` or `SftpError`.
- **Options, records, results and the arguments of events may get properties.** A new option has a default that keeps
  what was. Name the arguments of a constructor that has many.
- **An interface that an application implements may get members,** each with a body: `ITerminalChannel`,
  `IHostKeyVerifier` and `IRemoteSecretStore`.
- **`SshAlgorithms.Modern` and `Legacy` may lose an algorithm that was broken, or gain one,** in a patch release too. The
  changelog names it. A program that needs fixed lists sets them.
- **The text of a message and of a line in the log may change.** Decide by the type of an exception and by its members.

## Performance

Each row was measured beside OpenSSH 10.6p2's own client against the same `sshd`, over loopback, on a hosted runner with
four processors (Ubuntu 24.04), on 2026-12-26: the median of 25 passes a side. The time is what tells: below 1 the module
was the faster one. In most rows of files the server is the limit of both sides. No real network was measured, and the
numbers of two processors are not compared with each other.

With NativeAOT for `x86-64-v3`, on an AMD EPYC 7763 64-Core Processor:

| What | Module | OpenSSH | Time, module over OpenSSH |
|---|---|---|---|
| Ten connects with a login by an Ed25519 key | 345 ms | 1,226 ms | 0.28 |
| A file of 1 GiB down over SFTP, AES-256-GCM | 478 MiB/s | 464 MiB/s | 0.97 |
| The same up | 557 MiB/s | 510 MiB/s | 0.92 |
| A file of 1 GiB down over SFTP, ChaCha20-Poly1305 | 336 MiB/s | 329 MiB/s | 0.98 |
| The same up | 382 MiB/s | 366 MiB/s | 0.96 |

The same build, on an AMD EPYC 9V74 80-Core Processor:

| What | Module | OpenSSH | Time, module over OpenSSH |
|---|---|---|---|
| Ten connects with the post-quantum key exchange | 291 ms | 1,161 ms | 0.25 |
| 1,000 keystrokes, each with its echo | 69 ms | 85 ms | 0.82 |
| 32 commands at once that write 4 MiB each | 159 ms | 295 ms | 0.54 |
| 128 exchanges of the keys, X25519, 1 MiB after each | 602 ms | 863 ms | 0.70 |
| The same with ML-KEM and X25519 | 632 ms | 915 ms | 0.69 |
| The same with NIST P-256 | 338 ms | 295 ms | 1.15 |

With NativeAOT's default build, on an INTEL(R) XEON(R) PLATINUM 8573C:

| What | Module | OpenSSH | Time, module over OpenSSH |
|---|---|---|---|
| Ten connects with a login by an Ed25519 key | 258 ms | 1,137 ms | 0.23 |
| A file of 1 GiB down over SFTP, ChaCha20-Poly1305 | 535 MiB/s | 496 MiB/s | 0.93 |
| The same up | 515 MiB/s | 511 MiB/s | 0.99 |

`ssh` starts a process for each connect and the module does not, so a part of its lead there is no merit of the protocol
code. `sftp` starts one for each transfer too: without the connect the module took 0.96 to 1.04 of its time.

**ChaCha20-Poly1305 and the instruction set.** A NativeAOT build for x64 at the default instruction set has only the
128-bit ChaCha20, whatever the processor offers. The cipher alone then moved 741 MiB/s where the 256-bit path moved 1,108
(Xeon Platinum 8573C, 2026-12-08). The JIT takes the wider path by itself. A NativeAOT application gets it with

```xml
<PropertyGroup Condition="'$(RuntimeIdentifier)' == 'linux-x64' or '$(RuntimeIdentifier)' == 'win-x64'">
  <IlcInstructionSet>x86-64-v3</IlcInstructionSet>
</PropertyGroup>
```

Such a program ends at its start, with "The required instruction sets are not supported by the current CPU.", on a
processor without AVX2, BMI1, BMI2, FMA, LZCNT and MOVBE: Intel before Haswell (2013), many Pentium, Celeron and Atom
models, most AMD before Zen, and virtual machines that hide AVX2. AES-GCM is the platform's own and does not depend on
this.

## What it was tested against

- **Servers:** OpenSSH 10.6p2 and 8.9p1, and Dropbear 2026.94 and 2013.60, the last with `SshAlgorithms.Legacy`. Tests
  log in there, run commands and shells, move files, forward ports and agents, connect again after a cut and replace
  keys under load. The sample runs against the same four as a NativeAOT program. The servers stand in containers and
  are reached over loopback.
- **Agents and keys:** OpenSSH's `ssh-agent` on Linux and the agent of Windows, PuTTY's Pageant, key files of
  `ssh-keygen` and PuTTYgen, and security keys that OpenSSH emulates in software. No security key was touched.
- **Systems:** Linux (Ubuntu 24.04) and Windows, both on x64, under the JIT and as a NativeAOT program. The tests against
  the servers run on Linux alone; on Windows a scripted server takes their place.
- **Not tested:** nothing ran on macOS or on arm64. No old network device was at hand, and no real network was measured.
  Telnet and raw TCP were held to transcripts of servers in use and to a scripted server, and to no real one.
