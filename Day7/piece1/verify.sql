-- Day 7 Task 1 verification. Runs against QuotesDay7 through run.sh and THROWS (non-zero exit) if any check fails.
-- The statement under test is author-summary.sql itself: run.sh inlines it as a string (':rstr') and it is executed into #summary.
-- Counts and "latest" are re-derived independently (GROUP BY / NOT EXISTS), never from the statement's own CTE.
-- Author-specific checks assert the intentional edge cases written into setup.sql (seed design), not previously captured output.
SET NOCOUNT ON;
SET XACT_ABORT ON;   -- a runtime error aborts the whole script instead of skipping one check

CREATE TABLE #summary  (Pos int IDENTITY(1,1) PRIMARY KEY, Author nvarchar(max) NOT NULL, QuoteCount int NOT NULL,
                        LatestQuoteCreatedAt datetime2 NOT NULL, LatestQuoteId int NOT NULL, LatestQuote nvarchar(max) NOT NULL);
CREATE TABLE #summary2 (Pos int IDENTITY(1,1) PRIMARY KEY, Author nvarchar(max) NOT NULL, QuoteCount int NOT NULL,
                        LatestQuoteCreatedAt datetime2 NOT NULL, LatestQuoteId int NOT NULL, LatestQuote nvarchar(max) NOT NULL);
DECLARE @sql nvarchar(max) = N'
:rstr author-summary.sql
';
INSERT INTO #summary  (Author, QuoteCount, LatestQuoteCreatedAt, LatestQuoteId, LatestQuote) EXEC (@sql);
INSERT INTO #summary2 (Author, QuoteCount, LatestQuoteCreatedAt, LatestQuoteId, LatestQuote) EXEC (@sql);   -- second run: determinism

CREATE TABLE #r (Id int IDENTITY(1,1), [Check] nvarchar(300) NOT NULL, Passed bit NOT NULL, Detail nvarchar(1000) NOT NULL);

-- ---- seed sanity and domain rules -------------------------------------------------------------------------------------------
INSERT #r SELECT N'seed: 44 quotes = 39 active + 5 soft-deleted; 11 active authors; 4 collections; 23 items',
  CASE WHEN q.Total = 44 AND q.Active = 39 AND q.Deleted = 5 AND q.Authors = 11 AND c.Collections = 4 AND c.Items = 23 THEN 1 ELSE 0 END,
  CONCAT(N'total=', q.Total, N' active=', q.Active, N' deleted=', q.Deleted, N' authors=', q.Authors, N' collections=', c.Collections, N' items=', c.Items)
FROM (SELECT COUNT(*) AS Total, SUM(CASE WHEN IsDeleted = 0 THEN 1 ELSE 0 END) AS Active, SUM(CAST(IsDeleted AS int)) AS Deleted,
             (SELECT COUNT(DISTINCT Author) FROM dbo.Quotes WHERE IsDeleted = 0) AS Authors FROM dbo.Quotes) AS q
CROSS JOIN (SELECT (SELECT COUNT(*) FROM dbo.Collections) AS Collections, (SELECT COUNT(*) FROM dbo.CollectionItems) AS Items) AS c;

INSERT #r SELECT N'integrity: every item has an existing quote (no FK enforces it), AddedAt >= CreatedAt, <= 50 items per collection',
  CASE WHEN NOT EXISTS (SELECT 1 FROM dbo.CollectionItems AS ci LEFT JOIN dbo.Quotes AS q ON q.Id = ci.QuoteId WHERE q.Id IS NULL)
        AND NOT EXISTS (SELECT 1 FROM dbo.CollectionItems AS ci JOIN dbo.Quotes AS q ON q.Id = ci.QuoteId WHERE ci.AddedAt < q.CreatedAt)
        AND NOT EXISTS (SELECT 1 FROM dbo.CollectionItems GROUP BY CollectionId HAVING COUNT(*) > 50) THEN 1 ELSE 0 END, N'';

INSERT #r SELECT N'domain rules: author trimmed <= 200, text <= 1000, collection name 3-80, no authors differing only by case',
  CASE WHEN NOT EXISTS (SELECT 1 FROM dbo.Quotes WHERE Author <> LTRIM(RTRIM(Author)) OR LEN(Author) NOT BETWEEN 1 AND 200 OR LEN(Text) NOT BETWEEN 1 AND 1000)
        AND NOT EXISTS (SELECT 1 FROM dbo.Collections WHERE Name <> LTRIM(RTRIM(Name)) OR LEN(Name) NOT BETWEEN 3 AND 80)
        AND (SELECT COUNT(DISTINCT Author COLLATE Latin1_General_BIN2) FROM dbo.Quotes) = (SELECT COUNT(DISTINCT Author) FROM dbo.Quotes) THEN 1 ELSE 0 END, N'';

