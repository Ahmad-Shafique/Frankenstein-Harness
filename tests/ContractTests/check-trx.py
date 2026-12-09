#!/usr/bin/env python3
"""Validate that a VSTest TRX contains real, successful executed test cases."""

import argparse
import sys
import xml.etree.ElementTree as ET
from pathlib import Path


def fail(message: str) -> int:
    print(f"FAIL TRX {message}", file=sys.stderr)
    return 1


def local_name(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--trx", required=True, type=Path)
    parser.add_argument("--minimum", required=True, type=int)
    parser.add_argument("--test-exit", required=True, type=int)
    args = parser.parse_args()

    if args.minimum < 1:
        return fail(f"minimum must be positive, got {args.minimum}")
    if args.test_exit != 0:
        return fail(f"dotnet test exited {args.test_exit}")
    if not args.trx.is_file():
        return fail(f"missing results file: {args.trx}")

    try:
        root = ET.parse(args.trx).getroot()
    except (ET.ParseError, OSError) as error:
        return fail(f"could not parse {args.trx}: {error}")

    counters = next((node for node in root.iter() if local_name(node.tag) == "Counters"), None)
    if counters is None:
        return fail(f"has no Counters element: {args.trx}")

    try:
        total = int(counters.attrib["total"])
        executed = int(counters.attrib["executed"])
        passed = int(counters.attrib["passed"])
        failed = int(counters.attrib["failed"])
        error = int(counters.attrib.get("error", "0"))
        timeout = int(counters.attrib.get("timeout", "0"))
        aborted = int(counters.attrib.get("aborted", "0"))
        not_executed = int(counters.attrib.get("notExecuted", "0"))
    except (KeyError, ValueError) as error_value:
        return fail(f"has invalid Counters values: {error_value}")

    results = [node for node in root.iter() if local_name(node.tag) == "UnitTestResult"]
    outcomes = [node.attrib.get("outcome", "").casefold() for node in results]
    passed_results = sum(outcome == "passed" for outcome in outcomes)
    non_passed = [outcome or "missing outcome" for outcome in outcomes if outcome != "passed"]

    if total < 1 or executed < 1 or not results:
        return fail(f"contains no executed test cases (total={total}, executed={executed})")
    if total != len(results):
        return fail(f"counter total={total} differs from {len(results)} UnitTestResult elements")
    if executed < args.minimum:
        return fail(f"executed={executed} is below minimum={args.minimum}")
    if passed != executed or passed_results != passed:
        return fail(f"passed={passed}, result-passed={passed_results}, executed={executed}")
    if failed or error or timeout or aborted or not_executed or non_passed:
        return fail(
            f"contains non-passing results: failed={failed}, error={error}, timeout={timeout}, "
            f"aborted={aborted}, notExecuted={not_executed}, outcomes={non_passed[:5]}"
        )

    print(f"PASS TRX results={len(results)} executed={executed} passed={passed} minimum={args.minimum}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
