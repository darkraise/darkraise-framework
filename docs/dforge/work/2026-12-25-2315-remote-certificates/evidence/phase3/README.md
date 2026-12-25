# Drafts for phase 3, written in phase 1 and never compiled or run

Phase 3 takes them over and deletes this folder in its commit. They were written against the sources of OpenSSH 10.6p2 and 8.9p1
(the tarballs that `tools/remote/compose.yml` pins, whose hashes were compared).

- `HostFolder.cs.txt`, `ServerProgramsTests.cs.txt`: go to `tests/Darkraise.Core.Tests/Remote/Behaviour`. Seven theories, so
  `BehaviourTests` in `remote-test-servers.acceptance.cs` goes from 49 to 56, and its comment from forty-eight to fifty-five.
- `Dockerfile`, build stage: behind `make -j"$(nproc)"` also `make regress/misc/sk-dummy/sk-dummy.so`, a target of both versions;
  then copy it to `/usr/local/lib/sk-dummy.so`, a folder that `ssh-agent` allows by itself (`/usr/local/lib*/*`), and which the tests
  name with `-P` as well. The last stage gets `putty-tools`.
- `entrypoint.sh`: the log to a file and still to the container's output, with `sshd` staying process 1:
  `install -d /var/log/darkraise`; `: > /var/log/darkraise/sshd.log`; `chmod 0644` of it; `[ -p /run/sshd-log ] || mkfifo /run/sshd-log`;
  `tee -a /var/log/darkraise/sshd.log < /run/sshd-log >&2 &`; and `2> /run/sshd-log` behind the arguments of `exec …/sshd -D -e`.
- Read in the sources: a refused certificate is one `error` line in both versions, 10.6 with `Refusing certificate ID "…"` in front and
  8.9 with the reason alone, so tests look for the reason (`Certificate invalid: expired`, `… not yet valid`, `… name is not a listed
  principal`, `… not a user certificate`, `Certificate contains unsupported critical options`). `sshd` takes a host key on a security
  key and drops its wish for a touch. An `sshd` that is not root's does without `chroot`.
- Not known until push 1: whether `puttygen` 0.78 takes `--certificate`; whether `PerSourcePenalties` of the second `sshd` (10.6) gets
  in the way after a refusal (8.9 does not know the option, so it cannot simply be set).
