SELECT
    Author,
    Id AS QId,
    CreatedAt AS QDate,
    SUM(1) OVER (
        PARTITION BY Author
        ORDER BY CreatedAt, Id
        ROWS UNBOUNDED PRECEDING
    ) AS RC,
    DATEDIFF(DAY,
        LAG(CreatedAt) OVER (
            PARTITION BY Author
            ORDER BY CreatedAt, Id
        ), CreatedAt
    ) AS Gap,
    Text AS Quote
FROM dbo.Quotes
WHERE IsDeleted = 0
ORDER BY Author, CreatedAt, Id;
