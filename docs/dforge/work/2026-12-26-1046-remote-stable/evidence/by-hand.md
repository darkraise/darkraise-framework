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
