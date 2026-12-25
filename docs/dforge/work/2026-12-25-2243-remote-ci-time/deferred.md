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
