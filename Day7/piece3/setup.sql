SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.Tags', 'U') IS NULL
    CREATE TABLE dbo.Tags (
        Id int PRIMARY KEY,
        Name nvarchar(50) NOT NULL UNIQUE
    );

IF OBJECT_ID('dbo.QuoteTags', 'U') IS NULL
    CREATE TABLE dbo.QuoteTags (
        QuoteId int NOT NULL,
        TagId int NOT NULL REFERENCES dbo.Tags(Id),
        Category varchar(10) NOT NULL
            CHECK (Category IN ('Classic', 'Modern')),
        PRIMARY KEY (QuoteId, TagId, Category),
        FOREIGN KEY (QuoteId) REFERENCES dbo.Quotes(Id)
    );

IF NOT EXISTS (SELECT 1 FROM dbo.Tags)
    INSERT INTO dbo.Tags (Id, Name) VALUES
        (1, N'Wisdom'),
        (2, N'Craft'),
        (3, N'Reliability'),
        (4, N'Teamwork');

IF NOT EXISTS (SELECT 1 FROM dbo.QuoteTags)
    INSERT INTO dbo.QuoteTags (QuoteId, TagId, Category) VALUES
        (1, 1, 'Classic'),
        (5, 2, 'Modern'),
        (2, 1, 'Classic'),
        (8, 3, 'Modern'),
        (3, 4, 'Classic'),
        (11, 4, 'Modern'),
        (4, 2, 'Modern'),
        (9, 2, 'Classic'),
        (22, 4, 'Modern'),
        (6, 3, 'Modern');

COMMIT TRANSACTION;
