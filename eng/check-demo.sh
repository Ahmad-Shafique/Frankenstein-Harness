#!/usr/bin/env bash
# Enforce the wave-demo shape across all docs/demo/W<N>.md files:
# owner brief budget, ordered non-empty fields, word ceilings, resolving media
# and evidence receipts, commit SHAs, and matching docs/PRODUCT.md ledger rows.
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
import re
import subprocess
import sys
from pathlib import Path

OWNER_BRIEF_MAX_LINES = 12
OWNER_BRIEF_MAX_WORDS = 140
CARD_PROSE_WORDS = 200
CARD_TOTAL_WORDS = 320
MIN_FIELD_WORDS = 6
BASE_FIELDS = ("**Why.**", "**See it.**", "**Delta.**", "**Still not true.**")
MEDIA_EXTS = {".png", ".svg", ".jpg", ".jpeg", ".webp", ".gif", ".mp4", ".webm"}

demo = Path("docs/demo")
product_path = Path("docs/PRODUCT.md")

waves = []
for path in demo.glob("W*.md"):
    match = re.fullmatch(r"W(\d+)\.md", path.name)
    if match:
        waves.append((int(match.group(1)), path))
if not waves:
    print("FAIL demo guard — no docs/demo/W<N>.md exists")
    sys.exit(1)

waves.sort(key=lambda item: item[0])
errors = []

if not product_path.is_file():
    errors.append("docs/PRODUCT.md: missing file")
    product_text = ""
else:
    product_text = product_path.read_text(encoding="utf-8")
    ledger_match = re.search(r"(?ms)^## Capability ledger\s*\n(.*?)(?=^## |\Z)", product_text)
    if not ledger_match or not ledger_match.group(1).strip():
        errors.append("docs/PRODUCT.md: missing or empty '## Capability ledger' section")
    not_demo_match = re.search(r"(?ms)^## Not demoable today\s*\n(.*?)(?=^## |\Z)", product_text)
    if not not_demo_match or not not_demo_match.group(1).strip():
        errors.append("docs/PRODUCT.md: missing or empty '## Not demoable today' section")

total_cards = 0
total_artifacts = 0

def count_words(text: str) -> int:
    return len(re.findall(r"[A-Za-z0-9][A-Za-z0-9'’._/-]*", text))

def git_output(*args: str) -> str:
    result = subprocess.run(["git", *args], text=True, capture_output=True)
    if result.returncode != 0:
        raise RuntimeError(result.stderr.strip() or f"git {' '.join(args)} failed")
    return result.stdout.strip()

def tracked_markdown_paths() -> list[Path]:
    names = git_output("ls-files", "--cached", "--", "docs/demo/*.md").splitlines()
    names.extend(git_output("ls-files", "--cached", "--", "README.md", "tests/m4/linux-host/README.md").splitlines())
    return [Path(name) for name in sorted(set(names))]

def linked_milestone5_receipts(path: Path, text: str) -> list[Path]:
    receipts = []
    for target in re.findall(r"\[[^\]]*\]\(([^)]+)\)", text):
        clean = target.split("#")[0].split("?")[0]
        if not re.search(r"(?:^|/)LX-[^/]+\.md$", clean):
            continue
        resolved = (path.parent / clean).resolve()
        if "docs/evidence/milestone-5/" in resolved.as_posix() and resolved.is_file():
            receipts.append(resolved)
    return receipts

