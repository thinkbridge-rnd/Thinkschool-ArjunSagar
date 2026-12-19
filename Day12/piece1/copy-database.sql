-- Day 11 Task 2: make an isolated, exact copy of QuotesPerformance as QuotesPerformanceTask2 inside the existing container.
-- QuotesPerformance is only read (a COPY_ONLY backup does not touch its backup chain). Stops if anything it would create already exists.
-- The backup file is then copied to a host folder outside the repository (see results-optimized.txt).
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_ID(N'QuotesPerformanceTask2') IS NOT NULL THROW 50001, N'QuotesPerformanceTask2 already exists. Stopping.', 1;
IF EXISTS (SELECT 1 FROM sys.master_files WHERE physical_name LIKE N'%QuotesPerformanceTask2%') THROW 50002, N'A database file named QuotesPerformanceTask2 already exists. Stopping.', 1;
DECLARE @exists TABLE (file_exists int, is_directory int, parent_exists int);
INSERT @exists EXEC master.dbo.xp_fileexist N'/var/opt/mssql/backup/QuotesPerformance_task2_copyonly.bak';
IF EXISTS (SELECT 1 FROM @exists WHERE file_exists = 1) THROW 50003, N'The backup file already exists. Stopping.', 1;
DELETE @exists;
INSERT @exists EXEC master.dbo.xp_fileexist N'/var/opt/mssql/data/QuotesPerformanceTask2.mdf';
IF EXISTS (SELECT 1 FROM @exists WHERE file_exists = 1) THROW 50004, N'The destination data file already exists. Stopping.', 1;
DELETE @exists;
INSERT @exists EXEC master.dbo.xp_fileexist N'/var/opt/mssql/data/QuotesPerformanceTask2_log.ldf';
IF EXISTS (SELECT 1 FROM @exists WHERE file_exists = 1) THROW 50005, N'The destination log file already exists. Stopping.', 1;
PRINT 'pre-checks passed: destination database and files do not exist';
GO

BACKUP DATABASE QuotesPerformance TO DISK = N'/var/opt/mssql/backup/QuotesPerformance_task2_copyonly.bak'
    WITH COPY_ONLY, CHECKSUM, STATS = 100;
GO
RESTORE VERIFYONLY FROM DISK = N'/var/opt/mssql/backup/QuotesPerformance_task2_copyonly.bak' WITH CHECKSUM;
GO
RESTORE DATABASE QuotesPerformanceTask2 FROM DISK = N'/var/opt/mssql/backup/QuotesPerformance_task2_copyonly.bak'
    WITH CHECKSUM,
         MOVE N'QuotesPerformance'     TO N'/var/opt/mssql/data/QuotesPerformanceTask2.mdf',
         MOVE N'QuotesPerformance_log' TO N'/var/opt/mssql/data/QuotesPerformanceTask2_log.ldf',
         STATS = 100;
GO
