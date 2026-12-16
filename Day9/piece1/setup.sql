SET NOCOUNT ON;

CREATE TABLE dbo.IsolationDemo (
    Id INT PRIMARY KEY,
    Balance INT NOT NULL
);

INSERT INTO dbo.IsolationDemo (Id, Balance)
VALUES
    (1, 100),
    (3, 300),
    (5, 500);

SELECT *
FROM dbo.IsolationDemo
ORDER BY Id;
GO
