# Remote test servers — what the CI servers offer

Plan `docs/dforge/plans/2026-12-09-remote-test-servers.md`, spec `docs/dforge/specs/2026-12-09-remote-test-servers-design.md`.

## The first run

- Run 48244738848 (push of `e5cf8b2` to `feat/remote`, 2026-12-09, `ubuntu-24.04`).
- Both caches missed: the `remote-tools` and `remote-images` caches were created by this run.
- `Start remote servers`, uncached (three builds from the pinned tarballs, start, identification check, key and
  password proofs): **101 s** (06:40:46Z to 06:42:27Z), against the job's 90-minute limit.
- `tools/remote/offers.json` is the run's scanned file, copied unchanged.

## Per server

Lists are in the server's order. The key exchange list keeps the pseudo-names the server sends (`ext-info-s`,
`kex-strict-s-v00@openssh.com`, `kexguess2@matt.ucc.asn.au`).

### openssh-10.6

| | |
|---|---|
| Identification | `SSH-2.0-OpenSSH_10.6` |
| Key exchange | mlkem768x25519-sha256, sntrup761x25519-sha512, sntrup761x25519-sha512@openssh.com, curve25519-sha256, curve25519-sha256@libssh.org, ecdh-sha2-nistp256, ecdh-sha2-nistp384, ecdh-sha2-nistp521, ext-info-s, kex-strict-s-v00@openssh.com |
| Host keys | rsa-sha2-512, rsa-sha2-256, ecdsa-sha2-nistp256, ssh-ed25519 |
| Ciphers | chacha20-poly1305@openssh.com, aes128-gcm@openssh.com, aes256-gcm@openssh.com, aes128-ctr, aes192-ctr, aes256-ctr |
| MACs | umac-64-etm@openssh.com, umac-128-etm@openssh.com, hmac-sha2-256-etm@openssh.com, hmac-sha2-512-etm@openssh.com, hmac-sha1-etm@openssh.com, umac-64@openssh.com, umac-128@openssh.com, hmac-sha2-256, hmac-sha2-512, hmac-sha1 |
| Strict key exchange | yes |
| Shared with `Modern` | key exchange: all six of `Modern`; host keys: rsa-sha2-512, rsa-sha2-256, ecdsa-sha2-nistp256, ssh-ed25519; ciphers: chacha20-poly1305, both AES-GCM, aes128-ctr and aes256-ctr (with both SHA-2 ETM MACs) |

### openssh-8.9

| | |
|---|---|
| Identification | `SSH-2.0-OpenSSH_8.9` |
| Key exchange | curve25519-sha256, curve25519-sha256@libssh.org, ecdh-sha2-nistp256, ecdh-sha2-nistp384, ecdh-sha2-nistp521, sntrup761x25519-sha512@openssh.com, diffie-hellman-group-exchange-sha256, diffie-hellman-group16-sha512, diffie-hellman-group18-sha512, diffie-hellman-group14-sha256 |
| Host keys | rsa-sha2-512, rsa-sha2-256, ecdsa-sha2-nistp256, ssh-ed25519 |
| Ciphers | chacha20-poly1305@openssh.com, aes128-ctr, aes192-ctr, aes256-ctr, aes128-gcm@openssh.com, aes256-gcm@openssh.com |
| MACs | the same ten as openssh-10.6 |
| Strict key exchange | no (Terrapin-Scanner reports it vulnerable) |
| Shared with `Modern` | key exchange: curve25519 under both names and the three NIST ECDH methods (no ML-KEM); host keys: as openssh-10.6; ciphers: both AES-GCM, aes128-ctr and aes256-ctr — chacha20-poly1305 is offered but never negotiated without strict key exchange |

### dropbear-2026.94

| | |
|---|---|
| Identification | `SSH-2.0-dropbear_2026.94` |
| Key exchange | sntrup761x25519-sha512, sntrup761x25519-sha512@openssh.com, mlkem768x25519-sha256, curve25519-sha256, curve25519-sha256@libssh.org, ecdh-sha2-nistp521, ecdh-sha2-nistp384, ecdh-sha2-nistp256, diffie-hellman-group14-sha256, kexguess2@matt.ucc.asn.au, kex-strict-s-v00@openssh.com |
| Host keys | ssh-ed25519, ecdsa-sha2-nistp256, rsa-sha2-256 |
| Ciphers | chacha20-poly1305@openssh.com, aes256-ctr, aes128-ctr |
| MACs | hmac-sha2-256 |
| Strict key exchange | yes |
| Shared with `Modern` | key exchange: all six of `Modern`; host keys: ssh-ed25519, ecdsa-sha2-nistp256, rsa-sha2-256; ciphers: **chacha20-poly1305 only** — its one MAC is not encrypt-then-MAC, so its counter-mode ciphers are not usable under `Modern` |

Dropbear is the server that constrains `Modern` most: the transport epic must ship ChaCha20-Poly1305 with strict key
exchange, or this server cannot be reached under the default profile.
