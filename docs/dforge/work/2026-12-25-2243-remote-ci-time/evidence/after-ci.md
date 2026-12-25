# CI times after (2026-12-26)

Read with `job_times.py`; the times before are in `before-ci.txt`. Minutes from the push to the last job:

| Run | Result | Jobs | Whole | Work | Queue |
|---|---|---|---|---|---|
| before: 51454996746 (`feat/remote-sftp`) | green | 25 | 49 | - | - |
| before: seven pushes since 2026-12-20 | 5 green | 23 to 46 | 21 to 214 | - | - |
| 51814140947 (b6680250d) | red (`tools`) | 8 | 10.7 | 10.7 | 0 |
| 51821351703 (93ab49f9c) | green | 8 | 30.9 | 10.8 | 20.2 |
| `rest=true` 51825184464 (93ab49f9c) | green | 18 | 24.3 | 12.0 | 12.3 |
| 51832989613 (3d658a7f8) | green | 8 | 19.3 | 7.0 | 12.4 |
| 51836581828 (27169def4, after the review) | green | 8 | 7.9 | 7.8 | 0.1 |
| `rest=true` 51837600074 (27169def4) | green | 18 | 11.0 | 11.0 | 0 |

## Each job of the push run: start and run time in minutes

| Job | Before the plan (51454996746, sum of its steps) | 51814140947 | 51821351703: started | ran | 51832989613: started | ran |
|---|---|---|---|---|---|---|
| tools | 10.2 | 4.1 | 2.8 | 3.2 | 1.2 | 3.5 |
| framework-aot (remote) | 9.3, one job for both | 5.2 | 11.9 | 6.2 | 0.6 | 4.4 |
| framework-aot (others) | see above | 7.0 | 11.8 | 10.4 | 12.2 | 6.6 |
| framework-jit | 5.6 | 5.5 | 4.2 | 5.6 | 8.9 | 3.8 |
| aot-app | 7.3 | 8.3 | 7.0 | 9.5 | 12.4 | 6.4 |
| remote | 5.6 | 6.9 | 22.3 | 5.9 | 8.2 | 4.2 |
| framework-agree | 0.3 | 0.3 | 25.5 | 0.3 | 18.9 | 0.3 |
| test-remote | new | 10.7 | 21.5 | 9.5 | 5.8 | 7.0 |

## The queue

51821351703 waited 20.2 minutes. Six runs of the imaging branches (five dispatches and one push, all made at 17:06) held 11 of the account's
20 runners when it was made and 17 to 19 of them from its sixth minute on. No `Nightly` and no `darkpanel` ran then.

Recommendation: change nothing in this plan's jobs for it. With 7 to 11 minutes of work the run is in time while the queue stays under about 19
minutes. What helps is outside it: dispatches that nobody waits for started one after another, not five at once, and D1 (the smaller `Nightly`) on `master`.

## The last repair, in seconds

| Step | 51814140947 | 51821351703 | 51832989613 |
|---|---|---|---|
| publish of `framework-aot (others)` | 275 | 456 | 260 |
| publish of `framework-aot (remote)` | 278 | 318 | 229 |
| both publishes of `aot-app` | 330 | 414 | 237 |
| build of `test-remote` | 205 | 251 | 164 |
| build of `framework-jit` | 172 | 149 | 88 |

Runners differ: the one of `framework-aot (others)` in 51821351703 needed 238 s for the native code alone, that of 51814140947 137 s. At 1.6
times its run time no job of 51832989613 passes 11.1 minutes, and the publish with the least room is at 6.9 of its 8.

## The last head, 27169def4

Run time in minutes, all started within 0.1: `tools` 3.0, `remote` 4.1, `framework-aot (remote)` 4.5, `framework-jit` 5.0, `aot-app` 7.1, `test-remote` 7.1,
`framework-aot (others)` 7.5, then `framework-agree` 0.3. At 1.6 times no job passes 12.0. The publish of `framework-aot (others)` took 300 s, which at
1.6 times is its 8 minutes exactly: it passes with nothing to spare. The same step took 260 s in 51832989613; the slowest runner of all was 1.54
times the median. The longest job of the rest was `data-selection` with 10.9 minutes.
