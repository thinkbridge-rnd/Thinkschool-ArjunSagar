-- Day 7 Task 1: each author with their quote count and most recent quote, using a (non-recursive) CTE with window functions.
-- Returns EVERY author that has at least one active quote; run.sh limits it to 10 rows only for the submission output.
-- Soft-deleted quotes are excluded before counting and ranking. No join, so nothing multiplies the counts.
-- Recency is CreatedAt; Id is used only as the last tie-break between quotes with an identical CreatedAt.
WITH ranked AS (
    SELECT q.Author,
           q.Id,
           q.Text,
           q.CreatedAt,
           COUNT(*) OVER (PARTITION BY q.Author) AS QuoteCount,
           ROW_NUMBER() OVER (PARTITION BY q.Author ORDER BY q.CreatedAt DESC, q.Id DESC) AS rn
    FROM dbo.Quotes AS q
    WHERE q.IsDeleted = 0
)
SELECT r.Author,
       r.QuoteCount,
       r.CreatedAt AS LatestQuoteCreatedAt,
       r.Id        AS LatestQuoteId,
       r.Text      AS LatestQuote
FROM ranked AS r
WHERE r.rn = 1
ORDER BY r.QuoteCount DESC, r.CreatedAt DESC, r.Author ASC;
