-- Day 12 Task 2: how plan-ef.sqlplan and plan-dapper.sqlplan were captured (read-only SELECTs, run against QuotesPerformanceTask2).
SET NOCOUNT ON;
SET STATISTICS IO ON;
SET STATISTICS TIME ON;
SET STATISTICS XML ON;
GO
PRINT '=== EF ===';
EXEC sp_executesql
    N'SELECT [q2].[Author] AS [Group], [q3].[Id], [q3].[Author], [q3].[Text]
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
    SELECT [q1].[Id], [q1].[Author], [q1].[Text]
    FROM [Quotes] AS [q1]
    WHERE [q1].[IsDeleted] = CAST(0 AS bit)
) AS [q3] ON [q2].[Author] = [q3].[Author]
ORDER BY [q2].[Author], [q3].[Id]',
    N'@p int',
    @p = 50;
GO
PRINT '=== DAPPER ===';
EXEC sp_executesql
    N'SELECT [q2].[Author] AS [Group], [q3].[Id], [q3].[Author], [q3].[Text]
FROM (
    SELECT TOP(@take) [q0].[Author]
    FROM (
        SELECT DISTINCT [q].[Author]
        FROM [Quotes] AS [q]
        WHERE [q].[IsDeleted] = CAST(0 AS bit)
    ) AS [q0]
    ORDER BY [q0].[Author]
) AS [q2]
INNER JOIN (
    SELECT [q1].[Id], [q1].[Author], [q1].[Text]
    FROM [Quotes] AS [q1]
    WHERE [q1].[IsDeleted] = CAST(0 AS bit)
) AS [q3] ON [q2].[Author] = [q3].[Author]
ORDER BY [q2].[Author], [q3].[Id]',
    N'@take int',
    @take = 50;
GO
SET STATISTICS XML OFF;
SET STATISTICS IO OFF;
SET STATISTICS TIME OFF;
GO