-- ---- quote counts -----------------------------------------------------------------------------------------------------------
INSERT #r SELECT N'counts: one row per author with an active quote; the all-deleted author is absent',
  CASE WHEN (SELECT COUNT(*) FROM #summary) = (SELECT COUNT(DISTINCT Author) FROM dbo.Quotes WHERE IsDeleted = 0)
        AND NOT EXISTS (SELECT 1 FROM #summary WHERE Author = N'Mara Quill') THEN 1 ELSE 0 END,
  CONCAT(N'summary rows=', (SELECT COUNT(*) FROM #summary), N', distinct active authors=', (SELECT COUNT(DISTINCT Author) FROM dbo.Quotes WHERE IsDeleted = 0));

INSERT #r SELECT N'counts: every QuoteCount equals an independent GROUP BY; they add up to the 39 active quotes',
  CASE WHEN NOT EXISTS (SELECT 1 FROM (SELECT Author, COUNT(*) AS n FROM dbo.Quotes WHERE IsDeleted = 0 GROUP BY Author
                                       EXCEPT SELECT Author, QuoteCount FROM #summary) AS d)
        AND NOT EXISTS (SELECT 1 FROM (SELECT Author, QuoteCount FROM #summary
                                       EXCEPT SELECT Author, COUNT(*) FROM dbo.Quotes WHERE IsDeleted = 0 GROUP BY Author) AS d)
        AND (SELECT SUM(QuoteCount) FROM #summary) = (SELECT COUNT(*) FROM dbo.Quotes WHERE IsDeleted = 0) THEN 1 ELSE 0 END,
  CONCAT(N'sum of counts=', (SELECT SUM(QuoteCount) FROM #summary));

-- ---- timestamp-based recency ------------------------------------------------------------------------------------------------
INSERT #r SELECT N'recency: latest quote per author equals an independent NOT EXISTS (CreatedAt, then Id) definition',
  CASE WHEN NOT EXISTS (SELECT 1 FROM (SELECT q.Author, q.Id FROM dbo.Quotes AS q
                                       WHERE q.IsDeleted = 0 AND NOT EXISTS (SELECT 1 FROM dbo.Quotes AS n
                                             WHERE n.IsDeleted = 0 AND n.Author = q.Author
                                               AND (n.CreatedAt > q.CreatedAt OR (n.CreatedAt = q.CreatedAt AND n.Id > q.Id)))
                                       EXCEPT SELECT Author, LatestQuoteId FROM #summary) AS d)
        AND NOT EXISTS (SELECT 1 FROM #summary AS s JOIN dbo.Quotes AS q ON q.Id = s.LatestQuoteId
                        WHERE q.Author <> s.Author OR q.CreatedAt <> s.LatestQuoteCreatedAt) THEN 1 ELSE 0 END, N'';

INSERT #r SELECT N'recency: CreatedAt, not Id, decides: authors whose highest active Id is NOT their latest quote',
  CASE WHEN COUNT(*) = 3
        AND SUM(CASE WHEN (s.Author = N'Ada Marlowe' AND s.LatestQuoteId = 31 AND m.MaxId = 41)
                       OR (s.Author = N'Bram Okafor' AND s.LatestQuoteId = 32 AND m.MaxId = 40)
                       OR (s.Author = N'Imani Cole'  AND s.LatestQuoteId = 28 AND m.MaxId = 42) THEN 1 ELSE 0 END) = 3 THEN 1 ELSE 0 END,
  ISNULL(STRING_AGG(CONCAT(s.Author, N': latest Id ', s.LatestQuoteId, N' (CreatedAt ', CONVERT(varchar(16), s.LatestQuoteCreatedAt, 120), N'), highest Id ', m.MaxId), N'; '), N'none')
FROM #summary AS s
JOIN (SELECT Author, MAX(Id) AS MaxId FROM dbo.Quotes WHERE IsDeleted = 0 GROUP BY Author) AS m ON m.Author = s.Author
WHERE s.LatestQuoteId <> m.MaxId;

-- ---- timestamp ties ---------------------------------------------------------------------------------------------------------
INSERT #r SELECT N'ties (same author): Greta has two active quotes at her newest CreatedAt; the higher Id wins',
  CASE WHEN t.TiedAtMax = 2 AND s.LatestQuoteId = 37 THEN 1 ELSE 0 END,
  CONCAT(N'quotes at max CreatedAt=', t.TiedAtMax, N', chosen Id=', s.LatestQuoteId)
FROM (SELECT COUNT(*) AS TiedAtMax FROM dbo.Quotes AS q WHERE q.IsDeleted = 0 AND q.Author = N'Greta Lindqvist'
      AND q.CreatedAt = (SELECT MAX(CreatedAt) FROM dbo.Quotes WHERE IsDeleted = 0 AND Author = N'Greta Lindqvist')) AS t
CROSS JOIN (SELECT LatestQuoteId FROM #summary WHERE Author = N'Greta Lindqvist') AS s;

INSERT #r SELECT N'ties (across authors): Elise and Farid share count and latest CreatedAt; output is ordered by Author',
  CASE WHEN e.QuoteCount = f.QuoteCount AND e.LatestQuoteCreatedAt = f.LatestQuoteCreatedAt AND f.Pos = e.Pos + 1 THEN 1 ELSE 0 END,
  CONCAT(N'Elise position ', e.Pos, N', Farid position ', f.Pos)
FROM #summary AS e CROSS JOIN #summary AS f WHERE e.Author = N'Elise Thorne' AND f.Author = N'Farid Nasser';

INSERT #r SELECT N'ordering: positions follow QuoteCount DESC, latest CreatedAt DESC, Author; two executions are identical',
  CASE WHEN NOT EXISTS (SELECT 1 FROM (SELECT Pos, ROW_NUMBER() OVER (ORDER BY QuoteCount DESC, LatestQuoteCreatedAt DESC, Author) AS Expected FROM #summary) AS x WHERE x.Pos <> x.Expected)
        AND NOT EXISTS (SELECT 1 FROM (SELECT Pos, Author, QuoteCount, LatestQuoteId FROM #summary EXCEPT SELECT Pos, Author, QuoteCount, LatestQuoteId FROM #summary2) AS d)
        AND NOT EXISTS (SELECT 1 FROM (SELECT Pos, Author, QuoteCount, LatestQuoteId FROM #summary2 EXCEPT SELECT Pos, Author, QuoteCount, LatestQuoteId FROM #summary) AS d) THEN 1 ELSE 0 END, N'';

-- ---- soft-deleted quotes ----------------------------------------------------------------------------------------------------
INSERT #r SELECT N'soft delete: never chosen as latest; a newer deleted quote is ignored (Ada: 38 vs 31, Dev: 33 vs 44); deleted rows not counted',
  CASE WHEN NOT EXISTS (SELECT 1 FROM #summary AS s JOIN dbo.Quotes AS q ON q.Id = s.LatestQuoteId WHERE q.IsDeleted = 1)
        AND a.QuoteCount = 6 AND a.LatestQuoteId = 31 AND (SELECT COUNT(*) FROM dbo.Quotes WHERE Author = N'Ada Marlowe') = 7
        AND d.LatestQuoteId = 44 THEN 1 ELSE 0 END,
  CONCAT(N'Ada: count ', a.QuoteCount, N' of 7 rows, latest Id ', a.LatestQuoteId, N'; Dev: latest Id ', d.LatestQuoteId)
FROM (SELECT QuoteCount, LatestQuoteId FROM #summary WHERE Author = N'Ada Marlowe') AS a
CROSS JOIN (SELECT LatestQuoteId FROM #summary WHERE Author = N'Dev Raman') AS d;

-- ---- join duplication -------------------------------------------------------------------------------------------------------
INSERT #r SELECT N'join duplication: a naive join to CollectionItems inflates counts (Ada 10 vs 6); the statement does not',
  CASE WHEN n.AdaNaive = 10 AND a.QuoteCount = 6 AND n.AllNaive > 39 THEN 1 ELSE 0 END,
  CONCAT(N'Ada naive rows=', n.AdaNaive, N' vs summary=', a.QuoteCount, N'; all authors naive rows=', n.AllNaive, N' vs 39 active quotes')
FROM (SELECT SUM(CASE WHEN q.Author = N'Ada Marlowe' THEN 1 ELSE 0 END) AS AdaNaive, COUNT(*) AS AllNaive
      FROM dbo.Quotes AS q LEFT JOIN dbo.CollectionItems AS ci ON ci.QuoteId = q.Id WHERE q.IsDeleted = 0) AS n
CROSS JOIN (SELECT QuoteCount FROM #summary WHERE Author = N'Ada Marlowe') AS a;

-- ---- schema fidelity against the existing database created from the same migration (read-only metadata; skipped if absent) -----
CREATE TABLE #fpA (Obj nvarchar(300) NOT NULL, Info nvarchar(300) NOT NULL);   -- QuotesDay7
CREATE TABLE #fpB (Obj nvarchar(300) NOT NULL, Info nvarchar(300) NOT NULL);   -- QuotesN1
DECLARE @tpl nvarchar(max) = N'
INSERT #fp{T} (Obj, Info)
SELECT CONCAT(c.TABLE_NAME, CHAR(46), c.COLUMN_NAME), CONCAT(c.DATA_TYPE, CHAR(47), ISNULL(c.CHARACTER_MAXIMUM_LENGTH, 0), CHAR(47), c.IS_NULLABLE, CHAR(47), c.ORDINAL_POSITION)
FROM [{DB}].INFORMATION_SCHEMA.COLUMNS AS c
UNION ALL
SELECT CONCAT(t.name, CHAR(46), i.name), CONCAT(i.type_desc, CHAR(47), i.is_unique, CHAR(47), i.is_primary_key)
FROM [{DB}].sys.indexes AS i JOIN [{DB}].sys.tables AS t ON t.object_id = i.object_id WHERE i.name IS NOT NULL
UNION ALL
SELECT CONCAT(t.name, CHAR(46), f.name), CONCAT(rt.name, CHAR(47), f.delete_referential_action_desc)
FROM [{DB}].sys.foreign_keys AS f JOIN [{DB}].sys.tables AS t ON t.object_id = f.parent_object_id
JOIN [{DB}].sys.tables AS rt ON rt.object_id = f.referenced_object_id';
IF DB_ID(N'QuotesN1') IS NOT NULL
BEGIN
    DECLARE @a nvarchar(max) = REPLACE(REPLACE(@tpl, N'{T}', N'A'), N'{DB}', N'QuotesDay7');
    DECLARE @b nvarchar(max) = REPLACE(REPLACE(@tpl, N'{T}', N'B'), N'{DB}', N'QuotesN1');
    EXEC (@a);
    EXEC (@b);
END;
IF DB_ID(N'QuotesN1') IS NULL
    INSERT #r VALUES (N'schema: same tables/columns/types/indexes/foreign keys as QuotesN1 except Quotes.CreatedAt', 1, N'skipped: QuotesN1 not present');
ELSE
    INSERT #r SELECT N'schema: same tables/columns/types/indexes/foreign keys as QuotesN1 except Quotes.CreatedAt',
      CASE WHEN (SELECT COUNT(*) FROM #fpA) = (SELECT COUNT(*) FROM #fpB) + 1
            AND NOT EXISTS (SELECT 1 FROM (SELECT Obj, Info FROM #fpB EXCEPT SELECT Obj, Info FROM #fpA) AS d)
            AND (SELECT COUNT(*) FROM (SELECT Obj, Info FROM #fpA EXCEPT SELECT Obj, Info FROM #fpB) AS d) = 1
            AND EXISTS (SELECT 1 FROM (SELECT Obj, Info FROM #fpA EXCEPT SELECT Obj, Info FROM #fpB) AS d
                        WHERE d.Obj = N'Quotes.CreatedAt' AND d.Info = N'datetime2/0/NO/7') THEN 1 ELSE 0 END,
      CONCAT(N'compared ', (SELECT COUNT(*) FROM #fpB), N' column/index/FK fingerprints; only in QuotesDay7: ',
             ISNULL((SELECT STRING_AGG(CONCAT(Obj, N' ', Info), N'; ') FROM (SELECT Obj, Info FROM #fpA EXCEPT SELECT Obj, Info FROM #fpB) AS d), N'none'));

INSERT #r SELECT N'schema: Quotes.CreatedAt default is SYSUTCDATETIME()',
  CASE WHEN EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_Quotes_CreatedAt' AND LOWER(definition) = N'(sysutcdatetime())') THEN 1 ELSE 0 END, N'';

-- ---- output -----------------------------------------------------------------------------------------------------------------
PRINT '--- complete author summary (all authors with active quotes, not truncated)';
SELECT Pos, Author, QuoteCount, LatestQuoteCreatedAt, LatestQuoteId FROM #summary ORDER BY Pos;
PRINT '--- verification checks';
SELECT Id, CASE WHEN Passed = 1 THEN N'PASS' ELSE N'FAIL' END AS Result, [Check], Detail FROM #r ORDER BY Id;
IF (SELECT COUNT(*) FROM #r) <> 14
    THROW 50003, N'Expected 14 verification checks to be recorded.', 1;
IF EXISTS (SELECT 1 FROM #r WHERE Passed = 0)
    THROW 50002, N'Verification failed: see the FAIL rows above.', 1;
PRINT 'All verification checks passed.';
