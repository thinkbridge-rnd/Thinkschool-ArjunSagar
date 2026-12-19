#!/usr/bin/env bash
# Coverage gate entry point.
#   Usage: scripts/check-coverage.sh <min-line-percent> <merged-cobertura.xml> [<input-results-dir> ...]
# The checks (XML parsing with xml.etree.ElementTree, validation, exact integer threshold) are in check_coverage.py.
exec python3 "$(dirname "$0")/check_coverage.py" "$@"
