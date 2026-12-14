-- Day 7 Task 1: inner / left / cross joins and a recursive CTE on the existing tables (no helper tables).
-- Soft-deleted quotes (IsDeleted = 1) are excluded explicitly: raw SQL does not get the application's EF query filter.
-- Run with sqlcmd against the QuotesDay7 database.
SET NOCOUNT ON;

PRINT '--- 1. INNER JOIN: active quotes per collection (CollectionItems has no FK to Quotes, so the join is the only link)';
SELECT c.Name AS Collection, COUNT(*) AS ActiveQuotes, COUNT(DISTINCT q.Author) AS Authors
FROM dbo.Collections AS c
INNER JOIN dbo.CollectionItems AS ci ON ci.CollectionId = c.Id
INNER JOIN dbo.Quotes AS q ON q.Id = ci.QuoteId AND q.IsDeleted = 0   -- items of soft-deleted quotes drop out here
GROUP BY c.Name
ORDER BY ActiveQuotes DESC, c.Name;

PRINT '--- 2a. LEFT JOIN: collections with no items (kept by the left join, the inner join above drops them)';
SELECT c.Id, c.Name, COUNT(ci.QuoteId) AS Items
FROM dbo.Collections AS c
LEFT JOIN dbo.CollectionItems AS ci ON ci.CollectionId = c.Id
GROUP BY c.Id, c.Name
ORDER BY c.Id;

PRINT '--- 2b. LEFT JOIN + IS NULL: active authors and how many of their quotes are in no collection';
SELECT q.Author, COUNT(*) AS QuotesWithoutCollection
FROM dbo.Quotes AS q
LEFT JOIN dbo.CollectionItems AS ci ON ci.QuoteId = q.Id
WHERE q.IsDeleted = 0 AND ci.QuoteId IS NULL
GROUP BY q.Author
ORDER BY QuotesWithoutCollection DESC, q.Author;

PRINT '--- 2c. Join duplication: joining quotes to collection items multiplies rows for quotes in several collections';
SELECT q.Author,
       COUNT(*)             AS NaiveJoinedRows,   -- inflated: one row per (quote, collection)
       COUNT(DISTINCT q.Id) AS ActiveQuotes       -- the true number of quotes
FROM dbo.Quotes AS q
LEFT JOIN dbo.CollectionItems AS ci ON ci.QuoteId = q.Id
WHERE q.IsDeleted = 0
GROUP BY q.Author
HAVING COUNT(*) <> COUNT(DISTINCT q.Id)
ORDER BY q.Author;

PRINT '--- 3. CROSS JOIN: every active author x every collection; which collections does each author have no quote in?';
SELECT a.Author, STRING_AGG(CASE WHEN x.InCollection = 0 THEN x.Name END, N', ') WITHIN GROUP (ORDER BY x.Name) AS MissingFrom
FROM (SELECT DISTINCT Author FROM dbo.Quotes WHERE IsDeleted = 0) AS a
CROSS JOIN dbo.Collections AS c
CROSS APPLY (SELECT c.Name,
                    (SELECT COUNT(*) FROM dbo.CollectionItems AS ci
                     JOIN dbo.Quotes AS q ON q.Id = ci.QuoteId AND q.IsDeleted = 0 AND q.Author = a.Author
                     WHERE ci.CollectionId = c.Id) AS InCollection) AS x
GROUP BY a.Author
ORDER BY a.Author;

PRINT '--- 4. Recursive CTE: a date spine from the first to the last active quote, LEFT JOINed to count quotes per day (empty days stay)';
WITH Bounds AS (
    SELECT CAST(MIN(CreatedAt) AS date) AS FirstDay, CAST(MAX(CreatedAt) AS date) AS LastDay
    FROM dbo.Quotes WHERE IsDeleted = 0
),
Days AS (
    SELECT FirstDay AS Day, LastDay FROM Bounds                      -- anchor
    UNION ALL
    SELECT DATEADD(DAY, 1, Day), LastDay FROM Days WHERE Day < LastDay   -- recursive member
)
SELECT d.Day, COUNT(q.Id) AS ActiveQuotes
FROM Days AS d
LEFT JOIN dbo.Quotes AS q
       ON q.IsDeleted = 0 AND q.CreatedAt >= d.Day AND q.CreatedAt < DATEADD(DAY, 1, d.Day)
GROUP BY d.Day
ORDER BY d.Day
OPTION (MAXRECURSION 400);
