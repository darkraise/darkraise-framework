| Step (Debian GNU/Linux 13 (trixie), .NET 10.0.10) | Result |
|---|---|
| native SQLite and Python | ok 3.46.1 3.13.5 |
| a1 read-write handle (share ReadWrite) locks pending, reserved, shared range | pending ok; reserved ok; shared ok |
| a2 native read / write while held | read: error OperationalError database is locked; write: error OperationalError database is locked |
| a3 same handle locks the same three again | pending ok; reserved ok; shared ok |
| a4 same handle reads and writes page 1 while it holds the locks | ok |
| a5 same handle unlocks the shared range, then native read / write | ok; read: error OperationalError database is locked; write: error OperationalError database is locked |
| a6 same handle locks the shared range again after the unlock | ok |
| b1 first handle locks the three ranges | pending ok; reserved ok; shared ok |
| b2 second handle (same process) locks the shared range | ok |
| b3 second handle locks the pending byte | ok |
| b4 second handle reads page 1 | ok |
| b5 second handle closed: native read / write | read: ok 1; write: ok |
| b6 second handle closed: first handle locks the shared range again | ok |
| c1 handle locks the three ranges | pending ok; reserved ok; shared ok |
| c2 File.Copy of the locked file (under 1 GiB) | ok |
| c3 after the copy: native read / write | read: ok 1; write: ok |
| c4 after the copy: same handle locks the shared range again | ok |
| d share ReadWrite: native read / write, no lock held | read: ok 1; write: ok |
| d share ReadWrite: lock the three ranges | pending ok; reserved ok; shared ok |
| d share ReadWrite: native read / write while locked | read: error OperationalError database is locked; write: error OperationalError database is locked |
| d share Read: native read / write, no lock held | read: ok 1; write: ok |
| d share Read: lock the three ranges | pending ok; reserved ok; shared ok |
| d share Read: native read / write while locked | read: error OperationalError database is locked; write: error OperationalError database is locked |
| d share None: native read / write, no lock held | read: ok 1; write: ok |
| d share None: lock the three ranges | pending ok; reserved ok; shared ok |
| d share None: native read / write while locked | read: error OperationalError database is locked; write: error OperationalError database is locked |
| e1 read-only handle locks the shared range | ok |
| e2 native read / write while the read-only handle holds the shared range | read: ok 1; write: error OperationalError database is locked |
| e3 read-only handle locks pending and reserved | ok |
| e4 native read / write while it holds all three | read: ok 1; write: error OperationalError database is locked |
| e5 read-only handle A locks the shared range | ok |
| e6 read-only handle B (same process) locks the same range | ok |
| f hold-read: native process | held |
| f hold-read: share ReadWrite: lock shared range | IOException 0x0000000B The process cannot access the file '/tmp/sqlite-lock-probe-14657d7663334f46b5900b277ff9c82e/db9.sqlite' because it is being used by another process. |
| f hold-read: share ReadWrite: lock reserved byte | ok |
| f hold-read: share ReadWrite: lock pending byte | ok |
| f hold-read: share None: lock shared range | IOException 0x0000000B The process cannot access the file '/tmp/sqlite-lock-probe-14657d7663334f46b5900b277ff9c82e/db9.sqlite' because it is being used by another process. |
| f hold-read: share None: lock reserved byte | ok |
| f hold-read: share None: lock pending byte | ok |
| f hold-read: read-only handle locks the shared range | ok |
| f hold-read: native commits after release | released |
| f hold-write: native process | held |
| f hold-write: share ReadWrite: lock shared range | IOException 0x0000000B The process cannot access the file '/tmp/sqlite-lock-probe-14657d7663334f46b5900b277ff9c82e/db10.sqlite' because it is being used by another process. |
| f hold-write: share ReadWrite: lock reserved byte | IOException 0x0000000B The process cannot access the file '/tmp/sqlite-lock-probe-14657d7663334f46b5900b277ff9c82e/db10.sqlite' because it is being used by another process. |
| f hold-write: share ReadWrite: lock pending byte | ok |
| f hold-write: share None: lock shared range | IOException 0x0000000B The process cannot access the file '/tmp/sqlite-lock-probe-14657d7663334f46b5900b277ff9c82e/db10.sqlite' because it is being used by another process. |
| f hold-write: share None: lock reserved byte | IOException 0x0000000B The process cannot access the file '/tmp/sqlite-lock-probe-14657d7663334f46b5900b277ff9c82e/db10.sqlite' because it is being used by another process. |
| f hold-write: share None: lock pending byte | ok |
| f hold-write: read-only handle locks the shared range | ok |
| f hold-write: native commits after release | released |
