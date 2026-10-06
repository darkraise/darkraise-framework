# Imaging 2a-2 baselines

## Commits
- BASELINE (darkfoto): b4d588f2
- Framework: 7d9af5f3

## Tab-switch timing
- tab-switch median 125.7 ms, min 91.9 ms, max 158.7 ms over 20 switches
- tab-switch median 155.3 ms, min 94.1 ms, max 158.1 ms over 20 switches
- tab-switch median 125.6 ms, min 93.4 ms, max 158.7 ms over 20 switches

## develop.scrub
- run 1
  - develop.scrub     175.237 (target 88.550) FAIL [worst 369.095] [18.0 fps]
  - develop.scrub.detail  234.243 (target 195.500) FAIL [worst 285.618] [5.8 fps]
- run 2
  - develop.scrub     121.465 (target 88.550) FAIL [worst 145.838] [19.3 fps]
  - develop.scrub.detail  219.856 (target 195.500) FAIL [worst 279.313] [5.6 fps]
- run 3
  - develop.scrub     118.409 (target 88.550) FAIL [worst 140.480] [19.0 fps]
  - develop.scrub.detail  225.784 (target 195.500) FAIL [worst 281.408] [5.7 fps]

## Test counts per folder: App
- (root) 19
- Architecture 3
- Canvas 225
- Controls 35
- Desktop 1
- Develop 23
- Diagnostics 30
- Dialogs 222
- Input 128
- Mvvm 1
- Panels 578
- Ports 97
- Preferences 81
- Services 164
- Shell 901
- Spikes 15
- Startup 14
- Tools 431
- Verification 10

## Test counts per folder: Native
- (root) 29

## Test counts per folder: Verification
- (root) 43
- Kernels 4
- Recovery 6