for number, path in waves:
    text = path.read_text(encoding="utf-8")

    # 1. Owner brief at top of W<N>.md
    brief_match = re.search(
        r"(?ms)^## Owner brief\s*\n(.*?)(?=^---$|^### Card |^## |\Z)", text
    )
    if not brief_match:
        errors.append(f"{path.name}: missing '## Owner brief' section")
    else:
        brief_body = brief_match.group(1).strip()
        non_empty_lines = [ln for ln in brief_body.splitlines() if ln.strip()]
        brief_words = count_words(brief_body)
        if not non_empty_lines:
            errors.append(f"{path.name}: '## Owner brief' is empty")
        if len(non_empty_lines) > OWNER_BRIEF_MAX_LINES:
            errors.append(
                f"{path.name}: '## Owner brief' has {len(non_empty_lines)} non-empty lines, max {OWNER_BRIEF_MAX_LINES}"
            )
        if brief_words > OWNER_BRIEF_MAX_WORDS:
            errors.append(
                f"{path.name}: '## Owner brief' has {brief_words} words, max {OWNER_BRIEF_MAX_WORDS}"
            )

        progress_lines = [
            line for line in brief_body.splitlines()
            if re.search(r"\bM4(?:/AA)? register rows moved\s*:", line, re.IGNORECASE)
        ]
        explicit_progress = False
        for line in progress_lines:
            value = re.split(r"\bM4(?:/AA)? register rows moved\s*:", line, maxsplit=1, flags=re.IGNORECASE)[1]
            if re.match(r"\s*(?:\d+\b|none\b|(?:AA|M4)-\d+\b)", value, re.IGNORECASE):
                explicit_progress = True
        # W2 predates this field but already records an explicit before/after M4
        # acceptance-row count in its owner-brief cost line; retain that evidence
        # as the sole legacy equivalent allowed by this slice's write boundary.
        if number == 2 and re.search(
            r"\b\d+\s*/\s*\d+\s*(?:→|->)\s*\d+\s*/\s*\d+\s+M4 acceptance rows\b",
            brief_body,
            re.IGNORECASE,
        ):
            explicit_progress = True
        if len(progress_lines) > 1:
            errors.append(f"{path.name}: '## Owner brief' has multiple M4/AA register progress lines")
        elif not explicit_progress:
            errors.append(
                f"{path.name}: '## Owner brief' needs an explicit M4/AA register rows moved count or list (or historical M4 wording)"
            )

    # 2. PRODUCT.md Capability ledger row for W<N>
    if product_text:
        ledger_match = re.search(r"(?ms)^## Capability ledger\s*\n(.*?)(?=^## |\Z)", product_text)
        if ledger_match:
            if not re.search(rf"(?m)^\|\s*W{number}\b", ledger_match.group(1)):
                errors.append(f"docs/PRODUCT.md: '## Capability ledger' is missing a row for W{number}")

    # 3. Split cards cleanly without absorbing wave footer
    raw_cards = re.split(r"(?m)^### Card ", text)[1:]
    if not raw_cards:
        errors.append(f"{path.name}: no '### Card' sections")

    wave_artifacts = set()
    for target in re.findall(r"!\[[^\]]*\]\(([^)]+)\)", text):
        wave_artifacts.add(target)
    for target in re.findall(rf"\[[^\]]*\]\((w{number}/[^)]+)\)", text):
        wave_artifacts.add(target)

    if not wave_artifacts:
        errors.append(f"{path.name}: no rendered artifact — every wave owes at least one")

    has_rendered_media = False
    for target in sorted(wave_artifacts):
        target_clean = target.split("#")[0].split("?")[0]
        resolved = (path.parent / target_clean).resolve()
        if not resolved.is_file() or resolved.stat().st_size == 0:
            errors.append(f"{path.name}: artifact does not resolve — {target}")
        elif resolved.suffix.lower() in MEDIA_EXTS:
            has_rendered_media = True

    if wave_artifacts and not has_rendered_media:
        errors.append(
            f"{path.name}: no rendered media file ({', '.join(sorted(MEDIA_EXTS))}) found"
        )

    total_artifacts += len(wave_artifacts)

    for index, raw_card in enumerate(raw_cards, start=1):
        card = re.split(r"(?m)^(?:---|## )\s*$", raw_card, maxsplit=1)[0]
        card = re.split(r"(?m)^## ", card, maxsplit=1)[0]
        total_cards += 1
        title = card.splitlines()[0].strip(" ·—-") if card.splitlines() else f"card {index}"

        # Required fields and order
        positions = {}
        missing = []
        for field in BASE_FIELDS:
            pos = card.find(field)
            if pos == -1:
                missing.append(field)
                errors.append(f"{path.name}: card {index} ({title}) is missing {field}")
            else:
                positions[field] = pos

        protects_pos = card.find("**Protects.**")
        if protects_pos != -1:
            positions["**Protects.**"] = protects_pos

        expected_order = list(BASE_FIELDS)
        if "**Protects.**" in positions:
            expected_order = ["**Why.**", "**See it.**", "**Delta.**", "**Protects.**", "**Still not true.**"]

        present_expected = [f for f in expected_order if f in positions]
        actual_order = [f for f, _ in sorted(positions.items(), key=lambda kv: kv[1])]
        if present_expected != actual_order:
            errors.append(
                f"{path.name}: card {index} ({title}) fields out of order: "
                f"expected {' -> '.join(present_expected)}, got {' -> '.join(actual_order)}"
            )

        # Extract field bodies and enforce >= MIN_FIELD_WORDS
        ordered_present = sorted(positions.items(), key=lambda kv: kv[1])
        field_bodies = {}
        for idx, (fname, fpos) in enumerate(ordered_present):
            start = fpos + len(fname)
            end = ordered_present[idx + 1][1] if idx + 1 < len(ordered_present) else len(card)
            body_text = card[start:end].strip()
            field_bodies[fname] = body_text
            # Strip markdown table separator lines before counting words
            cleaned_for_words = re.sub(r"(?m)^\|[\s:\-|]+\|\s*$", " ", body_text)
            fwords = count_words(cleaned_for_words)
            if fwords < MIN_FIELD_WORDS:
                errors.append(
                    f"{path.name}: card {index} ({title}) field {fname} has {fwords} words (minimum {MIN_FIELD_WORDS})"
                )

        # If Delta starts with "User impact: not measured", Protects is mandatory
        delta_body = field_bodies.get("**Delta.**", "")
        if delta_body.startswith("User impact: not measured") and "**Protects.**" not in positions:
            errors.append(
                f"{path.name}: card {index} ({title}) Delta starts with 'User impact: not measured' but is missing **Protects.**"
            )

        # Word budgets: prose <= 200, total including tables <= 320
        prose_only = re.sub(r"(?m)^\|.*$", " ", card)
        prose_only = re.sub(r"!\[[^\]]*\]\([^)]*\)", " ", prose_only)
        prose_words = count_words(prose_only)
        if prose_words > CARD_PROSE_WORDS:
            errors.append(
                f"{path.name}: card {index} ({title}) is {prose_words} prose words, budget {CARD_PROSE_WORDS}"
            )

        total_body = re.sub(r"(?m)^\|[\s:\-|]+\|\s*$", " ", card)
        total_body = re.sub(r"!\[[^\]]*\]\([^)]*\)", " ", total_body)
        total_words = count_words(total_body)
        if total_words > CARD_TOTAL_WORDS:
            errors.append(
                f"{path.name}: card {index} ({title}) is {total_words} total words (including tables), budget {CARD_TOTAL_WORDS}"
            )

        # Card visual requirement: resolving artifact under w<N>/ OR table with >= 2 data rows
        card_artifacts = re.findall(rf"!\[[^\]]*\]\((w{number}/[^)]+)\)", card)
        card_artifacts += re.findall(rf"\[[^\]]*\]\((w{number}/[^)]+)\)", card)
        has_valid_card_artifact = False
        for target in card_artifacts:
            resolved = (path.parent / target.split("#")[0].split("?")[0]).resolve()
            if resolved.is_file() and resolved.stat().st_size > 0:
                has_valid_card_artifact = True
                break

        table_lines = [ln for ln in card.splitlines() if ln.strip().startswith("|")]
        data_rows = [
            ln for ln in table_lines
            if not re.fullmatch(r"\|[\s:\-|]+\|", ln.strip())
        ]
        # First non-separator row is header; require >= 2 data rows after header (>= 3 non-sep rows)
        has_table = len(data_rows) >= 3
        if not has_valid_card_artifact and not has_table:
            errors.append(
                f"{path.name}: card {index} ({title}) needs a resolving w{number}/ artifact or a table with >= 2 data rows"
            )

        # Receipt link under docs/evidence/...
        receipt_links = []
        for target in re.findall(r"\[[^\]]*\]\(([^)]+)\)", card):
            clean = target.split("#")[0].split("?")[0]
            if "evidence/" in clean:
                resolved = (path.parent / clean).resolve()
                if resolved.is_file() and resolved.stat().st_size > 0:
                    receipt_links.append(clean)
                else:
                    errors.append(
                        f"{path.name}: card {index} ({title}) receipt link does not resolve — {target}"
                    )
        if not receipt_links:
            errors.append(
                f"{path.name}: card {index} ({title}) is missing a resolving lane receipt link under docs/evidence/"
            )

        # Commit SHA (7-40 hex chars with at least one a-f letter)
        if not re.search(r"\b(?=[0-9a-f]*[a-f])[0-9a-f]{7,40}\b", card):
            errors.append(
                f"{path.name}: card {index} ({title}) is missing a 7-40 char commit SHA"
            )

