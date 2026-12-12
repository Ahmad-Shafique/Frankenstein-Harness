#!/usr/bin/env python3
"""Ensure every discovered test suite is executed or explicitly pending."""

from __future__ import annotations

import os
import re
import sys
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
SCAN_ROOTS = ("src", "tests", "eng", "integrations")
PRUNED_DIRECTORIES = {".git", "bin", "obj", "node_modules", ".venv", "venv", "artifacts"}

CLASS_RE = re.compile(
    r"^[ \t]*(?:(?:public|internal|private|protected|static|abstract|sealed|partial|new)\s+)*"
    r"(?:class|record)\s+([A-Za-z_][A-Za-z0-9_]*)\b",
    re.MULTILINE,
)
TEST_ATTRIBUTE_RE = re.compile(r"\[(Fact|Theory|LinuxOnlyFact|WindowsOnlyFact)\b")


def source_files() -> list[Path]:
    result: list[Path] = []
    for root_name in SCAN_ROOTS:
        root = ROOT / root_name
        if not root.is_dir():
            continue
        for current, directories, filenames in os.walk(root):
            directories[:] = sorted(name for name in directories if name not in PRUNED_DIRECTORIES)
            for filename in filenames:
                result.append(Path(current) / filename)
    return sorted(result)


def relative(path: Path) -> str:
    return path.relative_to(ROOT).as_posix()


def windows_only_suite_id(class_name: str) -> str:
    stem = class_name
    for suffix in ("AssertionTests", "Tests", "Contracts"):
        if stem.endswith(suffix):
            stem = stem[: -len(suffix)]
            break
    words = re.sub(r"([a-z0-9])([A-Z])", r"\1-\2", stem).lower().strip("-")
    return f"{words or class_name.lower()}-windowsonly"


def discover(files: list[Path]) -> set[str]:
    suites: set[str] = set()

    for path in files:
        rel = relative(path)
        if path.name.endswith((".test.mjs", ".test.js", ".test.cjs", ".test.ts", ".test.mts", ".test.cts")):
            # Node's directory form executes all matching files in the directory;
            # one discovered suite therefore represents the exact directory runner.
            suites.add(f"node-tests:{path.parent.relative_to(ROOT).as_posix()}")
        elif path.name.startswith("test_") and path.suffix == ".py":
            suites.add(f"python:{rel}")
        elif path.name.startswith("run-") and path.suffix == ".mjs":
            # Include all run-* module runners. This covers the requested
            # run-*tests*.mjs shape and the existing run-route-vectors.mjs runner.
            suites.add(f"runner:{rel}")

    for path in files:
        if path.suffix != ".cs":
            continue
        source = path.read_text(encoding="utf-8")
        classes = list(CLASS_RE.finditer(source))
        for index, match in enumerate(classes):
            end = classes[index + 1].start() if index + 1 < len(classes) else len(source)
            class_source = source[match.end() : end]
            attributes = set(TEST_ATTRIBUTE_RE.findall(class_source))
            attributes.update(
                re.findall(r"\[Xunit\.(Fact|Theory)\b", class_source)
            )
            if not attributes:
                continue
            class_name = match.group(1)
            suites.add(f"xunit:{class_name}")
            if "WindowsOnlyFact" in attributes:
                suites.add(windows_only_suite_id(class_name))

    return suites


def parse_pending(items: list[str]) -> tuple[set[str], list[str]]:
    pending: set[str] = set()
    errors: list[str] = []
    for item in items:
        marker, separator, suite = item.partition(":")
        if not separator or not marker.startswith("PENDING-") or not suite:
            errors.append(f"malformed pending suite entry: {item}")
        else:
            pending.add(suite)
    return pending, errors


def main() -> int:
    discovered = discover(source_files())
    executed = set(os.environ.get("EXECUTED_SUITES", "").split())
    pending_items = os.environ.get("PENDING_SUITES", "").split()
    pending, errors = parse_pending(pending_items)

    missing = sorted(discovered - executed - pending)
    unknown = sorted((executed | pending) - discovered)
    if errors or missing or unknown:
        print(
            f"FAIL test-discovery discovered={len(discovered)} executed={len(executed)} "
            f"pending={len(pending)} missing={len(missing)} unknown={len(unknown)}"
        )
        for error in errors:
            print(f"FAIL test-discovery {error}")
        for suite in missing:
            print(f"FAIL test-discovery unaccounted suite: {suite}")
        for suite in unknown:
            print(f"FAIL test-discovery entry is not discovered: {suite}")
        return 1

    print(
        f"PASS test-discovery discovered={len(discovered)} executed={len(executed)} "
        f"pending={len(pending)}"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
