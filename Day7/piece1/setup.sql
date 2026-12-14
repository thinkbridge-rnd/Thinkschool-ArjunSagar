-- Day 7 Task 1: creates the QuotesDay7 database, applies the Day 5 Task 6 SQL Server schema, adds Quotes.CreatedAt and seeds it.
-- Run with sqlcmd from the directory that contains schema.sql: the ':r schema.sql' line below is resolved relative to sqlcmd's working directory.
-- Fails safely if QuotesDay7 already exists; it never drops anything (drop the database manually to start over).
SET NOCOUNT ON;
IF DB_ID(N'QuotesDay7') IS NOT NULL
    THROW 50001, N'QuotesDay7 already exists. Drop it manually to recreate it.', 1;
GO
CREATE DATABASE QuotesDay7;
GO
USE QuotesDay7;
GO

-- 1. Baseline: the existing SqlServerQuotesDbContext migration (InitialSqlServer), generated unchanged by dotnet ef.
:r schema.sql

-- 2. The only domain schema addition. Day 7 database only: no EF migration, QuotesN1 and QuotesApi are untouched.
ALTER TABLE dbo.Quotes ADD CreatedAt datetime2 NOT NULL CONSTRAINT DF_Quotes_CreatedAt DEFAULT SYSUTCDATETIME();
GO

-- 3. Synthetic seed (fictional authors and quotes). Conventions follow the application's domain rules:
--    * quote ownership columns stay NULL (the legacy "ownerless" convention; no Users rows exist, so no QuotesApi/<id> owner);
--    * collections use OwnerId 0 and a 3-80 character name; an item is unique per (collection, quote), max 50 per collection;
--    * a quote soft-deleted after being added keeps its CollectionItems row (what the API does), so two such items exist;
--    * CollectionItems.QuoteId has no foreign key in the application schema, so every seeded QuoteId was checked against Quotes when the seed was verified.
-- Ids are explicit so the data is identical on every run. Ids 1-30 are in chronological order; 31-44 were "inserted later",
-- and 41-42 are backdated imports: their Id is higher than that of newer quotes by the same author.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

