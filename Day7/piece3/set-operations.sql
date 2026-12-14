-- 1. EXCEPT: authors with active quotes but no tagged active quotes.
SELECT Author
FROM dbo.Quotes
WHERE IsDeleted = 0
EXCEPT
SELECT q.Author
FROM dbo.Quotes AS q
JOIN dbo.QuoteTags AS qt ON qt.QuoteId = q.Id
WHERE q.IsDeleted = 0;

-- 2. INTERSECT: authors appearing in both categories.
SELECT q.Author
FROM dbo.Quotes AS q
JOIN dbo.QuoteTags AS qt ON qt.QuoteId = q.Id
WHERE q.IsDeleted = 0 AND qt.Category = 'Classic'
INTERSECT
SELECT q.Author
FROM dbo.Quotes AS q
JOIN dbo.QuoteTags AS qt ON qt.QuoteId = q.Id
WHERE q.IsDeleted = 0 AND qt.Category = 'Modern';

-- 3. UNION: unique tags used across Classic and Modern.
SELECT t.Name AS Tag
FROM dbo.Tags AS t
JOIN dbo.QuoteTags AS qt ON qt.TagId = t.Id
JOIN dbo.Quotes AS q ON q.Id = qt.QuoteId
WHERE q.IsDeleted = 0 AND qt.Category = 'Classic'
UNION
SELECT t.Name AS Tag
FROM dbo.Tags AS t
JOIN dbo.QuoteTags AS qt ON qt.TagId = t.Id
JOIN dbo.Quotes AS q ON q.Id = qt.QuoteId
WHERE q.IsDeleted = 0 AND qt.Category = 'Modern';
