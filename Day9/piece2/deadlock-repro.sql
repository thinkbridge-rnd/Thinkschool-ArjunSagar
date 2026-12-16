-- Execute the numbered steps in two separate SQLCMD sessions.

-- Step 1: Reset balances before the experiment.
UPDATE dbo.DeadlockDemo SET Balance = 1000;
GO

-- Step 2: Session A
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
SET DEADLOCK_PRIORITY NORMAL;
SET LOCK_TIMEOUT -1;
GO

-- Step 3: Session B
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
SET DEADLOCK_PRIORITY LOW;
SET LOCK_TIMEOUT -1;
GO

-- Step 4: Session A locks Account 1.
BEGIN TRANSACTION;
UPDATE dbo.DeadlockDemo WITH (ROWLOCK)
SET Balance = Balance + 100 WHERE AccountId = 1;
GO

-- Step 5: Session B locks Account 2.
BEGIN TRANSACTION;
UPDATE dbo.DeadlockDemo WITH (ROWLOCK)
SET Balance = Balance + 200 WHERE AccountId = 2;
GO

-- Step 6: Session A requests Account 2 and waits.
UPDATE dbo.DeadlockDemo WITH (ROWLOCK)
SET Balance = Balance + 100 WHERE AccountId = 2;
GO

-- Step 7: Session B requests Account 1, creating a deadlock.
UPDATE dbo.DeadlockDemo WITH (ROWLOCK)
SET Balance = Balance + 200 WHERE AccountId = 1;
GO

-- Step 8: Session B verifies automatic rollback.
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- Step 9: Session A commits after its blocked update completes.
COMMIT TRANSACTION;
SELECT @@TRANCOUNT AS OpenTransactions;
GO

-- Step 10: Verify final balances from either session.
SELECT AccountId, Balance
FROM dbo.DeadlockDemo ORDER BY AccountId;
GO
