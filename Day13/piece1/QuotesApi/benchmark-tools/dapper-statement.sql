SELECT [q2].[Author] AS [Group], [q3].[Id], [q3].[Author], [q3].[Text]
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
ORDER BY [q2].[Author], [q3].[Id]