# Darkraise Remote sample

`darkraise-remote-sample` is a console app that uses the Remote module (`Darkraise.Remote`) the way an application does. It
has two commands: `connect` opens a shell on a host, with the questions that an application puts to its user, and `check` runs
thirteen scenarios against a server that you name and checks every result. It references `src/Darkraise` only, calls nothing
but its public API and publishes with NativeAOT without a trim or AOT warning.

What needs Windows, which is Pageant, remembered passwords and serial ports, is in
[`Darkraise.Remote.WindowsSample`](../Darkraise.Remote.WindowsSample/README.md), over this one's `connect`.

The code to copy from:

- `Connect.cs` goes from the name of a host to the end of its shell: `ssh_config`, an old server, and what a failure says.
- `Questions.cs` puts the questions: a new host, a passphrase, a password, and what the server asks. `ITerminal.cs` is all that
  they need of a terminal, and `Terminal/` is the real one, on Unix and on Windows.
- `Scenarios.cs` has one method for each scenario of `check`. `Answers.cs` answers in the place of a person there, and
  `Check.cs` runs the scenarios.

## Opening a shell

```bash
dotnet run --project samples/Darkraise.Remote.Sample -c Release -- connect web
```

```
darkraise-remote-sample connect <host> [--user <name>] [--port <number>] [--key <file>] [--agent <socket or pipe>] [--config <file>] [--known-hosts <file>] [--legacy]
```

- The host is named as for `ssh`: an alias of your `ssh_config` file, a host name or an address. The files say the rest, jump
  hosts included. `--user` and `--port` win over them, and hold for that host alone.
- `--key` is a private key file, also a `.ppk` one of PuTTY. A certificate beside it, `<file>-cert.pub`, is found. `--agent` is
  the socket of an agent, or on Windows its pipe, `\\.\pipe\…`. Either takes the place of every key and agent that the files
  name; the other ways to log in stay.
- `--config` is read in place of your own `ssh_config` and the system's.
- `--known-hosts` takes the place of the files that hold the keys of hosts, for the jump hosts too. A `HostKeyAlias` and a
  `StrictHostKeyChecking` line do not count then: a new host is always asked about.
- `--legacy` allows weak algorithms for that host without the question below. A jump host gets them from its own block of the
  `ssh_config` file alone.
- No option takes a password, because others can see a command line.

What it asks and says:

- **A new host** is shown with the kind of its key, the fingerprint and how it signed. `yes` stores the key, and anything else
  ends the connect before the login. A key that has **changed** or was revoked, and a host without the certificate that it
  should have, are refused without a question. For a changed key both fingerprints are shown, with the file and the line.
- **A passphrase and a password** are not shown while you type. An empty line or Ctrl+D gives that way to log in up. A server's own
  questions stand behind the name of the account, and the server says whether the answer is shown. When the host hangs up on a
  question, the next one waits for Enter first, so that the rest of a password is not shown.
- **A security key** that may wait for a touch is named.
- **An old server** is asked about where weak algorithms would help, or might, with their names. A yes is for this one connect,
  and nothing stores it.
- **A line of the files that is not applied** is named with its file and line. It stops there at one that must not be passed over,
  such as a `ProxyCommand`. Forwards of the files are not opened, and a command without a terminal is not run.

In the shell every key goes to the host, Ctrl+C too, and so does a new size of the window. It ends with the status of the shell,
or with 255, as `ssh` does, when there is none: the host was not reached, the login was refused, you gave up with Ctrl+C, the
connection was lost, or a signal ended the shell. The terminal is then as it was before, also after a signal to this program.

With its input redirected, every question is a no, and the shell reads the input, with a Ctrl+D behind its end:

```bash
echo uptime | darkraise-remote-sample connect web 2>/dev/null
```

All but the shell's own output goes to the error output.

## Running the check

```bash
read -rs DARKRAISE_REMOTE_SAMPLE_PASSWORD && export DARKRAISE_REMOTE_SAMPLE_PASSWORD
dotnet run --project samples/Darkraise.Remote.Sample -c Release -- check \
    --host server.example --user alice --key ~/.ssh/id_ed25519
```

```
darkraise-remote-sample check --host <name> --user <name> --key <file> [--port 22] [--known-hosts <file>] [--inner 127.0.0.1:22] [--legacy]
```

- `check` is the command, and comes first.
- `--host`, `--port` and `--user` name the server and an account on it, whose shell is a POSIX one.
- `--key` is a private key file that opens the account. It has no passphrase.
- `--known-hosts` is a `known_hosts` file that has the server's key. The default is the user's own, `~/.ssh/known_hosts`.
  Connect with `ssh` once and compare the key, and it has it.
- `--inner` is the server's SSH port as the server itself reaches it. An IPv6 address stands in brackets, as in
  `[::1]:22`.
- `--legacy` is for an old server, whose algorithms are off by default because they are weak: every connection of the run
  takes `SshAlgorithms.Legacy`. It has no value. Where it is needed, `known-host` fails without it and names it. Where it is
  not, `known-host` fails with it: nobody should go on with weaker algorithms than need be.
- `DARKRAISE_REMOTE_SAMPLE_PASSWORD` is the account's password. No option takes it, because others can see a command
  line. Without it two scenarios are skipped.

In both commands each option comes at most once, and all but `--legacy` with a value. Anything else, and another command or
none, is a usage error: the reason on the error output, exit code 2, and no connection.

To run it as a native binary:

```bash
dotnet publish samples/Darkraise.Remote.Sample/Darkraise.Remote.Sample.csproj -c Release -r linux-x64 -o out
out/darkraise-remote-sample check --host server.example --user alice --key ~/.ssh/id_ed25519
```

## The scenarios

They run in this order. Each makes its own connections and has 10 seconds, and runs whatever has failed before it. There is one
exception: when `known-host` does not get as far as a login, all others are skipped, because each would send the same key again.

| Scenario | What it does | What it checks |
|---|---|---|
| `known-host` | connects to a host whose key is in the `known_hosts` file | nobody is asked, the login is by key, and something legacy is in use with `--legacy` and only then |
| `new-host` | connects twice with an empty list of hosts, and answers the question with `AcceptAndRemember` | the question comes once, about an `Unknown` host |
| `refused-host-key` | connects with a list that has another key for the host | nobody is asked, the connect throws an `SshHostKeyException` about a `Changed` key that has the one of the file in `KnownKeys`, and its `Progress` shows that no login was begun |
| `password` | logs in with the password alone | the method that `Info` names, and the user on the server |
| `keyboard-interactive` | answers one prompt that hides what is typed with the password, and no other | the same |
| `agent` | looks for the key in the user's agent with `SshAgentClient`, then logs in with it alone | the same |
| `command` | runs a command to its end, then sends 300,000 bytes through `cat` while it reads them back | the exit status, both outputs and every byte |
| `shell` | opens a shell in a terminal, changes its size, and types a line that prints the size and leaves | the new size and the exit status |
| `sftp` | makes a directory under `/tmp`, uploads a file, renames it, lists it, downloads it and deletes both | the length, the name, the content, and that the directory is gone |
| `forward` | forwards a free port of this machine to the port that `--inner` names, connects to it, and stops | an SSH server answers there, and the forward is `Stopped` |
| `jump` | connects to `--inner` through the first connection, with an `IHostKeyVerifier` of its own | a command runs, and the second connection is lost when the first one ends |
| `ssh-config` | writes an `ssh_config` with one `Host`, looks it up with `SshHostResolver`, and connects to what that gives | every line is applied, nobody is asked, and a command runs |
| `reconnect` | connects with `SshReconnectingConnection` over a `ConnectionRoute` of its own, and cuts the stream | the first connection is lost, and a command runs on the next one |

## What an application does otherwise

`check` has nobody to ask. Where it answers by itself, an application asks its user, as `connect` does:

- **`new-host`** accepts the key of a host that it does not know. An application shows the host, the kind of the key and its
  fingerprint, and a person compares them. It never accepts a `Changed` key by itself, nor one with a `CertificateProblem`:
  that is what an attack looks like.
- **`keyboard-interactive`** sends the password to the first prompt that stands alone and hides what is typed. It gives the login
  up at any other: one that shows what is typed, two at once, or one behind the password. The server writes the prompts, so an
  application shows them, escaped with `RemoteText.Escape`, and takes one answer for each.
- **`--legacy`** is a yes for a whole run. An application asks at the `SshAlgorithmException` whose `LegacyWouldHelp` is true,
  names what is weak, and takes the answer for that one host: the server may be old, or somebody on the way to it wants the
  user to give in.
- **`reconnect`** waits a tenth of a second and gives up after three attempts. The defaults of `SshReconnectPolicy` wait longer and
  go on for ever, which is right where the user sees it and can end it.
- **The password** comes from the environment, and so stays in the memory of the process as a `string`. An application lets
  its user type it into a `RemoteSecret`, which is erased when it is disposed.

`connect` makes one connect and ends. An application that stays keeps one `SshHostResolver` for all its hosts.

## What the check prints

One line for each scenario, and one at the end:

```
ok known-host
skip agent: no agent answers
FAIL shell: end of the shell: expected "TerminalExit { ExitCode = 3, Signal =  }", read "TerminalExit { ExitCode = 0, Signal =  }"
```

- `skip` means that something is missing here: the password, an agent that has the key, or the login method on the
  server. Behind a `known-host` that failed, and for a password that the server has refused, it means that nothing was sent again. Everything else that goes wrong is a `FAIL`, with what was expected and read, or with the type and the message
  of the exception.
- The last line is `12 scenarios passed, 1 skipped`, and the exit code 0. When a scenario failed it is
  `1 scenarios failed`, and the exit code 1.
- `left behind: ` and a name, below the line of a scenario, is a directory on the server or a folder here that it has made and
  could not remove.
- Ctrl+C ends the scenario that is under way, which removes what it has made. The last line is then `cancelled`, and the exit
  code 1. A second Ctrl+C ends the program at once.
- What a server sends can forge a line of a report or drive a terminal. `ScenarioFailure` in `Scenarios.cs` passes it
  through `RemoteText.Escape` and keeps 200 characters. The messages of the module's own exceptions are escaped already.

## What it leaves alone

- It never prints the password.
- `check` writes nothing under `~/.ssh`, and `connect` only the key of a host that you have said yes to. The scenarios that need another `known_hosts` file or an `ssh_config` make one in a temporary
  folder and delete it.
- It deletes its directory on the server also when the scenario fails or is cancelled, over a new connection, for which it has 10
  seconds. When that fails too, the directory stays under a name that begins with `/tmp/darkraise-remote-sample-`, and the report
  says so. A directory that was there before it has made its own is not touched.
- `check` asks the agent that `ssh` would ask for its keys, and has it sign with the key of `--key` alone.
- `check` logs in with nothing but the key and the password that you give. Servers count refused logins against the address,
  so no scenario provokes one, and what was refused once is not sent again.
