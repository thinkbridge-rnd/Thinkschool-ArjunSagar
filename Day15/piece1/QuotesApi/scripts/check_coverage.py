#!/usr/bin/env python3
"""Coverage gate (called by check-coverage.sh).

Usage: check_coverage.py <min-line-percent> <merged-cobertura.xml> [<input-results-dir> ...]

1. Every <input-results-dir> (one per test run) must contain at least one coverage.cobertura.xml and
   every such file must be a valid report.
2. The merged report must be valid and its line coverage must be >= <min-line-percent>.

Reports are parsed with xml.etree.ElementTree, so a document that is not well formed (truncated, unbalanced or
junk around valid-looking <coverage> tags) is rejected. The threshold uses exact integer arithmetic
(covered * 100 >= valid * MIN): no rounding, so exactly 70% passes and 69.99% fails.
"""
import os
import re
import sys
import xml.etree.ElementTree as ET
from fractions import Fraction

REPORT_NAME = "coverage.cobertura.xml"
INT = re.compile(r"[0-9]+")          # ASCII digits only: rejects '-5', '+5', ' 5', '5.0', '', 'abc'
RATE = re.compile(r"[0-9]*\.?[0-9]+([eE][-+]?[0-9]+)?")


class GateError(Exception):
    pass


def fail(message):
    print(f"COVERAGE GATE FAILED: {message}", file=sys.stderr)
    sys.exit(1)


def count(path, root, name, required=True):
    value = root.get(name)
    if value is None:
        if required:
            raise GateError(f"{path}: missing attribute '{name}'")
        return None
    if not INT.fullmatch(value):
        raise GateError(f"{path}: {name} '{value}' is not a non-negative integer")
    return int(value)


def validate(path):
    """Returns (lines_covered, lines_valid) for a valid report, else raises GateError."""
    if not os.path.isfile(path):
        raise GateError(f"coverage report not found: {path}")
    if os.path.getsize(path) == 0:
        raise GateError(f"coverage report is empty: {path}")
    try:
        root = ET.parse(path).getroot()          # raises on any malformed document
    except ET.ParseError as e:
        raise GateError(f"{path} is not well-formed XML: {e}")
    if root.tag != "coverage":
        raise GateError(f"{path}: root element is '{root.tag}', expected 'coverage'")

    covered = count(path, root, "lines-covered")
    valid = count(path, root, "lines-valid")
    if valid == 0:
        raise GateError(f"{path}: lines-valid is 0, nothing was measured")
    if covered > valid:
        raise GateError(f"{path}: lines-covered ({covered}) is greater than lines-valid ({valid})")

    b_cov = count(path, root, "branches-covered", required=False)
    b_val = count(path, root, "branches-valid", required=False)
    if (b_cov is None) != (b_val is None):
        raise GateError(f"{path}: only one of branches-covered / branches-valid is present")
    if b_cov is not None and b_cov > b_val:
        raise GateError(f"{path}: branches-covered ({b_cov}) is greater than branches-valid ({b_val})")

    rate = root.get("line-rate")
    if rate is not None:
        # Must be a plain number in [0,1] that agrees with covered/valid (tolerance covers float formatting).
        if not RATE.fullmatch(rate) or not 0 <= Fraction(rate) <= 1 \
                or abs(Fraction(rate) - Fraction(covered, valid)) >= Fraction(1, 1000):
            raise GateError(f"{path}: line-rate '{rate}' is invalid or inconsistent with lines-covered/lines-valid "
                            f"({covered}/{valid})")
    return covered, valid


def main(argv):
    if len(argv) < 3:
        fail(f"usage: {argv[0]} <min-line-percent> <merged-cobertura.xml> [<input-results-dir> ...]")
    if not INT.fullmatch(argv[1]) or int(argv[1]) > 100:
        fail(f"minimum '{argv[1]}' must be an integer from 0 to 100")
    minimum, merged, inputs = int(argv[1]), argv[2], argv[3:]

    try:
        for directory in inputs:
            if not os.path.isdir(directory):
                raise GateError(f"results directory not found: {directory}")
            reports = sorted(os.path.join(d, f) for d, _, files in os.walk(directory) for f in files if f == REPORT_NAME)
            if not reports:
                raise GateError(f"no {REPORT_NAME} in {directory}")
            for report in reports:
                covered, valid = validate(report)
                print(f"OK input report: {report} ({covered}/{valid} lines)")
        covered, valid = validate(merged)
    except GateError as e:
        fail(str(e))

    passed = covered * 100 >= valid * minimum
    percent = covered * 100 / valid
    print(f"Line coverage: {covered}/{valid} = {percent:.2f}% (minimum {minimum}%) -> {'PASSED' if passed else 'FAILED'}")
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
