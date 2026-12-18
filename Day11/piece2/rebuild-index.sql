-- Day 11 Task 2: physical index maintenance only (no schema or data change). Not part of any EF migration.
-- Run with sqlcmd -b against the local SQL Server container. Refuses to run unless the connected database is QuotesPerformanceTask2.
SET NOCOUNT ON;
USE QuotesPerformanceTask2;
IF DB_NAME() <> N'QuotesPerformanceTask2' OR @@SERVERNAME IS NULL
    THROW 50020, N'Refusing to rebuild: not connected to QuotesPerformanceTask2.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Quotes') AND name = N'PK_Quotes' AND type = 1)
    THROW 50021, N'Refusing to rebuild: clustered index PK_Quotes not found.', 1;
ALTER INDEX PK_Quotes ON dbo.Quotes REBUILD;
SELECT N'rebuilt PK_Quotes in ' + DB_NAME() AS result;
