-- Day 11 Task 1: actual execution plan, I/O and time statistics of the per-author statement the slow endpoint emits 50 times per request.
-- Read-only: one SELECT plus read-only DMV queries. The statement text and parameter type are copied from EF Core's own log.
-- Run against QuotesPerformance:  sqlcmd -d QuotesPerformance -i slow-query-plan.sql   (see results.txt for how it was run)
SET NOCOUNT ON;
SET STATISTICS IO ON;
SET STATISTICS TIME ON;
SET STATISTICS XML ON;
GO
EXEC sp_executesql
    N'SELECT [q].[Id], [q].[Author], [q].[CreatedByIssuer], [q].[CreatedBySubject], [q].[IsDeleted], [q].[Text]
FROM [Quotes] AS [q]
WHERE [q].[IsDeleted] = CAST(0 AS bit) AND [q].[Author] = @author
ORDER BY [q].[Id]',
    N'@author nvarchar(4000)',
    @author = N'Author 010';
GO
SET STATISTICS XML OFF;
SET STATISTICS IO OFF;
SET STATISTICS TIME OFF;
GO
-- Did SQL Server record a missing-index suggestion for dbo.Quotes in this database?
SELECT COUNT(*) AS missing_index_suggestions_for_quotes
FROM sys.dm_db_missing_index_details
WHERE database_id = DB_ID() AND object_id = OBJECT_ID(N'dbo.Quotes');
GO
