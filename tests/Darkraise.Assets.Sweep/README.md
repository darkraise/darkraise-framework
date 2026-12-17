# Darkraise.Assets.Sweep

The asset-viewer programme's corpus tool (`darkraise-assets-sweep`, not packed). It lists the in-scope asset files of
the owner's game project folders and runs them through the framework's readers, so a reader that crashes or hangs on a
real file is found before the app meets it. Run it through `tools/assets-sweep.sh`, which builds it in Release.

The project folders hold third-party assets and this repository is public: the manifest and the failure list name
those files and stay local. The default manifest path, `artifacts/assets-manifest.tsv`, is git-ignored.

## manifest

```
tools/assets-sweep.sh manifest [--out FILE] [--ignore NAME]... [--parent DIR]... [ROOT]...
```

Each `ROOT` is one project; `--parent DIR` adds every folder directly under `DIR` as a project. Folders named `.git`,
`node_modules`, `bin`, `obj`, `Library`, `Temp` or `Logs`, and any `--ignore NAME`, are not entered, whatever their
case and depth; links and junctions are not followed. A file is in scope by its extension (`SweepFormats`).

The manifest is tab-separated text: a header, the ignore list, then per root its path, one `total` line per format
(count and bytes) and one `file` line per file (format, bytes, path under the root). The same totals are printed.

## sweep

```
tools/assets-sweep.sh sweep [--manifest FILE] [--formats a,b] [--timeout SECONDS] [--workers N] [--failures FILE]
```

Every manifest file of the chosen formats goes to a child process that runs it through its format's reader. Without
`--formats` that is every format that has a reader (`Readers`); naming a format that has none is refused. Each file
ends as one of:

| Outcome | Meaning |
|---|---|
| ok | the reader loaded it |
| failed | the reader refused it with a `FileFormatException`, or the file could not be read |
| crashed | the reader threw anything else (a `CodecFaultException` counts as what the codec threw), or the child process died |
| hung | no answer within `--timeout` (60 seconds by default); the child is killed and replaced |

The report gives the counts per format and groups what did not load by reason, with numbers and the file's own path
taken out of the reason so that like failures fall together. `--failures FILE` lists every such file with its own
reason. Progress goes to the error stream every 1,000 files.

Exit codes: 0 when no file crashed or hung (refused files do not fail a sweep), 1 when one did, 2 for arguments, a
folder or a manifest that cannot be used.

## Adding a format's reader

A reader epic adds one line to `Readers.For`, mapping the format's id to a method that loads the file and throws when
it does not load. The tests are in `tests/Darkraise.Tests/Assets/Sweep`. The sweep references core alone, so a format
decoded only in Win32UI (MP3, through Media Foundation) has no reader here; an audio reader decodes every frame, since
a decoder meets most malformed data only when it reaches it.

## Fixtures

`tests/assets/verification/fixtures` holds one or two small files of each in-scope format, in a folder per format.
The OBJ files are in `wavefront`: a folder named `obj` is build output to git and to the manifest scan. They are
committed, so unlike the corpus they must be the project's own or come from a source whose licence allows it:
`fixtures.json` in that folder names each file's source, and each source's origin and licence.

`tools/assets/fixtures.py` makes today's files. It writes most of them byte for byte (`--check` compares the
committed ones with what it makes, and runs with the tool tests); `--encoded` also writes the JPEG, Vorbis and MP3
files, which need Pillow and soundfile.

`AssetFixtureTests` (`tests/Darkraise.Tests/Assets/Fixtures`) fails when a file has no entry or its source has no
origin or licence, when a format of `SweepFormats` has no fixture, when a file is larger than 64 KB (a larger set is
a corpus in Git LFS), and when a fixture does not load through its format's reader in `Readers`. A reader epic that
adds a fixture adds its line to `fixtures.json`, with a new source when the file is not made by the script.
