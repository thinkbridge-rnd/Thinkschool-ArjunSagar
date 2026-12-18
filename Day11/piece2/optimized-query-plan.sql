-- Day 11 Task 2: actual execution plan, I/O and time statistics of the single statement the optimized endpoint emits per request.
-- Read-only: one SELECT. The statement text and parameter type are copied from EF Core's own log. Run against QuotesPerformanceTask2.
SET NOCOUNT ON;
SET STATISTICS IO ON;
SET STATISTICS TIME ON;
SET STATISTICS XML ON;
GO
EXEC sp_executesql
    N'SELECT [q2].[Author] AS [Group], [q3].[Id], [q3].[Author], [q3].[CreatedByIssuer], [q3].[CreatedBySubject], [q3].[IsDeleted], [q3].[Text]
FROM (
    SELECT TOP(@p) [q0].[Author]
    FROM (
        SELECT DISTINCT [q].[Author]
        FROM [Quotes] AS [q]
        WHERE [q].[IsDeleted] = CAST(0 AS bit)
    ) AS [q0]
    ORDER BY [q0].[Author]
) AS [q2]
INNER JOIN (
    SELECT [q1].[Id], [q1].[Author], [q1].[CreatedByIssuer], [q1].[CreatedBySubject], [q1].[IsDeleted], [q1].[Text]
    FROM [Quotes] AS [q1]
    WHERE [q1].[IsDeleted] = CAST(0 AS bit)
) AS [q3] ON [q2].[Author] = [q3].[Author]
ORDER BY [q2].[Author], [q3].[Id]',
    N'@p int',
    @p = 50;
GO
SET STATISTICS XML OFF;
SET STATISTICS IO OFF;
SET STATISTICS TIME OFF;
GO
