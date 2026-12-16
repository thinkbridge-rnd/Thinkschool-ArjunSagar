-- Execute the numbered steps in two separate SQLCMD sessions.

-- Step 1: Reset balances before the experiment.
UPDATE dbo.DeadlockDemo SET Balance = 1000;
GO

-- Step 2: Execute in both sessions.
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
SET DEADLOCK_PRIORITY NORMAL;
SET LOCK_TIMEOUT -1;
GO

-- Step 3: Session A locks Account 1.
BEGIN TRANSACTION;
UPDATE dbo.DeadlockDemo WITH (ROWLOCK)
SET Balance = Balance + 100 WHERE AccountId = 1;
GO

-- Step 4: Session B requests Account 1.
BEGIN TRANSACTION;
UPDATE dbo.DeadlockDemo WITH (ROWLOCK)
SET Balance = Balance + 200 WHERE AccountId = 1;
GO

-- Step 5: Session A updates Account 2 and commits.
UPDATE dbo.DeadlockDemo WITH (ROWLOCK)
SET Balance = Balance + 100 WHERE AccountId = 2;
COMMIT TRANSACTION;
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- Step 6: After its pending update completes,
-- Session B updates Account 2 and commits.
UPDATE dbo.DeadlockDemo WITH (ROWLOCK)
SET Balance = Balance + 200 WHERE AccountId = 2;
COMMIT TRANSACTION;
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- Step 7: Verify final balances from either session.
SELECT AccountId, Balance
FROM dbo.DeadlockDemo ORDER BY AccountId;
GO
