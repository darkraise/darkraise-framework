# Archives

`Darkraise.Archives` reads ZIP, 7z, RAR 4 and 5, and tar archives from .NET alone, with limits against hostile files. It does not
write any. It references `Darkraise.IO` and the file-format failures of `Darkraise.Imaging`.

```csharp
using ArchiveFile archive = ArchiveFile.Open("files.rar");
foreach (ArchiveEntry entry in archive.Entries.Where(entry => entry.Kind == ArchiveEntryKind.File))
{
    using Stream content = archive.OpenEntry(entry);
    // entry.Path is safe to put behind the path of a folder
}

using ArchiveFile secret = ArchiveFile.Open("files.7z", new ArchiveOptions { Password = "…" });
byte[] bytes = secret.ReadEntry(secret.Entries[0]);
```

- `Open` tells the format by the content, never by the name. Given a path, it finds the other volumes beside the first one
  (`.part1.rar`, `.rar` with `.r00`, `.001`); given sources, it takes them as the volumes in their order. A self-extracting
  program is opened as the archive in it.
- One entry is open at a time: opening another ends the one before. A solid archive (`IsSolid`) is fast only when its entries are
  read in their order, because each needs those before it.
- `ArchiveEntry.Path` has `/`, never starts with one, and has no `..`, drive or stream name; `StoredPath` is what the archive says.
  Two entries may have the same path. A link is not followed: `LinkTarget` says where it leads, and a hard link is one too.
- The checksum is compared at the end of the content, so a damaged entry throws at the last `Read`.
- An instance is used by one thread at a time.

## What is read

| Format | Read | Refused |
| --- | --- | --- |
| ZIP, ZIP64 | stored, Deflate, Deflate64, BZip2, LZMA; Unicode names; bytes before the archive | encrypted entries, the methods of old PKZIP, PPMd, XZ, Zstandard |
| 7z | LZMA, LZMA2, PPMd, BZip2, Deflate, Deflate64, stored; the BCJ, BCJ2, ARM, ARM64, ARMT, IA-64, PowerPC, SPARC, RISC-V and Delta filters; AES-256, also of the list | Zstandard and other additions to the format |
| RAR 2.9 to 4 | all methods, with PPMd and WinRAR's filters; solid; volumes | encrypted entries and lists, archives of RAR before 2.9 |
| RAR 5 | all methods and filters; CRC-32 and BLAKE2sp; solid; volumes; older versions of a file as `name;1` | encrypted entries and lists, the packing of RAR 7 |
| tar | ustar, pax, GNU and old headers; files with holes | an archive that is itself compressed: unpack it first |

What is refused throws `UnsupportedFormatException`, at `Open` when the list is concerned and else when the entry is opened.
A missing or wrong password throws `ArchivePasswordException` (`IsWrong`).

## Limits

`ArchiveOptions` bounds the entries (200,000), the memory for the list (64 MiB) and for dictionaries (320 MiB), and the bytes
that are decoded for one entry (16 GiB, those before it in a solid archive included). What is over one throws
`ImageLimitExceededException`. `ReadEntry` has a limit of its own, 256 MiB. A dictionary is
allocated as large as the archive says; nothing else is allocated only because an archive names a length.

Opening an archive, `OpenEntry` and `ReadEntry` take a `CancellationToken`. That of `OpenEntry` also ends the reading of the
stream it gives. After an end the archive can be read on.

Names that are not UTF-8 are read as code page 437, or as `NameEncoding`: there is no way to tell the right one.

## Where it comes from

RAR after libarchive (BSD), PPMd and the filters of 7z after the LZMA SDK (public domain), the rest from the formats' descriptions.
No code of UnRAR is used, whose licence forbids that. Speed on 75 MB, against 7-Zip on one core: LZMA and LZMA2 take 1.8
times as long, PPMd 1.6 times, BZip2 1.25 times.

The archives of libarchive's and SharpCompress's tests are the corpus (`tests/assets/verification/conformance/archives`); the
fuzz target is `archive-read`.
