# What the two OpenSSH releases of the image do, for rules 21 and 28

Read on 2026-12-26 in `openssh-10.6p2.tar.gz` and `openssh-8.9p1.tar.gz`, whose SHA-256 equal the pins in `tools/remote/compose.yml`. Read, not run: phase 3 and push 1 show it.

| What the rules rest on | 10.6p2 | 8.9p1 |
|---|---|---|
| `Ciphers aes256-cbc` is a valid line | `cipher.c:92` | `cipher.c:93` |
| `server-sig-algs` holds what `PubkeyAcceptedAlgorithms` allows, so with `ssh-rsa` alone it is `ssh-rsa`; with nothing it is empty | `sshd-auth.c:800`, `kex.c:257-290` | no: `kex.c:430-446` sends every algorithm it has, whatever the settings |
| a name outside `PubkeyAcceptedAlgorithms` is refused at the query, and logged as `signature algorithm … not in PubkeyAcceptedAlgorithms` | `auth2-pubkey.c`, `userauth_pubkey` | not looked up; rule 28 (a) does not run there |
| each refused query counts against `MaxAuthTries` | `auth2.c:450-458`; only the first `none` is free | the same is not looked up |
| a host key of 1,024 bits loads: the least is 1,024, and `RequiredRSASize` is that where no line sets it | `sshkey.h:47`, `servconf.h:238`, `sshd.c:1661` | `sshkey.h:53`; it has no `RequiredRSASize` |
| `ssh-keygen -t rsa -b 1024` makes one | `ssh-keygen.c:203` | `ssh-keygen.c:214` |
