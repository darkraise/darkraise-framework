## 1. Fewer runner hours for the nightly fuzz campaigns
- Kind: later
- Why: two campaigns on one runner may halve their speed, and leaving out targets whose code has not changed weakens the sweep; the cap of 8 at a time is enough first
- Affects: nothing

## 2. The short push run for the other programmes' branches
- Kind: later
- Why: asked was `feat/remote*`; `only: remote` shows first whether the split holds
- Affects: ask 4 on the other branches: their push runs are not cancelled at 30 minutes until they have a short run too

## 3. Merge master into the branch before the Remote parts land
- Kind: later
- Why: gate 1 (`git merge-base --is-ancestor master HEAD`) is red: `master` moved 77 commits ahead (657774c09) before this branch was cut, so it is red at the base too. The part before it (`2026-12-23-1930-remote-forwarding/verify.md`) left the merge to the part that lands; this branch lands by `keep`, and a run merges nothing. `git merge-tree --write-tree HEAD master` shows no conflict
- Affects: nothing in this plan's asks. The part that lands runs gates 5, 13, 15, 16 and 20 again on the merged head, because `master` has changed `ci.yml` and `publish.yml` since
- Judged: dforge:judge-opus

## 4. The queue of the runners can still make a push run late
- Kind: not done
- Why: of the four push runs of the short set three ended after 7.9, 10.7 (red by `tools`, repaired since) and 19.3 minutes and one, 51821351703, after 30.9: 10.8 of work and 20.2 of queue, while six runs of the imaging branches held 17 to 19 of the account's 20 runners. The jobs of this branch cannot shorten that. What can is on `master` or in other programmes: the smaller `Nightly` (D1) counts only once it is on `master`, which is the owner's to push
- Affects: asked 1, no later phase
- Closing it takes: both of these, or the owner's word that a run late by its queue alone is accepted, since `tools/ci-wait.sh` cancels it at 30 minutes and names the queue. First, `git -C D:/Repositories/Personal/darkraise-framework cherry-pick abadea6cdef7da388951ab2ec1c17c9e5e14affc` and the owner's push of `master`. Second, dispatches that nobody waits for started one after another, not five at once: no `Nightly` ran beside 51821351703, so the first alone would not have saved it
- Judged: dforge:judge-opus

## 5. Room for the publish of framework-aot (others)
- Kind: later
- Why: it took 300 s in run 51836581828 and 260 s in 51832989613; its limit is 480 s and the plan reckons with a runner 1.6 times as slow, so 300 s leaves nothing to spare. More tests in the core suite make it longer. `evidence/job_times.py <push run>` turns red then; the matrix of `framework-aot` can be split once more
- Affects: nothing today; asked 1 and 6 once that publish grows
- Judged: dforge:judge-opus
