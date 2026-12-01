ChronoPlay isolated verification

Run from the repository root:

	dotnet run --project .\tests\ChronoPlay.Verification\ChronoPlay.Verification.csproj

The verification uses temporary SQLite databases and removes them after completion. It does not open or modify the user's AppData database. It covers daily totals versus sales and cash cut, empty-day output, reports older than 30 days, monthly totals, WAL-consistent backup integrity and row counts, migration idempotency, a 1.1-style database copy with verified backup and PBKDF2 conversion, repeat startup, linked stock purchases and multi-unit sales, deletion reversals and negative-stock blocking, orphan movement visibility, active-session deletion blocking, product-history preservation, the read-only future-schema guard, elapsed session time after delayed UI dispatch, fixed/free-time charge behavior, simultaneous expirations, and queued modeless session summaries. Clock tests simulate the requested two-minute popup delay without waiting in real time; UI automation is not required.
