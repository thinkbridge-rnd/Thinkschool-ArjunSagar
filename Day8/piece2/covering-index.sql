-- Prerequisite: Day 8 Task 1 benchmark table and indexes.
-- Run before IX_Benchmark_Author_Covering has been created.

-- Before: capture the Key Lookup and logical reads
SET STATISTICS IO ON;
SET STATISTICS XML ON;

SELECT Id, Author, Text
FROM dbo.IndexBenchmark
WHERE Author = 'Author 500';

SET STATISTICS XML OFF;
SET STATISTICS IO OFF;
GO

-- Create the covering index
CREATE NONCLUSTERED INDEX IX_Benchmark_Author_Covering
ON dbo.IndexBenchmark(Author)
INCLUDE (Text);
GO

-- After: verify that the Key Lookup is eliminated
SET STATISTICS IO ON;
SET STATISTICS XML ON;

SELECT Id, Author, Text
FROM dbo.IndexBenchmark
WHERE Author = 'Author 500';

SET STATISTICS XML OFF;
SET STATISTICS IO OFF;
GO
