SET NOCOUNT ON;
SET XACT_ABORT ON;

-- Identify the current index configuration
SELECT index_id, name, type_desc
FROM sys.indexes
WHERE object_id = OBJECT_ID('dbo.IndexBenchmark');

-- Prepare identical input rows outside the timed operation
SELECT
    Id + 100000 AS Id,
    Author,
    DATEADD(DAY, 100, CreatedAt) AS CreatedAt,
    Text
INTO #InsertBatch
FROM dbo.IndexBenchmark
WHERE Id <= 10000;

-- Repeat the benchmark three times
DECLARE @Run INT = 1;

WHILE @Run <= 3
BEGIN
    PRINT CONCAT('Write benchmark run: ', @Run);

    BEGIN TRANSACTION;

    SET STATISTICS TIME ON;
    SET STATISTICS IO ON;

    INSERT INTO dbo.IndexBenchmark
        (Id, Author, CreatedAt, Text)
    SELECT Id, Author, CreatedAt, Text
    FROM #InsertBatch;

    SET STATISTICS IO OFF;
    SET STATISTICS TIME OFF;

    ROLLBACK TRANSACTION;

    SET @Run = @Run + 1;
END;

DROP TABLE #InsertBatch;

-- Confirm that the original dataset is unchanged
SELECT COUNT(*) AS TotalRows
FROM dbo.IndexBenchmark;
