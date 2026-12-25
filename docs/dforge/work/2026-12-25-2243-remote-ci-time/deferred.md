## 1. Fewer runner hours for the nightly fuzz campaigns
- Kind: later
- Why: two campaigns on one runner may halve their speed, and leaving out targets whose code has not changed weakens the sweep; the cap of 8 at a time is enough first
- Affects: nothing

## 2. The short push run for the other programmes' branches
- Kind: later
- Why: asked was `feat/remote*`; `only: remote` shows first whether the split holds
- Affects: ask 4 on the other branches: their push runs are not cancelled at 30 minutes until they have a short run too
