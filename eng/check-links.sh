#!/usr/bin/env bash
# Check repository-local Markdown links and reject links to ignored artifacts/.
set -euo pipefail
ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cd "$ROOT"
if command -v python3 >/dev/null 2>&1; then
  PYTHON_CMD=(python3)
elif command -v python >/dev/null 2>&1; then
  PYTHON_CMD=(python)
elif command -v py >/dev/null 2>&1; then
  PYTHON_CMD=(py -3)
else
  echo 'FAIL Python 3 not found.' >&2
  exit 127
fi
"${PYTHON_CMD[@]}" -B - <<'PY'
from pathlib import Path
import re
import subprocess
import sys
from urllib.parse import unquote

root = Path.cwd().resolve()
raw_paths = subprocess.check_output(
    ["git", "ls-files", "--cached", "--others", "--exclude-standard", "-z", "--", "*.md"]
)
markdown = sorted({Path(item.decode()) for item in raw_paths.split(b"\0") if item})
link_pattern = re.compile(r"!?\[[^\]]*\]\(([^)]+)\)")
reference_pattern = re.compile(r"^\s{0,3}\[([^\]]+)\]:\s*(<[^>]+>|\S+)", re.MULTILINE)
heading_pattern = re.compile(r"^\s{0,3}(#{1,6})\s+(.+?)\s*#*\s*$")
html_anchor = re.compile(r"<a\s+(?:id|name)=[\"']([^\"']+)[\"']", re.IGNORECASE)
errors = []
links_checked = 0

def anchors(path):
    result = set()
    duplicates = {}
    text = path.read_text(encoding="utf-8", errors="replace")
    for line in text.splitlines():
        for match in html_anchor.finditer(line):
            result.add(match.group(1))
        heading = heading_pattern.match(line)
        if not heading:
            continue
        label = re.sub(r"`([^`]*)`", r"\1", heading.group(2))
        label = re.sub(r"<[^>]+>", "", label)
        label = re.sub(r"\[([^\]]+)\]\([^)]*\)", r"\1", label)
        slug = label.lower()
        slug = re.sub(r"[^\w\- ]", "", slug, flags=re.UNICODE).strip().replace(" ", "-")
        count = duplicates.get(slug, 0)
        duplicates[slug] = count + 1
        result.add(slug if count == 0 else f"{slug}-{count}")
    return result

anchor_cache = {}
for source in markdown:
    source_path = root / source
    if not source_path.is_file():
        continue
    content = source_path.read_text(encoding="utf-8", errors="replace")
    targets = [match.group(1) for match in link_pattern.finditer(content)]
    targets.extend(match.group(2) for match in reference_pattern.finditer(content) if not match.group(1).startswith("^"))
    for target in targets:
        target = target.strip()
        if target.startswith("<") and ">" in target:
            target = target[1:target.index(">")]
        else:
            target = re.split(r"\s+['\"]", target, maxsplit=1)[0]
        if not target or target.startswith(("http://", "https://", "mailto:", "tel:", "data:", "javascript:")):
            continue
        links_checked += 1
        path_part, separator, fragment = target.partition("#")
        path_part = path_part.partition("?")[0]
        decoded = unquote(path_part)
        if "artifacts" in Path(decoded).parts:
            errors.append(f"{source}: Markdown link targets ignored artifacts/: {target}")
            continue
        if not decoded:
            destination = source_path
        else:
            destination = (source_path.parent / decoded).resolve()
        try:
            destination.relative_to(root)
        except ValueError:
            # Parent-workspace references are outside this checkout; do not read them.
            continue
        if not destination.exists():
            errors.append(f"{source}: missing target {target}")
            continue
        if separator and fragment and destination.is_file() and destination.suffix.lower() == ".md":
            if destination not in anchor_cache:
                anchor_cache[destination] = anchors(destination)
            if fragment not in anchor_cache[destination]:
                errors.append(f"{source}: missing anchor {fragment} in {destination.relative_to(root)}")

if errors:
    print("FAIL markdown links")
    print("\n".join(errors))
    sys.exit(1)
print(f"SUMMARY markdown-links=PASS checked={links_checked} files={len(markdown)} ignored-artifact-links=0")
PY