SET IDENTITY_INSERT dbo.Quotes ON;
INSERT INTO dbo.Quotes (Id, Author, Text, IsDeleted, CreatedAt) VALUES
 ( 1, N'Ada Marlowe',     N'Write the boring part first; the clever part will wait.',  0, '2026-11-23T09:00:00'),
 ( 2, N'Bram Okafor',     N'A schema is a promise you make to your future self.',      0, '2026-11-23T14:30:00'),
 ( 3, N'Celia Venn',      N'Slow is smooth, and smooth gets reviewed once.',           0, '2026-11-24T10:15:00'),
 ( 4, N'Dev Raman',       N'Measure first, then argue about the tolerance.',           0, '2026-11-24T16:45:00'),
 ( 5, N'Ada Marlowe',     N'Every shortcut is a loan with interest.',                  0, '2026-11-25T08:20:00'),
 ( 6, N'Elise Thorne',    N'Silence in the logs is not the same as health.',           0, '2026-11-25T11:05:00'),
 ( 7, N'Farid Nasser',    N'Name the thing before you build the thing.',               0, '2026-11-26T13:40:00'),
 ( 8, N'Bram Okafor',     N'Cache invalidation is just honesty on a timer.',           0, '2026-11-27T09:10:00'),
 ( 9, N'Greta Lindqvist', N'Small functions age better than big comments.',            0, '2026-11-27T15:25:00'),
 (10, N'Hugo Delacroix',  N'Ship the smallest thing that can be wrong.',               0, '2026-11-28T10:00:00'),
 (11, N'Celia Venn',      N'A good rollback plan is a kind of optimism.',              0, '2026-11-29T12:30:00'),
 (12, N'Mara Quill',      N'This one was retracted before anyone read it.',            1, '2026-11-29T17:00:00'),
 (13, N'Ada Marlowe',     N'Readable code is a gift to a tired colleague.',            0, '2026-11-30T09:45:00'),
 (14, N'Imani Cole',      N'Ask what the data refuses to say.',                        0, '2026-12-01T08:55:00'),
 (15, N'Dev Raman',       N'Latency hides in the places nobody measures.',             0, '2026-12-01T14:15:00'),
 (16, N'Jonas Weber',     N'Tests are the questions you asked yesterday.',             0, '2026-12-02T10:30:00'),
 (17, N'Bram Okafor',     N'Indexes are opinions about the future.',                   0, '2026-12-02T16:00:00'),
 (18, N'Kira Sato',       N'Make the failure loud and the recovery quiet.',            0, '2026-12-03T09:20:00'),
 (19, N'Celia Venn',      N'Review the diff, not the author.',                         0, '2026-12-04T11:50:00'),
 (20, N'Elise Thorne',    N'Retries without limits are just a slower outage.',         0, '2026-12-04T15:35:00'),
 (21, N'Farid Nasser',    N'Simple joins make for kind reports.',                      0, '2026-12-05T10:10:00'),
 (22, N'Greta Lindqvist', N'Delete the code you are afraid to read.',                  0, '2026-12-06T13:00:00'),
 (23, N'Ada Marlowe',     N'Naming is the cheapest form of documentation.',            0, '2026-12-07T09:30:00'),
 (24, N'Dev Raman',       N'A dashboard nobody checks is decoration.',                 0, '2026-12-07T14:45:00'),
 (25, N'Mara Quill',      N'Withdrawn draft, kept only for the audit trail.',          1, '2026-12-08T08:40:00'),
 (26, N'Hugo Delacroix',  N'Start with the question, then pick the tool.',             0, '2026-12-08T12:20:00'),
 (27, N'Bram Okafor',     N'This quote was removed after it was filed.',               1, '2026-12-09T10:05:00'),
 (28, N'Imani Cole',      N'Counting twice is cheaper than explaining once.',          0, '2026-12-09T15:15:00'),
 (29, N'Celia Venn',      N'Leave the campsite cleaner than the ticket found it.',     0, '2026-12-10T09:00:00'),
 (30, N'Jonas Weber',     N'Flaky tests are bugs wearing a disguise.',                 0, '2026-12-10T13:30:00'),
 (31, N'Ada Marlowe',     N'Last week''s hack is this week''s architecture.',          0, '2026-12-11T10:00:00'),
 (32, N'Bram Okafor',     N'Constraints are documentation the database can enforce.',  0, '2026-12-11T14:00:00'),
 (33, N'Dev Raman',       N'Superseded take, retracted the same morning.',             1, '2026-12-12T09:00:00'),
 (34, N'Elise Thorne',    N'Observability starts with a question worth asking.',       0, '2026-12-12T11:30:00'),
 (35, N'Farid Nasser',    N'A migration is a conversation with every old row.',        0, '2026-12-12T11:30:00'),
 (36, N'Greta Lindqvist', N'Pair for the hard part, solo for the polish.',             0, '2026-12-12T16:00:00'),
 (37, N'Greta Lindqvist', N'Good defaults are a form of respect.',                     0, '2026-12-12T16:00:00'),
 (38, N'Ada Marlowe',     N'Retracted after a correction, newest of all.',             1, '2026-12-13T08:00:00'),
 (39, N'Kira Sato',       N'Rotate the secret before you need to.',                    0, '2026-12-11T08:30:00'),
 (40, N'Bram Okafor',     N'Idempotent scripts forgive impatient hands.',              0, '2026-12-10T18:00:00'),
 (41, N'Ada Marlowe',     N'Imported from the old wiki, written long ago.',            0, '2026-12-01T07:00:00'),
 (42, N'Imani Cole',      N'Imported from the old wiki, also long ago.',               0, '2026-11-20T08:00:00'),
 (43, N'Celia Venn',      N'Merge early, apologise rarely.',                           0, '2026-12-12T09:30:00'),
 (44, N'Dev Raman',       N'Capacity planning is mostly humility.',                    0, '2026-12-10T20:00:00');
SET IDENTITY_INSERT dbo.Quotes OFF;

SET IDENTITY_INSERT dbo.Collections ON;
INSERT INTO dbo.Collections (Id, Name, OwnerId) VALUES
 (1, N'Engineering Habits',    0),
 (2, N'Code Review Notes',     0),
 (3, N'Reliability Reminders', 0),
 (4, N'Unused Draft',          0);   -- no items: shows up in LEFT JOIN demos
SET IDENTITY_INSERT dbo.Collections OFF;

-- AddedAt is "hours after the quote was created", so it is always later than CreatedAt but orders differently (it is NOT a creation time).
INSERT INTO dbo.CollectionItems (CollectionId, QuoteId, AddedAt)
SELECT v.CollectionId, v.QuoteId, DATEADD(HOUR, v.HoursLater, q.CreatedAt)
FROM (VALUES
 (1, 1, 2), (2, 1, 5), (3, 1, 9),   -- quote 1 is in three collections
 (1, 5, 3), (2, 5, 6),
 (3,13, 4),
 (1,31, 1), (2,31, 2),
 (1, 8, 5),
 (2,17, 7),
 (1, 3, 2), (3, 3,12),
 (2,11, 3),
 (3,43, 1),
 (1, 4, 4),
 (2,24, 2), (3,24, 6),
 (3, 6, 5),
 (1, 9, 3),
 (2,37, 2),
 (2,14, 8),
 (1,27, 6),                          -- quote 27 was soft-deleted afterwards: the item stays
 (2,38, 4)                           -- quote 38 was soft-deleted afterwards: the item stays
) AS v (CollectionId, QuoteId, HoursLater)
JOIN dbo.Quotes AS q ON q.Id = v.QuoteId;

COMMIT TRANSACTION;
GO