# Every cited commit in a wave or its linked LX receipt must be in this tree's
# ancestry. Do not let a valid-looking abbreviated SHA silently point at a lane
# commit that was rebased away before integration.
sha_paths = set()
for _, path in waves:
    sha_paths.add(path.resolve())
    sha_paths.update(linked_milestone5_receipts(path, path.read_text(encoding="utf-8")))
for path in sorted(sha_paths):
    text = path.read_text(encoding="utf-8")
    relpath = path.relative_to(Path.cwd()).as_posix()
    commit_tokens = set(re.findall(
        r"(?<![0-9a-f])[0-9a-f]{7,40}(?![0-9a-f])", text, re.IGNORECASE
    ))
    for sha in sorted(commit_tokens):
        isolated_or_labeled = False
        for match in re.finditer(re.escape(sha), text, re.IGNORECASE):
            line_start = text.rfind("\n", 0, match.start()) + 1
            line_end = text.find("\n", match.end())
            if line_end < 0:
                line_end = len(text)
            line = text[line_start:line_end].lower()
            tick = chr(96)
            code_start = text.rfind(tick, 0, match.start())
            code_end = text.find(tick, match.end())
            isolated_inline_code = (
                code_start >= 0 and code_end >= 0 and text[code_start + 1:code_end].strip() == sha
            )
            context_words = set(re.findall(r"[a-z]+", line))
            has_commit_context = bool(
                context_words.intersection({"sha", "commit", "lane", "merge", "base"})
            )
            if isolated_inline_code or has_commit_context:
                isolated_or_labeled = True
                break
        resolves_as_commit = subprocess.run(
            ["git", "rev-parse", "--verify", "--quiet", sha + "^{commit}"],
            text=True,
            capture_output=True,
        ).returncode == 0
        # A plain English word such as "succeeded" and a numeric timestamp can
        # look hexadecimal. Include standalone/labeled citations and any token
        # that Git resolves as a commit; then require ancestry below.
        if not (isolated_or_labeled or resolves_as_commit):
            continue
        result = subprocess.run(
            ["git", "merge-base", "--is-ancestor", sha, "HEAD"],
            text=True,
            capture_output=True,
        )
        if result.returncode != 0:
            errors.append(f"{relpath}: cited commit SHA {sha} is not an ancestor of HEAD")

# Keep rendered docs portable. Scan tracked Markdown only so generated and
# ignored evidence can never make a clean source checkout depend on this host.
personal_path_patterns = (
    (re.compile(r"/home/dev/", re.IGNORECASE), "/home/dev/"),
    (re.compile(r"/Users/", re.IGNORECASE), "/Users/"),
    (re.compile(r"F:\\", re.IGNORECASE), "F:\\"),
    (re.compile(r"C:\\Users\\", re.IGNORECASE), "C:\\Users\\"),
)
for path in tracked_markdown_paths():
    text = path.read_text(encoding="utf-8")
    for line_number, line in enumerate(text.splitlines(), start=1):
        for pattern, label in personal_path_patterns:
            if pattern.search(line):
                errors.append(f"{path.as_posix()}:{line_number}: personal host path contains {label}")
                break

if errors:
    print("FAIL demo guard")
    print("\n".join(errors))
    sys.exit(1)

wave_names = ",".join(f"W{n}" for n, _ in waves)
print(
    f"SUMMARY demo=PASS waves={wave_names} cards={total_cards} artifacts={total_artifacts} "
    f"budget={CARD_PROSE_WORDS}/{CARD_TOTAL_WORDS} words"
)
PY
