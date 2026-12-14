#!/usr/bin/env bash
# Day 7 Task 1: runs the QuotesDay7 scripts inside the existing SQL Server container (quotes-n1-sql).
#   ./run.sh setup [--reset]   create QuotesDay7 (schema.sql + CreatedAt + seed). Fails if it exists; --reset drops it first.
#   ./run.sh queries           joins-and-ctes.sql, then author-summary.sql (all authors, then the top 10 for submission)
#   ./run.sh verify            verify.sql (exits non-zero on any FAIL)
#   ./run.sh all [--reset]     setup, queries, verify, in that order; also proves QuotesN1 was not changed
# The SA password never leaves the container: sqlcmd reads it from SQLCMDPASSWORD, set from the container's own
# MSSQL_SA_PASSWORD, so it is not an argument, not in this file and not printed. sqlcmd -b stops at the first error.
set -euo pipefail
cd "$(dirname "$0")"
CONTAINER=quotes-n1-sql
DB=QuotesDay7

# sql <database> [sqlcmd args...] : script on stdin
sql() {
  local db="$1"; shift
  docker exec -i "$CONTAINER" sh -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b -I -W -s " | " -d "$0" "$@"' "$db" "$@"
}

# inline <file> : expands ':r X' (verbatim include) and ':rstr X' (include as T-SQL string content, quotes doubled)
inline() {
  awk -v q="'" '
    /^:r +/    { f = $2; while ((getline l < f) > 0) print l; close(f); next }
    /^:rstr +/ { f = $2; while ((getline l < f) > 0) { gsub(q, q q, l); print l }; close(f); next }
    { print }' "$1"
}

# The N1 fingerprint is read-only: row checksums of the three quote tables plus the table/column layout.
n1_fingerprint() {
  sql QuotesN1 -h -1 <<'SQL'
SET NOCOUNT ON;
SELECT CONCAT((SELECT COUNT_BIG(*) FROM dbo.Quotes), '/', (SELECT CHECKSUM_AGG(CHECKSUM(*)) FROM dbo.Quotes), '/',
              (SELECT COUNT_BIG(*) FROM dbo.Collections), '/', (SELECT CHECKSUM_AGG(CHECKSUM(*)) FROM dbo.Collections), '/',
              (SELECT COUNT_BIG(*) FROM dbo.CollectionItems), '/', (SELECT CHECKSUM_AGG(CHECKSUM(*)) FROM dbo.CollectionItems), '/',
              (SELECT COUNT(*) FROM sys.tables), '/', (SELECT COUNT(*) FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id));
SQL
}

preflight() {
  [ "$(docker inspect -f '{{.State.Running}}' "$CONTAINER" 2>/dev/null)" = true ] || { echo "Container $CONTAINER is not running." >&2; exit 1; }
  docker exec "$CONTAINER" sh -c '[ -n "$MSSQL_SA_PASSWORD" ]' || { echo "MSSQL_SA_PASSWORD is not set in $CONTAINER." >&2; exit 1; }
}

do_setup() {
  if [ "${1:-}" = "--reset" ]; then
    echo ">> --reset given: dropping $DB (only this database)"
    sql master -Q "IF DB_ID(N'$DB') IS NOT NULL BEGIN ALTER DATABASE [$DB] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$DB]; END"
  elif [ -n "${1:-}" ]; then
    echo "Unknown option: $1" >&2; exit 2
  fi
  echo ">> setup: schema.sql + CreatedAt + seed"
  inline setup.sql | sql master
}

do_queries() {
  echo ">> joins-and-ctes.sql"
  sql "$DB" < joins-and-ctes.sql
  echo ">> author-summary.sql: complete result (all authors)"
  sql "$DB" < author-summary.sql
  echo ">> author-summary.sql: top 10 rows (submission output)"
  { echo "SET ROWCOUNT 10;"; echo "GO"; cat author-summary.sql; } | sql "$DB"
}

do_verify() {
  echo ">> verify.sql"
  inline verify.sql | sql "$DB"
}

preflight
case "${1:-}" in
  setup)   do_setup "${2:-}" ;;
  queries) do_queries ;;
  verify)  do_verify ;;
  all)
    before="$(n1_fingerprint)"
    do_setup "${2:-}"; do_queries; do_verify
    after="$(n1_fingerprint)"
    if [ "$before" = "$after" ]; then echo ">> QuotesN1 unchanged (read-only fingerprint identical before and after: $before)"
    else echo "QuotesN1 fingerprint changed: $before -> $after" >&2; exit 1; fi ;;
  *) echo "Usage: $0 {setup [--reset] | queries | verify | all [--reset]}" >&2; exit 2 ;;
esac
