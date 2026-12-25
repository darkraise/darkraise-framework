# The draft, read on 2026-12-25: agent, login, connection, resolver (rules 30 to 42)

Read, not built. A = `src/Darkraise/Remote/Ssh`, T = `tests/Darkraise.Core.Tests/Remote/Ssh`. Lines are those of 189f0d76d. Nothing that does not compile was
found, and no security hole. Part 6's last repair (41dfb3aaa: no password sent twice) is in the draft and not undone.

## To mend in the code

- **D1, Medium:** `A/SshHostResolverLogin.cs:49` always gives the key-file method a list of certificates, read once (`SshHostResolverKeyFiles.cs:42`), so a
  `-cert.pub` renewed while an `SshReconnectingConnection` lives is never found. Give it null when no `CertificateFile` line exists.
- **D2, Medium:** the same cause: an encrypted old PEM file with its certificate beside it asks for the passphrase before the server was asked
  (`Authentication/SshAuthenticatorKeyFiles.cs:203-206`, then `77-89`). The same mend.
- **D3, Medium:** a declined key is asked for again. The walk does not remember `NotSigned` (`Authentication/SshAuthenticatorWalk.cs:116-118`), and the resolver makes two
  methods over one agent (`SshHostResolverLogin.cs:87-95`): one declined touch gives up to four prompts. Remember for the walk, by key, what an agent declined, and
  ask no agent for it again; a key file may still offer that key. This ends D4 too, the bare key asked for right after its certificate was declined.
- **D5, Low to Medium:** the resolver drops the file of a security key without a word (`SshHostResolverKeyFiles.cs:51`), so with `IdentityAgent none`, or with a key the
  agent lacks, nobody is told to use `ssh-add`. The login says so already without a question (`SshAuthenticatorKeyFiles.cs:75-86`). Leave the path in the key files.
- **D6, Low:** a stale `.pub` of a security key beside a PEM file makes the resolver drop a good key file (`SshHostResolverKeyFiles.cs:45-54`). The mend of D5 ends it.
- D7, Low: an agent that never answers message 27 uses up the whole time limit of the login and is passed over. To be documented; no second timer.
- D8, D9, Low: a file opened although both of its offers were judged; an application's certificate over a key the agent lists only inside another certificate is
  passed over. Left as they are.

## Clauses without a test, or with one that proves too little

- 30: a certificate type outside `KeyTypes` in an agent's list.
- 31: a login where the agent answers with `webauthn-sk-ecdsa-sha2-nistp256@openssh.com` and the blob reaches the server unchanged; the cap of 4,096 bytes on it.
- 32: **a loaded key's own `Certificates`**: that they are offered, first, and once when the method has the same one (`SshAuthenticatorKeyList.cs:49`); a PuTTY file's
  stored certificate together with a method's list, and with an empty one; a security key's `.pub` or `-cert.pub` beside a file that shows no public half; a key
  partly accepted from the agent is not offered again by a key file; the agent lists a certificate without its bare key, and the application has one over that key.
- 34a: the host-bound form, where the host key adds length; a certificate that is too long beside a key file.
- 35: two waits in one login, each with its own `Completion`; the link's end or the caller's token while the callback runs; the log line on the ways that fail.
- 36: a silent agent at a login.
- 37: `T/Authentication/SshAuthenticatorAgentTests.cs:175-218` asserts only what the server heard, so three faults of the agent would pass as `NotSigned` too: assert the
  attempts. Offered again in a later walk; the two methods over one agent (D3).
- 38: no test shows a real `ssh-agent` whose key was added with `ssh-add -h`, which is the reason for the rule. `T/Agent/SshAgentOpenSshTests.cs:24` is the pattern.
- 39: a key file with a host-bound signature.
- 40: a host certificate behind an `SshJumpRoute`; `Info` of a connection that came back.
- 41: certificates and `SecurityKeyWait` on the options of jump hosts; renewal between reconnects (D1); D2, D5, D6; a PuTTY file with a stored certificate as `IdentityFile`.
- 41a: end to end, `HostKeyAlgorithms` with certificate names alone against a host without one; `PubkeyAcceptedAlgorithms` with certificates at a login.

## Verdict

- Taken as they stand: all of `A/Agent`, `SshAgentForwarderChannel`; in `A/Authentication` all but `SshAuthenticatorWalk` and `SshAuthenticatorAgent`; `SshConnectionInfo`,
  `SshConnectionOptions`, `SshHostResolver`, `SshHostResolverAlgorithms`, `SshHostResolverTrust`, `ConfigurationKeywords`, `ConfigurationTokens`; `ScriptedAgent`.
- Changed: `SshAuthenticatorWalk`, `SshAuthenticatorAgent` (D3); `SshHostResolverLogin.cs:49` (D1, D2); `SshHostResolverKeyFiles.cs:51` (D5, D6); the tests
  `SshHostResolverCertificateTests.cs:38-66,241-249`, which follow, and `SshAuthenticatorAgentTests.cs:175-218`. Dropped: nothing.

## What needs a later layer when built in steps

- The agent compiles with the base login: the base `SignAsync` takes an `SshAgentIdentity` already.
- `SshAuthenticatorCertificateFileTests.cs:354` needs the PuTTY reader and `:437` the refusal of a security key's file.
- `SshHostResolverCertificateTests.cs:366-405` needs `Info.HostCertificate`; `:297-362` needs `ListeningAgent` and `SecurityKeyWait`.
- About 200 new cases, all in memory with manual clocks.
