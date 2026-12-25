## 1. Host and user keys of `ssh-mldsa44-ed25519`

- Kind: later
- Why: it needs a second lattice kernel with its proofs, .NET has it on no platform that all targets share, and a login of today cannot be forged later. An authority with such a key breaks nothing (rule 3)
- Affects: nothing

## 2. Expired certificates of an agent behind the valid ones

- Kind: later
- Why: an agent that collects short-lived certificates uses up the six tries of `sshd` with those that ran out. OpenSSH's own client offers them in the agent's order too
- Affects: nothing

## 3. A login with a real security key

- Kind: later
- Why: every signature in the tests is made in software, OpenSSH's own agent and authenticator included; a device that has to be touched needs a person. The sample app of part 11 is the easy way to try it
- Affects: nothing

## 4. Two rare IPv6 forms are written otherwise than OpenSSH writes them

- Kind: later
- Why: `HostKeyContext.CanonicalHost` and `KnownHostsFileName.TextOf` write some forms in two ways off Windows; the SSH part listed it. Such a host is asked about again and never trusted wrongly
- Affects: nothing
