#!/usr/bin/env bash
# Enforce the wave-demo shape: the newest docs/demo/W<N>.md exists, every card
# carries Why / See it / Delta / Still not true, each stays inside its word
# budget, and every image or artifact it points at resolves.
set -euo pipefail
ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cd "$ROOT"
if command -v python3 >/dev/null 2>&1; then
  PYTHON_CMD=(python3)
elif command -v python - >/dev/null 2>&1; then
  PYTHON_CMD=(python)
elif command -v py >/dev/null 2>&1; then
  PYTHON_CMD=(py -3)
else
  echo 'FAIL Python 3 not found.' >&2
  exit 127
fi
"${PYTHON_CMD[@]}" -B - <<'PY'
import re
import sys
from pathlib import Path

CARD_WORDS = 200
FIELDS = ("**Why.**", "**See it.**", "**Delta.**", "**Still not true.**")
demo = Path("docs/demo")

waves = []
for path in demo.glob("W*.md"):
    match = re.fullmatch(r"W(\d+)\.md", path.name)
    if match:
        waves.append((int(match.group(1)), path))
if not waves:
    print("FAIL demo guard — no docs/demo/W<N>.md exists")
    sys.exit(1)

number, path = max(waves)
text = path.read_text(encoding="utf-8")
errors = []
cards = re.split(r"(?m)^### Card ", text)[1:]
if not cards:
    errors.append(f"{path.name}: no '### Card' sections")

for index, card in enumerate(cards, start=1):
    title = card.splitlines()[0].strip(" ·—-") if card.splitlines() else f"card {index}"
    for field in FIELDS:
        if field not in card:
            errors.append(f"{path.name}: card {index} ({title}) is missing {field}")
    body = re.sub(r"(?m)^\|.*$", " ", card)
    body = re.sub(r"!\[[^\]]*\]\([^)]*\)", " ", body)
    words = len(re.findall(r"[A-Za-z0-9][A-Za-z0-9'’._/-]*", body))
    if words > CARD_WORDS:
        errors.append(f"{path.name}: card {index} ({title}) is {words} words, budget {CARD_WORDS}")

artifacts = set()
for target in re.findall(r"!\[[^\]]*\]\(([^)]+)\)", text):
    artifacts.add(target)
for target in re.findall(r"\[[^\]]*\]\((w\d+/[^)]+)\)", text):
    artifacts.add(target)
if not artifacts:
    errors.append(f"{path.name}: no rendered artifact — every wave owes at least one")

for target in sorted(artifacts):
    resolved = (path.parent / target.split("#")[0]).resolve()
    if not resolved.is_file() or resolved.stat().st_size == 0:
        errors.append(f"{path.name}: artifact does not resolve — {target}")

if errors:
    print("FAIL demo guard")
    print("\n".join(errors))
    sys.exit(1)

print(f"SUMMARY demo=PASS wave=W{number} cards={len(cards)} artifacts={len(artifacts)} "
      f"budget={CARD_WORDS} words")
PY
