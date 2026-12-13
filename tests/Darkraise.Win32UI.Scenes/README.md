# win32ui-scenes

The fixed-scene runner of `Darkraise.Win32UI`. It opens one real window with a 960 by 640 client area, mounts each
scene in it, drives a fixed number of frames and prints, per scene, the median and the 10th and 90th percentile of
the layout, record, paint, present, frame and action times that `Window.FrameTimed` reports. It uses only the public
API of `Darkraise` and `Darkraise.Win32UI`.

Figures count only from a NativeAOT build run through `tools/scenes.sh`. A JIT build prints
`figures from a JIT build do not count` in its header.

## Command line

```
win32ui-scenes [--scene <id>[,<id>…]] [--frames N] [--warmup N] [--commit SHA] [--machine NAME] [--json FILE] [--list]
```

- `--scene`: the scenes to run, in catalog order when omitted.
- `--frames`: measured frames per scene (1 or more), replacing each scene's own count.
- `--warmup`: frames driven before the measured ones (0 or more, default 30).
- `--commit`, `--machine`: copied into the report header.
- `--json` writes the report as each scene ends. Each timing summary also includes nearest-rank
  `p95` and `p99` in milliseconds. Older reports omit them. Use at least 100 measured frames
  when comparing tails, since p99 for 50 frames is the slowest frame.
- `--list`: prints the scene ids, one per line, and opens nothing.

Exit codes: 0 when every chosen scene reported, 1 when a scene failed, 2 for a bad argument.

## Scenes

`cards-50`, `list-scroll`, `animation`, `code-edit-10mb` and `grid-sort-100k`.

## The header-only run

With `DARKRAISE_SCENES_HEADER_ONLY=1` the runner accepts its arguments, prints the header lines that need no window
and exits 0; it opens no window and writes no JSON, even with `--json`. `--list` and a bad argument behave as without
the variable. It exists for the suite's child-process test (`ScenesProcessTests`), which runs where no window can
open.
