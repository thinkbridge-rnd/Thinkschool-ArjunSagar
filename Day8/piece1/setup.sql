SET NOCOUNT ON;

CREATE TABLE dbo.IndexBenchmark (
    Id INT NOT NULL,
    Author NVARCHAR(100) NOT NULL,
    CreatedAt DATETIME2 NOT NULL,
    Text NVARCHAR(500) NOT NULL
);

-- Generate 100,000 sequential numbers
WITH Numbers AS (
    SELECT TOP (100000)
        ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects a
    CROSS JOIN sys.all_objects b
)
INSERT INTO dbo.IndexBenchmark (Id, Author, CreatedAt, Text)
SELECT
    n,
    CONCAT('Author ', (n - 1) % 1000 + 1),
    DATEADD(MINUTE, n - 1, CAST('2026-06-01' AS DATETIME2)),
    CONCAT('Quote ', n, ': ', REPLICATE('Sample quote text. ', 10))
FROM Numbers;

-- Verify the generated dataset
SELECT
    COUNT(*) AS TotalRows,
    COUNT(DISTINCT Id) AS UniqueIds,
    COUNT(DISTINCT Author) AS UniqueAuthors,
    MIN(CreatedAt) AS FirstDate,
    MAX(CreatedAt) AS LastDate
FROM dbo.IndexBenchmark;

-- Verify that the table is a heap
SELECT index_id, name, type_desc
FROM sys.indexes
WHERE object_id = OBJECT_ID('dbo.IndexBenchmark');
