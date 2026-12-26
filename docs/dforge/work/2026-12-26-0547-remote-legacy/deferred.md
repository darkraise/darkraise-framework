# What this part leaves for later

## 1. A connection to a real old device
- Kind: later
- Why: the profile is proved against Dropbear 2013.60, two versions of OpenSSH and the scripted server; what Cisco IOS, Nexus and RouterOS offer was read in their documents and in lists that users published. Whoever has such a device connects to it once with part 11's sample app
- Affects: nothing

## 2. A real old OpenSSH that counts its tries
- Kind: later
- Why: the order in which an RSA key is offered to a server before OpenSSH 7.2 is shown by a scripted server and by an OpenSSH of today that is set up like an old one. The old one itself needs an OpenSSL that the image does not have, so it would break the rule that all images share one base
- Affects: nothing

## 3. The question about a host does not say that the host signed with SHA-1
- Kind: later
- Why: the connection and the log say it, and the application knows that it chose `Legacy`, but a verifier that asks a person sees the key alone. It needs a new member on what the verifier gets, and part 11 looks at the whole public API
- Affects: nothing

## 4. What a jump host uses for an old server is in the log alone
- Kind: later
- Why: the `Info` of a hop is not reachable from the connection behind it, for this and for everything else; the Warning names the hop
- Affects: nothing

## 5. A shorter `test-remote`
- Kind: later
- Why: it has the least room of all jobs, about 530 s with this part of the 562 that its limit holds at 1.6 times its time. While it stays within them nothing is asked for; a run that passes them has it mended before the next push (D9), and its build, 212 of 517 s, is the place to look. The leg `others` of the native build is item 5 of the CI plan's `deferred.md`
- Affects: nothing

## 6. The last push run and the rest of the suite have no result
- Kind: approval
- Why: push 5's run 51896380737 on 45119279d was cancelled by `ci-wait.sh` after 30.2 minutes; all eight jobs had waited in GitHub's queue for 29.9 and none had run. The five approved pushes are used, and no line of the Approvals names a rerun. So the mends of Verify (`KexNegotiation`, `SshConnectionInfo`, `TransportLog`, `SshAuthenticatorLog`, `SshAuthenticatorKeyList`) have run on Windows alone: not on Linux, not natively and not at the real servers. The rest of the suite, run 51896405457 on the same commit, was still in the queue
- Affects: asked 14, 24, no later phase
- Closing it takes: a yes to `gh run rerun 51896380737`, best once `feat/imaging-wave-b-int` has no run in the queue, and a green end of it; and `gh run view 51896405457` green, with the steps "Data runs agree" and "Webview tests (JIT)" among the successful ones. A red job is mended on this branch and needs a push of its own
