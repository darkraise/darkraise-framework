# CI on ghr: queue times

Every `ci.yml` run of `feat/ci-ghr` through the final review, read from the jobs API (`created_at`, `started_at`, `completed_at`) of the pool job: `portable / linux`, or `portable / core (ubuntu-latest)` before Task 1's implementation commit. A run that was rerun (`gh run rerun`) has one row per attempt. Host is the Host check step's `host:` line where a ledger line records it.

| Run | Commit | Queue (s) | Duration (s) | Conclusion |
|---|---|---|---|---|
| 45520519543 | ef459ab1 | 27 | 24 | failure |
| 45520825649 | 5dc6cf5a | 2 | 209 | failure (primary) |
| 45533054683 | 0ec7ea4e | 17 | 20 | failure |
| 45533250411 | 26f3b6e4 | 2 | 132 | cancelled |
| 45533482249 | bc8fe286 | 16 | 299 | failure (secondary) |
| 45534484883 | 5bf7af05 | 18 | 19 | failure (secondary) |
| 45534615181 | 6ed6831c | 16 | 275 | failure (secondary) |
| 45535248463 | 8aa89d08 | 3 | 215 | failure (primary) |
| 45536378659 | 98cd7dcd | 48 | 258 | failure (secondary) |
| 45537008986 | 971e6ffb | 3 | 216 | failure (primary) |
| 45537601096 | 2a1e0db2 | 61 | 119 | failure (secondary, build) |
| 45538082088 attempt 1 | ccf8c8cd | 2 | 211 | success (primary) |
| 45538082088 attempt 2 | ccf8c8cd | 26 | 277 | failure (secondary) |
| 45539434861 attempt 1 | 8aa0babd | 23 | 203 | success (primary) |
| 45539434861 attempt 2 | 8aa0babd | 2 | 256 | success (secondary) |
| 45540608935 | 3390dc39 | 15 | 277 | failure (secondary) |
| 45541332947 attempt 1 | 60f5c389 | 20 | 282 | success (secondary) |
| 45541332947 attempt 2 | 60f5c389 | 16 | 280 | success (secondary) |
| 45542906885 attempt 1 | 5d53669b | 15 | 282 | success (secondary) |
| 45542906885 attempt 2 | 5d53669b | 13 | 261 | success (secondary) |
| 45542906885 attempt 3 | 5d53669b | 2 | 236 | success (primary) |
| 45544646509 | a74804f4 | 14 | 258 | success (secondary) |
| 45545367273 attempt 1 | 2e025110 (merged tree) | 25 | 213 | success (primary) |
| 45545367273 attempt 2 | 2e025110 (merged tree) | 2 | 271 | success (secondary) |

Median queue time: 15 s over 24 job attempts. Median duration over all attempts, red runs included: 216 s. Median of the full test runs (every attempt that reached the Test step): about 215 s on primary and 278 s on secondary.

Recommendation: the pool as it stands (two hosts, `primary` and `secondary-25-10-2028`) keeps a push's queue far under 10 minutes for two parallel tracks. A full portable job takes about 3.5 to 4.5 minutes, so even a single runner would queue a push behind at most one other track's job, about 4.5 minutes. The second host is headroom for a third track or a dispatched run, not a requirement. Changing the pool is the owner's decision. The master push's `publish.yml` pool run starts after this record is committed, and master is pushed once, so its row is reported with the merge rather than recorded here.
