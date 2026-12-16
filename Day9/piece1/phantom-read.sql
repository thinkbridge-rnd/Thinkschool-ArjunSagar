-- Execute each numbered block in the indicated session.
-- Initial table must contain IDs 1, 3 and 5.
-- ROWLOCK and FORCESEEK encourage reproducible locking
-- behaviour on the small indexed demonstration table.

-- EXPERIMENT 1: Reproduce a phantom read.

-- 1. Session A: Begin transaction and read a range.
SET TRANSACTION ISOLATION LEVEL REPEATABLE READ;
BEGIN TRANSACTION;
SELECT Id, Balance
FROM dbo.IsolationDemo WITH (ROWLOCK, FORCESEEK)
WHERE Id BETWEEN 1 AND 5
ORDER BY Id;
GO

-- 2. Session B: Insert a new matching row.
INSERT INTO dbo.IsolationDemo (Id, Balance)
VALUES (4, 400);
GO

-- 3. Session A: Repeat the same range query.
SELECT Id, Balance
FROM dbo.IsolationDemo WITH (ROWLOCK, FORCESEEK)
WHERE Id BETWEEN 1 AND 5
ORDER BY Id;
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- 4. Session A: End transaction.
COMMIT TRANSACTION;
GO

-- 5. Session B: Restore initial data.
DELETE FROM dbo.IsolationDemo WHERE Id = 4;
SELECT Id, Balance FROM dbo.IsolationDemo ORDER BY Id;
GO

-- EXPERIMENT 2: Prevent a phantom read.

-- 1. Session A: Begin transaction and protect the range.
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
BEGIN TRANSACTION;
SELECT Id, Balance
FROM dbo.IsolationDemo WITH (ROWLOCK, FORCESEEK)
WHERE Id BETWEEN 1 AND 5
ORDER BY Id;
GO

-- 2. Session B: Attempt to insert a matching row.
SET LOCK_TIMEOUT 5000;
INSERT INTO dbo.IsolationDemo (Id, Balance)
VALUES (4, 400);
GO

-- 3. Session A: Verify that the result set is unchanged.
SELECT Id, Balance
FROM dbo.IsolationDemo WITH (ROWLOCK, FORCESEEK)
WHERE Id BETWEEN 1 AND 5
ORDER BY Id;
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- 4. Session A: Release the locks.
COMMIT TRANSACTION;
GO

-- 5. Session B: Retry the insertion.
INSERT INTO dbo.IsolationDemo (Id, Balance)
VALUES (4, 400);
SELECT Id, Balance FROM dbo.IsolationDemo ORDER BY Id;
GO

-- 6. Session B: Restore initial data.
DELETE FROM dbo.IsolationDemo WHERE Id = 4;
SELECT Id, Balance FROM dbo.IsolationDemo ORDER BY Id;
GO
