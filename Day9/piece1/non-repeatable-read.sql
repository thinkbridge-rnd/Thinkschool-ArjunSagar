-- Execute each numbered block in the indicated session.
-- Initial balance of ID 1 must be 100.

-- EXPERIMENT 1: Reproduce a non-repeatable read.

-- 1. Session A: Begin transaction and read.
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
BEGIN TRANSACTION;
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO

-- 2. Session B: Modify and commit.
BEGIN TRANSACTION;
UPDATE dbo.IsolationDemo SET Balance = 200 WHERE Id = 1;
COMMIT TRANSACTION;
GO

-- 3. Session A: Read again within the same transaction.
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- 4. Session A: End transaction.
COMMIT TRANSACTION;
GO

-- 5. Session B: Restore initial data.
UPDATE dbo.IsolationDemo SET Balance = 100 WHERE Id = 1;
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO

-- EXPERIMENT 2: Prevent a non-repeatable read.

-- 1. Session A: Begin transaction and retain read locks.
SET TRANSACTION ISOLATION LEVEL REPEATABLE READ;
BEGIN TRANSACTION;
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO

-- 2. Session B: Attempt a concurrent update.
SET LOCK_TIMEOUT 5000;
UPDATE dbo.IsolationDemo SET Balance = 200 WHERE Id = 1;
GO

-- 3. Session A: Verify that the balance is unchanged.
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- 4. Session A: Release the locks.
COMMIT TRANSACTION;
GO

-- 5. Session B: Retry the update.
UPDATE dbo.IsolationDemo SET Balance = 200 WHERE Id = 1;
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO

-- 6. Session B: Restore initial data.
UPDATE dbo.IsolationDemo SET Balance = 100 WHERE Id = 1;
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO
