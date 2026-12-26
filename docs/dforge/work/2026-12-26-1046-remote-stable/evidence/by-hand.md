# What a person has to try

No test does these: each needs a device, a hand or a window. `connect` is the sample's, from the root of the repository:

    dotnet publish samples/Darkraise.Remote.Sample/Darkraise.Remote.Sample.csproj -c Release -r <win-x64 or linux-x64> -o artifacts/by-hand
    artifacts/by-hand/darkraise-remote-sample connect <host>

`<host>` is a name that `ssh <host>` reaches. Nothing here changes a server. A host that is new is stored in `~/.ssh/known_hosts` after a
`yes`; give `--known-hosts artifacts/by-hand/hosts` to keep your own file as it is. Write beside each number what you saw, with the date.

## 1. An old device (part 9's deferred item 1)

1. `connect <device>` without `--legacy`, and without a block for it in `ssh_config`. Expected: the reason, the names of the weak
   algorithms, and the question `Allow that for this one connect?`.
2. Answer `no`. Expected: no login, and `echo $?` (PowerShell: `$LASTEXITCODE`) is 255.
3. Again, with `yes`. Expected: the fingerprint of a new host, the login, `WEAK` with the names, and the prompt of the device.
4. Stay for more than an hour, or send more than 1 GiB, where the device can take it. A device that cannot exchange keys twice ends then:
   the README's "Old servers" has the two settings against it.
5. Again, a third time. Expected: the question comes again.

## 2. A security key

1. `ssh-add` a key of the kind `ed25519-sk` or `ecdsa-sk`, and put its public half on a server.
2. `connect <server>`. Expected: `Touch the security key SHA256:… if it blinks.` before the key blinks, and the shell after the touch.
3. Again, and do not touch it. Expected: it waits, and ends with words and 255 when the server or the agent gives up. Ctrl+C ends it at
   once, with `cancelled`.

## 3. A changed key

1. Copy your `known_hosts` file, and put another host's key in the line of a server.
2. `connect <server> --known-hosts <the copy>`. Expected: no question, both fingerprints, the file and the line, 255, and the copy
   unchanged. The log of the server has no login.

## 4. A Windows console

Run without a person on 2026-12-27, all well: `console_check.sh` beside this file does 1, 3 to 6 and the keys of 2 in a pseudo console with
`cmd`, 1 and 4 with PowerShell too, and number 5.1, at the scripted server. What is left for an eye is how `vim` or `htop` looks, also in a
window that grows (5.2).

In Windows Terminal and once in the old console window (`conhost.exe`), with PowerShell and with `cmd`:

1. `connect <server>` with a password. Expected: nothing is shown while you type; Backspace works.
2. In the shell: the arrow keys, Tab, a line with `ä€😀`, `htop` or `vim`, and its colours.
3. `sleep 60`, then Ctrl+C. Expected: `sleep` ends, the shell stays.
4. `exit 3`. Expected: `$LASTEXITCODE` is 3, and the console is as before: typed text is shown, Ctrl+C ends a program, the arrow keys
   bring back earlier lines, and `chcp` says what it said before.
5. Ctrl+C at the password. Expected: `cancelled`, 255, and the console as before.
6. Close the window in the shell. Expected: the shell on the server ends (`who` there).

## 5. A window that grows

1. In the shell, `stty size`; make the window larger and smaller; `stty size` again. Expected: the numbers of the window, within a second.
2. The same with `htop` open. Expected: it fills the new window.
3. The same on Linux or macOS, where the size comes by another way.

## 6. A terminal of macOS

Nothing here ran on macOS: numbers 4.1 to 4.5 there, in Terminal.

## 7. The Windows sample

From PowerShell in Windows Terminal. The program is the native one:

    dotnet publish samples/Darkraise.Remote.WindowsSample/Darkraise.Remote.WindowsSample.csproj -c Release -r win-x64 -o artifacts/by-hand-windows
    artifacts/by-hand-windows/darkraise-remote-windows-sample <command>

1. Pageant with a key of a server: `connect <server> --agent pageant`. Expected: the shell, and `login by  publickey`. With a key that
   Pageant asks about before each use: its question comes first, and the button "no" ends that way to log in.
2. Close Pageant, and again. Expected: another way to log in, or `No Pageant answers for this user.`
3. `connect <server> --remember` at a server that takes a password. Expected: the question, the shell, and that the password is
   remembered. Again: no question. The Control Panel's Credential Manager shows `Darkraise.Remote.WindowsSample/…` under the generic
   credentials.
4. Change the password there to a wrong one, and connect again. Expected: the question, once, behind `That was refused.`
5. `forget <server>`. Expected: `… is forgotten`, and the entry is gone from the Control Panel.
6. A serial adapter: `serial` lists it, and `serial COM<n>` shows the console of a device with 9600 baud. Expected: Ctrl+C reaches the
   device, Ctrl+] ends the session, and the console is as before.
7. The same port a second time in another window. Expected: `it is open already`, and 255.
8. Pull the adapter out in a session. Expected: `was lost`, 255, and the console as before.
9. The port of a Bluetooth device that is off. Expected: `did not open within 20 seconds`, or Windows' own error before that. Ctrl+C
   ends the wait at once.
