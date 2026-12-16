SET NOCOUNT ON;

CREATE TABLE dbo.DeadlockDemo (
    AccountId INT PRIMARY KEY,
    Balance INT NOT NULL
);

INSERT INTO dbo.DeadlockDemo (AccountId, Balance)
VALUES (1, 1000), (2, 1000);

SELECT * FROM dbo.DeadlockDemo
ORDER BY AccountId;
GO
