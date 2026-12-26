# Darkraise Remote sample

`darkraise-remote-sample` is a console app that uses the Remote module (`Darkraise.Remote`) the way an application does,
against an SSH server that you name, and checks every result. It references `src/Darkraise` only, calls nothing but its
public API and publishes with NativeAOT without a trim or AOT warning. `Scenarios.cs` holds one method for each scenario,
which is the code to copy from. `Answers.cs` has what answers the questions of a server, and `Check.cs` runs the scenarios.

## Running it

```bash
read -rs DARKRAISE_REMOTE_SAMPLE_PASSWORD && export DARKRAISE_REMOTE_SAMPLE_PASSWORD
dotnet run --project samples/Darkraise.Remote.Sample -c Release -- check \
    --host server.example --user alice --key ~/.ssh/id_ed25519
```

```
darkraise-remote-sample check --host <name> --user <name> --key <file> [--port 22] [--known-hosts <file>] [--inner 127.0.0.1:22]
```

- `check` is the command, and comes first.
- `--host`, `--port` and `--user` name the server and an account on it, whose shell is a POSIX one.
- `--key` is a private key file that opens the account. It has no passphrase.
- `--known-hosts` is a `known_hosts` file that has the server's key. The default is the user's own, `~/.ssh/known_hosts`.
  Connect with `ssh` once and compare the key, and it has it.
- `--inner` is the server's SSH port as the server itself reaches it. An IPv6 address stands in brackets, as in
  `[::1]:22`.
- `DARKRAISE_REMOTE_SAMPLE_PASSWORD` is the account's password. No option takes it, because others can see a command
  line. Without it two scenarios are skipped.

Each option comes at most once, with a value. Anything else, and another command or none, is a usage error: the reason on the error output, exit code
2, and no connection.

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
| `known-host` | connects to a host whose key is in the `known_hosts` file | nobody is asked, the login is by key, and no legacy algorithm is in use |
| `new-host` | connects twice with an empty list of hosts, and answers the question with `AcceptAndRemember` | the question comes once, about an `Unknown` host |
| `refused-host-key` | connects with a list that has another key for the host | nobody is asked, the connect throws an `SshHostKeyException` about a `Changed` key, and its `Progress` shows that no login was begun |
| `password` | logs in with the password alone | the method that `Info` names, and the user on the server |
| `keyboard-interactive` | answers one prompt that hides what is typed with the password, and no other | the same |
| `agent` | looks for the key in the user's agent with `SshAgentClient`, then logs in with it alone | the same |
| `command` | runs a command to its end, then sends 300,000 bytes through `cat` while it reads them back | the exit status, both outputs and every byte |
| `shell` | opens a shell in a terminal, changes its size, and types a line that prints the size and leaves | the new size and the exit status |
| `sftp` | makes a directory under `/tmp`, uploads a file, renames it, lists it, downloads it and deletes both | the length, the name, the content, and that the directory is gone |
| `forward` | forwards a free port of this machine to the port that `--inner` names, connects to it, and stops | an SSH server answers there, and the forward is `Stopped` |
| `jump` | connects to `--inner` through the first connection, with an `IHostKeyVerifier` of its own | a command runs, and the second connection is lost when the first one ends |

## What an application does otherwise

The sample has nobody to ask. Where it answers by itself, an application asks its user:

- **`new-host`** accepts the key of a host that it does not know. An application shows the host, the kind of the key and its
  fingerprint, and a person compares them. It never accepts a `Changed` key by itself, nor one with a `CertificateProblem`:
  that is what an attack looks like.
- **`keyboard-interactive`** sends the password to the first prompt that stands alone and hides what is typed. It gives the login
  up at any other: one that shows what is typed, two at once, or one behind the password. The server writes the prompts, so an
  application shows them, escaped with `RemoteText.Escape`, and takes one answer for each.
- **The password** comes from the environment, and so stays in the memory of the process as a `string`. An application lets
  its user type it into a `RemoteSecret`, which is erased when it is disposed.

## What it prints

One line for each scenario, and one at the end:

```
ok known-host
skip agent: no agent answers
FAIL shell: end of the shell: expected "TerminalExit { ExitCode = 3, Signal =  }", read "TerminalExit { ExitCode = 0, Signal =  }"
```

- `skip` means that something is missing here: the password, an agent that has the key, or the login method on the
  server. Behind a `known-host` that failed, and for a password that the server has refused, it means that nothing was sent again. Everything else that goes wrong is a `FAIL`, with what was expected and read, or with the type and the message
  of the exception.
- The last line is `10 scenarios passed, 1 skipped`, and the exit code 0. When a scenario failed it is
  `1 scenarios failed`, and the exit code 1.
- `left behind: ` and a name, below the line of a scenario, is a directory on the server or a folder here that it has made and
  could not remove.
- Ctrl+C ends the scenario that is under way, which removes what it has made. The last line is then `cancelled`, and the exit
  code 1. A second Ctrl+C ends the program at once.
- What a server sends can forge a line of a report or drive a terminal. `ScenarioFailure` in `Scenarios.cs` passes it
  through `RemoteText.Escape` and keeps 200 characters. The messages of the module's own exceptions are escaped already.

## What it leaves alone

- It never prints the password.
- It writes nothing under `~/.ssh`. The scenarios that need another `known_hosts` file make one in a temporary folder and
  delete it.
- It deletes its directory on the server also when the scenario fails or is cancelled, over a new connection, for which it has 10
  seconds. When that fails too, the directory stays under a name that begins with `/tmp/darkraise-remote-sample-`, and the report
  says so. A directory that was there before it has made its own is not touched.
- It asks the agent that `ssh` would ask for its keys, and has it sign with the key of `--key` alone.
- It logs in with nothing but the key and the password that you give. Servers count refused logins against the address,
  so no scenario provokes one, and what was refused once is not sent again.
