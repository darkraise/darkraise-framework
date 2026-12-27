# Darkraise Remote sample for Windows

`darkraise-remote-windows-sample` is a console app for what the Remote module can do on Windows alone, in the namespace
`Darkraise.Win32UI.Remote`: keys from Pageant, passwords in the Credential Manager, and serial ports. Its `connect` is that of
[`Darkraise.Remote.Sample`](../Darkraise.Remote.Sample/README.md), whose files it compiles: read there what that asks and says.
It calls nothing but public API and publishes with NativeAOT without a trim or AOT warning.

```
darkraise-remote-windows-sample connect <host> [the options of the other sample] [--agent pageant] [--remember]
darkraise-remote-windows-sample forget <host> [--user <name>] [--port <number>] [--config <file>]
darkraise-remote-windows-sample serial [<port>]
```

The code to copy from:

- `RememberedPassword.cs` keeps the password of one connect in an `IRemoteSecretStore`. An application that reconnects, or that
  remembers the passwords of jump hosts too, takes the class of the section "Keeping secrets" in the module's README instead.
- `SerialSession.cs` lists the ports, and passes on what a device sends and what is typed.
- `Program.cs` makes the `PageantConnector` and the `WindowsSecretStore`, and `Command.cs` reads the command line.

## Pageant

`--agent pageant` logs in with the keys of a running Pageant, or of a program that stands in for it. When none runs, the login goes
on with its other ways, and says so when nothing else lets you in.

## Remembering a password

- `--remember` looks for a password of the host in your Credential Manager before it asks you. Without the option nothing is read
  there and nothing is stored.
- What you type is stored once the host has accepted it, as a generic credential `Darkraise.Remote.WindowsSample/<user>@<address>:<port>`.
  Every program that runs as you can read it.
- A remembered password that the host refuses is sent once, then removed, and you are asked. It is also removed when you give up
  with Ctrl+C at a later question of the login, because nothing says then whether the host had refused it.
- Each user, address and port has an entry of its own, and so has a host behind other jump hosts. `forget` finds the entry by the
  same name of the host, through your `ssh_config`, and removes it. Its exit code is 0, also when there was none, or 255.
- It is the password of the host itself. The one of a jump host, and an answer to a server's own question, are asked for each time.

## A serial port

`serial` alone writes the name of each port on a line. `serial COM3` opens that port with 9600 baud, 8 data bits, no parity and one
stop bit; for other settings change the `SerialTerminalOptions` in `SerialSession.cs`. Every key goes to the device, Ctrl+C too, and
**Ctrl+] ends the session**. To open a port may restart the board behind it.

A port that is missing, open in another program, or not open after 20 seconds ends it with words and the exit code 255, and so does
one that is lost. A redirected input is refused, because nobody could end the session.

## As a native binary

```powershell
dotnet publish samples/Darkraise.Remote.WindowsSample/Darkraise.Remote.WindowsSample.csproj -c Release -r win-x64 -o out
out\darkraise-remote-windows-sample.exe serial
```

A wrong command line is the exit code 2, with the reason and the usage on the error output.
