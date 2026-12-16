-- Execute each numbered block in the indicated session.
-- Prerequisite: setup.sql

-- EXPERIMENT 1: Reproduce a dirty read.

-- 1. Session B: Modify without committing.
BEGIN TRANSACTION;
UPDATE dbo.IsolationDemo SET Balance = 900 WHERE Id = 1;
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- 2. Session A: Read uncommitted data.
SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO

-- 3. Session B: Roll back the modification.
ROLLBACK TRANSACTION;
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO

-- 4. Session A: Read the restored value.
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO

-- EXPERIMENT 2: Prevent a dirty read.

-- 1. Session B: Modify without committing.
BEGIN TRANSACTION;
UPDATE dbo.IsolationDemo SET Balance = 900 WHERE Id = 1;
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- 2. Session A: Attempt to read committed data.
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
SET LOCK_TIMEOUT 5000;
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO

-- 3. Session B: Roll back after the reader times out.
ROLLBACK TRANSACTION;
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO

-- 4. Session A: Read after the rollback.
SELECT Id, Balance FROM dbo.IsolationDemo WHERE Id = 1;
GO
