| Step (Microsoft Windows 10.0.26100, .NET 10.0.16) | Result |
|---|---|
| native SQLite and Python | ok 3.49.1 3.12.10 |
| a1 read-write handle (share ReadWrite) locks pending, reserved, shared range | pending ok; reserved ok; shared ok |
| a2 native read / write while held | read: error OperationalError database is locked; write: error OperationalError database is locked |
| a3 same handle locks the same three again | pending IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db1.sqlite'.; reserved IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db1.sqlite'.; shared IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db1.sqlite'. |
| a4 same handle reads and writes page 1 while it holds the locks | ok |
| a5 same handle unlocks the shared range, then native read / write | ok; read: error OperationalError database is locked; write: error OperationalError database is locked |
| a6 same handle locks the shared range again after the unlock | ok |
| b1 first handle locks the three ranges | pending ok; reserved ok; shared ok |
| b2 second handle (same process) locks the shared range | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db2.sqlite'. |
| b3 second handle locks the pending byte | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db2.sqlite'. |
| b4 second handle reads page 1 | ok |
| b5 second handle closed: native read / write | read: error OperationalError database is locked; write: error OperationalError database is locked |
| b6 second handle closed: first handle locks the shared range again | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db2.sqlite'. |
| c1 handle locks the three ranges | pending ok; reserved ok; shared ok |
| c2 File.Copy of the locked file (under 1 GiB) | ok |
| c3 after the copy: native read / write | read: error OperationalError database is locked; write: error OperationalError database is locked |
| c4 after the copy: same handle locks the shared range again | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db3.sqlite'. |
| d share ReadWrite: native read / write, no lock held | read: ok 1; write: ok |
| d share ReadWrite: lock the three ranges | pending ok; reserved ok; shared ok |
| d share ReadWrite: native read / write while locked | read: error OperationalError database is locked; write: error OperationalError database is locked |
| d share Read: native read / write, no lock held | read: ok 1; write: error OperationalError attempt to write a readonly database |
| d share Read: lock the three ranges | pending ok; reserved ok; shared ok |
| d share Read: native read / write while locked | read: error OperationalError database is locked; write: error OperationalError database is locked |
| d share None: native read / write, no lock held | read: error OperationalError unable to open database file; write: error OperationalError unable to open database file |
| d share None: lock the three ranges | pending ok; reserved ok; shared ok |
| d share None: native read / write while locked | read: error OperationalError unable to open database file; write: error OperationalError unable to open database file |
| e1 read-only handle locks the shared range | ok |
| e2 native read / write while the read-only handle holds the shared range | read: error OperationalError database is locked; write: error OperationalError database is locked |
| e3 read-only handle locks pending and reserved | ok |
| e4 native read / write while it holds all three | read: error OperationalError database is locked; write: error OperationalError database is locked |
| e5 read-only handle A locks the shared range | ok |
| e6 read-only handle B (same process) locks the same range | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db8.sqlite'. |
| f hold-read: native process | held |
| f hold-read: share ReadWrite: lock shared range | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db9.sqlite'. |
| f hold-read: share ReadWrite: lock reserved byte | ok |
| f hold-read: share ReadWrite: lock pending byte | ok |
| f hold-read: open read-write, share None | IOException 0x80070020 The process cannot access the file 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db9.sqlite' because it is being used by another process. |
| f hold-read: read-only handle locks the shared range | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db9.sqlite'. |
| f hold-read: native commits after release | released |
| f hold-write: native process | held |
| f hold-write: share ReadWrite: lock shared range | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db10.sqlite'. |
| f hold-write: share ReadWrite: lock reserved byte | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db10.sqlite'. |
| f hold-write: share ReadWrite: lock pending byte | ok |
| f hold-write: open read-write, share None | IOException 0x80070020 The process cannot access the file 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db10.sqlite' because it is being used by another process. |
| f hold-write: read-only handle locks the shared range | IOException 0x80070021 The process cannot access the file because another process has locked a portion of the file. : 'C:\Users\runneradmin\AppData\Local\Temp\sqlite-lock-probe-698d9fc7aac14b0d9b4d74a64de05515\db10.sqlite'. |
| f hold-write: native commits after release | released |
