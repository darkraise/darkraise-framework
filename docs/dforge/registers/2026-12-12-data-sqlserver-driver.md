# Data SQL Server driver — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 22, R35; the owner's answers of 2026-12-12 to this epic's brainstorm; rows handed on by earlier data epics
**Covers:** docs/dforge/specs/2026-12-12-data-sqlserver-driver-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R35: A SQL Server driver speaking TDS (pre-login, TLS, SQL login and integrated authentication through the BCL, parameterized RPC execution, transactions, cancellation, pooling) meeting R4, R5 and R15 where SQL Server has the type | docs/dforge/plans/2026-12-12-data-sqlserver-driver.md | A1-A49 of the spec | planned | - |
| 2 | Owner 2026-12-12: the driver supports and CI tests SQL Server 2022 and 2025 (2019 left mainstream support on 2025-02-28); R35 and the D5 stage exit are amended to read 2022 and 2025 | docs/dforge/plans/2026-12-12-data-sqlserver-driver.md | A1, A3, A33 on 2022 and 2025 | planned | - |
| 3 | Owner 2026-12-12: integrated authentication is implemented through the BCL and tested on the Windows dispatch against SQL Server Express installed on the runner, plus scripted-server tests of the token exchange on Linux | docs/dforge/plans/2026-12-12-data-sqlserver-driver.md | A8, A9 | planned | - |
| 4 | Owner 2026-12-12: SqlServerSource takes Microsoft.Data.SqlClient's connection-string keywords and aliases; an unsupported SqlClient keyword throws naming it | docs/dforge/plans/2026-12-12-data-sqlserver-driver.md | A35 | planned | - |
| 5 | The Darkraise side of data.sqlserver.driver.bykey, .list and .insert (data-benchmark-rows register row 10; the data.sqlserver.orm rows stay with epic 23) | docs/dforge/plans/2026-12-12-data-sqlserver-driver.md | A37 | planned | - |
| 6 | The one-provider proof becomes selected one of three: an AOT app built for one driver holds no type of the other two | docs/dforge/plans/2026-12-12-data-sqlserver-driver.md | A34 | planned | - |
| 7 | SQL Server on the Windows dispatch (data-ci-services register row 4, data-aot-test-app register row 5): the SQL Server half, as far as the driver's tests need it | docs/dforge/plans/2026-12-12-data-sqlserver-driver.md | A8, A33 Windows half | planned | - |
